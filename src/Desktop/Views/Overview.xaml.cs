using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PracticeHud.Core;

namespace PracticeHud.Desktop.Views;

public partial class Overview : UserControl
{
    private readonly bool detail;
    private readonly TextBlock[] values = new TextBlock[5];
    private PracticeReport report = new(null, []);
    private PracticeRun[] runs = [];
    private Guid? selected;
    public event Action<int>? Navigate;

    public Overview(bool detail = false)
    {
        InitializeComponent();
        this.detail = detail;
        if (detail)
        {
            Title.Text = "练习数据";
            RowsTitle.Text = "逐枪记录";
            HistoryControls.Visibility = Exports.Visibility = Visibility.Visible;
            Trend.Visibility = Details.Visibility = Visibility.Collapsed;
        }
        string[] labels = ["急停率", "合格", "不合格", "不确定", "已排除"];
        string[] colors = ["Ink","Pass","Fail","Ink","Ink"];
        for (int i=0; i<labels.Length; i++)
        {
            var group = new StackPanel { Margin = new Thickness(0,4,0,4) };
            group.Children.Add(new TextBlock { Text=labels[i], Style=(Style)FindResource("Note") });
            var value = new TextBlock { FontSize=30, FontFamily=new("Segoe UI"),
                FontWeight=FontWeights.SemiBold, Text="—" };
            value.SetResourceReference(ForegroundProperty, colors[i]);
            group.Children.Add(values[i]=value);
            Metrics.Children.Add(group);
        }
        Metrics.ToolTip = "急停率 = 合格 ÷（合格 + 不合格）。不确定和排除项不计入。";
        string[] titles = ["枪次","武器","速度","分界","判定","原因"];
        double[] widths = [48,1.6,1.3,1.3,1.1,2.7];
        for (int i=0;i<titles.Length;i++)
        {
            ColumnLabels.ColumnDefinitions.Add(new ColumnDefinition {
                Width=new GridLength(widths[i], i==0 ? GridUnitType.Pixel : GridUnitType.Star) });
            var text = new TextBlock { Text=titles[i], Style=(Style)FindResource("Note"),
                VerticalAlignment=VerticalAlignment.Center };
            Grid.SetColumn(text,i);
            ColumnLabels.Children.Add(text);
        }
        Render();
    }

    private void ResizeOverview(object sender, SizeChangedEventArgs e)
    {
        if (!detail && (e.PreviousSize.Width < 720) != (ActualWidth < 720)) DrawTrend();
        Metrics.Columns = ActualWidth < 720 ? 3 : 5;
        Shots.FontSize = ActualWidth < 720 ? 12 : 14;
    }

    internal void Update(PracticeReport next, string? warning)
    {
        Warning.Text = warning;
        Warning.Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
        if (ReferenceEquals(report,next)) return;
        bool changedHistory = !ReferenceEquals(report.History,next.History);
        report = next;
        runs = next.Current == null ? next.History.ToArray() : next.History.Prepend(next.Current).ToArray();
        if (changedHistory && !detail) DrawTrend();
        Render();
    }

    private static string Rate(PracticeRun? run) => run?.Rate is double rate ? $"{rate:F1}%" : "—";

    private void DrawTrend()
    {
        Bars.Children.Clear();
        NoHistory.Visibility = report.History.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int count = ActualWidth is > 0 and < 720 ? 5 : 10;
        TrendHint.Text = $"近 {count} 次  ·  从早到晚";
        foreach (var run in report.History.Take(count).Reverse())
        {
            var column = new StackPanel { VerticalAlignment=VerticalAlignment.Bottom,
                ToolTip=$"{run.Started.LocalDateTime:MM-dd HH:mm}  {run.Map}  ·  {Rate(run)}" };
            var bar = new Border { Width=24, Height=(run.Rate ?? 0)*.70, CornerRadius=new(3,3,0,0) };
            bar.SetResourceReference(BackgroundProperty, "Pass");
            var label = new TextBlock { Text=Rate(run), HorizontalAlignment=HorizontalAlignment.Center, FontSize=12 };
            column.Children.Add(label);
            column.Children.Add(bar);
            column.Children.Add(new TextBlock { Text=run.Started.LocalDateTime.ToString("MM-dd"),
                Style=(Style)FindResource("Note"), Height=22, VerticalAlignment=VerticalAlignment.Center,
                HorizontalAlignment=HorizontalAlignment.Center });
            Bars.Children.Add(column);
        }
    }

    private int Index => Math.Max(0,Array.FindIndex(runs, r => r.Id == selected));
    private void Render()
    {
        int index = Index;
        var run = runs.ElementAtOrDefault(index);
        if (index == 0) selected = null;
        ExportCurrent.IsEnabled = run?.Shots.Count > 0;
        ExportAll.IsEnabled = runs.Any(x => x.Shots.Count > 0);
        Newer.IsEnabled = index > 0;
        Older.IsEnabled = index+1 < runs.Length;
        var state = run == report.Current ? "练习中" : detail ? "已结束" : "最近一次";
        Context.Text = run == null ? "尚无练习记录" :
            $"{state}  ·  {run.Map}  ·  {run.Started.LocalDateTime:yyyy-MM-dd HH:mm:ss}";
        int?[] counts = [run?.Good,run?.Bad,run?.Uncertain,run?.Excluded];
        values[0].Text=Rate(run);
        for (int i=0;i<counts.Length;i++) values[i+1].Text=counts[i]?.ToString() ?? "—";
        Empty.Visibility = run == null || run.Shots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RowHint.Text = detail ? "最近 200 枪  ·  u/s" : "最近 5 枪  ·  u/s";
        Shots.ItemsSource = run?.Shots.Take(detail ? 200 : 5).Select(s => new {
            s.Number, Weapon=s.Weapon.Replace("weapon_", ""), Speed=s.Speed.ToString("F1"),
            Limit=s.Limit?.ToString("F1") ?? "—", s.Reason,
            Result=s.Verdict switch { Verdict.Good=>"合格", Verdict.Bad=>"不合格",
                Verdict.Uncertain=>"不确定", _=>"排除" }
        }).ToArray();
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        bool all = sender == ExportAll;
        PracticeRun[] snapshot = all ? runs : [runs[Index]];
        var dialog = new Microsoft.Win32.SaveFileDialog {
            Filter="CSV 表格 (*.csv)|*.csv", DefaultExt=".csv", AddExtension=true,
            FileName=$"CS2-{(all ? "全部练习" : "本场练习")}-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var data = PracticeCsv.Format(snapshot);
            await System.IO.File.WriteAllTextAsync(dialog.FileName, data, new System.Text.UTF8Encoding(true));
            ExportStatus.Text = $"已导出 {snapshot.Sum(x=>x.Shots.Count)} 枪";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        { ExportStatus.Text = "导出失败，请检查文件是否被占用或换一个目录。"; }
    }

    internal void Latest() { selected=null; Render(); Scroll.ScrollToTop(); }
    private void ShowDetails(object sender, RoutedEventArgs e) => Navigate?.Invoke(2);
    private void MoveOlder(object sender, RoutedEventArgs e) => Move(Index+1);
    private void MoveNewer(object sender, RoutedEventArgs e) => Move(Index-1);
    private void Move(int index)
    {
        if (index < 0 || index >= runs.Length) return;
        selected=runs[index].Id;
        Render();
        Scroll.ScrollToTop();
    }
}
