using System.Text.Json;

namespace PracticeHud.Core;

public static class WeaponSettings
{
    public static ScoringRules Load(string path, ScoringRules fallback)
    {
        if (!File.Exists(path)) return fallback;
        var saved = JsonSerializer.Deserialize<ScoringRules>(File.ReadAllBytes(path));
        if (saved?.Overrides == null) throw new JsonException();
        return new(saved.Automatic, new Dictionary<string,double>(saved.Overrides, StringComparer.OrdinalIgnoreCase));
    }

    public static void Save(string path, ScoringRules rules)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(rules));
        File.Move(path + ".tmp", path, true);
    }
}
