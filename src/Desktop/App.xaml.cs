using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PracticeHud.Transport;
using System.Windows;
using Forms = System.Windows.Forms;

namespace PracticeHud.Desktop;

public partial class App : Application
{
    private readonly string dataDir;
    private readonly string? testScope;
    private SingleInstanceManager? instance;

    public App() : this(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "CS2PracticeHud"), null) { }

    internal App(string dataDir, string? testScope)
    {
        this.dataDir = dataDir;
        this.testScope = testScope;
    }

    private Forms.NotifyIcon? tray;
    private Forms.ContextMenuStrip? menu;
    private Icon? icon;
    private bool exiting;
    private Action? afterShutdown;
    private readonly CancellationTokenSource stop = new();
    private DiagnosticLog? log;
    private HudRuntime? hud;
    private Task? listening;
    private readonly DispatcherTimer status = new() { Interval = TimeSpan.FromMilliseconds(200) };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Verify the packaged WPF window without starting the tray, pipes or user journal.
        if (e.Args is ["--verify"])
        {
            try
            {
                var isolated = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
                var rules = new Core.ScoringRules(Overrides: new System.Collections.Generic.Dictionary<string, double>());
                var window = new MainWindow(new Receiver(rules), isolated, true)
                {
                    Opacity = 0, ShowActivated = false, ShowInTaskbar = false
                };
                window.Show();
                bool ready = window.IsLoaded && window.IsVisible && window.EnvironmentButton.IsEnabled;
                window.Close();
                Shutdown(ready ? 0 : 1);
            }
            catch (Exception) { Shutdown(2); }
            return;
        }
        bool background = Array.IndexOf(e.Args, "--gamebar-host") >= 0;
        try
        {
            instance = new SingleInstanceManager(testScope ?? "CS2PracticeHud.Desktop");
            if (!instance.TryStart(background))
            {
                Shutdown();
                return;
            }
        }
        catch (Exception ex) when (ex is TimeoutException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            if (!background) MessageBox.Show("无法启动桌面宿主。\n" + ex.Message, "CS2 Practice HUD");
            Shutdown(1);
            return;
        }

        log = new DiagnosticLog(dataDir);
        hud = new HudRuntime(dataDir, testScope, log);
        var receiver = hud.Receiver;
        var panel = new MainWindow(receiver, dataDir, testScope!=null);
        panel.Modes.ExitAndLaunch += launch =>
        {
            if(exiting) return;
            if(receiver.Journal.Warning!=null && MessageBox.Show(panel,
                receiver.Journal.Warning+"\n请确认重要数据已导出，仍要退出并启动吗？","游戏环境",
                MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
            afterShutdown=launch;
            exiting=true;
            instance.BeginExit();
            Shutdown();
        };
        MainWindow = panel;
        var bridge = new WidgetBridge(hud.Center, log);
        var widgetPipe = testScope == null ? null : testScope + ".Widget";
        listening = Task.WhenAll(Task.Run(() => receiver.Run(stop.Token)),
            Task.Run(() => bridge.Serve(stop.Token, widgetPipe)));
        status.Tick += (_, _) =>
        {
            panel.UpdatePractice(receiver.Journal.Report, receiver.Journal.Warning);
            var s = receiver.State;
            panel.GameStatus.Text = ConnectionText(s, receiver.PeerPid, Environment.TickCount64);
            panel.GameStatus.ToolTip = s.Map ?? (receiver.PeerPid > 0 ?
                "插件已连接，等待确认本地练习地图。" : "请从「环境」启动本地练习，或检查插件和 -insecure 启动选项。");
        };
        panel.IsVisibleChanged += (_, _) => status.IsEnabled = panel.IsVisible;
        panel.Closing += (_, args) =>
        {
            if (exiting) return;
            args.Cancel = true;
            panel.Hide();
        };
        void OpenPanel()
        {
            if (exiting) return;
            panel.Show();
            if (panel.WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(panel);
            panel.Activate();
        }
        menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开控制面板", null, (_, _) => OpenPanel());
        menu.Items.Add("退出", null, (_, _) => { exiting = true; instance.BeginExit(); Shutdown(); });
        icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        tray = new Forms.NotifyIcon
        {
            Text = "CS2 Practice HUD", ContextMenuStrip = menu, Icon = icon, Visible = true
        };
        tray.MouseClick += (_, args) => { if (args.Button == Forms.MouseButtons.Left) OpenPanel(); };
        instance.Listen(() => Dispatcher.InvokeAsync(OpenPanel));
        if (!background) panel.Show();
    }

    internal static string ConnectionText(LiveState state, int peer, long now)
    {
        if (peer <= 0) return "插件未连接";
        if (state.Map == null) return "已连接 · 等待地图";
        if (!state.Alive || state.Latest == null) return "本地练习 · 等待角色";
        return state.Fresh(now) ? "本地练习 · 采集中" : "本地练习 · 数据超时";
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        exiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        exiting = true;
        instance?.BeginExit();
        try
        {
            status.Stop();
            hud?.Dispose();
            stop.Cancel();
            try { listening?.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            finally { hud?.Receiver.Journal.FlushAsync().GetAwaiter().GetResult(); }
        }
        finally
        {
            stop.Dispose();
            tray?.Dispose();
            menu?.Dispose();
            icon?.Dispose();
            try { log?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            finally { instance?.Dispose(); }
            base.OnExit(e);
        }
        if(afterShutdown!=null)
        {
            try { afterShutdown(); }
            catch(Exception ex)
            {

                MessageBox.Show("HUD 已退出，未能确认启动。请重新检测游戏环境。\n"+ex.Message,
                    "CS2 Practice HUD",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
    }
}
