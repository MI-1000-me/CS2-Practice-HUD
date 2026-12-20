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
