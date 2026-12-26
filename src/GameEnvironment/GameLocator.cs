using Microsoft.Win32;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PracticeHud.GameEnvironment;

public sealed record SteamState(string? Root, string? SteamExe, string? Blocked, bool ThirdParty=false,
    string? BuildId=null, bool MultipleInstalls=false)
{
    // Compared only in memory. Don't log the account or launch arguments.
    internal string? SessionHash { get; init; }
}

public static class GameLocator
{
    public static SteamState Locate(string? manual=null)
    {
        if (!OperatingSystem.IsWindows()) return new(null,null,"需要 Windows。");
        string? root=manual;
        string? exe=null;
        try
        {
            using var steam=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var home=steam?.GetValue("SteamPath") as string;
            if (string.IsNullOrWhiteSpace(home)) return new(root,null,"未找到 Steam。");
            exe=Path.GetFullPath(Path.Combine(home,"steam.exe"));
            if (!File.Exists(exe)) return new(root,null,"未找到 Steam 启动程序。");
            var folders=KeyValues.Parse(File.ReadAllText(Path.Combine(home,"steamapps","libraryfolders.vdf")))
                .Require("libraryfolders");
            var paths=folders.Block.Where(x=>x.Children!=null).Select(x=>x.Find("path")?.Value)
                .OfType<string>().Append(home).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase);
            var games=new List<(string Root,bool Ready,string? Build)>();
            foreach(var path in paths)
            {
                var apps=Path.Combine(path,"steamapps");
                var manifest=Path.Combine(apps,"appmanifest_730.acf");
                if (!File.Exists(manifest)) continue;
                var app=KeyValues.Parse(File.ReadAllText(manifest)).Require("AppState");
                var dir=app.Require("installdir").Value;
                if (app.Require("appid").Value!="730" || dir.Length==0 || Path.GetFileName(dir)!=dir || dir is "." or "..")
                    continue;
                games.Add((Path.GetFullPath(Path.Combine(apps,"common",dir)),
                    app.Require("StateFlags").Value=="4" && !Directory.Exists(Path.Combine(apps,"downloading","730")), app.Find("buildid")?.Value));
            }
            // -applaunch selects the game by AppID, not by our manually chosen folder.
            bool multiple=games.Count>1;
            if (manual!=null)
            {
                root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(manual));
                if (root.EndsWith(@"\game\csgo",StringComparison.OrdinalIgnoreCase))
                    root=Path.GetFullPath(Path.Combine(root,"..",".."));
                games.RemoveAll(g=>!string.Equals(g.Root,root,StringComparison.OrdinalIgnoreCase));
            }
            if (games.Count!=1) return new(root,exe,"未唯一匹配 Steam 的 CS2 安装，请选择游戏根目录。");
            root=games[0].Root;
            if (!games[0].Ready) return new(root,exe,"Steam 正在更新或游戏安装未就绪。");
            using var user=steam!.OpenSubKey("ActiveProcess");
            if (user?.GetValue("ActiveUser") is not int id || id==0) return new(root,exe,"请先登录 Steam。");
            string file=Path.Combine(home,"userdata",unchecked((uint)id).ToString(),"config","localconfig.vdf");
            return CheckOptions(root,exe,File.ReadAllText(file),id) with
            {
                BuildId=games[0].Build, MultipleInstalls=multiple
            };
        }
        catch(Exception ex) when (EnvironmentDetector.Expected(ex))
        { return new(root,exe,"无法核实 Steam 安装或启动选项。"); }
    }

    internal static SteamState CheckOptions(string root,string exe,string text,int account=0)
    {
        var app=KeyValues.Parse(text).Require("UserLocalConfigStore").Require("Software")
            .Require("Valve").Require("Steam").Require("apps").Find("730");
        var options=app?.Find("LaunchOptions");
        var args=options?.Value.Replace("\"","") ?? "";
        if (options?.Children!=null || args.Contains('%') ||
            Regex.IsMatch(args,@"(?i)(^|\s)[+-](insecure|secure|game|addon|dedicated|tools|exec|connect|plugin_load|dev|vconsole)(?=$|\s|=)"))
            return new(root,exe,"Steam 常驻启动项有冲突，请检查 CS2 启动选项。");
        return new(root,exe,null,args.Contains("-allow_third_party_software",StringComparison.OrdinalIgnoreCase))
        {
            SessionHash=EnvironmentDetector.Hash(System.Text.Encoding.UTF8.GetBytes($"{account}\0{options?.Value}"))
        };
    }

    internal static bool Running(string name)
    {
        var processes=Process.GetProcessesByName(name);
        foreach(var process in processes) process.Dispose();
        return processes.Length>0;
    }
}
