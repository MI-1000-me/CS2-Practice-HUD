using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using PracticeHud.Core;
using PracticeHud.Transport;

namespace PracticeHud.Desktop.Views;

public partial class WeaponLimits : UserControl
{
    private readonly Receiver receiver;
    private readonly string path;
    private readonly Dictionary<string,TextBox> boxes = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string,double> speeds = new(StringComparer.OrdinalIgnoreCase);
    private bool unreadable;
    private PracticeReport? previewReport;

    public WeaponLimits(Receiver receiver, string path)
    {
        InitializeComponent();
        this.receiver = receiver;
        this.path = path;
        try { receiver.Rules = WeaponSettings.Load(path, receiver.Rules); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            receiver.Log?.Info("Config", "Weapon rules fallback", "WARN");
            unreadable = true;
        }
        Percent.Text = receiver.Rules.ReferencePercent.ToString(CultureInfo.InvariantCulture);
        Auto.IsChecked = receiver.Rules.Automatic;
        AddGroup(Pistols, "手枪", ["glock","usp_silencer","hkp2000","elite","p250",
            "tec9","fiveseven","cz75a","deagle","revolver"]);
        AddGroup(MidTier, "中级武器", ["mac10","mp9","mp7","mp5sd","ump45","p90","bizon",
            "nova","xm1014","sawedoff","mag7","negev","m249"]);
        AddGroup(Rifles, "高级武器", ["galilar","famas","ak47","m4a1","m4a1_silencer","sg556",
            "aug","ssg08","awp","g3sg1","scar20"]);
        var extra = receiver.Rules.Overrides!.Keys.Where(k => !boxes.ContainsKey(k)).ToArray();
        if (extra.Length > 0)
        {
            Extra.Visibility = Visibility.Visible;
            AddGroup(Extra, "其他自定义武器", extra);
        }
        foreach (var box in boxes.Values.Append(Percent)) box.TextChanged += Edit;
        Auto.Click += Edit;
        ChangedOnly.Click += Edit;
        Search.TextChanged += Edit;
        IsVisibleChanged += async (_,_) =>
        {
            if (!IsVisible) return;
            var snapshot = receiver.Journal.Report;
            if (ReferenceEquals(snapshot, previewReport)) return;
            previewReport = snapshot;
            var samples = await System.Threading.Tasks.Task.Run(() => LatestSpeeds(snapshot));
            if (!ReferenceEquals(snapshot, previewReport)) return;
            speeds = samples;
            RefreshFields(updateStatus:false);
        };
        RefreshFields();
    }

    private static Dictionary<string,double> LatestSpeeds(PracticeReport report)
    {
        var samples = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        var runs = report.Current == null ? report.History : report.History.Prepend(report.Current);
        foreach (var run in runs)
        foreach (var shot in run.Shots)
        {
            if (shot.Telemetry?.MaxSpeed is not float speed || !float.IsFinite(speed) || speed <= 0 ||
                string.IsNullOrWhiteSpace(shot.Weapon)) continue;
            string key = shot.Weapon.StartsWith("weapon_",StringComparison.OrdinalIgnoreCase) ? shot.Weapon[7..] : shot.Weapon;
            samples.TryAdd(key, speed);
        }
        return samples;
    }

    private void Edit(object sender, RoutedEventArgs e) => RefreshFields();

    private string Saved(string key) => receiver.Rules.Overrides!.TryGetValue(key,out var limit) && limit > 0
        ? limit.ToString(CultureInfo.InvariantCulture) : "";

    private static bool Number(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value) && value >= 0;

    private void RefreshFields(bool updateStatus = true)
    {
        string query = Search.Text.Trim();
        bool valid = Number(Percent.Text,out var percent) && percent is > 0 and <= 100;
        Percent.SetResourceReference(BorderBrushProperty, valid ? "Line" : "Fail");
        int changes = Auto.IsChecked != receiver.Rules.Automatic ? 1 : 0;
        if (Percent.Text != receiver.Rules.ReferencePercent.ToString(CultureInfo.InvariantCulture)) changes++;
        int shown = 0;
        foreach (var (key, box) in boxes)
        {
            var row = (DockPanel)box.Parent;
            var preview = (TextBlock)row.Children[1];
            bool edited = box.Text != Saved(key);
            if (edited) changes++;
            bool visible = (ChangedOnly.IsChecked != true || edited) &&
                (key.Contains(query,StringComparison.OrdinalIgnoreCase) || WeaponNames.Display(key).Contains(query,StringComparison.OrdinalIgnoreCase));
            row.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible) shown++;
            bool numeric = Number(box.Text,out double manual) || string.IsNullOrWhiteSpace(box.Text);
            box.SetResourceReference(BorderBrushProperty, numeric ? (edited ? "Pass" : "Line") : "Fail");
            preview.Text = !numeric ? "格式错误" : manual > 0 ? "手动" :
                Auto.IsChecked != true ? "未设置" : !valid ? "百分比错误" :
                speeds.TryGetValue(key,out double speed) ? $"自动 {speed * percent / 100:F1}" : "待采样";
        }
        foreach (var column in Fields.Children.Cast<StackPanel>().Append(Extra))
            column.Visibility = column.Children.OfType<DockPanel>().Any(r=>r.Visibility==Visibility.Visible)
                ? Visibility.Visible : Visibility.Collapsed;
        NoMatches.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = changes > 0;
        if (!updateStatus) return;
        Status.Text = unreadable ? "无法读取分界文件，保存将替换该文件。" :
            !valid ? "百分比须大于 0 且不超过 100。" : changes > 0 ? $"{changes} 项未保存" : "";
    }

    private void Cancel(object sender, RoutedEventArgs args)
    {
        Auto.IsChecked = receiver.Rules.Automatic;
        Percent.Text = receiver.Rules.ReferencePercent.ToString(CultureInfo.InvariantCulture);
        foreach (var (key,box) in boxes) box.Text = Saved(key);
        RefreshFields();
    }

    private void ArrangeGroups(object sender, SizeChangedEventArgs args)
    {
        double available = args.NewSize.Width - 20;
        bool wide = available >= 760;
        Fields.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
        foreach (StackPanel column in Fields.Children)
        {
            column.Width = Math.Clamp(wide ? (available - 48) / 3 : available, 0, 340);
            column.Margin = wide && column != Rifles ? new Thickness(0,0,24,0) : default;
        }
    }

    private void AddGroup(StackPanel column, string title, string[] keys)
    {
        var limits = receiver.Rules.Overrides!;
        var header = new DockPanel { Margin = new Thickness(0,0,0,9) };
        var unit = new TextBlock { Text="u/s", FontSize=12, VerticalAlignment=VerticalAlignment.Center };
        unit.SetResourceReference(ForegroundProperty,"Label");
        DockPanel.SetDock(unit,Dock.Right);
        header.Children.Add(unit);
        header.Children.Add(new TextBlock { Text=title, FontSize=16, FontWeight=FontWeights.SemiBold });
        var line = new Border { Child=header, BorderThickness=new Thickness(0,0,0,1), Margin=new Thickness(0,0,0,10) };
        line.SetResourceReference(BorderBrushProperty,"Line");
        column.Children.Add(line);
        foreach (var key in keys)
        {
            var name = WeaponNames.Display(key);
            var group = new DockPanel { Margin=new Thickness(0,0,0,4) };
            var box = new TextBox { Width=94, Padding=new Thickness(8,1,8,1), ToolTip=name+" · u/s",
                Text=limits.TryGetValue(key,out var value) && value>0 ? value.ToString(CultureInfo.InvariantCulture) : "" };
            box.SetResourceReference(ForegroundProperty,"Ink");
            box.SetResourceReference(BackgroundProperty,"Intro");
            box.SetResourceReference(BorderBrushProperty,"Line");
            box.SetResourceReference(TextBox.CaretBrushProperty,"Ink");
            System.Windows.Automation.AutomationProperties.SetName(box,name+" 速度上限");
            boxes[key]=box;
            DockPanel.SetDock(box,Dock.Right);
            group.Children.Add(box);
            var preview = new TextBlock { FontSize=12, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(4,0,8,0) };
            preview.SetResourceReference(ForegroundProperty,"Label");
            DockPanel.SetDock(preview,Dock.Right);
            group.Children.Add(preview);
            group.Children.Add(new TextBlock { Text=name, TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center });
            column.Children.Add(group);
        }
    }

    private void Save(object sender, RoutedEventArgs args)
    {
        var limits = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key,box) in boxes)
        {
            if (string.IsNullOrWhiteSpace(box.Text)) continue;
            if (!Number(box.Text,out double value))
            {
                ChangedOnly.IsChecked=false;
                Search.Clear();
                RefreshFields();
                box.BringIntoView();
                Status.Text = $"请为 {WeaponNames.Display(key)} 填写非负数，小数点使用英文句点。";
                box.Focus();
                return;
            }
            if (value > 0) limits[key]=value;
        }
        if (!double.TryParse(Percent.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
            out var percent) || !double.IsFinite(percent) || percent is <= 0 or > 100)
        {
            Status.Text = "训练参考百分比须大于 0 且不超过 100。";
            Percent.Focus();
            return;
        }
        var rules = receiver.Rules with { Automatic=Auto.IsChecked == true, Overrides=limits,
            ReferencePercent=percent, Policy=receiver.Rules.Policy ?? new AnalysisPolicy() };
        try
        {
            WeaponSettings.Save(path,rules);
            receiver.Rules = rules;
            unreadable = false;
            Cancel(sender,args);
            receiver.Log?.Info("Config", "Weapon rules saved");
            Status.Text = "已保存，从下一枪开始生效。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { receiver.Log?.Info("Config", "Weapon rules save failed", "ERROR"); Status.Text = "保存失败，原判定规则仍然生效。"; }
    }
}
