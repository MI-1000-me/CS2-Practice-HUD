using System.Text.Json;

namespace PracticeHud.Core;

public sealed record ShotRow(int Number, string Weapon, double Speed, double? Limit, Verdict Verdict, string Reason);
public sealed record PracticeRun(Guid Id, string Map, DateTimeOffset Started, int Good, int Bad,
    int Uncertain, int Excluded, IReadOnlyList<ShotRow> Shots)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public double? Rate => Good + Bad == 0 ? null : 100d * Good / (Good + Bad);
}

public sealed record PracticeReport(PracticeRun? Current, IReadOnlyList<PracticeRun> History);

// The receiver is the only writer. Published snapshots are never edited.
public sealed class PracticeJournal
{
    private readonly string? path;
    private volatile PracticeReport report = new(null, []);
    public PracticeReport Report => report;
    private Task saving = Task.CompletedTask;
    public Task FlushAsync() => saving;
    private volatile string? warning;
    public string? Warning => warning;

    public PracticeJournal(string? path = null)
    {
        if (path == null || !File.Exists(path)) { this.path = path; return; }
        try
        {
            var rows = JsonSerializer.Deserialize<PracticeRun[]>(File.ReadAllBytes(path));
            if (rows == null || rows.Any(r => r == null || string.IsNullOrWhiteSpace(r.Map)
                || r.Shots is not { Count: > 0 and <= 200 } || r.Shots.Any(s => s == null || !Enum.IsDefined(s.Verdict))
                || r.Good < 0 || r.Bad < 0 || r.Uncertain < 0 || r.Excluded < 0))
                throw new JsonException();
            report = new(null, rows.Take(30).ToArray());
            this.path = path;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            warning = "历史记录无法读取，已保留原文件。本次仅在内存中记录。";
        }
    }

    public void Begin(string map)
    {
        End();
        report = report with { Current = new(Guid.NewGuid(), map, DateTimeOffset.Now, 0, 0, 0, 0, []) };
    }

    public void Add(Assessment result)
    {
        if (report.Current is not { } run) return;
        var shot = result.Shot;
        var row = new ShotRow(run.Good + run.Bad + run.Uncertain + run.Excluded + 1,
            shot.Weapon, shot.Motion.Speed, shot.Limit, result.Verdict, result.Reason);
        report = report with { Current = run with {
            Good = run.Good + (result.Verdict == Verdict.Good ? 1 : 0),
            Bad = run.Bad + (result.Verdict == Verdict.Bad ? 1 : 0),
            Uncertain = run.Uncertain + (result.Verdict == Verdict.Uncertain ? 1 : 0),
            Excluded = run.Excluded + (result.Verdict == Verdict.Excluded ? 1 : 0),
            Shots = run.Shots.Prepend(row).Take(200).ToArray()
        }};
    }

    public void End()
    {
        if (report.Current is not { } run) return;
        if (run.Shots.Count == 0) { report = report with { Current = null }; return; }
        var history = report.History.Prepend(run).Take(30).ToArray();
        report = new(null, history);
        if (path == null) return;
        var previous = saving;
        saving = Task.Run(async () =>
        {
            await previous;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                await File.WriteAllBytesAsync(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(history));
                File.Move(path + ".tmp", path, true);
                warning = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warning = "练习记录保存失败，请检查目录权限或磁盘空间。";
            }
        });
    }
}
