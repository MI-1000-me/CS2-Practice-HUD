using System.IO.Pipes;
using System.Text.Json;
using Microsoft.Gaming.XboxGameBar;
using PracticeHud.Shared;
using Windows.ApplicationModel.Activation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using WinRT;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041.0")]

namespace PracticeHud.Widget;

sealed class App : Application
{
    private XboxGameBarWidget widget;
    private HudView view;

    // UWP starts on an MTA thread. Application.Start creates the window's UI thread.
    [MTAThread]
    static void Main(string[] args)
    {
        if (args is ["--check-bridge",var suffix] && Guid.TryParseExact(suffix,"N",out _))
        {
            try {
                using var pipe = new NamedPipeClientStream(".",WidgetFrame.Pipe+suffix,PipeDirection.In,PipeOptions.Asynchronous);
                pipe.Connect(5000);
                using var reader=new StreamReader(pipe);
                using var limit=new CancellationTokenSource(2000);
                while(reader.ReadLineAsync(limit.Token).AsTask().GetAwaiter().GetResult() is string line) {
                    var f=JsonSerializer.Deserialize<WidgetFrame>(line);
                    if(f.Fresh && f.Speed=="42.5 u/s" && f.Fill(4)=="#123456" && f.Fill(0)=="#FFFFFF"
                        && f.Label(2)=="空格" && f.Label(6)=="滚轮↓" && f.Fill(6)=="#FFFFFF") return;
                }
                Environment.ExitCode=2;
            } catch {Environment.ExitCode=3;}
            return;
        }
        if (args is ["--check-build"])
        {
            var frame=JsonSerializer.Deserialize<WidgetFrame>(JsonSerializer.Serialize(WidgetFrame.Hidden));
            if (Thread.CurrentThread.GetApartmentState()!=ApartmentState.MTA ||
                frame != WidgetFrame.Hidden || typeof(XboxGameBarWidget).GetProperty("Pinned")==null ||
                typeof(Frame).Assembly.GetName().Name!="Microsoft.Windows.UI.Xaml") Environment.ExitCode=1;
            return;
        }
        ComWrappersSupport.InitializeComWrappers();
        try
        {
            Application.Start(_ => {
                var app = new App();
                app.UnhandledException += (_,e) => TraceStage("XAML",e.Exception);
                TraceStage("XAML initialized");
            });
        }
        catch (Exception ex) { TraceStage("Application.Start",ex); throw; }
    }

    internal static void TraceStage(string stage, Exception error=null)
    {
        try
        {
            var log=Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path,"activation.log");
            var line=$"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {stage} {error}\n";
            lock (typeof(App)) {
                if (File.Exists(log) && new FileInfo(log).Length>65536) File.WriteAllText(log,line);
                else File.AppendAllText(log,line);
            }
        }
        catch (Exception) { /* Diagnostic storage must not prevent activation. */ }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        TraceStage("standalone launch");
        Window.Current.Content = new TextBlock {
            Text="按 Win + G，打开 CS2 Practice HUD，固定并开启鼠标穿透。\n小组件会自动启动宿主。可通过系统托盘查看统计、调整设置或退出。",
            Margin=new Thickness(24), TextWrapping=TextWrapping.Wrap };
        Window.Current.Activate();
    }

    protected override void OnActivated(IActivatedEventArgs args)
    {
        TraceStage("activation "+args.Kind);
        if (args is not IProtocolActivatedEventArgs protocol || protocol.Uri.Scheme!="ms-gamebarwidget") return;
        var launch = args as XboxGameBarWidgetActivatedEventArgs ?? args.As<XboxGameBarWidgetActivatedEventArgs>();
        if (!launch.IsLaunchActivation) return;
        var window = Window.Current;
        var frame = new Frame { Background=new SolidColorBrush(Colors.Transparent) };
        window.Content = frame;
        widget = new XboxGameBarWidget(launch,window.CoreWindow,frame);
        TraceStage("Game Bar connected");
        view = new HudView(widget);
        frame.Content = view.Root;
        var currentView = view;
        window.Closed += (_,_) => {
            currentView.Dispose();
            if (view == currentView) { view=null; widget=null; }
        };
        window.Activate();
        TraceStage("widget ready");
    }
}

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
    volatile WidgetFrame latest=WidgetFrame.Hidden;
    volatile bool connected;
    volatile string hostHint = "正在连接桌面宿主…";
    WidgetFrame previous;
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
                var text = new TextBlock { Text=WidgetFrame.Labels[index], FontWeight=Windows.UI.Text.FontWeights.SemiBold,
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
                using var pipe = new NamedPipeClientStream(".",WidgetFrame.Pipe,PipeDirection.In,PipeOptions.Asynchronous);
                await pipe.ConnectAsync(firstAttempt ? 300 : 800,ct);
                firstAttempt=false;
                launchTime=0;
                hostHint="宿主已断开。关闭此小组件后重新打开即可启动。";
                using var reader=new StreamReader(pipe);
                connected=true;
                App.TraceStage("desktop connected");
                lastError=null;
                while(await reader.ReadLineAsync(ct) is string line) {
                    if(line.Length>2048) break;
                    latest=JsonSerializer.Deserialize<WidgetFrame>(line) ?? WidgetFrame.Hidden;
                }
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
                      hostHint="自动启动失败。请从解压目录手动运行桌面宿主。";
                  }
              }
              catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or TimeoutException or JsonException or PlatformNotSupportedException) {
                  if (firstAttempt || launchTime!=0 && Environment.TickCount64-launchTime>8000)
                      hostHint="未能连接。请检查桌面宿主或重新打开小组件。";
                  firstAttempt=false;
                  if(lastError!=ex.Message) App.TraceStage("desktop unavailable",ex);
                  lastError=ex.Message;
              }
            finally {connected=false; latest=WidgetFrame.Hidden;}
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
        if(editing || !widget.Pinned || !widget.ClickThroughEnabled || !f.Fresh) {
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
        if(previous!=null && previous with { Time=f.Time } == f) return;
        previous=f;
        var z=Math.Clamp(f.Scale,.5,2);
        panel.Width=196*z;
        keys.Visibility=f.ShowKeys?Visibility.Visible:Visibility.Collapsed;
        for(int i=0;i<9;i++) {
            var b=cells[i];
            var c=Parse(f.Fill(i),(byte)(Math.Clamp(f.Opacity,0,1)*255));
            b.Height=29*z;
            b.Background=new SolidColorBrush(c);
            var t=(TextBlock)b.Child;
            t.Text=f.Label(i);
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
        Update(speed,f.Speed,f.ShowSpeed); Update(rate,f.Rate,f.ShowRate);
    }

    public void Dispose() {timer.Stop();stop.Cancel();}
}
