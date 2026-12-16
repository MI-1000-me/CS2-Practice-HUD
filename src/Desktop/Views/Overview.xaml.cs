using System;
using System.Windows;
using System.Windows.Controls;

namespace PracticeHud.Desktop.Views;

public partial class Overview : UserControl
{
    public Overview()
    {
        InitializeComponent();
        Loaded += (_,_) => Scroll.ScrollToTop();
    }

    public event Action<int>? Navigate;
    private void Go(object sender, RoutedEventArgs e) => Navigate?.Invoke(int.Parse((string)((Button)sender).Tag));

    private void ResizeOverview(object sender, SizeChangedEventArgs e)
    {
        double w = ActualWidth, h = ActualHeight;
        bool narrow = w <= 690, stacked = w <= 865, compact = w <= 1080;
        bool low = !stacked && h <= 570;
        double gutter = narrow ? w*.06 : compact ? w*.04 : w > 1460 ? (w-1304)/2 : w*.0515;
        double vertical = narrow ? 24 : low ? 20 : 30;
        Intro.Padding = new Thickness(gutter, vertical, gutter, vertical);
        Intro.MinHeight = narrow ? 0 : low ? Math.Clamp(h*.35,168,206) : Math.Clamp(h*.35,186,265);
        Headline.FontSize = narrow ? Math.Clamp(w*.07,28,36) :
            low ? Math.Clamp(w*.0328,33,41) : Math.Clamp(w*.035,34,52);
        Copy.Margin = new Thickness(0,0,narrow ? 0 : 305,0);
        Summary.FontSize = stacked ? 13 : 14;
        Summary.Margin = new Thickness(0,narrow || low ? 10 : 13,0,0);
        Summary.Text = "为 CS2 本地练习设计的悬浮显示工具。" + (narrow ? "" : "\n") +
            "在游戏中查看键鼠输入与移动速度，练习后回顾急停表现。";
        Grid.SetRow(Actions,narrow ? 1 : 0);
        Actions.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Actions.Margin = new Thickness(0,narrow ? 18 : 0,0,0);

        double top = narrow ? 24 : low ? Math.Clamp(h*.039,14,22) : Math.Clamp(h*.0555,25,55);
        Details.Margin = new Thickness(gutter,top,gutter,low ? 15 : 26);
        Gap.Width = new GridLength(narrow ? 0 : w*(compact ? .04 : .06));
        LinkColumn.Width = stacked ? new GridLength(narrow ? 0 : 206) : new GridLength(1,GridUnitType.Star);
        LinkColumn.MinWidth = stacked ? 0 : 225;
        Grid.SetRow(Links,narrow ? 1 : 0);
        Grid.SetColumn(Links,narrow ? 0 : 2);
        Links.Margin = new Thickness(0,narrow ? 24 : 0,0,0);
        Links.Padding = new Thickness(narrow ? 0 : Math.Min(60,w*(compact ? .035 : .04)),0,0,0);
        Links.BorderThickness = new Thickness(narrow ? 0 : 1,0,0,0);
        Features.Margin = Quick.Margin = new Thickness(0,narrow ? 8 : low ? 9 : 13,0,0);
        foreach (Border item in Features.Children)
        {
            item.MinHeight = low ? Math.Clamp(h*.109,46,56) : Math.Clamp(h*.108,48,76);
            item.Padding = new Thickness(0,narrow ? 13 : low ? 7 : 11,0,narrow ? 13 : low ? 7 : 11);
            var row = (Grid)item.Child;
            row.ColumnDefinitions[0].Width = stacked ? new GridLength(1,GridUnitType.Star) : new GridLength(compact ? 132 : 156);
            row.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(1,GridUnitType.Star);
            var description = (TextBlock)row.Children[1];
            Grid.SetColumn(description, stacked ? 0 : 1);
            Grid.SetRow(description, stacked ? 1 : 0);
            description.Margin = new Thickness(stacked && !narrow ? 33 : 0,narrow ? 7 : stacked ? 4 : 0,0,0);
            description.FontSize = compact ? 13 : 14;
            description.LineHeight = description.FontSize*1.7;
        }
        foreach (Border item in Quick.Children)
            item.MinHeight = narrow ? 48 : stacked ? 54 : low ? Math.Clamp(h*.0872,37,45) : Math.Clamp(h*.0864,39,61);
    }
}
