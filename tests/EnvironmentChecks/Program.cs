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
