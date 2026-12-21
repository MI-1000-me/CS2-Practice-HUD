using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PracticeHud.Core;

namespace PracticeHud.Desktop.Views;

public partial class Overview : UserControl
{
    private readonly bool detail;
    private readonly TextBlock[] values = new TextBlock[3];
    private PracticeReport report = new(null, []);
    private PracticeRun[] runs = [];
    private Guid? selected;
    public event Action<Guid?>? Navigate;

    public Overview(bool detail = false)
    {
        InitializeComponent();
        this.detail = detail;
        Shots.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(TableScrolled));
        if (detail)
        {
            Title.Text = "练习数据";
            Exports.Visibility = Visibility.Visible;
            Trend.Visibility = Details.Visibility = Visibility.Collapsed;
        }
        string[] labels = ["急停率", "有效判定", "总射击数"];
        for (int i=0; i<labels.Length; i++)
        {
            var group = new StackPanel { Margin = new Thickness(0,4,0,4) };
            group.Children.Add(new TextBlock { Text=labels[i], Style=(Style)FindResource("Note") });
            var value = new TextBlock { FontSize=30, FontFamily=new("Segoe UI"),
                FontWeight=FontWeights.SemiBold, Text="—" };
            value.SetResourceReference(ForegroundProperty, "Ink");
            group.Children.Add(values[i]=value);
            Metrics.Children.Add(group);
        }
        Render();
    }

    private void ResizeOverview(object sender, SizeChangedEventArgs e)
    {
        if (!detail && (e.PreviousSize.Width < 720) != (ActualWidth < 720)) DrawTrend();
        foreach (var value in values) value.FontSize = ActualWidth < 540 ? 21 : 30;
        ArrangeReview();
    }

    private void StepBurst(object sender, RoutedEventArgs e)
    {
        int next = BurstList.SelectedIndex + (sender == NextBurst ? 1 : -1);
        if (next >= 0 && next < BurstList.Items.Count) BurstList.SelectedIndex = next;
    }

    private void ChangeBurst(object sender, SelectionChangedEventArgs e)
    {
        if (group != null && BurstList.SelectedItem is Entry entry)
        {
            entry.Open?.Invoke();
            if (BurstList.IsVisible) BurstList.ScrollIntoView(entry);
        }
    }

    private void ArrangeReview()
    {
        bool split = group != null && ActualWidth >= 960;
        if (split && BurstPane.Visibility != Visibility.Visible && BurstList.SelectedItem is Entry current)
            Dispatcher.InvokeAsync(() => BurstList.ScrollIntoView(current));
        BurstPane.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        int count = BurstList.Items.Count;
        BurstStepper.Visibility = !split && group != null && count > 1 ? Visibility.Visible : Visibility.Collapsed;
        int position = BurstList.SelectedIndex + 1;
        BurstPosition.Text = $"{position} / {count}";
        PreviousBurst.IsEnabled = position > 1;
        NextBurst.IsEnabled = position < count;
        PreviousBurst.Opacity = PreviousBurst.IsEnabled ? 1 : .45;
        NextBurst.Opacity = NextBurst.IsEnabled ? 1 : .45;
        SizeTable();
        bool compact = ActualWidth - (split ? BurstPane.Width + BurstPane.Margin.Left : 0) < 720;
        ColumnLabels.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Shots.Tag = compact ? "Compact" : "Wide";
        Shots.FontSize = compact ? 13 : 14;
    }

    private void SizeTable()
    {
        if (!detail) return;
        double reserved = group == null ? 370 : group == 0 ? 215 : 295;
        if (BurstStepper.Visibility == Visibility.Visible) reserved += 44;
        Shots.MaxHeight = Math.Max(170, ActualHeight - reserved);
    }

    internal void Update(PracticeReport next, string? warning)
    {
        Warning.Text = warning;
        Warning.Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
        if (ReferenceEquals(report,next)) return;
        bool changedHistory = !ReferenceEquals(report.History,next.History);
        var previous = selected == null ? null : runs.ElementAtOrDefault(Index);
        report = next;
        runs = next.Current == null ? next.History.ToArray() : next.History.Prepend(next.Current).ToArray();
        // Keep focus and scrolling intact when only a different run receives new shots.
        if (previous != null && ReferenceEquals(previous,runs.FirstOrDefault(r=>r.Id==selected))) return;
        if (changedHistory && !detail) DrawTrend();
        if (selected != null && runs.FirstOrDefault(r=>r.Id==selected) is { } live &&
            (group != null || Offset > 0) && previous != null)
        {
            pinned ??= previous;
            if (live.Total!=pinned.Total) RowHint.Text=group == null ? "有新记录，滚回顶部刷新" : "有新记录，返回分组查看";
            UpdateTotals(live);
            return;
        }
        Render();
    }

    private static string Rate(PracticeRun? run) => run?.Rate is double rate ? $"{rate:F1}%" : "—";

    private void DrawTrend()
    {
        Bars.Children.Clear();
        NoHistory.Visibility = report.History.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int count = ActualWidth is > 0 and < 720 ? 5 : 10;
        Bars.MaxWidth = Math.Max(1, Math.Min(count,report.History.Count)) * 112;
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
            var link = new Button { Content = column, Style = (Style)FindResource("ReviewLink"),
                VerticalAlignment = VerticalAlignment.Bottom, ToolTip = column.ToolTip };
            System.Windows.Automation.AutomationProperties.SetName(link, $"复盘 {column.ToolTip}");
            link.Click += (_,_) => Navigate?.Invoke(run.Id);
            Bars.Children.Add(link);
        }
    }

    private double groupOffset,outerOffset,listOffset,listOuterOffset;
    private int? group;
    private int? lastViewedShot;
    private int initialPosition;
    private string groupTitle="";
    private BurstReview.Range range;
    private PracticeRun? pinned;
    private int Index => Math.Max(0,Array.FindIndex(runs, r => r.Id == selected));

    private void Cells(Grid grid, string[] fields)
    {
        double[] widths = [1.5,1.65,1.1,1,1.2,1.85];
        for (int i=0;i<fields.Length;i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(widths[i],GridUnitType.Star) });
            var cell = new TextBlock { Text=fields[i], TextWrapping=TextWrapping.Wrap,
                Margin=new Thickness(3,0,3,0), VerticalAlignment=VerticalAlignment.Center };
            cell.Style=(Style)FindResource("Note");
            Grid.SetColumn(cell,i);
            grid.Children.Add(cell);
        }
    }

    internal enum RowType { Session, Burst, Shot }
    internal sealed record Entry(string[] Fields,Action? Open, RowType Type, bool First)
    {
        public bool LastViewed { get; init; }
        public string Primary => Type == RowType.Session ? Fields[0] : $"{Fields[0]}  ·  {Fields[1]}";
        public string Secondary => Type switch
        {
            RowType.Session => $"{Fields[1]}  ·  时长 {Fields[2]}  ·  {Fields[3]} 发",
            RowType.Burst => $"{Fields[2]} 发  ·  首枪 {Fields[3]} u/s",
            _ => $"速度 {Fields[2]}  ·  分界 {Fields[3]} u/s"
        };
        public string Summary => $"{Fields[2]} 发  ·  {Fields[4]}";
        public bool Interactive => Open != null;
    }
    private System.Collections.Generic.List<Entry> entries=new();
    private void Row(string[] fields, Action? open=null, bool first=false) =>
        entries.Add(new(fields,open, selected == null ? RowType.Session : group == null ? RowType.Burst : RowType.Shot, first));
    private void EnterRow(object sender,RoutedEventArgs e) => ((Entry)((Button)sender).DataContext).Open?.Invoke();
    internal ScrollViewer? TableScroll => Shots.Template?.FindName("RowsScroll",Shots) as ScrollViewer;
    private double Offset => TableScroll?.VerticalOffset ?? 0;

    private void ScrollTableEdge(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (TableScroll is not { } table || Scroll.ScrollableHeight == 0) return;
        bool atEdge = e.Delta > 0 ? table.VerticalOffset <= 0 : table.VerticalOffset >= table.ScrollableHeight;
        if (!atEdge) return;
        // The nested ScrollViewer otherwise consumes the wheel even when it cannot scroll.
        Scroll.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent
        });
        e.Handled = true;
    }

    private void TableScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != TableScroll) return;
        // 表头在滚动容器外，仅扣除实际滚动条的宽度。
        ColumnLabels.Margin = e.ViewportWidth > 0
            ? new Thickness(0,0,Math.Max(0,Shots.ActualWidth-e.ViewportWidth),0) : default;
        if (e.VerticalChange<0 && e.VerticalOffset==0 && group==null && pinned!=null)
        {
            pinned=null;
            Render();
        }
    }

    private void UpdateTotals(PracticeRun? run)
    {
        values[0].Text = Rate(run);
        values[1].Text = run == null ? "—" : (run.Good + run.Bad).ToString();
        values[2].Text = run?.Total.ToString() ?? "—";
        Passed.Text = $"合格  {run?.Good ?? 0}";
        Failed.Text = $"不合格  {run?.Bad ?? 0}";
        Other.Text = $"不确定  {run?.Uncertain ?? 0}    已排除  {run?.Excluded ?? 0}";
        if (run?.VerifiedRate != null) Other.Text += $"    已验证  {run.VerifiedGood + run.VerifiedBad}";
    }

    private static string Clock(long? ms, bool precise=false)
    {
        if (ms is not long t) return "—";
        return $"{t/60000:00}:{t/1000%60:00}" + (precise ? $".{t%1000:000}" : "");
    }

    private void Render()
    {
        if (selected.HasValue && !runs.Any(r=>r.Id==selected)) { selected=null; group=null; pinned=null; }
        var run = runs.ElementAtOrDefault(Index);
        bool list = selected == null;
        bool groups = !list && group == null;
        bool shots = group.HasValue;
        if (!shots) BurstList.ItemsSource = null;
        ArrangeReview();
        if (detail && !shots) Title.Text = "练习数据";
        Totals.Visibility = shots ? Visibility.Collapsed : Visibility.Visible;
        FirstShot.Visibility = shots && group != 0 ? Visibility.Visible : Visibility.Collapsed;
        Exports.Visibility = detail && !shots ? Visibility.Visible : Visibility.Collapsed;
        ShotExport.Visibility = shots ? Visibility.Visible : Visibility.Collapsed;
        HistoryControls.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
        Filters.Visibility = groups ? Visibility.Visible : Visibility.Collapsed;
        Back.Content = groups ? "← 场次列表" : "← 射击分组";
        ExportCurrent.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
        ExportCurrent.IsEnabled = run?.Shots.Count > 0;
        ExportAll.IsEnabled = runs.Any(x => x.Shots.Count > 0);
        var state = list && run != null && run != report.Current ? "最近一次" : ReviewLabels.Status(run?.Status ?? RunEnd.Legacy);
        Context.Text = run == null ? "尚无练习记录" :
            $"{state}  ·  {run.Map}  ·  {run.Started.LocalDateTime:yyyy-MM-dd HH:mm:ss}  ·  训练参考" +
            (run.VerifiedRate is double rate ? $"  ·  验证急停率 {rate:F1}%" : "") +
            (run.Total > run.Shots.Count ? "  ·  旧版明细不完整" : "");
        UpdateTotals(run);
        entries=new();
        ColumnLabels.Children.Clear();
        ColumnLabels.ColumnDefinitions.Clear();
        RowsTitle.Text = list ? (detail ? "场次列表" : "最近 5 场") :
            groups ? "射击分组" : group == 0 ? "旧版逐枪记录" : "逐枪记录";
        RowHint.Text = list ? "选择场次查看详情" : groups ? "点击查看逐枪记录 · u/s" : "速度与分界 · u/s";
        Cells(ColumnLabels,list ? ["地图","开始时间","时长","发数","急停率","状态"] :
            groups ? ["组号","武器","发数","首枪速度","首枪判定","分组依据"] :
            ["枪次","相对时间","速度","分界","判定","来源 / 原因"]);
        var displayed = pinned ?? run;
        if (pinned != null && pinned.Total != run!.Total)
            RowHint.Text = shots ? "有新记录，返回分组查看" : "有新记录，滚回顶部刷新";
        Exclusions.Text = groups && run!.Excluded > 0
            ? "排除共 " + run.Excluded + " 发  ·  " + string.Join("  ·  ",run.Shots
                .Where(s=>s.Verdict==Verdict.Excluded).GroupBy(s=>s.Reason)
                .OrderByDescending(g=>g.Count()).Select(g=>$"{g.Key} {g.Count()}"))
            : "";
        if (list)
        {
            foreach (var item in runs.Take(detail ? runs.Length : 5))
                Row([item.Map,item.Started.LocalDateTime.ToString("MM-dd HH:mm"),Clock(item.DurationMs),
                    item.Total.ToString(),Rate(item),(item.Total>item.Shots.Count ? "旧版明细不完整":ReviewLabels.Status(item.Status))+"  ›"],
                    ()=>{ if(detail) Open(item.Id); else Navigate?.Invoke(item.Id); });
        }
        else if (groups)
        {
            var rows = displayed!.Shots;
            string query = WeaponFilter.Text.Trim();
            var results = SelectedResults;
            foreach (var burst in BurstReview.Groups(rows))
            {
                var first=rows[burst.First];
                int id=first.Group;
                if (!BurstReview.Matches(rows,burst,query,results)) continue;
                bool merged=id!=rows[burst.Start].Group;
                string label=merged ? $"#{id}–{rows[burst.Start].Group}" : $"#{id}";
                int position = entries.Count;
                Row(id==0 ? ["未分组","—",burst.Count.ToString(),"—","—","旧版明细  ›"] :
                    [label,WeaponNames.Display(first.Weapon),burst.Count.ToString(),first.Speed.ToString("F1"),
                    first.Verdict==Verdict.Excluded ? first.Reason : ReviewLabels.Result(first.Verdict),
                    (merged ? "连射合并" : ReviewLabels.Input(first))+"  ›"],
                    ()=>{
                        if (group == null)
                        {
                            initialPosition=position;
                            groupOffset=Offset;
                            outerOffset=Scroll.VerticalOffset;
                            BurstList.ItemsSource=entries;
                            BurstList.SelectedIndex=position;
                        }
                        group=id;
                        groupTitle=label;
                        range=burst;
                        pinned=displayed;
                        Move(0);
                    });
                if (lastViewedShot != null && rows[burst.Start].Number >= lastViewedShot && first.Number <= lastViewedShot)
                    entries[^1] = entries[^1] with { LastViewed = true };
            }
        }
        else
        {
            var head = displayed!.Shots[range.First];
            Title.Text = group == 0 ? "未分组明细" : $"{groupTitle} · {WeaponNames.Display(head.Weapon)} · {range.Count} 发";
            FirstVerdict.Text = ReviewLabels.Result(head.Verdict);
            FirstVerdict.SetResourceReference(ForegroundProperty, head.Verdict switch
            {
                Verdict.Good => "Pass", Verdict.Bad => "Fail", _ => "Ink"
            });
            FirstSpeed.Text = head.Speed.ToString("F1");
            FirstLimit.Text = head.Limit?.ToString("F1") ?? "—";
            foreach (int i in range.Chronological())
            {
                var s=displayed!.Shots[i];
                bool first = group != 0 && i == range.First;
                Row([$"#{s.Number}" + (first ? " · 首枪" : ""),Clock(s.ElapsedMs,true),s.Speed.ToString("F1"),s.Limit?.ToString("F1") ?? "—",
                    ReviewLabels.Result(s.Verdict),ReviewLabels.Source(s.Source)+" · "+s.Reason], first:first);
            }
        }
        if (groups)
        {
            bool filtered = !string.IsNullOrWhiteSpace(WeaponFilter.Text) || SelectedResults != BurstReview.Results.Default;
            ClearFilters.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
            if (filtered) RowsTitle.Text = $"匹配 {entries.Count} 组";
        }
        Shots.ItemsSource=entries;
        Empty.Text = groups && SelectedResults == BurstReview.Results.None ? "请选择至少一种首枪判定。" :
            groups ? "没有符合条件的射击分组。" : "在标题栏选择本地练习，进入地图开枪后即可查看记录。";
        Empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
            var path = dialog.FileName;
            Exports.IsEnabled = false;
            ExportStatus.Visibility = Visibility.Visible;
            ExportStatus.Text = "正在导出…";
            await System.Threading.Tasks.Task.Run(() => {
                using var writer = new System.IO.StreamWriter(path, false, new System.Text.UTF8Encoding(true));
                PracticeCsv.Write(writer,snapshot);
            });
            ExportStatus.Text = $"已导出 {snapshot.Sum(x=>x.Shots.Count)} 枪";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        { ExportStatus.Text = "导出失败，请检查文件是否被占用或换一个目录。"; }
        finally { Exports.IsEnabled = true; }
    }

    private BurstReview.Results SelectedResults =>
        (ShowGood.IsChecked == true ? BurstReview.Results.Good : 0) |
        (ShowBad.IsChecked == true ? BurstReview.Results.Bad : 0) |
        (ShowOther.IsChecked == true ? BurstReview.Results.Other : 0);

    private void ResetResults()
    {
        ShowGood.IsChecked = ShowBad.IsChecked = true;
        ShowOther.IsChecked = false;
    }

    private void ClearGroupFilters(object sender, RoutedEventArgs e)
    {
        ResetResults();
        if (WeaponFilter.Text.Length == 0) Move(0);
        else WeaponFilter.Clear();
        WeaponFilter.Focus();
    }

    private void FilterGroups(object sender, RoutedEventArgs e)
    {
        if (selected != null && group == null) Move(0);
    }

    internal void Open(Guid? id)
    {
        listOuterOffset=selected==null ? Scroll.VerticalOffset : 0;
        listOffset=selected==null ? Offset : 0;
        selected=null;
        lastViewedShot=null;
        WeaponFilter.Clear();
        ResetResults();
        selected=id; group=null; pinned=null; ExportStatus.Text=""; Move(0);
    }
    private void ShowDetails(object sender, RoutedEventArgs e) => Navigate?.Invoke(null);
    private void GoBack(object sender, RoutedEventArgs e)
    {
        if (group != null)
        {
            bool switched = BurstList.SelectedIndex != initialPosition;
            lastViewedShot = pinned!.Shots[range.First].Number;
            group=null;
            if (groupOffset==0) pinned=null;
            Move(groupOffset,outerOffset);
            // Preserve the exact offset unless the user navigated to a different burst.
            if (switched)
            {
                var rows = entries;
                Dispatcher.InvokeAsync(() =>
                {
                    if (entries != rows) return;
                    int index = rows.FindIndex(row => row.LastViewed);
                    if (index >= 0 && Shots.Template.FindName("RowsPanel", Shots) is VirtualizingStackPanel panel)
                        panel.BringIndexIntoViewPublic(index);
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
        else { selected=null; pinned=null; Move(listOffset,listOuterOffset); }
    }
    private void Move(double offset,double outer=0)
    {
        ExportStatus.Visibility = Visibility.Collapsed;
        Render();
        Scroll.ScrollToVerticalOffset(outer);
        TableScroll?.ScrollToVerticalOffset(offset);
    }
}
