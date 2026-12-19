using System.Globalization;

namespace PracticeHud.Core;

// The desktop owns both the semantic snapshot and the rendered frame.
// Only the rendered frame is intended for a future widget connection.
public sealed record HudSnapshot(KeyState Input, double Speed, Score Score, Verdict? Feedback);
public sealed record HudStyle
{
    public string Background { get; init; } = "#101318";
    public string Pressed { get; init; } = "#E6E9EE";
    public string Good { get; init; } = "#31B86A";
    public string Bad { get; init; } = "#EE5353";
    public string Uncertain { get; init; } = "#E9B949";
    public int FeedbackMs { get; init; } = 650;
    public double Opacity { get; init; } = 0.82;
    public double Scale { get; init; } = 1;
    public bool ShowKeys { get; init; } = true;
    public bool ShowSpeed { get; init; } = true;
    public bool ShowRate { get; init; } = true;
    public bool FollowJumpBindings { get; init; } = true;
    public bool AutoThreshold { get; init; } = true;
    public Dictionary<string,double> WeaponThresholds { get; init; } = new();
}

public sealed record KeyTile(string Label, string Color);
public sealed record HudFrame(long CreatedMs, IReadOnlyList<KeyTile> Keys, string? Speed,
    string? Rate, double Scale, double Opacity);

public sealed record HudOutput(HudSnapshot Snapshot, HudFrame Frame);

public sealed class HudCenter(HudStyle style)
{
    private volatile HudOutput? latest;
    public HudOutput? Latest => latest;
    public void Hide() => latest = null;

    public void Publish(MotionSample motion, KeyState keys, Score score, Assessment? feedback, long now)
    {
        long age = feedback == null ? -1 : now - (long)feedback.Shot.Motion.Time.TotalMilliseconds;
        Verdict? active = age >= 0 && age < style.FeedbackMs ? feedback?.Verdict : null;
        var snapshot = new HudSnapshot(keys, motion.Speed, score, active);
        latest = new(snapshot, Render(snapshot, now));
    }

    private HudFrame Render(HudSnapshot snapshot, long now)
    {
        var color = snapshot.Feedback switch
        {
            Verdict.Good => style.Good,
            Verdict.Bad => style.Bad,
            Verdict.Uncertain => style.Uncertain,
            _ => null
        };
        var tiles = new KeyTile[style.ShowKeys ? KeyState.Count : 0];
        for (int i = 0; i < tiles.Length; i++)
        {
            var normal = snapshot.Input.Pressed(i) ? style.Pressed : style.Background;
            tiles[i] = new(snapshot.Input.Label(i), i == KeyState.LeftMouse ? color ?? normal : normal);
        }
        string? rate = snapshot.Score.Rate is double percent
            ? percent.ToString("F1", CultureInfo.InvariantCulture) + "%" : "—";
        return new(now, Array.AsReadOnly(tiles),
            style.ShowSpeed ? snapshot.Speed.ToString("F1", CultureInfo.InvariantCulture) + " u/s" : null,
            style.ShowRate ? rate : null, style.Scale, style.Opacity);
    }
}
