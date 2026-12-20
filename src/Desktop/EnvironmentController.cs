using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using PracticeHud.GameEnvironment;

namespace PracticeHud.Desktop;

internal sealed class EnvironmentController
{
    private readonly string pathFile, log;
    private string? manual;
    private readonly ModeSwitchService service;
    private readonly bool isolated;
    public ModeView View { get; private set; } = null!;
    public event Action? Changed;
    public event Action<Action>? ExitAndLaunch;
    public ObservableCollection<string> Entries { get; } = new();

    private readonly PracticeHud.Transport.DiagnosticLog? diagnostics;
    public EnvironmentController(string dir,bool isolated, PracticeHud.Transport.DiagnosticLog? diagnostics)
    {
        this.isolated=isolated;
        this.diagnostics=diagnostics;
        var folder=Path.Combine(dir,"environment");
        pathFile=Path.Combine(folder,"install.txt");
        log=Path.Combine(dir,"logs","environment.log");
        service=new(folder,new EnvironmentDetector());
        try
        {
            if(File.Exists(pathFile)) manual=File.ReadAllText(pathFile).Trim();
            if(File.Exists(log))
                foreach(var line in File.ReadLines(log).TakeLast(200).Reverse()) Entries.Add(line);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        { Entries.Insert(0,"无法读取上次的目录或日志。"); }
        Inspect();
    }

    internal static string Name(GameMode mode)=>mode switch
    {
        GameMode.Practice=>"本地练习", GameMode.Online=>"联机配置",
        GameMode.Conflict=>"配置冲突", _=>"未知环境"
    };
    internal void Log(string entry)
    {
        var line=$"{DateTime.Now:MM-dd HH:mm:ss}    {entry}";
        Entries.Insert(0,line);
        if(Entries.Count>200) Entries.RemoveAt(Entries.Count-1);
        if(isolated) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            if(new FileInfo(log) is { Exists:true, Length:>262144 }) File.Move(log,log+".1",true);
            File.AppendAllText(log,line+Environment.NewLine);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        { Entries[0]+="（日志仅保存在内存中）"; }
    }

    internal void Failure(Exception error) =>
        diagnostics?.Info("Environment", $"Operation failed reason={error.GetType().Name}", "ERROR");

    public void Inspect()
    {
        var next=isolated ? new ModeView(new(new(null,null,"模拟环境未安装 CS2。")),false,false,null) :
            service.Inspect(manual);
        if(next==View) return;
        View=next;
        diagnostics?.Info("Environment", $"Detected mode={View.Current.Mode} blocked={View.Current.Blocked != null}",
            View.Current.Blocked != null ? "WARN" : "INFO");
        Log($"{Name(View.Current.Mode)}  {View.Current.Blocked ?? View.Notice ?? "检测完成"}");
        Changed?.Invoke();
    }

    public void Select(string? root)
    {
        if(isolated) return;
        Directory.CreateDirectory(Path.GetDirectoryName(pathFile)!);
        if(root==null) File.Delete(pathFile);
        else File.WriteAllText(pathFile,root);
        manual=root;
        Inspect();
    }

    public void Change(ModeView before,GameMode target)
    {
        if(isolated) return;
        View=service.Switch(before,target);
        diagnostics?.Info("Environment", $"Switched mode={target}");
        Log($"已切换到{Name(target)}。"+(target==GameMode.Online ?
            "已暂停共享插件入口。" : "共享插件可能随 Metamod 加载。")+
            (View.Current.Bots ? "已恢复人机资源入口。" : ""));
        Changed?.Invoke();
    }

    public void Start(ModeView before)
    {
        if(isolated) return;
        var launcher=new GameLauncher(service);
        if(before.Current.Mode==GameMode.Online)
        {
            if(service.Inspect(manual)!=before) throw new InvalidOperationException("环境已变化，请重新检测。");
            diagnostics?.Info("Launcher", "Online launch requested after shutdown");
            Log("准备退出宿主，复核后请求 Steam 启动联机配置。");
            ExitAndLaunch?.Invoke(()=>
            {
                try { launcher.Launch(before); }
                catch (Exception)
                {
                    Log("退出时复核或 Steam 启动失败。");
                    throw;
                }
            });
        }
        else
        {
            launcher.Launch(before);
            diagnostics?.Info("Launcher", "Practice launch requested");
            Log("已请求 Steam 启动本地练习。");
        }
    }
}
