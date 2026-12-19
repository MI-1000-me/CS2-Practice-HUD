using System.IO.Pipes;
using System.Text.Json;
using Microsoft.Gaming.XboxGameBar;
using PracticeHud.Core;
using PracticeHud.Transport;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace PracticeHud.Widget;

internal sealed class HudView : IDisposable
{
    public Grid Root {get;} = new();
    readonly XboxGameBarWidget widget;
    readonly StackPanel panel = new() { HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
    readonly StackPanel keys = new() { Spacing=4 };
    readonly Border[] cells = new Border[9];
    readonly TextBlock speed=new(), rate=new();
    readonly TextBlock hint=new() { Foreground=new SolidColorBrush(Colors.White), FontSize=13, TextWrapping=TextWrapping.Wrap,
        Margin=new Thickness(12), VerticalAlignment=VerticalAlignment.Center };
    readonly DispatcherTimer timer=new() { Interval=TimeSpan.FromMilliseconds(16) };
    readonly CancellationTokenSource stop=new();
    volatile HudFrame latest;
    volatile bool connected;
    volatile string hostHint = "正在连接桌面宿主…";
    HudFrame previous;
    public HudView(XboxGameBarWidget widget)
    {
        this.widget=widget;
        Root.Background=new SolidColorBrush(Colors.Transparent);
        Root.Children.Add(panel);
        Root.Children.Add(hint);
        panel.Children.Add(keys);
        panel.Spacing=4;
        void Row(params int[] positions) {
            var row=new Grid {ColumnSpacing=4};
            for (int n=0;n<positions.Length;n++) {
                row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
                int index=positions[n];
                if(index<0) continue;
                var text = new TextBlock { FontWeight=Windows.UI.Text.FontWeights.SemiBold,
                    HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
                var b = new Border {CornerRadius=new CornerRadius(4), Child=text};
                cells[index]=b; Grid.SetColumn(b,n); row.Children.Add(b);
            }
            keys.Children.Add(row);
        }
        Row(-1,0,-1); Row(1,2,3); Row(4,5); Row(6); Row(7,8);
        void Metric(string title,TextBlock value) {
            var line = new Grid { Padding=new Thickness(9,3,9,3), CornerRadius=new CornerRadius(4),
                Background=new SolidColorBrush(Color.FromArgb(186,13,17,23)) };
            line.Children.Add(new TextBlock { Text=title, Foreground=new SolidColorBrush(Color.FromArgb(255,207,218,231)) });
            value.Foreground=new SolidColorBrush(Colors.White);
            value.HorizontalAlignment=HorizontalAlignment.Right;
            value.FontWeight=Windows.UI.Text.FontWeights.SemiBold;
            line.Children.Add(value); panel.Children.Add(line);
        }
        Metric("速度", speed); Metric("急停率",rate);
        panel.Visibility=Visibility.Collapsed;
        timer.Tick+=Paint;
        timer.Start();
        _=Task.Run(()=>Read(stop.Token));
    }

    async Task Read(CancellationToken ct)
    {
        string lastError=null;
        // Only the first failed connection on a new widget activation may launch the host.
        // A tray exit or a lost connection after that must never cause a relaunch loop.
        bool firstAttempt=true;
        long launchTime=0;
        while(!ct.IsCancellationRequested) {
            try {
                using var pipe = new NamedPipeClientStream(".",@"LOCAL\" + WidgetWire.Leaf,PipeDirection.In,PipeOptions.Asynchronous);
                await pipe.ConnectAsync(firstAttempt ? 300 : 800,ct);
                firstAttempt=false;
                launchTime=0;
                hostHint="宿主已断开。关闭此小组件后重新打开即可启动。";
                connected=true;
                App.TraceStage("desktop connected");
                lastError=null;
                while (!ct.IsCancellationRequested)
                    latest = await WidgetWire.Read(pipe, ct);
            } catch(OperationCanceledException) {return;}
              catch(TimeoutException) when(firstAttempt && !ct.IsCancellationRequested) {
                  firstAttempt=false;
                  hostHint="正在启动桌面宿主…";
                  try {
                      App.TraceStage("starting packaged desktop");
                      await Windows.ApplicationModel.FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("WidgetHost");
                      launchTime=Environment.TickCount64;
                  } catch(Exception error) {
                      App.TraceStage("desktop launch failed",error);
                      hostHint="自动启动失败。请从桌面手动启动控制面板。";
                  }
              }
              catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException or JsonException or PlatformNotSupportedException) {
                  if (firstAttempt || launchTime!=0 && Environment.TickCount64-launchTime>8000)
                      hostHint="未能连接。请检查桌面宿主或重新打开小组件。";
                  firstAttempt=false;
                  if(lastError!=ex.Message) App.TraceStage("desktop unavailable",ex);
                  lastError=ex.Message;
              }
            finally {connected=false; latest=null;}
            try { await Task.Delay(450,ct); } catch(OperationCanceledException) { return; }
        }
    }

    static Color Parse(string text,byte alpha) {
        if(text==null || !uint.TryParse(text.TrimStart('#'),System.Globalization.NumberStyles.HexNumber,null,out uint rgb)) rgb=0;
        return Color.FromArgb(alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    }

    void Paint(object sender,object args)
    {
        var f=latest;
        var editing=widget.GameBarDisplayMode!=XboxGameBarDisplayMode.PinnedOnly;
        if(editing || !widget.Pinned || !widget.ClickThroughEnabled || f?.Fresh(Environment.TickCount64) != true) {
            panel.Visibility=Visibility.Collapsed;
            previous=null;
            hint.Visibility=editing?Visibility.Visible:Visibility.Collapsed;
            if(editing) hint.Text=!connected ? hostHint :
                !widget.Pinned ? "请先固定小组件，再开启鼠标穿透。" :
                !widget.ClickThroughEnabled ? "请在 Game Bar 顶栏开启鼠标穿透。" :
                "宿主已连接 · 鼠标穿透已开启\n收起 Game Bar，返回本地练习后显示。";
            return;
        }
        hint.Visibility=Visibility.Collapsed;
        panel.Visibility=Visibility.Visible;
        panel.Opacity=Math.Clamp(widget.RequestedOpacity,0,1);
        if(f.SameContent(previous)) return;
        previous=f;
        var z=Math.Clamp(f.Scale,.5,2);
        panel.Width=196*z;
        keys.Visibility=f.Keys.Count > 0?Visibility.Visible:Visibility.Collapsed;
        for(int i=0;i<f.Keys.Count;i++) {
            var b=cells[i];
            var c=Parse(f.Keys[i].Color,(byte)(Math.Clamp(f.Opacity,0,1)*255));
            b.Height=29*z;
            b.Background=new SolidColorBrush(c);
            var t=(TextBlock)b.Child;
            t.Text=f.Keys[i].Label;
            t.FontSize=13*z;
            t.Foreground=new SolidColorBrush(299*c.R+587*c.G+114*c.B>150000?Colors.Black:Colors.White);
        }
        void Update(TextBlock t,string value,bool show) {
            t.Text=value;
            var row=(Grid)t.Parent;
            row.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            foreach(TextBlock label in row.Children) label.FontSize=13*z;
            row.Background=new SolidColorBrush(Parse(f.Background,(byte)(Math.Clamp(f.Opacity,0,1)*255)));
        }
        Update(speed,f.Speed,f.Speed != null); Update(rate,f.Rate,f.Rate != null);
    }

    public void Dispose() {timer.Stop();stop.Cancel();}
}
