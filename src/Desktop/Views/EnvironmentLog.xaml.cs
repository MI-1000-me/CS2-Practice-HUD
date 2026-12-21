using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Documents;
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
        Module.Items.Add("全部模块");
        Module.SelectedIndex = 0;
        Follow.Checked += (_,_) =>
        {
            Refresh();
            ConsoleText.ScrollToEnd();
        };
        Pause.Unchecked += (_,_) => Refresh();
        timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) => { timer.IsEnabled = IsVisible; if (IsVisible) Refresh(); };
    }

    private void Filter(object sender, RoutedEventArgs args) => revision = -1;

    private void JumpToLatest(object sender, RoutedEventArgs e)
    {
        ConsoleText.Selection.Select(ConsoleText.Document.ContentEnd, ConsoleText.Document.ContentEnd);
        Follow.IsChecked = true;
        Pause.IsChecked = false;
        Refresh();
        ConsoleText.ScrollToEnd();
    }

    private void ConsoleScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange < 0 && e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            Follow.IsChecked = false;
    }

    private void CopySelection(object sender, RoutedEventArgs e)
    {
        if (ConsoleText.Selection.IsEmpty) { Status.Text = "请先选中日志文本。"; return; }
        try
        {
            Clipboard.SetText(ConsoleText.Selection.Text);
            Status.Text = "已复制选中的日志。";
        }
        catch (System.Runtime.InteropServices.ExternalException) { Status.Text = "剪贴板忙，请重试。"; }
    }

    private void Refresh()
    {
        if (receiver.Log is not { } log || revision == log.Revision) return;
        // Keep the visible snapshot stable even when the rolling buffer drops old lines.
        if (revision >= 0 && (Follow.IsChecked != true || !ConsoleText.Selection.IsEmpty))
        {
            Latest.Visibility = Visibility.Visible;
            return;
        }
        if (Pause.IsChecked == true) return;
        Latest.Visibility = Visibility.Collapsed;
        revision = log.Revision;
        double offset = ConsoleText.VerticalOffset;
        string query = Search.Text.Trim();
        string? level = (Level.SelectedItem as ComboBoxItem)?.Content as string;
        var paragraph = new Paragraph { Margin = default };
        foreach (string line in log.Recent())
        {
            // [time] [module/level] message. Never infer severity from message text.
            int start = line.IndexOf("] [",StringComparison.Ordinal);
            int end = start < 0 ? -1 : line.IndexOf(']',start+3);
            var tag = end < 0 ? Array.Empty<string>() : line[(start+3)..end].Split('/',2);
            string source = tag.ElementAtOrDefault(0) ?? "";
            string severity = tag.ElementAtOrDefault(1) ?? "";
            if (source.Length > 0 && !Module.Items.Contains(source)) Module.Items.Add(source);
            if (Level.SelectedIndex > 0 && level != severity ||
                Module.SelectedIndex > 0 && (string)Module.SelectedItem != source ||
                !line.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (paragraph.Inlines.Count > 0) paragraph.Inlines.Add(new LineBreak());
            var run = new Run(line);
            run.SetResourceReference(TextElement.ForegroundProperty, severity switch
            {
                "ERROR" => "Fail", "WARN" => "Caution", _ => "Ink"
            });
            paragraph.Inlines.Add(run);
        }
        ConsoleText.Document = new FlowDocument(paragraph) { PagePadding = new Thickness(0),
            FontFamily = ConsoleText.FontFamily, FontSize = ConsoleText.FontSize };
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
