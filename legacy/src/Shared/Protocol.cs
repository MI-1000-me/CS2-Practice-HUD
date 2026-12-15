namespace PracticeHud.Shared;

public static class Protocol
{
    public const int Version = 1;
    public const string PipeName = "CS2PracticeHud.v1";
}

public sealed record GameMessage(
    int Version,
    string Kind,
    string Session,
    long Sequence,
    long Tick,
    double ServerTime,
    double Speed,
    bool Grounded,
    string Weapon,
    string Player,
    bool LocalPractice,
    long ObservedUtcTicks = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double MaxSpeed { get; init; }
}

public enum ShotVerdict { Excluded, Good, Bad, Uncertain }

public sealed record ShotAssessment(ShotVerdict Verdict, double Speed, string Reason);

public sealed class ShotClassifier
{
    private readonly Queue<GameMessage> _samples = new();
    private long _lastShotTick = -1;
    private long _lastAirborneTick = -1000;
    public int Good { get; private set; }
    public int Bad { get; private set; }
    public double? LastShotSpeed { get; private set; }
    public double Rate => Good + Bad == 0 ? 0 : 100.0 * Good / (Good + Bad);
    public string RateText => Good + Bad == 0 ? "—" : $"{Rate:F1}%";
    public static double? Limit(GameMessage shot, double manual, bool automatic)
    {
        if (double.IsFinite(manual) && manual > 0) return manual;
        if (!automatic || !double.IsFinite(shot.MaxSpeed) || shot.MaxSpeed <= 0) return null;
        return shot.MaxSpeed * 34 / 100;
    }

    public void AddSample(GameMessage sample)
    {
        if (!sample.Grounded) _lastAirborneTick = sample.Tick;
        _samples.Enqueue(sample);
        while (_samples.Count > 96) _samples.Dequeue();
    }

    public ShotAssessment Assess(GameMessage shot, double? threshold)
    {
        LastShotSpeed = shot.Speed;
        if (!shot.LocalPractice) return new(ShotVerdict.Excluded, shot.Speed, "非本地练习");
        var previousShot = _lastShotTick;
        _lastShotTick = shot.Tick;
        if (!shot.Grounded || shot.Tick - _lastAirborneTick < 3)
            return new(ShotVerdict.Excluded, shot.Speed, "非本地或非地面射击");
        bool repeated = previousShot >= 0 && shot.Tick - previousShot < 16;
        if (repeated) return new(ShotVerdict.Excluded, shot.Speed, "连续射击");
        if (threshold is null)
            return new(ShotVerdict.Excluded, shot.Speed, "缺少速度分界");
        // Count each movement only once. A sample after the event cannot qualify it.
        if (shot.Speed < threshold && !_samples.Any(s => s.Grounded && s.Tick > previousShot &&
            s.Tick > _lastAirborneTick && shot.Tick-s.Tick is >= 0 and <= 64 && s.Speed >= threshold))
            return new(ShotVerdict.Excluded, shot.Speed, "原地射击或没有新的移动");
        // A one-tick boundary band avoids treating sampling error as certainty.
        var nearby = _samples.Where(x => Math.Abs(x.Tick - shot.Tick) <= 1).ToArray();
        if (nearby.Length == 0)
            return new(ShotVerdict.Uncertain, shot.Speed, "缺少相邻速度样本");
        var min = Math.Min(shot.Speed, nearby.Min(x => x.Speed));
        var max = Math.Max(shot.Speed, nearby.Max(x => x.Speed));
        if (min < threshold && max >= threshold)
            return new(ShotVerdict.Uncertain, shot.Speed, "阈值附近存在采样歧义");
        if (shot.Speed < threshold) { Good++; return new(ShotVerdict.Good, shot.Speed, "已停稳"); }
        Bad++;
        return new(ShotVerdict.Bad, shot.Speed, "未停稳");
    }

    public void ClearMotion()
    {
        _samples.Clear();
        _lastShotTick = -1; _lastAirborneTick = -1000;
    }
    public void Reset()
    {
        ClearMotion(); Good = Bad = 0; LastShotSpeed = null;
    }
}
