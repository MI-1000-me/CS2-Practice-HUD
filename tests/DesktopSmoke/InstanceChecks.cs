using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PracticeHud.Core;
using PracticeHud.Desktop;

internal static class InstanceChecks
{
    internal static string Scope(Guid id) => "PracticeHudSmoke." + id.ToString("N");
    internal static string Folder(Guid id) => Path.Combine(Path.GetTempPath(), Scope(id));

    private static Process Launch(Guid id, string mode, bool background = false)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute=false, CreateNoWindow=true };
        info.ArgumentList.Add(mode);
        info.ArgumentList.Add(id.ToString("N"));
        if (background) info.ArgumentList.Add("--gamebar-host");
        return Process.Start(info)!;
    }

    private static void Verify(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
        Console.WriteLine("PASS " + test);
    }

    internal static int Child(string mode, Guid id)
    {
        string name = Scope(id);
        if (mode == "handover")
        {
            using var next = new SingleInstanceManager(name);
            using var waiting = EventWaitHandle.OpenExisting(name + ".waiting");
            waiting.Set();
            if (!next.TryStart(false)) return 4;
            var saved = new PracticeJournal(Path.Combine(Folder(id), "practice-v1.json"));
            return saved.Report.History is [{ Map:"shutdown-test", Good:1 }] ? 0 : 5;
        }
        if (mode == "crash")
        {
            var dying = new SingleInstanceManager(name);
            if (!dying.TryStart(true)) return 9;
            Environment.Exit(12); // Simulate process loss without Dispose.
        }

        var app = new App(Folder(id), name);
        app.InitializeComponent();
        if (mode == "widget-host")
        {
            using var release = EventWaitHandle.OpenExisting(name + ".release");
            app.Dispatcher.InvokeAsync(async () =>
            {
                if (app.MainWindow == null || app.MainWindow.IsVisible) { app.Shutdown(8); return; }
                bool done = await Task.Run(() => release.WaitOne(20000));
                if (!done || app.MainWindow.IsVisible) { app.Shutdown(7); return; }
                var tray = (System.Windows.Forms.NotifyIcon)typeof(App).GetField("tray",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(app)!;
                tray.ContextMenuStrip.Items[1].PerformClick();
            }, DispatcherPriority.ApplicationIdle);
            return app.Run();
        }
        // Secondary instances shut down before this callback runs.
        app.Dispatcher.InvokeAsync(() =>
        {
            if (app.MainWindow == null) return;
            if (mode != "race" || app.MainWindow.IsVisible) { app.Shutdown(8); return; }
            File.WriteAllText(Path.Combine(Folder(id), Environment.ProcessId + ".owner"), "");
            using var release = EventWaitHandle.OpenExisting(name + ".release");
            if (!release.WaitOne(20000)) { app.Shutdown(7); return; }
            app.Shutdown();
        }, DispatcherPriority.ApplicationIdle);
        return app.Run();
    }

    internal static async Task Repeat(Guid id, bool background)
    {
        using var process = Launch(id,"repeat",background);
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Verify(process.ExitCode==0, "Duplicate exits before creating a window");
        await Task.Delay(150);
    }

    internal static Process StartSuccessor(Guid id)
    {
        using var waiting = new EventWaitHandle(false,EventResetMode.AutoReset,Scope(id)+".waiting");
        var process = Launch(id,"handover");
        Verify(waiting.WaitOne(10000) && !process.WaitForExit(200), "Successor waits while host is closing");
        return process;
    }

    internal static async Task Widget(Guid id)
    {
        string name = Scope(id);
        using var release = new EventWaitHandle(false, EventResetMode.ManualReset, name+".release");
        using var host = Launch(id,"widget-host",true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        NamedPipeClientStream Connect() => new(".", name+".Widget", PipeDirection.In, PipeOptions.Asynchronous);
        async Task Hidden(NamedPipeClientStream client)
        {
            var frame = new byte[8];
            await client.ReadExactlyAsync(frame, ct);
            Verify(BitConverter.ToInt32(frame)==4 && System.Text.Encoding.UTF8.GetString(frame,4,4)=="null",
                "WPF sends a hide heartbeat without a game");
        }
        try
        {
            using (var first = Connect())
            {
                await first.ConnectAsync(ct);
                await Hidden(first);
                await Repeat(id,true);
                await Hidden(first);
            }
            await Task.Delay(800, ct);
            Verify(!host.HasExited,"Widget close keeps the original host");
            using var second = Connect();
            await second.ConnectAsync(ct);
            await Hidden(second);
            release.Set();
            await host.WaitForExitAsync(ct);
            Verify(host.ExitCode == 0, "Background host stayed hidden and exited via tray");
            var buffer = new byte[64];
            while (await second.ReadAsync(buffer.AsMemory(),ct) != 0) { }
            Verify(!second.IsConnected, "Tray exit closes the active widget connection");
        }
        finally
        {
            release.Set();
            if (!host.HasExited) await host.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
        }
    }

    internal static void Race(Guid id)
    {
        string name = Scope(id);
        using var release = new EventWaitHandle(false,EventResetMode.ManualReset,name+".release");
        var children = Enumerable.Range(0,10).Select(_ => Launch(id,"race",true)).ToArray();
        try
        {
            bool ready = SpinWait.SpinUntil(() => children.Count(p=>p.HasExited)==9 &&
                Directory.GetFiles(Folder(id),"*.owner").Length==1, 15000);
            Verify(ready, "Ten concurrent starts leave one hidden host");
        }
        finally
        {
            release.Set();
            bool clean = true;
            foreach (var child in children)
            {
                clean &= child.WaitForExit(10000) && child.ExitCode==0;
                child.Dispose();
            }
            Verify(clean,"Concurrent launches exit cleanly");
        }

        using var next = new SingleInstanceManager(name);
        using var crash = Launch(id,"crash");
        Verify(crash.WaitForExit(10000) && crash.ExitCode==12 && next.TryStart(false),
            "Acquire abandoned mutex after child process loss");
    }
}
