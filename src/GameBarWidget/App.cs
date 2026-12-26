using Microsoft.Gaming.XboxGameBar;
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
    private Window activeWindow;

    // UWP starts on an MTA thread. Application.Start creates the window's UI thread.
    [MTAThread]
    static void Main(string[] args)
    {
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
            Text="按 Win + G，打开 CS2 Practice HUD，固定并开启鼠标穿透。\n小组件会自动启动宿主。可通过系统托盘打开控制面板或退出。",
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
        // A second launch in the same window must not leave a competing pipe reader.
        if (activeWindow == window && view != null)
        {
            window.Activate();
            return;
        }
        activeWindow=window;
        var frame = new Frame { Background=new SolidColorBrush(Colors.Transparent) };
        window.Content = frame;
        widget = new XboxGameBarWidget(launch,window.CoreWindow,frame);
        TraceStage("Game Bar connected");
        view = new HudView(widget);
        frame.Content = view.Root;
        var currentView = view;
        window.Closed += (_,_) => {
            currentView.Dispose();
            if (view == currentView) { view=null; widget=null; activeWindow=null; }
        };
        window.Activate();
        TraceStage("widget ready");
    }
}
