using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Reflection;
using System.Threading.Tasks;
using PracticeHud.Desktop;
using Forms=System.Windows.Forms;
class Test
{
    [STAThread]
    static int Main()
    {
        var app = new App();

        app.InitializeComponent();
        int result=1;
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(300);
                var panel=(MainWindow)app.MainWindow;
                T Element<T>(string name) => (T)panel.FindName(name);
                void Check(bool ok,string msg) {if(!ok) throw new Exception(msg); Console.WriteLine("PASS "+msg);}
                var tray=(Forms.NotifyIcon)typeof(App).GetField("tray",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(app)!;
                var menu=tray.ContextMenuStrip;
                Check(tray.Visible && tray.Icon!=null && menu.Items.Count==2,"Tray commands");
                var tabs=Element<StackPanel>("Tabs");
                var ws=Element<ContentControl>("Workspace");
                var home=ws.Content;
                for(int n=7;n>=0;n--){
                    ((Button)tabs.Children[n]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check((ws.Content==home)==(n==0) && ((Button)tabs.Children[n]).IsTabStop,"Navigation "+n);
                }
                panel.WindowState=WindowState.Minimized;
                await Task.Delay(200);
                menu.Items[0].PerformClick();
                await Task.Delay(300);
                Check(panel.WindowState==WindowState.Normal,"Restore from minimized");
                panel.Close();
                Check(!panel.IsVisible && tray.Visible,"Close to tray");
                menu.Items[0].PerformClick();
                Check(panel.IsVisible,"Reopen panel");
                result=0;
                menu.Items[1].PerformClick();
            } catch(Exception ex){Console.WriteLine(ex); app.Shutdown(1);}
        },DispatcherPriority.ApplicationIdle);
        app.Run();
        Console.WriteLine("App exited");
        return result;
    }
}
