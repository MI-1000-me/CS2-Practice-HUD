#nullable enable
namespace PracticeHud.Core;

public sealed record KeyTile(string Label, string Color);
public sealed record HudFrame(long SampleMs, IReadOnlyList<KeyTile> Keys, string? Speed,
    string? Rate, double Scale, double Opacity, string Background)
{
    public bool Fresh(long now) => SampleMs >= 0 && now - SampleMs is >= 0 and < 400;

    public bool SameContent(HudFrame? other) => other != null &&
        Speed == other.Speed && Rate == other.Rate && Scale == other.Scale &&
        Opacity == other.Opacity && Background == other.Background && Keys.SequenceEqual(other.Keys);
}
