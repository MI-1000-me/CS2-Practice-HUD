using System;
using System.Linq;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PracticeHud.Desktop.Views;

namespace PracticeHud.Desktop;

public partial class MainWindow : Window
{
    private static readonly (string Name, string Icon)[] Pages =
    [
        ("总览","grid"), ("练习数据","chart"), ("分析","trend"),
        ("HUD 自定义","sliders"), ("插件扩展","blocks"), ("日志","logbook"), ("设置","gear"), ("关于","info")
    ];
    private readonly FrameworkElement[] views = new FrameworkElement[Pages.Length];
    private int selected;
    private bool light;

    internal EnvironmentController Modes { get; }
    private void ManageEnvironment(object sender,RoutedEventArgs e)
    {
        new ModeWindow(Modes) { Owner=this }.ShowDialog();
    }

    internal MainWindow(PracticeHud.Transport.Receiver receiver, string dataDir,bool isolated)
    {
        InitializeComponent();
        Modes=new(dataDir,isolated,receiver.Log);
        void ShowMode()
        {
            string current = EnvironmentController.Name(Modes.View.Current.Mode);
            EnvironmentButton.Content = $"训练 / 联机   ·   {current}   ▾";
            AutomationProperties.SetName(EnvironmentButton, $"切换训练或联机模式，当前{current}");
        }
        Modes.Changed+=ShowMode;
        ShowMode();
        views[5]=new EnvironmentLog(receiver);
        var home = new Overview();
        var details = new Overview(true);
        views[6] = new WeaponLimits(receiver, System.IO.Path.Combine(dataDir, "weapons-v1.json"));
        views[1] = details;
        home.Navigate += id => { SelectPage(1); details.Open(id); };
        views[0] = home;
        for (int i = 0; i < Pages.Length; i++)
        {
            views[i] ??= new Grid();
            Tabs.Children.Add(CreateLink(i));
        }
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * .95);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * .94);
        AutomationProperties.SetName(Theme, "切换到浅色");
        AutomationProperties.SetName(MaxButton, "最大化");
        SelectPage(0, false);
    }

    private PracticeHud.Core.PracticeReport report = new(null, []);
    private string? warning;
    internal void UpdatePractice(PracticeHud.Core.PracticeReport data, string? message)
    {
        report = data;
        warning = message;
        if (views[selected] is Overview page) page.Update(data, message);
    }

    private Button CreateLink(int index)
    {
        var (label, icon) = Pages[index];
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Control { Template = (ControlTemplate)FindResource("Icon." + icon),
            Focusable = false, Width = 18, Height = 18, Margin = new Thickness(0,0,8,0) });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, ToolTip = label, Height = 42,
            Margin = new Thickness(0, index is 1 or 3 or 5 ? 14 : 2, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, label);
        button.Style = (Style)FindResource("TabLink");
        button.Click += (_,_) => SelectPage(index);
        return button;
    }

    private void SelectPage(int index, bool focus = true)
    {
        selected = index;
        Workspace.Content = views[index];
        UpdatePractice(report, warning);
        AutomationProperties.SetName(Workspace, Pages[index].Name);
        for (int i = 0; i < Pages.Length; i++)
        {
            var tab = (Button)Tabs.Children[i];
            bool active = i == index;
            tab.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            tab.BorderThickness = new Thickness(active ? 3 : 0,0,0,0);
            tab.Padding = new Thickness(active ? 13 : 16,0,0,0);
            tab.SetResourceReference(BorderBrushProperty, "Ink");
            tab.SetResourceReference(BackgroundProperty, active ? "Hover" : "Chrome");
            if (active) tab.SetResourceReference(ForegroundProperty,"Ink");
            else tab.ClearValue(ForegroundProperty);
        }
        var first = (StackPanel)((Button)Tabs.Children[0]).Content;
        ((Control)first.Children[0]).Template = (ControlTemplate)FindResource(index == 0 ? "Icon.selected" : "Icon.grid");
        if (focus) Tabs.Children[index].Focus();
    }

    private bool folded;
    private void ToggleNavigation(object sender, RoutedEventArgs e)
    {
        folded = !folded;
        ArrangeNavigation();
    }

    private void ArrangeNavigation()
    {
        bool compact = ActualWidth < 960;
        bool icons = compact || folded;
        Navigation.Width = icons ? 54 : 174;
        Fold.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Fold.ToolTip = folded ? "展开导航" : "折叠导航";
        AutomationProperties.SetName(Fold, (string)Fold.ToolTip);
        foreach (Button tab in Tabs.Children)
            ((StackPanel)tab.Content).Children[1].Visibility = icons ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResizePanel(object sender, SizeChangedEventArgs e)
    {
        double width = ActualWidth;
        bool small = width <= 600;
        double inset = small ? 12 : width <= 760 ? 16 : width <= 1110 ? 20 : 24;
        Brand.Margin = new Thickness(inset,0,0,0);
        Footer.Margin = new Thickness(inset,0,inset,0);
        Print.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        Bars.Width = width <= 1060 ? 80 : width <= 1110 ? 100 : 132;
        ProductName.Visibility = Rule.Visibility = width < 670 ? Visibility.Collapsed : Visibility.Visible;
        Logo.Width = small ? 63 : 84;
        Logo.Height = small ? 17 : 21;
        Rule.Margin = new Thickness(small ? 8 : 14,0,small ? 8 : 14,0);
        TextElement.SetFontSize(Brand, small ? 12 : 14);
        foreach (var b in Controls.Children.OfType<Button>()) b.Width = small ? 34 : 46;
        ArrangeNavigation();
    }

    private void ToggleTheme(object sender, RoutedEventArgs e)
    {
        light = !light;
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri("/PracticeHud.Desktop;component/Resources/" + (light ? "Light.xaml" : "Dark.xaml"), UriKind.Relative)
        };
        ThemeIcon.Template = (ControlTemplate)FindResource(light ? "Icon.moon" : "Icon.sun");
        Theme.ToolTip = light ? "切换到深色" : "切换到浅色";
        AutomationProperties.SetName(Theme, (string)Theme.ToolTip);
    }

    private void Minimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void HidePanel(object sender, RoutedEventArgs e) => Close();
    private void Maximize(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void StateChangedHandler(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized) return;
        bool max = WindowState == WindowState.Maximized;
        var border = SystemParameters.WindowResizeBorderThickness;
        Root.Margin = max ? new Thickness(border.Left+4, border.Top+4, border.Right+4, border.Bottom+4) : default;
        MaxButton.ToolTip = max ? "向下还原" : "最大化";
        AutomationProperties.SetName(MaxButton, (string)MaxButton.ToolTip);
        MaxIcon.Template = (ControlTemplate)FindResource(max ? "Icon.restore" : "Icon.maximize");
    }
}
