using System.Diagnostics;

namespace PracticeHud.GameEnvironment;

public sealed class GameLauncher(ModeSwitchService modes)
{
    public static string? Denied(GameSnapshot s)
    {
        if (s.Blocked!=null) return s.Blocked;
        if (s.Mode is not (GameMode.Online or GameMode.Practice)) return "请先确认模式。";
        if (s.Mode==GameMode.Practice && (!s.CanPractice || s.Bots && !s.BotResource))
            return "练习组件未就绪，请先检查插件和资源。";
        return null;
    }

    internal ProcessStartInfo Prepare(ModeView expected)
    {
        var actual=modes.Inspect(expected.Current.Steam.Root);
        if(actual!=expected) throw new InvalidOperationException("环境已改变，请重新确认模式。");
        if(Denied(actual.Current) is string reason) throw new InvalidOperationException(reason);
        var steam=new ProcessStartInfo(actual.Current.Steam.SteamExe!) { UseShellExecute=false };
        steam.ArgumentList.Add("-applaunch");
        steam.ArgumentList.Add("730");
        if(actual.Current.Mode==GameMode.Practice) steam.ArgumentList.Add("-insecure");
        return steam;
    }

    public void Launch(ModeView expected)
    {
        using var process=Process.Start(Prepare(expected)) ?? throw new IOException("无法启动 Steam。");
    }
}
