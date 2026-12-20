using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PracticeHud.Core;

public enum RunEnd { Legacy, Active, MapEnd, Interrupted, Exit }
public sealed record ShotRow(int Number, string Weapon, double Speed, double? Limit, Verdict Verdict, string Reason,
    long? ElapsedMs = null, RatingSource Source = RatingSource.Legacy, WeaponTelemetry? Telemetry = null,
    MovementFacts? Movement = null, int Group = 0, bool Inferred = true);
public sealed record PracticeRun(Guid Id, string Map, DateTimeOffset Started, int Good, int Bad,
    int Uncertain, int Excluded, IReadOnlyList<ShotRow> Shots, RunEnd Status = RunEnd.Legacy,
    long? DurationMs = null, int VerifiedGood = 0, int VerifiedBad = 0)
{
    [JsonIgnore] public int Total => Good + Bad + Uncertain + Excluded + VerifiedGood + VerifiedBad;
    [JsonIgnore] public double? Rate => Good + Bad == 0 ? null : 100d * Good / (Good + Bad);
    [JsonIgnore] public double? VerifiedRate => VerifiedGood + VerifiedBad == 0 ? null : 100d * VerifiedGood / (VerifiedGood + VerifiedBad);
}

public sealed record PracticeReport(PracticeRun? Current, IReadOnlyList<PracticeRun> History);

// A single receiver publishes immutable snapshots. Insert shares the unchanged tree with earlier readers.
public sealed class PracticeJournal
{
    private readonly PracticeStore? store;
    private volatile PracticeReport report = new(null, []);
    public PracticeReport Report => report;
    private Task saving = Task.CompletedTask;
    public event Action<bool>? ArchiveCompleted;
    public Task FlushAsync() => saving;
    private volatile string? warning;
    public string? Warning => warning;
    private long started;
    public ShootingGroups Groups { get; } = new();

    public PracticeJournal(string? path = null)
    {
        if (path == null) return;
        try
        {
            var disk = new PracticeStore(path);
            report = new(null, disk.Load());
            store = disk;
            if (disk.Skipped > 0)
                warning = $"有 {disk.Skipped} 场明细缺失或损坏，已跳过并保留原文件。其他场次可正常保存。";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            warning = "历史记录无法读取，已保留原文件。本次仅在内存中记录。";
        }
    }

    public void Begin(string map, long? now = null)
    {
        End();
        Groups.Break(newRun:true);
        started = now ?? Environment.TickCount64;
        report = report with { Current = new(Guid.NewGuid(), map, DateTimeOffset.Now, 0, 0, 0, 0,
            ImmutableList<ShotRow>.Empty, RunEnd.Active) };
    }

    public void Add(Assessment result)
    {
        if (report.Current is not { } run) return;
        var shot = result.Shot;
        var match = Groups.Match(shot.Weapon, (long)shot.Motion.Time.TotalMilliseconds);
        var row = new ShotRow(run.Total + 1, shot.Weapon, shot.Motion.Speed, shot.Limit, result.Verdict,
            result.Reason, Math.Max(0,(long)shot.Motion.Time.TotalMilliseconds - started),
            shot.Source, shot.Telemetry, shot.Movement, match.Group, match.Inferred);
        var verified = shot.Source == RatingSource.Verified;
        int good = result.Verdict == Verdict.Good ? 1 : 0;
        int bad = result.Verdict == Verdict.Bad ? 1 : 0;
        report = report with { Current = run with {
            Good = run.Good + (verified ? 0 : good), Bad = run.Bad + (verified ? 0 : bad),
            VerifiedGood = run.VerifiedGood + (verified ? good : 0),
            VerifiedBad = run.VerifiedBad + (verified ? bad : 0),
            Uncertain = run.Uncertain + (result.Verdict == Verdict.Uncertain ? 1 : 0),
            Excluded = run.Excluded + (result.Verdict == Verdict.Excluded ? 1 : 0),
            Shots = ((ImmutableList<ShotRow>)run.Shots).Insert(0,row)
        }};
    }

    public void End(RunEnd reason = RunEnd.MapEnd, long? now = null)
    {
        if (report.Current is not { } run) return;
        Groups.Break();
        if (run.Total == 0) { report = report with { Current = null }; return; }
        run = run with { Status=reason, DurationMs=Math.Max(0,(now ?? Environment.TickCount64)-started) };
        var history = report.History.Prepend(run).Take(30).ToArray();
        report = new(null, history);
        if (store == null) return;
        var previous = saving;
        saving = Task.Run(async () =>
        {
            await previous;
            try
            {
                store.Save(history);
                warning = null;
            }
            catch (HistoryConflictException)
            {
                warning = "历史索引已被其他程序修改，未覆盖。请导出本次练习并重启宿主。";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                warning = "练习记录保存失败，请检查目录权限或磁盘空间。";
            }
            ArchiveCompleted?.Invoke(warning == null);
        });
    }
}
