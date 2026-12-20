namespace PracticeHud.Core;

public enum Verdict { Good, Bad, Uncertain, Excluded }
public sealed record Shot(MotionSample Motion, string Weapon, double? Limit);
public sealed record Assessment(Shot Shot, Verdict Verdict, string Reason);
public sealed record Score(int Good = 0, int Bad = 0, int Uncertain = 0, Assessment? Last = null)
{
    public double? Rate => Good + Bad == 0 ? null : 100d * Good / (Good + Bad);
}

public sealed record ScoringRules(bool Automatic = true, IReadOnlyDictionary<string,double>? Overrides = null)
{
    public double? Limit(string weapon, double maximum)
    {
        var name = weapon.StartsWith("weapon_", StringComparison.OrdinalIgnoreCase) ? weapon[7..] : weapon;
        if (Overrides != null && Overrides.TryGetValue(name, out var manual) && double.IsFinite(manual) && manual > 0)
            return manual;
        return Automatic && double.IsFinite(maximum) && maximum > 0 ? maximum * 34 / 100 : null;
    }
}

// Mutated only on the receiver loop. The HUD reads the immutable aggregate, never the pending shot.
internal sealed class ShotAnalysis(MotionHistory history)
{
    private long previous = -1, airborne = -1000;
    private Shot? pending;
    private long airborneAtFire;
    public Score Score { get; private set; } = new();
    public Assessment? Feedback { get; private set; }
    public event Action<Assessment>? Settled;

    public void Fire(Shot shot)
    {
        Settle();
        // 曾经在结算时读取最新腾空 Tick，开枪后立即起跳会把上一枪误判为刚落地。
        // 在开枪时保存落地保护所需的状态，后续腾空只影响之后的射击。
        airborneAtFire = airborne;
        pending = shot;
    }

    public void Observe(MotionSample sample)
    {
        if (!sample.Grounded) airborne = sample.Tick;
        if (pending != null && sample.Tick > pending.Motion.Tick) Settle();
    }

    public void End(bool death)
    {
        if (death && pending != null)
            Record(new(pending, Verdict.Uncertain, "死亡前缺少后续采样"));
        pending = null;
        Feedback = null;
        previous = -1;
        airborne = -1000;
    }

    private void Settle()
    {
        if (pending is not { } shot) return;
        pending = null;
        var result = Evaluate(shot);
        previous = shot.Motion.Tick;
        Record(result);
    }

    private void Record(Assessment result)
    {
        Score = Score with
        {
            Good = Score.Good + (result.Verdict == Verdict.Good ? 1 : 0),
            Bad = Score.Bad + (result.Verdict == Verdict.Bad ? 1 : 0),
            Uncertain = Score.Uncertain + (result.Verdict == Verdict.Uncertain ? 1 : 0),
            Last = result
        };
        if (result.Verdict != Verdict.Excluded) Feedback = result;
        Settled?.Invoke(result);
    }

    private Assessment Evaluate(Shot shot)
    {
        var m = shot.Motion;
        if (!m.Grounded || m.Tick - airborneAtFire < 3) return new(shot, Verdict.Excluded, "非地面或刚落地");
        if (previous >= 0 && m.Tick - previous < 16) return new(shot, Verdict.Excluded, "连续射击");
        if (shot.Limit is not double limit) return new(shot, Verdict.Excluded, "缺少速度分界");

        bool moved = m.Speed >= limit, nearby = false, crossed = false;
        for (int i = history.Count - 1; i >= 0 && i >= history.Count - 96; --i)
        {
            var s = history.At(i);
            long delta = m.Tick - s.Tick;
            if (delta > 64) break;
            // 起跳后的空中速度不能用来判断上一枪的地面速度是否跨过分界。
            if (!s.Grounded) continue;
            if (delta >= 0 && s.Tick > previous && s.Tick > airborneAtFire && s.Speed >= limit)
                moved = true;
            if (delta is < -1 or > 1) continue;
            nearby = true;
            crossed |= (s.Speed < limit) != (m.Speed < limit);
        }
        if (!moved) return new(shot, Verdict.Excluded, "原地射击或没有新的移动");
        if (!nearby || crossed) return new(shot, Verdict.Uncertain, nearby ? "阈值附近存在采样歧义" : "缺少相邻速度样本");
        return m.Speed < limit ? new(shot, Verdict.Good, "已停稳") : new(shot, Verdict.Bad, "未停稳");
    }
}
