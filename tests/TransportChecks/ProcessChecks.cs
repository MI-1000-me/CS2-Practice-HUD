using System.Diagnostics;
using PracticeHud.Core;
using PracticeHud.ServerPlugin;
using PracticeHud.Transport;

// Exercise the production sender and receiver with separate PIDs, an isolated pipe
// and a synthetic map. Never connect a test process to the installed game.
internal static class ProcessChecks
{
    private static string Pipe(Guid id) => $"PracticeHud.Test.{id:N}";

    public static async Task Publish(Guid id)
    {
        using var self = Process.GetCurrentProcess();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var sender = new Publisher();
        var task = sender.Run(stop.Token,Pipe(id),self.ProcessName);
        try
        {
            while (sender.Current == null) await Task.Delay(10,stop.Token);
            var link = sender.Current;
            var now = Environment.TickCount64;
            link.Send(new(Kind.Map,1,now,Map:"test"));
            link.Send(new(Kind.Spawn,1,now));
            link.Send(new(Kind.Sample,2,now,X:120,Grounded:true));
            link.Send(new(Kind.Shot,2,now,X:120,Grounded:true,Weapon:"ak47",MaxSpeed:215));
            link.Send(new(Kind.Sample,3,now,X:115,Grounded:true));
            link.Send(new(Kind.MapEnd,4,now));
            await Console.In.ReadLineAsync(stop.Token);
        }
        finally
        {
            stop.Cancel();
            try { await task; } catch(OperationCanceledException) { }
        }
    }

    public static async Task Run(Action<bool,string> check)
    {
        using var self = Process.GetCurrentProcess();
        var id = Guid.NewGuid();
        var directory = Directory.CreateTempSubdirectory("PracticeHudTest-");
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var history = Path.Combine(directory.FullName,"test.json");
            await using (var log = new DiagnosticLog(directory.FullName))
            {
                var host = new Receiver(Pipe(id),self.ProcessName,historyPath:history,log:log);
                var listening = host.Run(stop.Token);
                var start = new ProcessStartInfo(Environment.ProcessPath!) {
                    UseShellExecute=false, RedirectStandardInput=true, CreateNoWindow=true
                };
                if(self.ProcessName.Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(typeof(ProcessChecks).Assembly.Location);
                start.ArgumentList.Add("--publish-fixture");
                start.ArgumentList.Add(id.ToString("N"));
                using var child = Process.Start(start)!;
                try
                {
                    while(host.Journal.Report.History.Count==0 && !child.HasExited)
                        await Task.Delay(10,stop.Token);
                    check(host.PeerPid==child.Id && child.Id!=self.Id,"cross-process peer PID");
                    check(host.Journal.Report.History is [{ Total:1, Bad:1, Status:RunEnd.MapEnd }],
                        "cross-process v3 shot settled exactly once");
                }
                finally
                {
                    child.StandardInput.Close();
                    stop.Cancel();
                    try { await listening; } catch(OperationCanceledException) { }
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));
                    await host.Journal.FlushAsync();
                }
                check(child.ExitCode==0 && host.PeerPid==0,"cross-process shutdown");
            }
            var trace = File.ReadAllText(Path.Combine(directory.FullName,"logs","practice-debug.log"));
            check(trace.Contains("[SHOT] id=1") && trace.Contains("[RESULT] id=1") &&
                new PracticeJournal(history).Report.History.Single().Shots.Single().Speed==120,
                "cross-process trace and persisted speed agree");
        }
        finally { directory.Delete(true); }
    }
}
