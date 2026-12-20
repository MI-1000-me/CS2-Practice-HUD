using System.Text.Json;

namespace PracticeHud.Core;

// The v1 file is retained as a read-only backup. Commit the new index last.
internal sealed class PracticeStore(string legacy)
{
    private readonly string directory = Path.ChangeExtension(legacy, "runs");
    private string Index => Path.Combine(directory, "index.json");
    private string FileFor(Guid id) => Path.Combine(directory, id.ToString("N") + ".json");
    private Guid[] committed = [];

    private static T Read<T>(string path) where T : class
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream) ?? throw new JsonException();
    }

    public PracticeRun[] Load()
    {
        bool indexed = File.Exists(Index);
        if (!indexed && !File.Exists(legacy)) return [];
        var runs = Read<PracticeRun[]>(indexed ? Index : legacy);
        if (runs.Length > 30 || runs.Any(r => r == null || r.Id == Guid.Empty || string.IsNullOrWhiteSpace(r.Map)
            || r.Good < 0 || r.Bad < 0 || r.Uncertain < 0 || r.Excluded < 0 || r.VerifiedGood < 0 || r.VerifiedBad < 0 || r.Total <= 0
            || r.Shots == null || !Enum.IsDefined(r.Status)) || runs.Select(r=>r.Id).Distinct().Count()!=runs.Length)
            throw new JsonException();
        for (int i=0; i<runs.Length; i++)
        {
            var run = runs[i];
            var rows = indexed ? Read<ShotRow[]>(FileFor(run.Id)) : run.Shots;
            if (rows == null || rows.Count == 0 || rows.Count > run.Total ||
                (run.Status != RunEnd.Legacy && rows.Count != run.Total) ||
                rows.Any(s => s == null || s.Weapon == null || s.Reason == null || s.Group < 0 || s.ElapsedMs < 0 ||
                    !Enum.IsDefined(s.Source) || !Enum.IsDefined(s.Verdict)))
                throw new JsonException();
            runs[i] = run with { Shots = rows };
        }
        if (indexed) committed = runs.Select(r=>r.Id).ToArray();
        else Save(runs);
        return runs;
    }

    private static void Write<T>(string path, T value)
    {
        using (var stream = File.Create(path + ".tmp")) JsonSerializer.Serialize(stream, value);
        File.Move(path + ".tmp", path, true);
    }

    public void Save(PracticeRun[] history)
    {
        Directory.CreateDirectory(directory);
        foreach (var run in history)
            if (!committed.Contains(run.Id)) Write(FileFor(run.Id),run.Shots);
        Write(Index,history.Select(r=>r with { Shots=[] }).ToArray());
        var previous = committed;
        committed = history.Select(r=>r.Id).ToArray();
        foreach (var id in previous.Except(committed)) File.Delete(FileFor(id));
    }
}
