using System.Text.Json;

namespace PracticeHud.Core;

public static class WeaponSettings
{
    public static ScoringRules Load(string path, ScoringRules fallback)
    {
        if (!File.Exists(path)) return fallback;
        var saved = JsonSerializer.Deserialize<ScoringRules>(File.ReadAllBytes(path));
        return Normalize(saved ?? throw new JsonException());
    }

    private static ScoringRules Normalize(ScoringRules saved)
    {
        var overrides = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        if (saved.Overrides != null)
            foreach (var (key,value) in saved.Overrides)
                if (string.IsNullOrWhiteSpace(key) || !double.IsFinite(value) || value < 0 ||
                    !overrides.TryAdd(key,value)) throw new JsonException();
        if (!double.IsFinite(saved.ReferencePercent) || saved.ReferencePercent is <= 0 or > 100 ||
            saved.Policy is { LookbackMs: < 1 or > 10000 } or { MovingSpeed: <= 0 } or { MinimumDrop: <= 0 }
                or { LandingTicks: < 0 } or { BurstTicks: < 0 } or { AdjacentTicks: < 0 }) throw new JsonException();
        return saved with { Overrides = overrides };
    }

    public static void Save(string path, ScoringRules rules)
    {
        rules = Normalize(rules);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(rules));
        File.Move(path + ".tmp", path, true);
    }
}
