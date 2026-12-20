using System.IO.Compression;
using PracticeHud.Core;
using PracticeHud.Transport;

internal static class LogChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        using var temp = new TemporaryFolder();
        var root = temp.Path;
        var zip = Path.Combine(root, "diagnostics.zip");
        var folder = Path.Combine(root, "logs");
        var detail = Path.Combine(folder, "practice-debug.log");
        await using (var log = new DiagnosticLog(root))
        {
            log.Info("Config", "Loaded");
            log.BeginPractice();
            log.Detail("MOTION", $"tick={42} speed={1.25}");
            var export = log.ExportAsync(zip, new ScoringRules(true, new Dictionary<string,double> {
                ["ak47"]=20, ["private/path"]=44 }));
            log.Detail("MOTION", $"tick={43}");
            log.BeginPractice();
            log.Detail("MOTION", $"tick={99}");
            await export;
            using var archive = ZipFile.OpenRead(zip);
            string Read(string name)
            {
                using var reader = new StreamReader(archive.GetEntry(name)!.Open());
                return reader.ReadToEnd();
            }
            var snapshot = Read("practice-debug.log");
            check(snapshot.Contains("speed=1.25") && !snapshot.Contains("tick=43") && !snapshot.Contains("tick=99"), "bounded export during map switch");
            check(Read("latest.log").Contains("Loaded") && !Read("latest.log").Contains("MOTION"), "runtime and practice separated");
            check(Read("config-snapshot.json").Contains("ak47") && !Read("config-snapshot.json").Contains("private"), "export configuration allowlist");
        }
        var saved = File.ReadAllText(detail);
        check(saved.Contains("tick=99") && !saved.Contains("tick=42"), "new practice replaces previous trace");
        await using (var log = new DiagnosticLog(root)) log.Info("System", "Restart");
        check(File.Exists(Path.Combine(folder,"latest.log.1")) && File.ReadAllText(detail)==saved, "startup rotates runtime only");
        await using (var log = new DiagnosticLog(root))
        {
            var receiver = new Receiver("test", "test", log:log);
            Packet Event(Kind kind,int tick) => new(kind,tick,Environment.TickCount64,"test",X:95,
                Grounded:true,Weapon:"ak47",MaxSpeed:200);
            receiver.Apply(Event(Kind.Map,1));
            receiver.Apply(Event(Kind.Spawn,1));
            receiver.Apply(Event(Kind.Sample,2),3);
            receiver.Apply(Event(Kind.Shot,2),4);
            receiver.Apply(Event(Kind.Shot,2),5);
            receiver.Apply(Event(Kind.Sample,4),6);
            receiver.Apply(Event(Kind.Shot,5));
            receiver.Apply(Event(Kind.Death,5));
            receiver.Apply(Event(Kind.Spawn,9));
            receiver.Apply(Event(Kind.Shot,10));
            receiver.Apply(Event(Kind.MapEnd,11));
        }
        saved = File.ReadAllText(detail);
        check(saved.Contains("seq=3 tick=2") && saved.Contains("missing=1"), "motion sequence and missing tick");
        check(saved.Contains("[RESULT] id=1 tick=2") && saved.Contains("[RESULT] id=2 tick=2") &&
            saved.Contains("reason=BURST"), "same tick shots keep separate ids");
        check(saved.Contains("DEATH_PENDING") && saved.Contains("[DISCARD] id=4") &&
            saved.Contains("settled=3"), "death settles and end discards pending shot");
        var blocked = new DiagnosticLog(detail);
        blocked.BeginPractice();
        await blocked.DisposeAsync();
        check(blocked.Failed && File.ReadAllText(detail)==saved, "unwritable log folder does not fault shutdown");
    }

    private sealed class TemporaryFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory().FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
}
