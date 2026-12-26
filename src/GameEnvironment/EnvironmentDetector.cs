using System.Security.Cryptography;

namespace PracticeHud.GameEnvironment;

public enum GameMode { Unknown, Online, Practice, Conflict }
public sealed record GameSnapshot(SteamState Steam, GameMode Mode=GameMode.Unknown,
    bool Running=false, bool MetaInstalled=false, bool SharpInstalled=false, bool HudInstalled=false,
    bool Bots=false, bool BotResource=false, string Fingerprint="", string? Error=null, string ModesHash="")
{
    public string? Blocked => Error ?? Steam.Blocked ?? (Running ? "请先退出 CS2。" : null);
    public bool CanPractice => MetaInstalled && SharpInstalled && HudInstalled;
}

public sealed class EnvironmentDetector
{
    private readonly Func<string?,SteamState> locate;
    private readonly Func<string,bool> running;
    public EnvironmentDetector() : this(GameLocator.Locate,GameLocator.Running) {}
    internal EnvironmentDetector(Func<string?,SteamState> locate, Func<string,bool> running)
        => (this.locate,this.running)=(locate,running);

    internal static bool Expected(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException
        or ArgumentException or NotSupportedException or System.Security.SecurityException
        or System.Text.RegularExpressions.RegexMatchTimeoutException or System.ComponentModel.Win32Exception;
    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal static string GameInfo(string root) => Path.Combine(root,"game","csgo","gameinfo.gi");
    internal static void CheckPath(string file)
    {
        for(string? p=Path.GetFullPath(file); p!=null; p=Path.GetDirectoryName(p))
            if ((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("游戏路径包含符号链接或目录联接。");
    }
    // Only compare the game-mode configs. Never modify or persist their contents.
    private static string HashModes(string cs)
    {
        string directory=Path.Combine(cs,"cfg");
        if (!Directory.Exists(directory)) return "";
        CheckPath(directory);
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var paths=Directory.GetFiles(directory,"gamemode_*.cfg");
        if(paths.Length==0) return "";
        foreach(var path in paths.Order(StringComparer.OrdinalIgnoreCase))
        {
            CheckPath(path);
            digest.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetFileName(path).ToLowerInvariant()+"\0"));
            using var stream=File.OpenRead(path);
            digest.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }

    public GameSnapshot Inspect(string? manual=null)
    {
        var steam=locate(manual);
        if (steam.Root==null) return new(steam,Error:steam.Blocked ?? "未找到 CS2。");
        try
        {
            string root=steam.Root, path=GameInfo(root);
            if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\") ||
                !File.Exists(Path.Combine(root,"game","bin","win64","cs2.exe")))
                return new(steam,Error:"未找到本机 CS2，请选择安装目录。");
            CheckPath(path);
            var bytes=File.ReadAllBytes(path);
            var editor=new GameInfoEditor(bytes);
            var cs=Path.GetDirectoryName(path)!;
            bool Has(string part)=>File.Exists(Path.Combine(cs,part.Replace('/',Path.DirectorySeparatorChar)));
            bool meta=Has("addons/metamod/bin/win64/server.dll") && Has("addons/metamod/bin/win64/metamod.2.cs2.dll");
            bool sharp=Has("addons/metamod/counterstrikesharp.vdf") && Has("addons/counterstrikesharp/api/CounterStrikeSharp.API.dll");
            bool hud=Has("addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin/PracticeHud.ServerPlugin.dll");
            var mode=editor.HasMeta ? GameMode.Practice : editor.HasBot ? GameMode.Conflict : GameMode.Online;
            return new(steam,mode,running("cs2"),meta,sharp,hud,editor.HasBot,Has("overrides/botprofile.vpk"),
                Hash(bytes),running("Panel") ? "请先关闭正在运行的 Panel 面板。" : null,HashModes(cs));
        }
        catch(Exception e) when (Expected(e))
        { return new(steam,Error:e is InvalidDataException ? e.Message : "无法读取游戏文件或进程状态。"); }
    }
}
