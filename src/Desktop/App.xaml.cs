using System;
using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace PracticeHud.Desktop;

public partial class App : Application
{
    private Forms.NotifyIcon? tray;
    private Forms.ContextMenuStrip? menu;
    private Icon? icon;
    private bool exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var panel = new MainWindow();
        MainWindow = panel;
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
        panel.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        exiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        menu?.Dispose();
        icon?.Dispose();
        base.OnExit(e);
    }
}
