using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PracticeHud.GameEnvironment;

namespace PracticeHud.Desktop.Views;

internal partial class ModeWindow : Window
{
    private readonly EnvironmentController controller;
    private ModeView displayed=null!;
    internal ModeWindow(EnvironmentController controller)
    {
        InitializeComponent();
        this.controller=controller;
        MaxHeight=SystemParameters.WorkArea.Height*.96;
        UpdateView();
    }

    internal void UpdateView()
    {
        controller.Inspect();
        Draw(controller.View);
    }

    internal void Draw(ModeView view)
    {
        displayed=view;
        var s=view.Current;
        bool unknown=s.Mode==GameMode.Unknown;
        Mode.Text=EnvironmentController.StatusName(view);
        ProcessState.Text=unknown ? "状态待确认" : s.Running ? "CS2 运行中" : "CS2 未运行";
        Location.Text=s.Steam.Root ?? "尚未定位游戏安装目录";
        Meta.Text=unknown ? "—" : !s.MetaInstalled ? "未找到" : s.Mode==GameMode.Practice ? "已启用" : "入口已停用";
        Sharp.Text=unknown ? "—" : s.SharpInstalled ? "文件已就绪" : "未找到";
        Plugin.Text=unknown ? "—" : s.HudInstalled ? "已找到插件文件" : "未安装";
        Practice.IsEnabled=s.Mode!=GameMode.Practice && view.Denied(GameMode.Practice)==null;
        Online.IsEnabled=(s.Mode!=GameMode.Online || view.CanRepairSpacing) && view.Denied(GameMode.Online)==null;
        Practice.Content=s.Mode==GameMode.Practice ? "本地练习 · 当前" : "本地练习";
        Online.Content=view.CanRepairSpacing ? "修复联机配置" :
            s.Mode==GameMode.Online ? EnvironmentController.StatusName(view)+" · 当前" : "联机配置";
        Verification.Visibility=view.CheckMessage==null ? Visibility.Collapsed : Visibility.Visible;
        CheckStatus.Text=view.CheckMessage ?? "";
        CheckStatus.SetResourceReference(TextBlock.ForegroundProperty,view.MatchesOnline ? "Ink" : "Caution");
        ConfirmBaseline.Visibility=view.CanConfirm ? Visibility.Visible : Visibility.Collapsed;
        Launch.Visibility=view.CanConfirm ? Visibility.Collapsed : Visibility.Visible;
        Launch.IsEnabled=GameLauncher.Denied(view)==null;
        Launch.Content=s.Mode==GameMode.Online ? "退出 HUD 并启动 CS2" : "启动 CS2";
        Impact.Text="练习时可能加载其他共享插件，联机配置会暂停这些入口。"+
            (view.RestoreBots ? "练习时保留人机资源。" : "不额外启用人机资源。");
        Notice.Text=string.Join("\n",new[]{view.Notice,GameLauncher.Denied(view) ?? view.Denied(GameMode.Practice),
            s.Steam.ThirdParty ? "Steam 已配置允许第三方软件，启动前请核对常驻选项。" : null}
            .Where(x=>x!=null).Distinct());
    }

    private void Run(Action action)
    {
        try { action(); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException or
            InvalidDataException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            UpdateView();
            var message=e is IOException or InvalidDataException or InvalidOperationException ?
                e.Message : "操作失败，请检查文件权限、启动项或目录。";
            if(message.Contains('\\') || message.Contains('/')) message="文件操作失败，请检查权限、磁盘和占用情况。";
            controller.Failure(e);
            controller.Log("操作未完成。"+message);
            Notice.Text=message;
        }
    }

    private bool Confirm(string message) => MessageBox.Show(this,message,"游戏环境",
        MessageBoxButton.OKCancel,MessageBoxImage.Information,MessageBoxResult.Cancel)==MessageBoxResult.OK;
    private void Remember(object sender,RoutedEventArgs args)=>Run(()=>
    {
        var before=displayed;
        UpdateView();
        if(before!=displayed || !before.CanConfirm) { Notice.Text="环境已变化，请重新核对。"; return; }
        if(!Confirm("已在 Steam 库 → CS2 → 属性 → 已安装文件中完成验证，且之后未再修改配置？\n"+
            "确认后将当前版本的 gameinfo.gi 和游戏模式配置记录为本机对照。不会替你验证文件，也不代表 VAC 认证。")) return;
        controller.ConfirmOnline(before);
        UpdateView();
    });

    private void Switch(object sender,RoutedEventArgs args)=>Run(()=>
    {
        var target=sender==Practice ? GameMode.Practice : GameMode.Online;
        var before=displayed;
        UpdateView();
        if(before!=displayed) { Notice.Text="环境已变化，请核对后重新选择。"; return; }
        string action=before.CanRepairSpacing && target==GameMode.Online ? "修复联机配置" :
            $"切换到{EnvironmentController.Name(target)}";
        string detail=target==GameMode.Online ? "关闭训练入口。仅在能精确恢复联机基准时移除入口残留空行。" :
            "仅变更游戏加载入口，保留插件文件和原面板设置。";
        if(!Confirm($"{action}？\n{Impact.Text}\n{detail}")) return;
        controller.Change(before,target);
        UpdateView();
    });

    private void Start(object sender,RoutedEventArgs args)=>Run(()=>
    {
        var before=displayed;
        UpdateView();
        if(before!=displayed) { Notice.Text="环境已变化，请重新确认。"; return; }
        bool online=before.Current.Mode==GameMode.Online;
        if(online && !Confirm("将归档练习并退出 HUD，再请求 Steam 启动 CS2。\n"+
            (before.Current.Steam.ThirdParty ? "Steam 启动项包含 -allow_third_party_software，请确认仍需保留。\n" : "")+
            "已核对本地配置基准，不能保证反作弊兼容性。")) return;
        controller.Start(before);
        if(!online) Close();
    });

    private void Browse(object sender,RoutedEventArgs args)=>Run(()=>
    {
        var dialog=new Microsoft.Win32.OpenFolderDialog { Title="选择 CS2 安装根目录或 game\\csgo" };
        if(dialog.ShowDialog(this)==true) { controller.Select(dialog.FolderName); UpdateView(); }
    });
    private void AutoLocate(object sender,RoutedEventArgs args)=>Run(()=>{ controller.Select(null); UpdateView(); });
    private void Reload(object sender,RoutedEventArgs args)=>UpdateView();
    private void Dismiss(object sender,RoutedEventArgs args)=>Close();
}
