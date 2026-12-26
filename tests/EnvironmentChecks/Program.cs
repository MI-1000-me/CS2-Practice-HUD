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
static SteamState Options(string flags,int account=0) => GameLocator.CheckOptions("root","steam",
    "UserLocalConfigStore { Software { Valve { Steam { apps { 730 { LaunchOptions \""+flags+"\" } } } } } }",account);
Check(Options("-insecure").Blocked!=null && Options("-game custom").Blocked!=null,"reject conflicting options");
Check(Options("-novid").Blocked==null,"compatible launch options");
Check(Options("-novid")!=Options("-console") && Options("-novid",1)!=Options("-novid",2),
    "distinct options or Steam account invalidate the in-memory snapshot");
Check(Options("-novid \\\"-InSecure\\\"").Blocked!=null,"quoted mixed-case conflict rejected");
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
string build="123";
var detector=new EnvironmentDetector(_=>new(root,"steam.exe",null,BuildId:build),name=>name=="cs2"?running:panel);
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
    const string cfg="game/csgo/cfg/gamemode_competitive.cfg";
    Put(cfg,"original");
    var clean=modes.Inspect();
    Check(clean.Current.Mode==GameMode.Online && !clean.Current.CanPractice,"clean CS2");
    Reject(()=>modes.Switch(clean,GameMode.Practice),"missing dependencies");
    Put("game/csgo/addons/metamod/bin/win64/server.dll");
    Put("game/csgo/addons/metamod/bin/win64/metamod.2.cs2.dll");
    Put("game/csgo/addons/metamod/counterstrikesharp.vdf");
    Put("game/csgo/addons/counterstrikesharp/api/CounterStrikeSharp.API.dll");
    Put("game/csgo/addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin/PracticeHud.ServerPlugin.dll");
    File.Delete(FileAt(cfg));
    Check(!modes.Inspect().CanConfirm,"empty mode directory cannot be confirmed");
    Put(cfg,"original");
    build="invalid";
    Check(!modes.Inspect().CanConfirm,"unrecognized build cannot be confirmed");
    build="123";
    var legacyState=Path.Combine(data,EnvironmentDetector.Hash(Encoding.UTF8.GetBytes(root.ToUpperInvariant())),"state.json");
    Directory.CreateDirectory(Path.GetDirectoryName(legacyState)!);
    File.WriteAllText(legacyState,System.Text.Json.JsonSerializer.Serialize(new {
        Mode=GameMode.Online, Bots=false, Fingerprint=clean.Current.Fingerprint }));
    var pending=modes.Inspect();
    Check(pending.CanConfirm && pending.Baseline==null,"legacy mode records are readable but not verified");
    Reject(()=>launcher.Prepare(pending),"no baseline cannot silently launch online");
    Put(cfg,"external");
    Reject(()=>modes.ConfirmOnline(pending),"confirmation rechecks game mode files");
    Put(cfg,"original");
    var unconfirmed=modes.Switch(modes.Switch(pending,GameMode.Practice),GameMode.Online);
    Check(!unconfirmed.MatchesOnline && unconfirmed.CanConfirm && unconfirmed.BeforePractice==unconfirmed.Current.Fingerprint,
        "restoring unconfirmed bytes does not grant online approval");
    var first=modes.ConfirmOnline(modes.Inspect());
    Check(first.MatchesOnline && !first.CanConfirm && modes.Inspect()==first,"confirmed baseline persists");
    var ambiguous=new ModeSwitchService(data,new EnvironmentDetector(
        _=>new(root,"steam.exe",null,BuildId:build,MultipleInstalls:true),_=>false));
    Check(!new ModeSwitchService(data,new EnvironmentDetector(
        _=>new(root,"steam.exe",null,BuildId:"456",MultipleInstalls:true),_=>false)).Inspect(root).CanConfirm,
        "ambiguous Steam installs cannot be approved");
    Reject(()=>new GameLauncher(ambiguous).Prepare(ambiguous.Inspect(root)),"manual folder cannot dictate Steam AppID target");
    Reject(()=>new GameLauncher(ambiguous).Prepare(first),"another Steam manifest invalidates previous launch");
    Put(cfg,"original\nextra mode setting");
    var changed=modes.Inspect();
    Check(!changed.MatchesOnline && changed.CanConfirm,"mode file change detected despite clean SearchPaths");
    Reject(()=>launcher.Prepare(changed),"modified mode configuration blocks online launch");
    Reject(()=>launcher.Prepare(first),"stale confirmed view rejected after cfg change");
    Put(cfg,"original");
    Put("game/csgo/cfg/gamemode_custom.cfg","added");
    Reject(()=>launcher.Prepare(modes.Inspect()),"added mode config detected");
    File.Delete(FileAt("game/csgo/cfg/gamemode_custom.cfg"));
    build="124";
    Reject(()=>launcher.Prepare(modes.Inspect()),"new build cannot reuse previous approval");
    build="123";
    var orphan=online.Replace("            Game csgo","\n\n            Game csgo");
    Put(info,orphan);
    var residual=modes.Inspect();
    Check(residual.CanRepairSpacing && !residual.CanConfirm,"detect two leftover blank lines");
    Reject(()=>launcher.Prepare(residual),"residual files require repair");
    Reject(()=>modes.Switch(residual,GameMode.Practice),"repair before a new reversible round trip");
    Check(modes.Switch(residual,GameMode.Online).MatchesOnline && File.ReadAllText(file)==online,"exact online repair");
    var annotatedPractice=online.Replace("            Game csgo",
        "            Game csgo/overrides/botprofile.vpk\n\n            Game csgo/addons/metamod\n\n            Game csgo");
    Put(info,annotatedPractice);
    var repaired=modes.Switch(modes.Inspect(),GameMode.Online);
    Check(repaired.MatchesOnline && File.ReadAllText(file)==online,"external practice layout restores exact original");
    var foreign=orphan.Replace("Compression 3","Compression 7");
    Put(info,foreign);
    var unknown=modes.Inspect();
    Check(!unknown.CanRepairSpacing && !unknown.MatchesOnline,"unrelated changes prevent whitespace correction");
    var back=modes.Switch(modes.Switch(unknown,GameMode.Practice),GameMode.Online);
    Check(!back.MatchesOnline && File.ReadAllText(file)==foreign,"practice round trip cannot bless unrelated edits");
    Put(info,online);
    first=modes.Inspect();
    Check(launcher.Prepare(first).ArgumentList.SequenceEqual(["-applaunch","730"]),"online arguments");
    var practice=modes.Switch(first,GameMode.Practice);
    Check(practice.Current is { Mode:GameMode.Practice, Bots:false } &&
        launcher.Prepare(practice).ArgumentList.SequenceEqual(["-applaunch","730","-insecure"]),"independent practice");
    Reject(()=>modes.ConfirmOnline(practice),"practice cannot become online baseline");
    var stamp=File.GetLastWriteTimeUtc(file);
    Check(modes.Switch(practice,GameMode.Practice)==practice && File.GetLastWriteTimeUtc(file)==stamp,"same mode no rewrite");
    running=true;
    Reject(()=>modes.Switch(practice,GameMode.Online),"CS2 running");
    running=false; panel=true;
    Reject(()=>modes.Switch(practice,GameMode.Online),"other panel running");
    panel=false;
    modes.Switch(practice,GameMode.Online);
    Check(modes.Inspect().MatchesOnline && File.ReadAllText(file)==online,"byte stable default round trip");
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
    var racing=new ModeSwitchService(data,new EnvironmentDetector(_=>new(root,"steam.exe",null,BuildId:build),
        name=>name=="cs2" && ++reads==3));
    Reject(()=>racing.Switch(baseline,GameMode.Online),"post-write verification rejects concurrent start");
    Check(reads==3 && File.ReadAllBytes(file).SequenceEqual(original) &&
        Directory.GetFiles(data,"*.pending",SearchOption.AllDirectories).Length>=1,
        "rollback original bytes and retain failed backup");

    int probes=0;
    var upgrading=new ModeSwitchService(data,new EnvironmentDetector(
        _=>new(root,"steam.exe",null,BuildId:++probes==3 ? "new" : build),_=>false));
    Reject(()=>upgrading.Switch(baseline,GameMode.Online),"build change while switching");
    Check(probes==3 && File.ReadAllBytes(file).SequenceEqual(original),"build change rolls back HUD-only edit");
    int cfgProbes=0;
    var rewriting=new ModeSwitchService(data,new EnvironmentDetector(_=>
    {
        if(++cfgProbes==3) Put(cfg,"changed during switch");
        return new(root,"steam.exe",null,BuildId:build);
    },_=>false));
    Reject(()=>rewriting.Switch(baseline,GameMode.Online),"cfg changed during switch");
    Check(cfgProbes==3 && File.ReadAllBytes(file).SequenceEqual(original) &&
        File.ReadAllText(FileAt(cfg))=="changed during switch","rollback leaves external cfg edits untouched");
    Put(cfg,"original");
    int optionProbes=0;
    var differentUser=new ModeSwitchService(data,new EnvironmentDetector(_=>
        new SteamState(root,"steam.exe",null,BuildId:build) { SessionHash=++optionProbes==3 ? "changed" : null },_=>false));
    Reject(()=>differentUser.Switch(baseline,GameMode.Online),"Steam session changed during switch");
    Check(optionProbes==3 && File.ReadAllBytes(file).SequenceEqual(original),"session change rolls back gameinfo");
    int dependencyProbes=0;
    const string hudPath="game/csgo/addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin/PracticeHud.ServerPlugin.dll";
    var uninstalling=new ModeSwitchService(data,new EnvironmentDetector(_=>
    {
        if(++dependencyProbes==3) File.Delete(FileAt(hudPath));
        return new(root,"steam.exe",null,BuildId:build);
    },_=>false));
    Reject(()=>uninstalling.Switch(baseline,GameMode.Online),"external plugin change detected during switch");
    Check(dependencyProbes==3 && File.ReadAllBytes(file).SequenceEqual(original) && !File.Exists(FileAt(hudPath)),
        "rollback does not undo another tool's plugin removal");
    Put(hudPath);
    int changes=0;
    string edited=online.Replace("Compression 3","Compression 9");
    var external=new ModeSwitchService(data,new EnvironmentDetector(_=>new(root,"steam.exe",null,BuildId:build),name=>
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
        var blank=crlf.Replace("            Game csgo","\r\n            Game csgo");
        var residualEditor=new GameInfoEditor([..encoding.GetPreamble(),..encoding.GetBytes(blank)]);
        Check(residualEditor.RestoreSpacing(EnvironmentDetector.Hash(encoded))?.SequenceEqual(encoded)==true,
            "exact single CRLF repair "+encoding.WebName);
    }
    var annotated=online.Replace("            Game csgo","            \"Game\" \"csgo/addons/metamod\" // local note\n            Game csgo");
    Check(Encoding.UTF8.GetString(Parse(annotated).Render(false,false)).Contains("// local note"),"inline comment retained");
    var update=new EnvironmentDetector(_=>new(root,"steam.exe","Steam 更新中"),_=>false);
    Check(new ModeSwitchService(data,update).Inspect().Denied(GameMode.Practice)!=null,"Steam update blocks switching");

    if (args.Contains("--inspect") && new EnvironmentDetector().Inspect() is { Mode:GameMode.Online, Steam.Root: {} onlineRoot })
    {
        var actualPath=EnvironmentDetector.GameInfo(onlineRoot);
        var beforeBytes=File.ReadAllBytes(actualPath);
        File.WriteAllBytes(file,beforeBytes);
        var reference=modes.ConfirmOnline(modes.Inspect());
        for(int j=0;j<3;j++)
            reference=modes.Switch(modes.Switch(reference,GameMode.Practice),GameMode.Online);
        Check(reference.MatchesOnline && File.ReadAllBytes(file).SequenceEqual(beforeBytes),
            "installed online config copy round trips three times");
        Check(File.ReadAllBytes(actualPath).SequenceEqual(beforeBytes),"live gameinfo untouched");
    }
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
