using PracticeHud.Shared;
using PracticeHud.ServerPlugin;
using PracticeHud.DesktopHost;

var classifier = new ShotClassifier();
GameMessage Sample(long tick, double speed, bool grounded = true, string kind = "speed_sample")
    => new(1, kind, "test", tick, tick, tick / 64.0, speed, grounded, "ak47", "local", true);
void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
foreach (var a in new[] { "loopback", "Loopback:0", "loopback:27015", "127.0.0.1:1234", "[::1]:1234", "::1" })
    Check(PracticeAddress.IsLoopback(a, out _), "local " + a);
foreach (var a in new string?[] { null, "", "loopback:", "loopback:123x", "loopback:65536", "0.0.0.0:0", "::", "192.168.1.2", "203.0.113.1:27015" })
    Check(!PracticeAddress.IsLoopback(a, out _), "reject " + a);

classifier.AddSample(Sample(100, 150));
classifier.AddSample(Sample(101, 10));
classifier.AddSample(Sample(102, 8));
classifier.AddSample(Sample(103, 8));
var good = classifier.Assess(Sample(102, 8, kind: "shot"), 30);
Check(good.Verdict == ShotVerdict.Good && classifier.Good == 1, "good shot");

classifier.AddSample(Sample(120, 120));
classifier.AddSample(Sample(121, 100));
var bad = classifier.Assess(Sample(120, 120, kind: "shot"), 30);
Check(bad.Verdict == ShotVerdict.Bad && classifier.Bad == 1, "moving shot");
Check(classifier.Rate == 50, "rate denominator");

var spray = classifier.Assess(Sample(122, 105, kind: "shot"), 30);
Check(spray.Verdict == ShotVerdict.Excluded && classifier.Bad == 1, "continuous fire excluded");
for (int i=128;i<174;i+=6) {
    classifier.AddSample(Sample(i,100));
    Check(classifier.Assess(Sample(i,100,kind:"shot"),30).Verdict==ShotVerdict.Excluded,"long spray excluded");
}
classifier.ClearMotion();
Check(classifier.Bad==1 && classifier.Good==1,"disconnect retains session totals");
Check(classifier.Assess(Sample(220,0,kind:"shot"),30).Verdict==ShotVerdict.Excluded,"old motion cleared");
var frame=new WidgetFrame(Environment.TickCount64,true,1<<4,"#018231","88.1 u/s","50%","#111111","#eeeeee",.8,1,true,true,true);
Check(frame.Fresh && frame.Fill(4)=="#018231" && frame.Fill(0)=="#111111","feedback overrides physical press");
Check(!(frame with { Time=Environment.TickCount64-450 }).Fresh && !WidgetFrame.Hidden.Fresh,"widget expires on loss");

classifier.Reset();
classifier.AddSample(Sample(200, 100));
classifier.AddSample(Sample(201, 28));
classifier.AddSample(Sample(202, 32));
var uncertain = classifier.Assess(Sample(201, 30, kind: "shot"), 30);
Check(uncertain.Verdict == ShotVerdict.Uncertain, "threshold ambiguity");
Check(classifier.Good + classifier.Bad == 0, "uncertain excluded from denominator");
classifier.Reset();
classifier.AddSample(Sample(300, 100, false));
classifier.AddSample(Sample(301, 10));
classifier.AddSample(Sample(302, 8));
Check(classifier.Assess(Sample(301, 10, kind: "shot"), 30).Verdict == ShotVerdict.Excluded,
    "landing transition excluded");
classifier.Reset();
classifier.AddSample(Sample(400, 80));
classifier.AddSample(Sample(401, 8));
classifier.AddSample(Sample(402, 8));
Check(classifier.Assess(Sample(401, 8, kind: "shot"), null).Verdict == ShotVerdict.Excluded,
    "uncalibrated weapon cannot turn green");
var layout = JumpBindings.Parse(["\"bindings\"","{","\"s\" \"<unbound>\"","\"SPACE\" \"+back\"",
    "\"MWHEELDOWN\" \"+jump\"","\"MWHEELUP\" \"invprev\"","}"]);
Check(layout == (KeyLayout.SpaceBack | KeyLayout.WheelDown),"vcfg");
Check(JumpBindings.Mask(layout,k=>k==0x20,false)==4,"space back only");
Check(JumpBindings.Mask(layout,k=>k==0x53,false)==0,"unbound S");
Check(JumpBindings.Mask(layout,k=>false,true)==64,"wheel jump only");
var pulse=new WheelPulse();
pulse.Push(layout,120,100); Check(!pulse.Active(101),"wheel up ignored");
pulse.Push(layout,-120,100); Check(pulse.Active(239) && !pulse.Active(240),"wheel timeout");
pulse.Push(layout,-120,300);pulse.Push(layout,-120,400); Check(pulse.Active(532),"repeat wheel");
pulse.Clear(); Check(!pulse.Active(533),"stop wheel on focus loss");
Check(JumpBindings.Mask(KeyLayout.Standard,k=>k==0x20,false)==64,"standard");
var autoShot=Sample(505,5,kind:"shot") with { MaxSpeed=215 };
var limit=ShotClassifier.Limit(autoShot,0,true);
Check(limit==73.1 && ShotClassifier.Limit(autoShot,20,true)==20 &&
    ShotClassifier.Limit(autoShot,0,false)==null && ShotClassifier.Limit(autoShot with {MaxSpeed=100},0,true)==34,"mode limits");
classifier.Reset();
Check(classifier.RateText=="—","empty rate");
classifier.AddSample(Sample(500,150));classifier.AddSample(Sample(504,10));classifier.AddSample(Sample(506,5));
Check(classifier.Assess(autoShot,limit).Verdict==ShotVerdict.Good,"green");
classifier.AddSample(Sample(530,0));
Check(classifier.Assess(autoShot with { Tick=530 },limit).Verdict==ShotVerdict.Excluded,"no recycled movement");
classifier.AddSample(Sample(550,73.1));
Check(classifier.Assess(autoShot with { Tick=550,Speed=73.1 },limit).Verdict==ShotVerdict.Bad,"red at boundary");
classifier.AddSample(Sample(570,78)); classifier.AddSample(Sample(571,70));
Check(classifier.Assess(autoShot with {Tick=571,Speed=70},limit).Verdict==ShotVerdict.Uncertain && classifier.Rate==50,"yellow ignored");
if(args.Length==1) {
    var actual=JumpBindings.Parse(File.ReadLines(args[0]));
    var live=frame with {Layout=actual};
    Console.WriteLine($"CS2 bindings: {live.Label(2)} / {live.Label(6)}");
    Check(actual==layout,"expected current account layout");
}
Console.WriteLine("Core checks passed.");
