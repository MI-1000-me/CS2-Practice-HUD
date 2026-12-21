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

    public WeaponLimits(Receiver receiver, string path)
    {
        InitializeComponent();
        this.receiver = receiver;
        this.path = path;
        try { receiver.Rules = WeaponSettings.Load(path, receiver.Rules); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            receiver.Log?.Info("Config", "Weapon rules fallback", "WARN");
            Status.Text = "无法读取分界文件，已使用原配置。保存将替换该文件。";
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
            if (!double.TryParse(box.Text.Trim(), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out double value) || !double.IsFinite(value) || value < 0)
            {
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
            receiver.Log?.Info("Config", "Weapon rules saved");
            Status.Text = "已保存，从下一枪开始生效。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { receiver.Log?.Info("Config", "Weapon rules save failed", "ERROR"); Status.Text = "保存失败，原判定规则仍然生效。"; }
    }
}
