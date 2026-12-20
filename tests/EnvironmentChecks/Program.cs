using PracticeHud.GameEnvironment;
using System.Text;

static void Check(bool ok,string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
if (args.Contains("--inspect"))
{
    var actual=new EnvironmentDetector().Inspect();
    Console.WriteLine($"Read only: {actual.Mode}, meta={actual.MetaInstalled}, sharp={actual.SharpInstalled}, hud={actual.HudInstalled}, bots={actual.Bots}, running={actual.Running}, blocked={actual.Blocked}, thirdParty={actual.Steam.ThirdParty}");
}

const string online="""
"GameInfo"
{
    FileSystem
    {
        SearchPaths
        {
            // Game csgo/addons/metamod
            Game csgo
            Game core
            Mod csgo
        }
    }
    ShaderCompiler { Compression 3 }
}
""";
static GameInfoEditor Parse(string text)=>new(Encoding.UTF8.GetBytes(text));
Check(!Parse(online).HasMeta,"comment ignored");
Check(Parse(online.Replace("            Game csgo","            Game csgo/addons/metamod\n            Game csgo")).HasMeta,"metamod entry recognized");
foreach(var bad in new[]{"Game csgo/addons/other","Game csgo/addons/metamod\nGame csgo/addons/metamod","Game csgo"})
{
    try { Parse(online.Replace("Game core",bad+"\nGame core")); throw new Exception("unsafe entry"); }
    catch(InvalidDataException) { Check(true,"reject unsupported search layout"); }
}
static SteamState Options(string flags) => GameLocator.CheckOptions("root","steam",
    "UserLocalConfigStore { Software { Valve { Steam { apps { 730 { LaunchOptions \""+flags+"\" } } } } } }");
Check(Options("-insecure").Blocked!=null && Options("-game custom").Blocked!=null,"reject conflicting options");
Check(Options("-novid").Blocked==null,"compatible launch options");
Check(new EnvironmentDetector(_=>new(null,null,"missing"),_=>false).Inspect().Mode==GameMode.Unknown,"missing game supported");

// Never call Launch or Switch on the user's Steam installation.
var root=Path.Combine(Path.GetTempPath(),"hud-env-"+Guid.NewGuid().ToString("N"));
var data=Path.Combine(root,"hud-data");
string FileAt(string relative)=>Path.Combine(root,relative);
void Put(string relative,string content="")
{
    var path=FileAt(relative);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path,content);
}
const string info="game/csgo/gameinfo.gi";
var file=FileAt(info);
bool running=false,panel=false;
var detector=new EnvironmentDetector(_=>new(root,"steam.exe",null),name=>name=="cs2"?running:panel);
var modes=new ModeSwitchService(data,detector);
var launcher=new GameLauncher(modes);
void Reject(Action action,string name)
{
    try { action(); }
    catch(Exception ex) when(ex is InvalidOperationException or InvalidDataException or IOException)
    { Check(true,name); return; }
    throw new Exception(name);
}
try
{
    Put("game/bin/win64/cs2.exe");
    Put(info,online);
    var clean=modes.Inspect();
    Check(clean.Current.Mode==GameMode.Online && !clean.Current.CanPractice,"clean CS2");
    Reject(()=>modes.Switch(clean,GameMode.Practice),"missing dependencies");
    Put("game/csgo/addons/metamod/bin/win64/server.dll");
    Put("game/csgo/addons/metamod/bin/win64/metamod.2.cs2.dll");
    Put("game/csgo/addons/metamod/counterstrikesharp.vdf");
    Put("game/csgo/addons/counterstrikesharp/api/CounterStrikeSharp.API.dll");
    Put("game/csgo/addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin/PracticeHud.ServerPlugin.dll");
    var first=modes.Inspect();
    Check(launcher.Prepare(first).ArgumentList.SequenceEqual(["-applaunch","730"]),"online arguments");
    var practice=modes.Switch(first,GameMode.Practice);
    Check(practice.Current is { Mode:GameMode.Practice, Bots:false } &&
        launcher.Prepare(practice).ArgumentList.SequenceEqual(["-applaunch","730","-insecure"]),"independent practice");
    var stamp=File.GetLastWriteTimeUtc(file);
    Check(modes.Switch(practice,GameMode.Practice)==practice && File.GetLastWriteTimeUtc(file)==stamp,"same mode no rewrite");
    running=true;
    Reject(()=>modes.Switch(practice,GameMode.Online),"CS2 running");
    running=false; panel=true;
    Reject(()=>modes.Switch(practice,GameMode.Online),"other panel running");
    panel=false;
    modes.Switch(practice,GameMode.Online);
    Check(File.ReadAllText(file)==online,"byte stable default round trip");
    Put("game/csgo/overrides/botprofile.vpk");
    const string other="game/csgo/addons/counterstrikesharp/plugins/Other/other.dll";
    Put(other,"untouched");
    var otherHash=EnvironmentDetector.Hash(File.ReadAllBytes(FileAt(other)));
    File.WriteAllBytes(file,Parse(online).Render(true,true));
    var bots=modes.Inspect();
    Check(bots.ExternalChange && bots.RestoreBots,"external switch with bot profile");
    var paused=modes.Switch(bots,GameMode.Online);
    Check(paused.Current.Mode==GameMode.Online && !paused.Current.Bots,"deactivate shared entries");
    Put(info,online.Replace("Compression 3","Compression 4"));
    Reject(()=>modes.Switch(paused,GameMode.Practice),"stale snapshot");
    var restored=modes.Switch(modes.Inspect(),GameMode.Practice);
    Check(restored.Current.Bots && File.ReadAllText(file).Contains("Compression 4"),"restore combination after Steam update");
    Check(EnvironmentDetector.Hash(File.ReadAllBytes(FileAt(other)))==otherHash,"unrelated mod hash preserved");
    for(int i=0;i<12;i++) modes.Switch(modes.Inspect(),i%2==0 ? GameMode.Online:GameMode.Practice);
    Check(Directory.GetFiles(data,"*.bak",SearchOption.AllDirectories).Length==10,"ten successful backups");
    Check(!Directory.GetFiles(data,"*.pending",SearchOption.AllDirectories).Any(),"no uncommitted backups");

    var original=File.ReadAllBytes(file);
    var baseline=modes.Inspect();
    using(var locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        Reject(()=>modes.Switch(baseline,GameMode.Online),"locked original is never truncated");
    Check(File.ReadAllBytes(file).SequenceEqual(original),"locked file unchanged");

    // Simulate CS2 starting just after Replace. Verification must detect and roll back.
    int reads=0;
    var racing=new ModeSwitchService(data,new EnvironmentDetector(_=>new(root,"steam.exe",null),
        name=>name=="cs2" && ++reads==3));
    Reject(()=>racing.Switch(baseline,GameMode.Online),"post-write verification rejects concurrent start");
    Check(reads==3 && File.ReadAllBytes(file).SequenceEqual(original) &&
        Directory.GetFiles(data,"*.pending",SearchOption.AllDirectories).Length>=1,
        "rollback original bytes and retain failed backup");

    int changes=0;
    string edited=online.Replace("Compression 3","Compression 9");
    var external=new ModeSwitchService(data,new EnvironmentDetector(_=>new(root,"steam.exe",null),name=>
    {
        if(name!="cs2" || ++changes!=3) return false;
        Put(info,edited);
        return true;
    }));
    Reject(()=>external.Switch(baseline,GameMode.Online),"competing external change");
    Check(File.ReadAllText(file)==edited,"rollback never overwrites external update");
    Reject(()=>launcher.Prepare(baseline),"launch rechecks actual environment");
    Put(info,online.Replace("Game core","Game csgo/addons/unknown\nGame core"));
    Check(modes.Inspect().Current.Mode==GameMode.Unknown,"unknown third-party search path blocks automation");
    Put(info,online.Replace("            Game csgo","            Game csgo/overrides/botprofile.vpk\n            Game csgo"));
    var conflict=modes.Inspect();
    Check(conflict.Current.Mode==GameMode.Conflict && GameLauncher.Denied(conflict.Current)!=null,"partial mode cannot launch");
    Check(modes.Switch(conflict,GameMode.Online).Current.Mode==GameMode.Online,"explicit known-entry repair");

    File.Delete(FileAt("game/csgo/overrides/botprofile.vpk"));
    var standalone=modes.Inspect();
    Check(!standalone.RestoreBots && standalone.Notice!=null &&
        modes.Switch(standalone,GameMode.Practice).Current is {Mode:GameMode.Practice,Bots:false},
        "shared runtime still works after bot resources removed");
    Put("game/csgo/overrides/botprofile.vpk");
    foreach(var encoding in new Encoding[]{ new UTF8Encoding(false),new UTF8Encoding(true),Encoding.Unicode,Encoding.BigEndianUnicode })
    {
        string crlf=online.ReplaceLineEndings("\r\n").Replace("Game core","Game core // 不应改动");
        byte[] encoded=[..encoding.GetPreamble(),..encoding.GetBytes(crlf)];
        var off=new GameInfoEditor(encoded);
        var on=new GameInfoEditor(off.Render(true,true));
        Check(on.Render(false,false).SequenceEqual(encoded),"encoding, comment and CRLF preserved "+encoding.WebName);
    }
    var annotated=online.Replace("            Game csgo","            \"Game\" \"csgo/addons/metamod\" // local note\n            Game csgo");
    Check(Encoding.UTF8.GetString(Parse(annotated).Render(false,false)).Contains("// local note"),"inline comment retained");
    var update=new EnvironmentDetector(_=>new(root,"steam.exe","Steam 更新中"),_=>false);
    Check(new ModeSwitchService(data,update).Inspect().Denied(GameMode.Practice)!=null,"Steam update blocks switching");

    if (args.Contains("--inspect") && new EnvironmentDetector().Inspect() is { Mode:GameMode.Practice, Steam.Root: {} realRoot })
    {
        // Only copy the current search-path file. All writes use the synthetic root and fake Steam locator.
        var live=EnvironmentDetector.GameInfo(realRoot);
        var liveOriginal=File.ReadAllBytes(live);
        File.WriteAllBytes(file,liveOriginal);
        var before=modes.Inspect();
        var off=modes.Switch(before,GameMode.Online);
        var after=modes.Switch(off,GameMode.Practice);
        Check(off.Current.Mode==GameMode.Online && after.Current.Bots==before.Current.Bots &&
            new GameInfoEditor(File.ReadAllBytes(file)).Render(false,false).SequenceEqual(new GameInfoEditor(liveOriginal).Render(false,false)),
            "installed config copy round trip preserves other entries");
        Check(File.ReadAllBytes(live).SequenceEqual(liveOriginal),"live gameinfo untouched");
    }
}
finally { Directory.Delete(root,true); }
