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
    private static readonly string[] Names = [
        "tec9","deagle","mp9","ak47","m4a1","m4a1_silencer","awp","glock","usp_silencer",
        "hkp2000","elite","p250","fiveseven","cz75a","revolver","mac10","mp7","mp5sd",
        "ump45","p90","bizon","galilar","famas","aug","sg556","ssg08","scar20","g3sg1",
        "nova","xm1014","mag7","sawedoff","m249","negev"];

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
        foreach (var key in Names.Concat(limits.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var name = key switch { "deagle"=>"沙漠之鹰", "ak47"=>"AK-47", "tec9"=>"Tec-9",
                "m4a1_silencer"=>"M4A1-S", "m4a1"=>"M4A4", "usp_silencer"=>"USP-S",
                "hkp2000"=>"P2000", "sg556"=>"SG 553", "galilar"=>"Galil AR", _=>key.ToUpperInvariant() };
            var group = new DockPanel { Width=254, Margin=new Thickness(0,0,20,12) };
            group.Children.Add(new TextBlock { Text=name, Width=138, VerticalAlignment=VerticalAlignment.Center });
            var box = new TextBox { Padding=new Thickness(10,6,10,6), ToolTip=key+" · u/s",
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
                Status.Text = $"请为 {key} 填写非负数，小数点使用英文句点。";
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
