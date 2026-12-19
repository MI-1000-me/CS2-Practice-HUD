using PracticeHud.Core;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

static MotionSample Sample(int tick, int ms) =>
    new(tick, TimeSpan.FromMilliseconds(ms), new(3, 4, -1), true);

var ten = TimeSpan.FromSeconds(10);
var history = new MotionHistory(3);
Check(history.Latest is null && history.ReadRecent(ten).Length == 0, "empty");
for (int i = 0; i < 12; i++) history.TryAppend(Sample(i, i * 100));
var snapshot = history.ReadRecent(ten);
Check(snapshot.Select(s => s.Tick).SequenceEqual(new long[] { 9, 10, 11 }), "wraparound");
Check(history.ReadRecent(TimeSpan.FromMilliseconds(200)).Length == 2, "exclusive start");
Check(!history.TryAppend(Sample(11, 1200)) && !history.TryAppend(Sample(12, 500)), "duplicate tick and time regression");
Check(!history.TryAppend(Sample(12, 1200) with { Velocity = new(float.NaN, 1, 2) }), "invalid vector");
history.TryAppend(Sample(12, 11100));
Check(history.Count == 1 && snapshot[0].Tick == 9, "expire after gap and isolate copy");
history.Clear();
Check(history.Latest is null && history.TryAppend(Sample(0, 0)), "clear and restart");
var full = new MotionHistory(640);
for (int i = 0; i <= 640; i++) full.TryAppend(Sample(i, 0) with { Time = TimeSpan.FromTicks(i * 156250L) });
Check(full.Count == 640 && full.ReadRecent(ten)[0].Tick == 1, "10 seconds at simulated 64 Hz");

var session = new PracticeSession(8);
session.Spawn();
session.StartPractice();
Check(!session.Accept(Sample(1, 0)) && session.Practice == PracticeState.Idle, "unconfirmed");
session.ConfirmLocalMap("training");
session.Spawn();
session.StartPractice();
session.Accept(Sample(1, 0));
var death = session.EndLife(LifeEnd.Death);
Check(death?.Samples.Length == 1 && session.Latest is null && !session.Alive, "keep final samples");
Check(session.Map == "training" && session.Practice == PracticeState.Running, "death preserves practice");
Check(session.EndLife(LifeEnd.Death) is null, "duplicate death");
session.Spawn();
Check(session.Accept(Sample(2, 50)) && session.ReadRecent(ten).Length == 1, "respawn isolation");
session.EndLife(LifeEnd.Disconnect);
Check(session.Map is null && session.Practice == PracticeState.Interrupted &&
    !session.Accept(Sample(3, 100)), "disconnect stops intake");
session.ConfirmLocalMap("training");
session.Spawn();
Check(session.Practice == PracticeState.Interrupted, "reconnect leaves practice decision to caller");
session.StartPractice();
session.EndLife(LifeEnd.MapEnd);
Check(session.Map is null && !session.Alive && session.Practice == PracticeState.Idle, "normal map end");

static MotionSample At(int tick, float speed, bool ground = true) =>
    new(tick, TimeSpan.FromMilliseconds(tick * 16), new(speed, 0, 99), ground);
static PracticeSession Start()
{
    var s = new PracticeSession(1280);
    s.ConfirmLocalMap("test");
    s.StartPractice();
    s.Spawn();
    return s;
}
static void Shoot(PracticeSession s, int tick, float speed, double? limit = 30, bool ground = true)
    => s.Fire(new Shot(At(tick,speed,ground),"test",limit));

Check(Sample(0,0).Speed == 5 && At(1,0).Speed == 0, "horizontal only");
var rules = new ScoringRules(true,new Dictionary<string,double> { ["test"] = 40 });
Check(rules.Limit("weapon_test",200) == 40 && rules.Limit("other",200) == 68 &&
    new ScoringRules(false).Limit("other",200) == null, "manual or automatic threshold");
var analysis = Start();
analysis.Accept(At(1,100));
analysis.Accept(At(5,10));
Shoot(analysis,5,10);
Check(analysis.Score.Last == null,"wait for next sample");
analysis.Accept(At(6,5));
Check(analysis.Score.Good == 1 && analysis.Score.Rate == 100,"good");
Shoot(analysis,21,30);
analysis.Accept(At(22,40));
Check(analysis.Score.Bad == 1 && analysis.Score.Rate == 50,"threshold equality and denominator");
for(int tick=25;tick<=100;tick+=5)
{
    Shoot(analysis,tick,80);
    analysis.Accept(At(tick+1,80));
}
Check(analysis.Score.Bad == 1 && analysis.Feedback?.Shot.Motion.Tick == 21 &&
    analysis.Score.Last?.Verdict == Verdict.Excluded,"spray does not refresh feedback");
Shoot(analysis,120,50);
analysis.Accept(At(121,10));
Check(analysis.Score.Uncertain == 1 && analysis.Score.Rate == 50,"boundary excluded from rate");
Shoot(analysis,150,0);
analysis.Accept(At(151,90));
Check(analysis.Score.Last?.Verdict == Verdict.Excluded,"future movement cannot qualify a shot");
Shoot(analysis,170,90,null);
analysis.Accept(At(171,90));
Check(analysis.Score.Last?.Verdict == Verdict.Excluded,"missing threshold");
Shoot(analysis,200,90,30,false);
analysis.Accept(At(201,90,false));
Shoot(analysis,202,90);
analysis.Accept(At(203,90));
Check(analysis.Score.Bad == 1 && analysis.Score.Last?.Verdict == Verdict.Excluded,"air and landing");
var count = analysis.Records.Count;
Shoot(analysis,230,100);
analysis.EndLife(LifeEnd.Death);
analysis.EndLife(LifeEnd.Death);
analysis.Spawn();
analysis.Accept(At(231,100));
Check(analysis.Records.Count == count+1 && analysis.Score.Uncertain == 2 &&
    analysis.Feedback == null && analysis.Score.Rate == 50,"death only once, no carryover");
foreach(var reason in new[]{LifeEnd.MapEnd, LifeEnd.Disconnect})
{
    Shoot(analysis,250,100);
    analysis.EndLife(reason);
    Check(analysis.Records.Count == count+1 && analysis.Score.Rate == 50,"drop pending on "+reason);
    analysis.ConfirmLocalMap("test");
    analysis.StartPractice();
    analysis.Spawn();
}
Shoot(analysis,300,100);
analysis.StopPractice();
Shoot(analysis,320,100);
analysis.Accept(At(321,100));
Check(analysis.Records.Count == count+1,"manual stop discards pending and pauses scoring");

var layout = JumpBindings.Parse(["\"bindings\"", "{", "\"SPACE\" \"+back\"", "\"S\" \"\"", "\"MWHEELDOWN\" \"+jump\"", "}"]);
Check(layout == (KeyLayout.SpaceBack | KeyLayout.WheelDown), "space back and wheel jump config");
var keys = new KeyState(layout, JumpBindings.Mask(layout, k => k == 0x20, false));
Check(keys.Mask == 4 && keys.Label(2) == "空格" && keys.Label(6) == "滚轮↓", "physical space maps to back");
Check(JumpBindings.Mask(layout,k => k == 0x53,false) == 0, "unbound S");
var pulse = new WheelPulse();
pulse.Push(layout,120,100);
Check(!pulse.Active(101),"wrong wheel direction ignored");
pulse.Push(layout,-120,100);
Check(pulse.Active(239) && !pulse.Active(240),"wheel expiry");
pulse.Push(layout,-120,300);
pulse.Push(layout,-120,400);
Check(pulse.Active(539) && JumpBindings.Mask(layout,k => false,true) == 64,"extend pulse");
pulse.Clear();
Check(!pulse.Active(450),"clear on focus loss");
Check(JumpBindings.Mask(KeyLayout.Standard,k => true,false) == 511 &&
    JumpBindings.Mask(KeyLayout.Standard,k => false,false) == 0,"nine keys press and release");
Check(JumpBindings.Mask(KeyLayout.WheelUp | KeyLayout.AlsoSpaceJump,k => k == 32,false) == 64,
    "dual jump");
