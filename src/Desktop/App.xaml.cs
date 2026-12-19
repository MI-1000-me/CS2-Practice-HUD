using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PracticeHud.Transport;
using System.Windows;
using Forms = System.Windows.Forms;

namespace PracticeHud.Desktop;

public partial class App : Application
{
    private Forms.NotifyIcon? tray;
    private Forms.ContextMenuStrip? menu;
    private Icon? icon;
    private bool exiting;
    private readonly CancellationTokenSource stop = new();
    private HudRuntime? hud;
    private Task? listening;
    private readonly DispatcherTimer status = new() { Interval = TimeSpan.FromMilliseconds(200) };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        hud = new HudRuntime();
        var receiver = hud.Receiver;
        var panel = new MainWindow(receiver);
        MainWindow = panel;
        var bridge = new WidgetBridge(hud.Center);
        listening = Task.WhenAll(Task.Run(() => receiver.Run(stop.Token)),
            Task.Run(() => bridge.Serve(stop.Token)));
        status.Tick += (_, _) =>
        {
            panel.UpdatePractice(receiver.Journal.Report, receiver.Journal.Warning);
            var s = receiver.State;
            panel.GameStatus.Text = s.Map == null ? "CS2 未连接" :
                s.Latest == null ? "本地练习 · 等待角色" : "本地练习 · 已连接";
            panel.GameStatus.ToolTip = s.Map;
        };
        panel.IsVisibleChanged += (_, _) => status.IsEnabled = panel.IsVisible;
        panel.Closing += (_, args) =>
        {
            if (exiting) return;
            args.Cancel = true;
            panel.Hide();
            panel.ResetNavigation();
        };
        void OpenPanel()
        {
            panel.Show();
            if (panel.WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(panel);
            panel.Activate();
        }
        menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开控制面板", null, (_, _) => OpenPanel());
        menu.Items.Add("退出", null, (_, _) => { exiting = true; Shutdown(); });
        icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        tray = new Forms.NotifyIcon
        {
            Text = "CS2 Practice HUD", ContextMenuStrip = menu, Icon = icon, Visible = true
        };
        tray.MouseClick += (_, args) => { if (args.Button == Forms.MouseButtons.Left) OpenPanel(); };
        if (Array.IndexOf(e.Args, "--gamebar-host") < 0) panel.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        exiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        status.Stop();
        hud?.Dispose();
        stop.Cancel();
        try { listening?.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        hud?.Receiver.Journal.FlushAsync().GetAwaiter().GetResult();
        stop.Dispose();
        tray?.Dispose();
        menu?.Dispose();
        icon?.Dispose();
        base.OnExit(e);
    }
}
