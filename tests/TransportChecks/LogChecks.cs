using System.IO.Compression;
using PracticeHud.Core;
using PracticeHud.Transport;

internal static class LogChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        static string ReadActive(string file)
        {
            // The logger still has write access during these checks.
            using var reader = new StreamReader(File.Open(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd();
        }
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
            // Hold an export-style handle across rotation even when compression is very fast.
            using (var old = new StreamReader(File.Open(detail, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete)))
            {
                log.BeginPractice();
                log.Detail("MOTION", $"tick={100}");
                await log.ExportAsync(zip,new());
                check(!log.Failed && old.ReadToEnd()==saved && ReadActive(detail).Contains("tick=100"),
                    "open snapshot survives replacement while new trace is writable");
            }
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
        await using (var log = new DiagnosticLog(root))
        {
            var tracer = new PracticeTrace(log);
            var run = new PracticeRun(Guid.NewGuid(),"map",DateTimeOffset.Now,0,0,0,0,[]);
            var first = new Packet(Kind.Map, 80, Environment.TickCount64, run.Map);
            tracer.Begin(first,run.Id,new());
            tracer.End(run,LifeEnd.Disconnect,RunEnd.Interrupted,true);
            tracer.Begin(first with { Tick=90, Milliseconds=Environment.TickCount64 }, Guid.NewGuid(),new());
            await log.ExportAsync(zip,new());
            check(ReadActive(detail).Contains("[RECONNECT]") && ReadActive(detail).Contains("tick=80"),
                "short same-map reconnect keeps previous segment");
            tracer.End(run,LifeEnd.Disconnect,RunEnd.Interrupted,true);
            tracer.Begin(first with { Tick=1, Milliseconds=Environment.TickCount64 }, Guid.NewGuid(),new());
        }
        check(!File.ReadAllText(detail).Contains("[RECONNECT]"), "tick rewind starts a new trace");
        await using (var overloaded = new DiagnosticLog(root, capacity:0))
        {
            overloaded.BeginPractice();
            overloaded.Detail("MOTION", $"tick={7}");
            await overloaded.ExportAsync(zip,new());
            check(overloaded.Failed && overloaded.Recent().Any(line => line.Contains("Queue full")) &&
                ReadActive(detail).Length == 0, "overload reports loss and retains rotation and export");
        }
        saved = File.ReadAllText(detail);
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
