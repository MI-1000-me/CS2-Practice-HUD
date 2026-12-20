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
}
finally { Directory.Delete(root,true); }
