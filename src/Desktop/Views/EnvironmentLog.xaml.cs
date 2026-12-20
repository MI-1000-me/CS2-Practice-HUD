using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using PracticeHud.Transport;

namespace PracticeHud.Desktop.Views;

public partial class EnvironmentLog : System.Windows.Controls.UserControl
{
    private readonly Receiver receiver;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int revision = -1;

    internal EnvironmentLog(Receiver receiver)
    {
        this.receiver = receiver;
        InitializeComponent();
        timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) => { timer.IsEnabled = IsVisible; if (IsVisible) Refresh(); };
    }

    private void Filter(object sender, RoutedEventArgs args) => revision = -1;

    private void Refresh()
    {
        if (Pause.IsChecked == true || receiver.Log is not { } log || revision == log.Revision) return;
        revision = log.Revision;
        double offset = ConsoleText.VerticalOffset;
        var lines = log.Recent().Where(line => line.Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        ConsoleText.Text = string.Join(Environment.NewLine, lines);
        if (Follow.IsChecked == true) ConsoleText.ScrollToEnd();
        else ConsoleText.ScrollToVerticalOffset(offset);
        if (log.Failed) Status.Text = "部分日志未能写入，请检查磁盘空间和目录权限。";
    }

    private void Folder(object sender, RoutedEventArgs args)
    {
        if (receiver.Log is not { } log) return;
        try
        {
            Directory.CreateDirectory(log.Folder);
            Process.Start(new ProcessStartInfo(log.Folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Status.Text = "无法打开日志目录。"; }
    }

    private async void Export(object sender, RoutedEventArgs args)
    {
        if (receiver.Log is not { } log) return;
        var dialog = new Microsoft.Win32.SaveFileDialog {
            Filter="ZIP (*.zip)|*.zip", DefaultExt=".zip", AddExtension=true,
            FileName=$"CS2PracticeHUD-Diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        if (!Path.GetExtension(dialog.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        { Status.Text = "请使用 .zip 扩展名。"; return; }
        ExportButton.IsEnabled = false;
        Status.Text = "正在导出…";
        try
        {
            await log.ExportAsync(dialog.FileName, receiver.Rules);
            Status.Text = log.Failed ? "已导出，部分日志可能缺失。" : "诊断包已保存到本机。";
            log.Info("Export", "Diagnostic ZIP saved");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            log.Info("Export", $"Failed reason={ex.GetType().Name}", "ERROR");
            Status.Text = "导出失败，请检查磁盘空间或更换目录。";
        }
        finally { ExportButton.IsEnabled = true; }
    }
}
