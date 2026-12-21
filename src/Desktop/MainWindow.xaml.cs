using System;
using System.Linq;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using PracticeHud.Desktop.Views;

namespace PracticeHud.Desktop;

public partial class MainWindow : Window
{
    private static readonly (string Name, string Icon)[] Pages =
    [
        ("总览","grid"), ("设置","gear"), ("练习数据","chart"), ("分析","trend"),
        ("HUD 自定义","sliders"), ("插件扩展","blocks"), ("日志","logbook"), ("关于","info")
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
        void ShowMode()=>EnvironmentButton.Content="环境 · "+EnvironmentController.Name(Modes.View.Current.Mode)+"  ›";
        Modes.Changed+=ShowMode;
        ShowMode();
        views[6]=new EnvironmentLog(receiver);
        var home = new Overview();
        var details = new Overview(true);
        views[1] = new WeaponLimits(receiver, System.IO.Path.Combine(dataDir, "weapons-v1.json"));
        views[2] = details;
        home.Navigate += id => { SelectPage(2); details.Open(id); };
        views[0] = home;
        for (int i = 0; i < Pages.Length; i++)
        {
            views[i] ??= new Grid();
            Tabs.Children.Add(CreateLink(i, false));
            Choices.Children.Add(CreateLink(i, true));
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

    private Button CreateLink(int index, bool choice)
    {
        var (label, icon) = Pages[index];
        var content = new DockPanel();
        if (choice)
        {
            var hint = new Border { Style = (Style)FindResource("Hint"), Child = new TextBlock { Text = $"Alt + {index + 1}" } };
            DockPanel.SetDock(hint, Dock.Right);
            content.Children.Add(hint);
        }
        content.Children.Add(new Control { Template = (ControlTemplate)FindResource("Icon." + icon),
            Focusable = false, Width = 18, Height = 18, Margin = new Thickness(0,0,choice ? 10 : 8,0) });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAcceleratorKey(button, $"Alt+{index+1}");
        if (choice)
        {
            button.Padding = new Thickness(12,9,10,9);
            button.GotKeyboardFocus += (_,_) => button.SetResourceReference(BackgroundProperty,"Hover");
            button.LostKeyboardFocus += (_,_) => button.ClearValue(BackgroundProperty);
        }
        else button.Style = (Style)FindResource("TabLink");
        button.Click += (_,_) => SelectPage(index);
        return button;
    }

    private void SelectPage(int index, bool focus = true)
    {
        Overlay.Visibility = Visibility.Collapsed;
        Shell.IsEnabled = true;
        selected = index;
        Workspace.Content = views[index];
        UpdatePractice(report, warning);
        AutomationProperties.SetName(Workspace, Pages[index].Name);
        for (int i = 0; i < Pages.Length; i++)
        {
            var tab = (Button)Tabs.Children[i];
            bool active = i == index;
            tab.IsTabStop = active;
            tab.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            tab.BorderThickness = new Thickness(0,0,0,active ? 2 : 0);
            tab.Padding = new Thickness(0,active ? 2 : 0,0,0);
            tab.SetResourceReference(BorderBrushProperty, "Ink");
            if (active) tab.SetResourceReference(ForegroundProperty,"Ink");
            else tab.ClearValue(ForegroundProperty);
        }
        var first = (DockPanel)((Button)Tabs.Children[0]).Content;
        ((Control)first.Children[0]).Template = (ControlTemplate)FindResource(index == 0 ? "Icon.selected" : "Icon.grid");
        if (focus)
        {
            var target = (Button)Tabs.Children[index];
            target.Visibility = Visibility.Visible;
            target.Focus();
        }
        Dispatcher.InvokeAsync(MeasureRail, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ResizePanel(object sender, SizeChangedEventArgs e)
    {
        double width = ActualWidth;
        bool small = width <= 600;
        double inset = small ? 12 : width <= 760 ? 16 : width <= 1110 ? 20 : 24;
        Brand.Margin = new Thickness(inset,0,0,0);
        Footer.Margin = new Thickness(inset,0,inset,0);
        Print.Margin = new Thickness(0,0,inset,0);
        Bars.Width = width <= 1060 ? 80 : width <= 1110 ? 100 : 132;
        Logo.Width = small ? 63 : 84;
        Logo.Height = small ? 17 : 21;
        Rule.Margin = new Thickness(small ? 8 : 14,0,small ? 8 : 14,0);
        TextElement.SetFontSize(Brand, small ? 12 : 14);
        foreach (var b in Controls.Children.OfType<Button>()) b.Width = small ? 34 : 46;
        Navigation.Height = small ? 45 : 50;
        double gap = small ? 20 : width <= 1060 ? 21 : width <= 1180 ? 24 : 34;
        foreach (Button tab in Tabs.Children)
        {
            tab.Margin = new Thickness(tab == Tabs.Children[0] ? 0 : gap,0,0,0);
            tab.FontSize = small ? 13 : 14;
        }
        Dispatcher.InvokeAsync(MeasureRail, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void MeasureRail()
    {
        double pad = Brand.Margin.Left;
        double width = Navigation.ActualWidth - 2 * pad;
        bool paging = Tabs.ActualWidth > width;
        Print.Visibility = ActualWidth > 990 && Tabs.ActualWidth + Bars.Width + 93 <= width
            ? Visibility.Visible : Visibility.Collapsed;
        Rail.Margin = new Thickness(paging ? 34 : pad,0,paging ? 34 : pad,0);
        Rail.UpdateLayout();
        var current = (Button)Tabs.Children[selected];
        double start = LeftEdge(current);
        if (start < Rail.HorizontalOffset)
            Rail.ScrollToHorizontalOffset(start);
        else if (start + current.ActualWidth > Rail.HorizontalOffset + Rail.ViewportWidth)
            Rail.ScrollToHorizontalOffset(start + current.ActualWidth - Rail.ViewportWidth);
        else UpdateArrows();
    }

    private double LeftEdge(Button tab) => tab.TranslatePoint(new Point(), Tabs).X;

    private void UpdateArrows()
    {
        double left = Rail.HorizontalOffset, right = left + Rail.ViewportWidth;
        Prev.Visibility = left >= 1 ? Visibility.Visible : Visibility.Collapsed;
        Next.Visibility = Rail.ScrollableWidth - left >= 1 ? Visibility.Visible : Visibility.Collapsed;
        // Hidden 保留布局宽度，翻页时不会露出半个标签。
        foreach (Button tab in Tabs.Children)
        {
            double x = LeftEdge(tab);
            tab.Visibility = x >= left - 1 && x + tab.ActualWidth <= right + 1
                ? Visibility.Visible : Visibility.Hidden;
        }
    }

    private void Scrolled(object sender, ScrollChangedEventArgs e) => UpdateArrows();
    private void PageRail(object sender, RoutedEventArgs e) => PageTabs(sender == Next);
    private void ScrollRail(object sender, MouseWheelEventArgs e)
    {
        PageTabs(e.Delta < 0);
        e.Handled = true;
    }

    private void PageTabs(bool forward)
    {
        double left = Rail.HorizontalOffset, right = left + Rail.ViewportWidth;
        var tabs = Tabs.Children.Cast<Button>();
        var edge = forward ? tabs.FirstOrDefault(t => LeftEdge(t) + t.ActualWidth > right + 1)
                           : tabs.LastOrDefault(t => LeftEdge(t) < left - 1);
        if (edge == null) return;
        Rail.ScrollToHorizontalOffset(forward ? LeftEdge(edge)
            : LeftEdge(edge) + edge.ActualWidth - Rail.ViewportWidth);
    }

    private void OpenSwitcher(object sender, RoutedEventArgs e)
    {
        Overlay.Visibility = Visibility.Visible;
        Shell.IsEnabled = false;
        if (SystemParameters.ClientAreaAnimation)
            Overlay.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(120)));
        Overlay.UpdateLayout();
        ((Button)Choices.Children[selected]).Focus();
    }
    private void Dismiss(object sender, RoutedEventArgs e) => SelectPage(selected);
    private void OutsideClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == Overlay) Dismiss(sender,e);
    }
    private static int Move(int position, Key key, Key previous, Key next) =>
        key == previous ? (position+Pages.Length-1)%Pages.Length :
        key == next ? (position+1)%Pages.Length :
        key == Key.Home ? 0 : key == Key.End ? Pages.Length-1 : -1;

    private void TabKeys(object sender, KeyEventArgs e)
    {
        int index = Move(selected,e.Key,Key.Left,Key.Right);
        if (index >= 0) { e.Handled = true; SelectPage(index); }
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool open = Overlay.IsVisible;
        if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.K)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (open) Dismiss(sender,e); else OpenSwitcher(sender,e);
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key >= Key.D1 && key <= Key.D8)
        {
            e.Handled = true;
            SelectPage(key-Key.D1);
        }
        else if (open)
        {
            if (key == Key.Escape) { e.Handled = true; Dismiss(sender,e); return; }
            int index = Move(Choices.Children.IndexOf(Keyboard.FocusedElement as UIElement),key,Key.Up,Key.Down);
            if (index >= 0) { e.Handled = true; ((Button)Choices.Children[index]).Focus(); }
        }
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
