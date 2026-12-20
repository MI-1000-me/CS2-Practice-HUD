using System.Text.Json;

namespace PracticeHud.Core;

// The v1 file is retained as a read-only backup. Commit the new index last.
internal sealed class PracticeStore(string legacy)
{
    private readonly string directory = Path.ChangeExtension(legacy, "runs");
    private string Index => Path.Combine(directory, "index.json");
    private string FileFor(Guid id) => Path.Combine(directory, id.ToString("N") + ".json");
    private Guid[] committed = [];
    private byte[]? baseline;
    public int Skipped { get; private set; }

    private byte[]? ReadIndex()
    {
        try { return File.ReadAllBytes(Index); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static T Read<T>(string path) where T : class
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream) ?? throw new JsonException();
    }

    public PracticeRun[] Load()
    {
        baseline = ReadIndex();
        bool indexed = baseline != null;
        if (!indexed && !File.Exists(legacy)) return [];
        var runs = baseline == null ? Read<PracticeRun[]>(legacy) :
            JsonSerializer.Deserialize<PracticeRun[]>(baseline) ?? throw new JsonException();
        if (runs.Length > 30) throw new JsonException();
        var valid = new List<PracticeRun>();
        var ids = new HashSet<Guid>();
        foreach (var run in runs)
        {
            try
            {
                if (run == null || run.Id == Guid.Empty || string.IsNullOrWhiteSpace(run.Map) ||
                    run.Good < 0 || run.Bad < 0 || run.Uncertain < 0 || run.Excluded < 0 ||
                    run.VerifiedGood < 0 || run.VerifiedBad < 0 || run.Total <= 0 || run.DurationMs < 0 ||
                    !Enum.IsDefined(run.Status) || !ids.Add(run.Id)) throw new JsonException();
                var rows = indexed ? Read<ShotRow[]>(FileFor(run.Id)) : run.Shots;
                if (rows == null || rows.Count == 0 || rows.Count > run.Total ||
                    (run.Status != RunEnd.Legacy && rows.Count != run.Total) ||
                    rows.Any(s => s == null || s.Weapon == null || s.Reason == null || s.Speed < 0 ||
                        s.Group < 0 || s.ElapsedMs < 0 || !Enum.IsDefined(s.Source) || !Enum.IsDefined(s.Verdict)))
                    throw new JsonException();
                if (run.Status != RunEnd.Legacy) ValidateSummary(run, rows);
                valid.Add(run with { Shots = rows });
            }
            // Only isolate known bad data. Never prune a run on a transient sharing/permission error.
            catch (Exception ex) when (indexed && ex is JsonException or FileNotFoundException)
            {
                Skipped++;
            }
        }
        var history = valid.ToArray();
        if (indexed) committed = history.Select(r=>r.Id).ToArray();
        else Save(history);
        return history;
    }

    // 旧版可能只保留最后 200 枪。新版按倒序逐枪核对，不重新判定或改写历史。
    private static void ValidateSummary(PracticeRun run, IReadOnlyList<ShotRow> rows)
    {
        int number = rows.Count;
        int good = 0, bad = 0, verifiedGood = 0, verifiedBad = 0, uncertain = 0, excluded = 0;
        foreach (var row in rows)
        {
            if (row.Number != number--) throw new JsonException();
            switch (row.Verdict)
            {
                case Verdict.Good when row.Source == RatingSource.Verified: verifiedGood++; break;
                case Verdict.Bad when row.Source == RatingSource.Verified: verifiedBad++; break;
                case Verdict.Good: good++; break;
                case Verdict.Bad: bad++; break;
                case Verdict.Uncertain: uncertain++; break;
                case Verdict.Excluded: excluded++; break;
                default: throw new JsonException();
            }
        }
        if (good != run.Good || bad != run.Bad || verifiedGood != run.VerifiedGood ||
            verifiedBad != run.VerifiedBad || uncertain != run.Uncertain || excluded != run.Excluded)
            throw new JsonException();
    }

    private static void Write<T>(string path, T value)
    {
        using (var stream = File.Create(path + ".tmp")) JsonSerializer.Serialize(stream, value);
        File.Move(path + ".tmp", path, true);
    }

    public void Save(PracticeRun[] history)
    {
        Directory.CreateDirectory(directory);
        // Compare under a separate lease because the index itself is atomically replaced.
        using var lease = File.Open(Index + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var current = ReadIndex();
        if (baseline == null ? current != null : current == null || !baseline.AsSpan().SequenceEqual(current))
            throw new HistoryConflictException();
        if (Skipped > 0 && baseline != null)
        {
            File.WriteAllBytes(Path.Combine(directory, $"index-{Guid.NewGuid():N}.bak"), baseline);
            Skipped = 0;
        }
        foreach (var run in history)
            if (!committed.Contains(run.Id)) Write(FileFor(run.Id),run.Shots);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(history.Select(r=>r with { Shots=[] }).ToArray());
        File.WriteAllBytes(Index + ".tmp", bytes);
        File.Move(Index + ".tmp", Index, true);
        baseline = bytes;
        var previous = committed;
        committed = history.Select(r=>r.Id).ToArray();
        foreach (var id in previous.Except(committed)) File.Delete(FileFor(id));
    }
}

internal sealed class HistoryConflictException : IOException;
