using PracticeHud.Core;

namespace PracticeHud.Transport;

// 仅接收循环修改。断线续写仅影响诊断文件，不改变正式练习分场。
internal sealed class PracticeTrace(DiagnosticLog log)
{
    private string? interruptedMap;
    private long interruptedAt, lastTick = -1, lastSample = -1, samples, shots;
    private bool pending;
    private Assessment? settled;
    private long lastShot = -1, lastAir = -1;

    public void Begin(Packet p, Guid id, ScoringRules rules)
    {
        bool resume = interruptedMap == p.Map && p.Tick >= lastTick &&
            p.Milliseconds - interruptedAt is >= 0 and <= 5000;
        interruptedMap = null;
        if (!resume)
        {
            log.BeginPractice();
            samples = shots = 0;
        }
        lastTick = p.Tick;
        lastSample = -1;
        var policy = rules.Policy ?? new();
        log.Info("Practice", $"Session started id={id} resumeTrace={resume}");
        log.Detail(resume ? "RECONNECT" : "BEGIN", $"format=1 id={id} tick={p.Tick} ms={p.Milliseconds} reference={rules.ReferencePercent} burst={policy.BurstTicks} landing={policy.LandingTicks} adjacent={policy.AdjacentTicks} lookbackMs={policy.LookbackMs}");
    }

    public void Spawn(Packet p)
    {
        lastSample = lastShot = lastAir = -1;
        log.Detail("SPAWN", $"tick={p.Tick} ms={p.Milliseconds}");
    }

    public void Sample(Packet p, long sequence, MotionSample motion)
    {
        if (lastSample >= 0 && p.Tick > lastTick + 1)
            log.Detail("GAP", $"expected={lastTick+1} actual={p.Tick} missing={p.Tick-lastTick-1}");
        log.Detail("MOTION", $"seq={sequence} tick={p.Tick} ms={p.Milliseconds} intervalMs={(lastSample < 0 ? 0 : p.Milliseconds-lastSample)} latencyMs={Environment.TickCount64-p.Milliseconds} vx={p.X:R} vy={p.Y:R} vz={p.Z:R} speed={motion.Speed:R} ground={p.Grounded}");
        lastSample = p.Milliseconds;
        lastTick = p.Tick;
        if (!p.Grounded) lastAir = p.Tick;
        samples++;
        WriteResult("SAMPLE");
    }

    public void Fire(Packet p, Shot shot, long sequence)
    {
        WriteResult("NEXT_SHOT");
        shots++;
        pending = true;
        var weapon = p.Weapon!;
        if (weapon.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase)) weapon = weapon[7..];
        if (!WeaponNames.Keys.Contains(weapon, StringComparer.OrdinalIgnoreCase)) weapon = "unknown";
        log.Detail("SHOT", $"id={shots} seq={sequence} tick={p.Tick} ms={p.Milliseconds} weapon={weapon} speed={shot.Motion.Speed:R} ground={p.Grounded} mode={p.Telemetry?.Mode} maxSpeed={p.MaxSpeed:R} limit={shot.Limit:R} source={shot.Source} previousShotTick={lastShot} lastAirTick={lastAir}");
        lastShot = p.Tick;
    }

    // 先写触发结算的移动样本，再输出判定。下一枪到来时先结算旧编号。
    public void Settled(Assessment result) => settled = result;

    private void WriteResult(string trigger)
    {
        if (settled is not { } result) return;
        settled = null;
        var facts = result.Shot.Movement;
        var reason = result.Reason switch {
            "死亡前缺少后续采样" => "DEATH_PENDING", "非地面或刚落地" => "AIR_OR_LANDING",
            "连续射击" => "BURST", "原地射击或没有新的移动" => "STATIONARY",
            "缺少可靠分界" => "NO_LIMIT", "移动中未急停" => "NOT_BRAKING",
            "阈值附近存在采样歧义" => "THRESHOLD_CROSSED", "缺少相邻速度样本" => "NO_NEIGHBOR",
            "已停稳" => "STOPPED", "未停稳" => "MOVING", _ => "UNKNOWN"
        };
        log.Detail("RESULT", $"id={shots} tick={result.Shot.Motion.Tick} movement={facts?.Kind} peak={facts?.PeakSpeed:R} acceleration={facts?.Acceleration:R} angle={facts?.DirectionChangeDegrees:R} verdict={result.Verdict} reason={reason} trigger={trigger}");
        pending = false;
    }

    public void End(PracticeRun run, LifeEnd reason, RunEnd end, bool lostPipe)
    {
        WriteResult("DEATH");
        if (pending) log.Detail("DISCARD", $"id={shots} reason={reason}");
        pending = false;
        if (reason == LifeEnd.Death)
        {
            log.Detail("DEATH", $"ms={Environment.TickCount64}");
            return;
        }
        interruptedMap = lostPipe ? run.Map : null;
        interruptedAt = Environment.TickCount64;
        log.Detail("END", $"id={run.Id} reason={end} traceSamples={samples} traceShots={shots} settled={run.Total} good={run.Good} bad={run.Bad} verifiedGood={run.VerifiedGood} verifiedBad={run.VerifiedBad} uncertain={run.Uncertain} excluded={run.Excluded}");
        log.Info("Practice", $"Session ended reason={end} settled={run.Total}");
    }
}
