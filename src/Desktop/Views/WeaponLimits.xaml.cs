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
            Status.Text = "无法读取分界文件，已使用原配置。保存将替换该文件。";
        }
        Auto.IsChecked = receiver.Rules.Automatic;
        var limits = receiver.Rules.Overrides!;
        foreach (var key in WeaponNames.Keys.Concat(limits.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var name = WeaponNames.Display(key);
            var group = new DockPanel { Width=254, Margin=new Thickness(0,0,20,12) };
            group.Children.Add(new TextBlock { Text=name, Width=138, VerticalAlignment=VerticalAlignment.Center });
            var box = new TextBox { Padding=new Thickness(10,6,10,6), ToolTip=name+" · u/s",
                Text=limits.TryGetValue(key,out var value) && value>0 ? value.ToString(CultureInfo.InvariantCulture) : "" };
            box.SetResourceReference(ForegroundProperty,"Ink");
            box.SetResourceReference(BackgroundProperty,"Intro");
            box.SetResourceReference(BorderBrushProperty,"Line");
            box.SetResourceReference(TextBox.CaretBrushProperty,"Ink");
            System.Windows.Automation.AutomationProperties.SetName(box,name+" 速度上限");
            boxes[key]=box;
            group.Children.Add(box);
            Fields.Children.Add(group);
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
        var rules = new ScoringRules(Auto.IsChecked == true, limits);
        try
        {
            WeaponSettings.Save(path,rules);
            receiver.Rules = rules;
            Status.Text = "已保存，从下一枪开始生效。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status.Text = "保存失败，原判定规则仍然生效。"; }
    }
}
