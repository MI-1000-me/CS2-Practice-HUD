using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using PracticeHud.GameEnvironment;

namespace PracticeHud.Setup;

public partial class SetupWindow : Window
{
    private readonly Catalog catalog;
    private readonly string stateRoot, desktop;
    private readonly Installer manager;
    private string Executable => Path.Combine(desktop,"PracticeHud.Desktop.exe");

    [STAThread]
    public static int Main(string[] args)
    {
        bool verify=args is ["--verify"];
        try
        {
            var release=Catalog.Read(typeof(SetupWindow).Assembly);
            if (verify)
            {
                Installer.VerifySource(Path.Combine(AppContext.BaseDirectory,"Desktop"),release.Desktop);
                Installer.VerifySource(Path.Combine(AppContext.BaseDirectory,"Training","PracticeHud.ServerPlugin"),release.Training);
                var checkApp=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var window=new SetupWindow(release,Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")))
                {
                    Opacity=0, ShowActivated=false, ShowInTaskbar=false
                };
                window.Show();
                bool ready=window.IsLoaded && window.IsVisible && window.Install.IsEnabled;
                window.Close();
                checkApp.Shutdown();
                return ready ? 0 : 1;
            }
            var app=new Application();
            return app.Run(new SetupWindow(release,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
        }
        catch (Exception e)
        {
            if (verify) return 1;
            MessageBox.Show(e.Message,"CS2 Practice HUD",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }

    internal SetupWindow(Catalog catalog,string local)
    {
        InitializeComponent();
        this.catalog=catalog;
        stateRoot=Path.Combine(local,"CS2PracticeHud","installation");
        desktop=Path.Combine(local,"Programs","CS2PracticeHUD","Desktop");
        manager=new(Path.Combine(AppContext.BaseDirectory,"Desktop"),desktop,Path.Combine(stateRoot,"Desktop"),catalog.Desktop,CheckHost);
        PluginVersion.Text="v"+catalog.Training.Version;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        string status=manager.Status();
        State.Text=status;
        Install.Content=status=="未安装" ? "安装桌面端" : "更新或修复";
        Remove.IsEnabled=status.StartsWith("已安装") || status=="需要修复";
        Open.IsEnabled=status.StartsWith("已安装");
    }

    private static void CheckHost()
    {
        var hosts=Process.GetProcessesByName("PracticeHud.Desktop");
        foreach(var process in hosts) process.Dispose();
        if(hosts.Length!=0) throw new IOException("请先从托盘退出桌面端。");
    }

    private bool Confirm(string message) => MessageBox.Show(this,message,"确认组件操作",
        MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;

    private void Run(Action action)
    {
        try { action(); RefreshStatus(); }
        catch(Exception e)
        {
            Status.Text=e.Message;
            MessageBox.Show(this,e.Message,"操作未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
    private void DesktopInstall(object sender,RoutedEventArgs args) => Run(()=>ChangeDesktop(false));
    private void DesktopRemove(object sender,RoutedEventArgs args) => Run(()=>ChangeDesktop(true));
    private void PluginInstall(object sender,RoutedEventArgs args) => Run(()=>ChangePlugin(false));
    private void PluginRemove(object sender,RoutedEventArgs args) => Run(()=>ChangePlugin(true));
    private void OpenPanel(object sender,RoutedEventArgs args) => Run(()=>
    {
        if (!manager.Status().StartsWith("已安装")) throw new IOException("请先修复桌面文件。");
        using var process=Process.Start(new ProcessStartInfo(Executable) { WorkingDirectory=desktop, UseShellExecute=false });
    });

    private void ChangeDesktop(bool remove)
    {
        if ((remove || manager.Status()!="未安装") &&
            !Confirm((remove ? "卸载桌面端？" : "备份并更新桌面端？")+"\n"+desktop+"\n保留设置和训练记录。")) return;
        var backup=manager.Apply(remove);
        var message=remove ? "已卸载桌面端。" : "已安装到 "+desktop+"。可点「打开面板」。";
        try
        {
            if (!StartMenu.Update(Environment.GetFolderPath(Environment.SpecialFolder.Programs),Executable,remove))
                message+=" 保留了开始菜单中的同名快捷方式。";
        }
        catch (Exception) { message+=" 开始菜单快捷方式未更新。"; }
        Status.Text=message+(backup==null ? "" : "\n备份位于 "+backup);
    }

    private void ChangePlugin(bool remove)
    {
        var detector=new EnvironmentDetector();
        var snapshot=detector.Inspect();
        if (snapshot.Steam.Root==null || snapshot.Steam.MultipleInstalls || snapshot.Mode==GameMode.Unknown)
            throw new IOException(snapshot.Blocked ?? "请先核对 Steam 的 CS2 安装目录。");
        string css=Path.Combine(snapshot.Steam.Root,"game","csgo","addons","counterstrikesharp");
        string api=Path.Combine(css,"api","CounterStrikeSharp.API.dll");
        string target=Path.Combine(css,"plugins","PracticeHud.ServerPlugin");
        string id=Installer.Hash(System.Text.Encoding.UTF8.GetBytes(target.ToUpperInvariant()));
        void Check()
        {
            CheckHost();
            var current=detector.Inspect();
            if (current.Blocked!=null) throw new IOException(current.Blocked);
            if (current.Mode!=GameMode.Online || current.Steam!=snapshot.Steam ||
                current.Fingerprint!=snapshot.Fingerprint || current.ModesHash!=snapshot.ModesHash)
                throw new IOException("请先关闭训练入口，并确保 Steam 安装和配置没有变化。");
            if (remove) return;
            Installer.CheckPath(api);
            if (!current.MetaInstalled || !current.SharpInstalled ||
                AssemblyName.GetAssemblyName(api).Version?.ToString()!=catalog.Api)
                throw new IOException("请核对 Metamod 与 CounterStrikeSharp。此包使用 API "+catalog.Api+"。");
        }
        Check();
        var plugin=new Installer(Path.Combine(AppContext.BaseDirectory,"Training","PracticeHud.ServerPlugin"),
            target,Path.Combine(stateRoot,id),catalog.Training,Check);
        string warning=Directory.Exists(Path.Combine(css,"plugins","PracticeHud.Diagnostics"))
            ? "\n发现独立诊断目录，请自行核对。它会保留。" : "";
        if (!Confirm((remove ? "卸载本管理器安装的练习插件？" : "安装练习插件并备份已有同名文件？")+
            "\n"+target+"\n"+plugin.Status()+"。仅供本地练习，保留共享框架和其他 Mod。"+warning)) return;
        string? backup=plugin.Apply(remove);
        Status.Text=(remove ? "练习插件已卸载。" : "练习插件已安装，训练入口保持关闭。")+
            (backup==null ? "" : "\n备份位于 "+backup);
    }
}
