using PracticeHud.Diagnostics;
using PracticeHud.ServerPlugin;
using System.Globalization;

int count=0;
void Check(bool value,string label)
{
    if(!value) throw new Exception(label);
    Console.WriteLine($"PASS {label}");
    count++;
}

CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("de-DE");
Check(PracticeAddress.CanActivate("cs2",["-insecure"]),"local launch");
Check(!PracticeAddress.CanActivate("cs2",[]) &&
      !PracticeAddress.CanActivate("cs2",["-insecure","-secure"]) &&
      !PracticeAddress.CanActivate("cs2",["-insecure","-dedicated"]),"unsafe launches rejected");
Check(PracticeAddress.IsLoopback("loopback:1",out _) &&
      !PracticeAddress.IsLoopback("192.168.1.10:27015",out _) &&
      !PracticeAddress.IsLoopback(null,out _),"local addresses only");
const string raw="""
CMsgTEFireBullets [452], 452, origin {
  x: -100.2
}
player: 6390016
mode: 1
inaccuracy: 0.00490000239
spread: 0.0015
seed: 99887766
tick: 98
player_scoped: false
extra {
  attack_tick_count: 97
  attack_tick_frac: 0.375
  inaccuracy_move: 0
  inaccuracy_air: 1.23e-05
}
""";
// Fixed vectors for both v0.1.1 failure modes. The saved summaries contain no original handles.
const uint wirePawn=6390016; // index 256, serial 390
const uint pawn=12779776;
Check(FireMessage.Parse(raw,pawn,99,1000)?.Pawn==pawn,"even serial: formerly index-only");
Check(FireMessage.Parse(raw.Replace("6390016","6406400"),12812544,99,1000)?.Pawn==12812544,"odd serial: formerly other");
Check(FireMessage.Parse(raw,pawn+(1024u<<15),99,1000)?.Pawn==pawn+(1024u<<15),"high serial bits omitted on wire, retained for correlation");
Check(FireMessage.Parse(raw,pawn+16384,99,1000)==null,"server-only index never aliases a player");
Check(FireMessage.Parse(raw,wirePawn,99,1000)==null,"raw coincidence cannot bypass network serial");
Check(FireMessage.Parse(raw.Replace("6390016","23167232"),pawn,99,1000)==null,"overwide wire handle rejected");
var msg=FireMessage.Parse(raw,pawn,99,1000)!;
Check(msg is {Move:0,Extra:true,AttackTick:97,Fraction:0.375f,MessageTick:98,Scoped:false,Spread:0.0015f},"explicit zero, nested and tick fields");
Check(msg.Air==1.23e-5f,"exponential notation");
Check(FireMessage.Parse(raw,7,99,1000)==null,"other player ignored");
Check(FireMessage.Parse(raw.Split("extra")[0],pawn,99,1000) is {Extra:false,Move:null,Air:null},"missing extra not zero");
Check(FireMessage.Parse(raw.Replace("inaccuracy_move: 0",""),pawn,99,1000) is {Extra:true,Move:null},"missing move not zero");
Check(FireMessage.Parse(raw.Replace("inaccuracy_move: 0","inaccuracy_move: nan"),pawn,99,1000)?.Move==null,"invalid float rejected");
Check(FireMessage.Parse("no player",pawn,99,1000)==null,"missing identity");
const uint controller=32769;
var withoutId=raw.Replace("player: 6390016","");
Sample? Identify(string text,uint? typed,out FireMessage.Identity kind) =>
    FireMessage.Parse(text,pawn,99,1000,controller,typed,out kind);
Check(Identify(withoutId,wirePawn,out var kind) is {Pawn:pawn} && kind==FireMessage.Identity.Pawn,"typed pawn when debug omits player");
Check(Identify(withoutId,16385,out kind) is {Pawn:pawn} && kind==FireMessage.Identity.Controller,"local controller normalized to active pawn");
Check(Identify(raw,controller,out kind)==null && kind==FireMessage.Identity.Conflict,"conflicting identities rejected");
Check(Identify(withoutId,wirePawn+16384,out kind)==null && kind==FireMessage.Identity.PawnIndexOnly,"same index with different serial rejected");
Check(Identify(withoutId,1,out kind)==null && kind==FireMessage.Identity.ControllerIndexOnly,"slot-like value cannot identify controller");
Check(Identify(withoutId,0xffffff,out kind)==null && kind==FireMessage.Identity.Invalid,"invalid network handle");
Check(Identify(withoutId,null,out kind)==null && kind==FireMessage.Identity.Missing,"missing identity distinguished");
Check(Identify(raw+"\nplayer: 7",pawn,out kind)==null && kind==FireMessage.Identity.Conflict,"duplicate identity rejected");
var audit=new Recording();
audit.ObserveIdentity(FireMessage.Identity.Controller);
audit.ObserveIdentity(FireMessage.Identity.Other);
Check(audit.Summary.Contains("unidentified=1") && audit.Summary.Contains("id_Other=1"),"identity counts without raw identifiers");
var shot=new Sample(Source.Fire,100,pawn,1010,"weapon_m4a1",0,225,3,4,50,true,1,true,false);
Check(shot.Speed==5,"horizontal speed excludes Z");
var damage=new Sample(Source.Damage,100,pawn,1011,Move:0,Total:0.0049f);
(string Summary,string Csv) Run(params Sample[] events)
{
    var rec=new Recording();
    foreach(var e in events)rec.Add(e);
    var text=new StringWriter();
    var result=rec.Write(text);
    return (result,text.ToString());
}
var single=Run(msg,shot,damage);
Check(single.Summary.Contains("unique_move=1/1 unique_damage=1/1"),"message before shot, callback tick independent from attack tick");
Check(single.Csv.Contains("0.0015") && !single.Csv.Contains("99887766") && !single.Csv.Contains("-100.2"),"invariant CSV without seed or origin");
var lines=single.Csv.Split(Environment.NewLine,StringSplitOptions.RemoveEmptyEntries);
Check(lines.Length==4 && lines.All(l=>l.Split(',').Length==31),"CSV schema");
Check(lines[1].Split(',')[23]=="0" && lines[2].Split(',')[23]=="","explicit zero and missing in CSV");
Check(Run(shot).Summary.Contains("unique_msg=0/1"),"shot without hit");
Check(Run(shot,msg with {Move=null}).Summary.Contains("unique_msg=1/1 unique_move=0/1"),"absent movement not counted");
Check(Run(shot,damage,damage).Summary.Contains("unique_damage=0/1"),"multiple victims not counted twice");
Check(Run(shot,msg,msg).Csv.Contains("Message,1,multiple"),"duplicate messages flagged");
Check(Run(shot,msg,shot).Csv.Contains("Message,,ambiguous"),"ambiguous not forced");
Check(Run(shot,msg with {Tick=96}).Csv.Contains("Message,,unmatched"),"unmatched tick");
Check(Run(shot,msg with {Ms=2000}).Csv.Contains("Message,,unmatched"),"long stall");
Check(Run(shot,msg with {Pawn=8}).Csv.Contains("Message,,unmatched"),"different life handle");
var full=new Recording();
for(int i=0;i<Recording.Capacity;i++)full.Add(shot);
Check(!full.Add(msg) && full.Events.Count==Recording.Capacity,"bounded capture");
var folder=Path.Combine(AppContext.BaseDirectory,"isolated",Guid.NewGuid().ToString("N"));
var recorder=new Recording();
recorder.Add(shot);
recorder.Add(msg);
recorder.Save(folder,"map-end");
recorder.Save(folder,"manual");
Check(Directory.GetFiles(folder,"*.csv").Length==2 && Directory.GetFiles(folder,"*.txt").Length==2,"distinct saved sessions");
Check(Directory.GetFiles(folder,"*.txt").Any(f=>File.ReadAllText(f).Contains("map-end")),"teardown result");
var path=Path.Combine(folder,"lifecycle");
var session=new CaptureSession(path);
session.MapEnd();
session.Start();
Check(!session.Busy && !Directory.Exists(path),"inactive teardown and late start ignored");
session.MapStart();
session.Start();
session.Current!.Add(shot);
session.Start();
Check(session.Current.Fires==1,"duplicate start keeps current recording");
session.MapEnd();
session.MapEnd();
session.Unload();
Check(session.Ending && session.Current==null && session.Status.StartsWith("map-end") &&
      Directory.GetFiles(path,"*.csv").Length==1,"map end and unload flush exactly once");
session.MapStart();
Check(!session.Busy && session.Current==null,"new map requires manual start");
session.Start();
session.Current!.Add(msg);
session.Unload();
Check(session.Status.StartsWith("unload") && Directory.GetFiles(path,"*.csv").Length==2,"unload with unmatched packet");
var invalid=new CaptureSession(Directory.GetFiles(path,"*.csv")[0]);
invalid.Start();
invalid.Unload();
Check(invalid.Status.StartsWith("保存失败"),"write failure reported without native calls");
Console.WriteLine($"Passed {count} checks");
