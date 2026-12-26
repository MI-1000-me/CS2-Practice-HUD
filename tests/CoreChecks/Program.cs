using PracticeHud.Desktop.Views;
using PracticeHud.Core;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var accuracyGround = Path.Combine(AppContext.BaseDirectory, "accuracy-ground.csv");
AccuracyGroundRegression.Validate(accuracyGround);
Check(true, "337 ground accuracy rows, weapons, parameters, intervals and candidate formula");
var mutationFailure = AccuracyGroundRegression.MutationFailure(accuracyGround);
Check(mutationFailure.Contains("line=2", StringComparison.Ordinal) &&
    mutationFailure.Contains("weapon=weapon_ak47", StringComparison.Ordinal) &&
    mutationFailure.Contains("expected=0.001", StringComparison.Ordinal) &&
    mutationFailure.Contains("actual=0", StringComparison.Ordinal),
    "mutated measured delta is rejected with row, weapon, expected and actual");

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
foreach (var (speed, nextSpeed, expected) in new[] {
    (0, 0, Verdict.Good), (0, 90, Verdict.Good), (90, 0, Verdict.Bad) })
{
    var jump = Start();
    jump.Accept(At(7,140));
    jump.Accept(At(9,speed));
    jump.Accept(At(10,speed));
    Shoot(jump,10,speed);
    jump.Accept(At(11,nextSpeed,false));
    Check(jump.Score.Last?.Verdict == expected && jump.Feedback?.Verdict == expected &&
        jump.Score.Rate == (expected == Verdict.Good ? 100 : 0),
        $"ground shot {speed} before jump {nextSpeed}");
}
var sameTickJump = Start();
sameTickJump.Accept(At(7,140));
sameTickJump.Accept(At(9,0));
Shoot(sameTickJump,10,0);
sameTickJump.Accept(At(10,90,false));
sameTickJump.Accept(At(11,90,false));
Check(sameTickJump.Score.Good == 1, "jump sample after fire on same tick");
var landing = Start();
landing.Accept(At(20,100,false));
landing.Accept(At(21,100));
Shoot(landing,21,100);
landing.Accept(At(22,100));
Check(landing.Score.Last?.Reason == "非地面或刚落地", "landing protection without previous fire");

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
Check(analysis.Score.Last?.Verdict == Verdict.Uncertain,"missing threshold");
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
Check(analysis.Records.Count == count+1 && analysis.Score.Uncertain == 3 &&
    analysis.Feedback == null && analysis.Score.Rate == 50,"death only once, no carryover");
foreach(var reason in new[]{LifeEnd.MapEnd, LifeEnd.Disconnect})
{
    var settledBeforeEnd = analysis.Score;
    Shoot(analysis,250,100);
    analysis.EndLife(reason);
    Check(analysis.Records.Count == count+1 && analysis.Score == settledBeforeEnd,"drop pending on "+reason);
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

var style = new HudStyle { Bad = "#AA00FF" };
var hud = new HudCenter(style);
var physical = new KeyState(KeyLayout.Standard, 1 << KeyState.LeftMouse);
string Left() => hud.Latest!.Frame.Keys[KeyState.LeftMouse].Color;
var result = new Assessment(new Shot(Sample(10,100), "w", 30), Verdict.Bad, "");
var total = new Score(1,1);
hud.Publish(Sample(1,0),physical,new(),null,0);
Check(Left() == style.Pressed && hud.Latest!.Frame.Rate == "—" && hud.Latest.Frame.Speed == "5.0 u/s",
    "ordinary mouse press has no score");
hud.Publish(Sample(10,100),default,total,result,100);
var oldFrame = hud.Latest!.Frame;
Check(Left() == "#AA00FF" && hud.Latest.Snapshot.Feedback == Verdict.Bad &&
    oldFrame.Rate=="50.0%", "custom feedback and formatted rate");
hud.Publish(Sample(11,200),physical,total,result,200);
Check(Left()==style.Bad, "feedback overrides re-press");
var good = new Assessment(new Shot(Sample(26,350),"w",30),Verdict.Good,"");
hud.Publish(Sample(26,350),physical,total,good,350);
Check(Left()==style.Good && oldFrame.Keys[4].Color == style.Bad,"replace without changing old frame");
hud.Publish(Sample(27,999),physical,total,good,999);
Check(Left()==style.Good,"new feedback has independent expiry");
hud.Publish(Sample(28,1000),physical,total,good,1000);
Check(Left()==style.Pressed,"held on expiry");
hud.Publish(Sample(29,1001),default,total,good,1001);
Check(Left()==style.Background,"released on expiry");
hud.Publish(Sample(30,105),default,total,result with { Verdict=Verdict.Uncertain },105);
Check(Left()==style.Uncertain,"uncertain feedback");
hud.Hide();
Check(hud.Latest==null,"hide clears snapshot");
var none = new HudCenter(style with { ShowKeys=false,ShowRate=false,ShowSpeed=false });
none.Publish(Sample(30,105),default,total,null,105);
Check(none.Latest!.Frame is { Keys.Count:0, Rate:null, Speed:null },"visibility flags");

var file = Path.Combine(Path.GetTempPath(), $"practice-{Guid.NewGuid():N}.json");
try
{
    var journal = new PracticeJournal(file);
    journal.Begin("empty");
    journal.End();
    Check(journal.Report.History.Count == 0, "skip empty practice");
    for (int n = 0; n < 31; n++)
    {
        journal.Begin("map" + n);
        journal.Add(good);
        journal.End();
    }
    journal.Begin("final");
    for (int n = 0; n < 201; n++) journal.Add(result);
    var saved = journal.Report.Current!;
    journal.Add(good);
    journal.Add(result with { Verdict = Verdict.Excluded });
    journal.Add(result with { Verdict = Verdict.Uncertain });
    Check(saved.Shots.Count == 201 && saved.Shots[0].Number == 201 && saved.Bad == 201, "stable untruncated snapshot");
    journal.End();
    await journal.FlushAsync();
    var loaded = new PracticeJournal(file).Report.History;
    Check(loaded.Count == 30 && loaded[^1].Map == "map2" && loaded[0].Map == "final", "30 latest practices survive restart");
    Check(loaded[0].Rate == 100d / 202 && loaded[0].Shots[0].Number == 204, "full rate independent of retained rows");
    Check(loaded[0].Shots.Count == 204 && loaded[0].Shots[^1].Number == 1,"complete history over 200");
    Check(Directory.GetFiles(Path.ChangeExtension(file,"runs"),"*.json").Length == 31,"30 files plus index");
    var old = Path.ChangeExtension(file,"legacy.json");
    File.WriteAllText(old,System.Text.Json.JsonSerializer.Serialize(new[]{
        new { Id=Guid.NewGuid(), Map="legacy", Started=DateTimeOffset.Now, Good=300, Bad=0, Uncertain=0, Excluded=0,
            Shots=loaded[0].Shots.Take(200).Select(s=>new {s.Number,s.Weapon,s.Speed,s.Limit,s.Verdict,s.Reason}) } }));
    var exported = PracticeCsv.Format([loaded[0]]).Split(Environment.NewLine,StringSplitOptions.RemoveEmptyEntries);
    Check(exported.Length == 205 && exported[0].Contains("相对时间(ms)") && exported.Any(line=>line.Contains(",推断,")),
        "CSV exports all shots with grouping and relative time");
    var migration = new PracticeJournal(old);
    Check(migration.Report.History[0] is { Total:300, Shots.Count:200, Status:RunEnd.Legacy } &&
        File.Exists(old),"partial v1 migration keeps backup");
    var migrated = new PracticeJournal(old).Report.History.Single();
    Check(migrated.Shots.All(s=>s is { Group:0, ElapsedMs:null, Source:RatingSource.Legacy }) &&
        PracticeCsv.Format([migrated]).Contains(",,,未记录,旧版,旧版,,否,"),"old rows never fabricate times or mouse presses");
    File.Delete(old);
    RemoveStore(old);
    RemoveStore(file);
    File.WriteAllText(file,"bad");
    var damaged = new PracticeJournal(file);
    damaged.Begin("test");
    damaged.Add(good);
    damaged.End();
    await damaged.FlushAsync();
    Check(damaged.Warning != null && File.ReadAllText(file) == "bad", "preserve damaged file");
}
finally { File.Delete(file); RemoveStore(file); }
static void RemoveStore(string file)
{
    var directory = Path.ChangeExtension(file,"runs");
    if (!Directory.Exists(directory)) return;
    foreach(var child in Directory.GetFiles(directory)) File.Delete(child);
    Directory.Delete(directory);
}

var weaponFile = Path.Combine(Path.GetTempPath(), $"weapons-{Guid.NewGuid():N}.json");
try
{
    WeaponSettings.Save(weaponFile, new(true, new Dictionary<string,double> {
        ["tec9"]=45.5, ["deagle"]=55, ["mp9"]=65, ["ak47"]=75 }));
    var custom = WeaponSettings.Load(weaponFile,new());
    Check(custom.Limit("weapon_TEC9",200)==45.5 && custom.Limit("deagle",200)==55 &&
        custom.Limit("weapon_mp9",200)==65 && custom.Limit("ak47",200)==75, "per-weapon settings persist");
    Check(custom.Limit("awp",100)==34 && custom.Limit("awp",200)==68 &&
        (custom with {Automatic=false}).Limit("awp",200)==null,"mode-dependent automatic limit");
}
finally { File.Delete(weaponFile); }
var csv = PracticeCsv.Format([new PracticeRun(Guid.NewGuid(), "=test", DateTimeOffset.Now,1,0,0,0,
    [new ShotRow(1,"ak47",12.5,73.1,Verdict.Good,"a,\"b\"")])]);
Check(csv.Contains("\"'=test\"") && csv.Contains("12.5,73.1,合格,\"a,\"\"b\"\"\""),"CSV quoting and invariant decimals");
Check(WeaponNames.Keys.Count() == 34 && WeaponNames.Display("weapon_NEGEV") == "内格夫" &&
    WeaponNames.Display("sawedoff") == "截短霰弹枪", "Chinese weapon names");
Check(csv.Contains("\"AK-47\"") && WeaponNames.Display("weapon_future") == "future", "export names and fallback");
var movementHistory = new MotionHistory(32);
movementHistory.TryAppend(At(1,100));
var facts = MovementAnalyzer.Analyze(movementHistory, At(2,-20), -1,-1,new());
Check(facts is { Kind:MovementKind.Braking, Acceleration:<0, DirectionChangeDegrees:180 }, "weapon-independent motion");
var running = Start();
running.Accept(At(1,20));
Shoot(running,1,20);
running.Accept(At(2,20));
Check(running.Score.Last?.Verdict == Verdict.Excluded, "tolerated running is not a stop");
Check(new ScoringRules(ReferencePercent:25).Limit("test",200)==50,"configurable reference");
var early = Start();
early.Accept(At(10,90));
Shoot(early,10,90);
early.Accept(At(11,90));
Check(early.Score.Bad == 1, "full-speed early shot still fails");
Check(MovementAnalyzer.Analyze(movementHistory, At(2,0),1,-1,new()).Kind == MovementKind.Stationary,
    "prior attempt does not supply movement");
var grouping = new ShootingGroups();
grouping.Mouse(true,10);
grouping.Mouse(false,240);
grouping.Mouse(true,245);
Check(grouping.Match("ak",20)==(1,false) && grouping.Match("ak",230)==(1,false),"hold groups delayed shots");
Check(grouping.Match("ak",246)==(2,false),"quick release and click");
Check(grouping.Match("mp9",250)==(3,false),"weapon splits hold");
grouping.Break();
Check(grouping.Match("mp9",260)==(4,true) && grouping.Match("mp9",290)==(4,true),"split on focus loss, mark inference");
Check(grouping.Match("mp9",570)==(5,true),"distant fallback split");
grouping.Break(true);
Check(grouping.Match("mp9",580)==(1,true),"new run resets groups");
var separate = new PracticeJournal();
separate.Begin("rates",0);
separate.Add(good with { Shot=good.Shot with { Source=RatingSource.Verified } });
separate.Add(result);
Check(separate.Report.Current is { VerifiedRate:100, Rate:0, Total:2 }, "verified and reference rates stay separate");

// 模拟索引替换失败，随后重试并多次重启，归档应恰好一次。
var retryPath = Path.Combine(Path.GetTempPath(), $"retry-{Guid.NewGuid():N}.json");
var indexPath = Path.Combine(Path.ChangeExtension(retryPath,"runs"),"index.json");
try
{
    var retry = new PracticeJournal(retryPath);
    retry.Begin("first");
    retry.Add(good);
    Directory.CreateDirectory(indexPath+".tmp");
    try
    {
        retry.End();
        await retry.FlushAsync();
        Check(retry.Warning != null && !File.Exists(indexPath), "failed save leaves index unpublished");
    }
    finally { Directory.Delete(indexPath+".tmp"); }
    retry.Begin("second");
    retry.Add(result);
    retry.End(RunEnd.Exit);
    retry.End();
    await retry.FlushAsync();
    for (int i=0; i<3; i++)
        Check(retry.Warning == null && new PracticeJournal(retryPath).Report.History
            .Select(r=>r.Map).SequenceEqual(["second","first"]), "retry and restart "+i);
    File.WriteAllText(indexPath,"[");
    var damagedIndex = new PracticeJournal(retryPath);
    damagedIndex.Begin("memory");
    damagedIndex.Add(good);
    damagedIndex.End();
    await damagedIndex.FlushAsync();
    Check(damagedIndex.Warning != null && File.ReadAllText(indexPath)=="[", "retain truncated index");
}
finally { RemoveStore(retryPath); }

var mixedPath = Path.Combine(Path.GetTempPath(), $"mixed-{Guid.NewGuid():N}.json");
try
{
    Assessment[] cases = [good, result, good with { Verdict=Verdict.Uncertain },
        result with { Verdict=Verdict.Excluded }, good with { Shot=good.Shot with { Source=RatingSource.Verified } },
        result with { Shot=result.Shot with { Source=RatingSource.Verified } }];
    var mixed = new PracticeJournal(mixedPath);
    long baseline = GC.GetTotalMemory(true);
    var timer = System.Diagnostics.Stopwatch.StartNew();
    mixed.Begin("mixed",0);
    for (int i=0; i<100000; i++)
    {
        var item = cases[i%cases.Length];
        var motion = item.Shot.Motion with { Tick=i, Time=TimeSpan.FromMilliseconds(i*300L) };
        mixed.Add(item with { Shot=item.Shot with { Motion=motion } });
    }
    long heap = GC.GetTotalMemory(true)-baseline;
    mixed.End(now:30000000);
    await mixed.FlushAsync();
    var restoredRun = new PracticeJournal(mixedPath).Report.History.Single();
    Check(restoredRun is { Good:16667, Bad:16667, Uncertain:16667, Excluded:16667,
        VerifiedGood:16666, VerifiedBad:16666, Shots.Count:100000 } &&
        restoredRun.Shots.SequenceEqual(mixed.Report.History.Single().Shots), "100k mixed rows and totals");
    var csvPath = Path.Combine(Path.ChangeExtension(mixedPath,"runs"),"mixed.csv");
    using (var writer = new StreamWriter(csvPath)) PracticeCsv.Write(writer,[restoredRun]);
    int n = 0;
    // 本夹具的文本字段不含逗号或换行。
    foreach (var line in File.ReadLines(csvPath).Skip(1))
    {
        var fields = line.Split(',');
        var item = cases[n++%cases.Length];
        if (fields[8]!=n.ToString() || fields[12]!=ReviewLabels.Result(item.Verdict) ||
            fields[14]!=n.ToString() || fields[17]!=ReviewLabels.Source(item.Shot.Source))
            throw new Exception($"CSV mismatch at {n}");
    }
    Check(n==100000,"100k CSV order, verdict, group and source");
    Console.WriteLine($"100k mixed {timer.ElapsedMilliseconds}ms, managed heap delta {heap} bytes");
}
finally { RemoveStore(mixedPath); }

// ST-01: lose one run at a time, keep every unaffected file and continue saving.
foreach (var damage in new[] { "missing", "invalid-json", "invalid-row", "wrong-verdict", "wrong-number", "wrong-source" })
{
    var path = Path.Combine(Path.GetTempPath(), $"archive-{Guid.NewGuid():N}.json");
    try
    {
        var seed = new PracticeJournal(path);
        foreach (var name in new[] { "before","broken","after" })
        {
            seed.Begin(name);
            seed.Add(good);
            seed.End();
        }
        await seed.FlushAsync();
        var badId = seed.Report.History[1].Id;
        var badFile = Path.Combine(Path.ChangeExtension(path,"runs"), $"{badId:N}.json");
        var row = seed.Report.History[1].Shots[0];
        var corrupt = damage switch {
            "missing" => null, "invalid-json" => "{",
            _ => System.Text.Json.JsonSerializer.Serialize(new[]{damage switch {
                "wrong-verdict" => row with { Verdict=Verdict.Bad },
                "wrong-number" => row with { Number=2 },
                "wrong-source" => row with { Source=RatingSource.Verified },
                _ => row with { Speed=-1 }
            }})
        };
        if (corrupt == null) File.Delete(badFile); else File.WriteAllText(badFile,corrupt);
        var restored = new PracticeJournal(path);
        Check(restored.Warning != null && restored.Report.History.Select(x=>x.Map).SequenceEqual(["after","before"]),
            "isolate "+damage);
        restored.Begin("new");
        restored.Add(good);
        restored.End();
        await restored.FlushAsync();
        var reopened = new PracticeJournal(path);
        Check(reopened.Report.History.Select(x=>x.Map).SequenceEqual(["new","after","before"]) &&
            (corrupt == null ? !File.Exists(badFile) : File.ReadAllText(badFile)==corrupt),
            "continue after "+damage+" without touching original");
    }
    finally { RemoveStore(path); }
}

var conflictPath=Path.Combine(Path.GetTempPath(), $"conflict-{Guid.NewGuid():N}.json");
try
{
    var stale=new PracticeJournal(conflictPath);
    var owner=new PracticeJournal(conflictPath);
    owner.Begin("newer"); owner.Add(good); owner.End();
    await owner.FlushAsync();
    stale.Begin("older"); stale.Add(good); stale.End();
    await stale.FlushAsync();
    Check(stale.Warning != null && new PracticeJournal(conflictPath).Report.History.Single().Map=="newer",
        "stale writer cannot replace newer index");
}
finally { RemoveStore(conflictPath); }

var settingsPath=Path.Combine(Path.GetTempPath(), $"defaults-{Guid.NewGuid():N}.json");
try
{
    WeaponSettings.Save(settingsPath,new());
    var defaults=WeaponSettings.Load(settingsPath,new(false));
    Check(defaults.Overrides is { Count:0 } && defaults.Limit("ak47",200)==68, "default rules round trip");
    var direct=new ScoringRules(true,new Dictionary<string,double>{{"AK47",55}});
    Check(direct.Limit("weapon_ak47",200)==55, "case insensitive in-memory override");
    foreach (string invalid in new[]{"""{"Overrides":{"ak47":-1}}""","""{"Overrides":{"ak47":1,"AK47":2}}""",
        """{"Overrides":{},"ReferencePercent":101}""","""{"Policy":{"LookbackMs":0}}"""})
    {
        File.WriteAllText(settingsPath,invalid);
        try { WeaponSettings.Load(settingsPath,new()); throw new Exception("accepted invalid rules"); }
        catch (System.Text.Json.JsonException) { Check(true,"reject invalid weapon settings"); }
    }
}
finally { File.Delete(settingsPath); }

// ST-10: deterministic simulated long run, including persistence and full streaming export.
var loadPath=Path.Combine(Path.GetTempPath(), $"endurance-{Guid.NewGuid():N}.json");
try
{
    const int shotCount=30000;
    var watch=System.Diagnostics.Stopwatch.StartNew();
    long initial=GC.GetTotalMemory(true);
    var longRun=new PracticeJournal(loadPath);
    long start=(long)good.Shot.Motion.Time.TotalMilliseconds;
    longRun.Begin("endurance",start);
    for(int i=0;i<shotCount;i++)
    {
        var sample=good.Shot.Motion with { Tick=i, Time=TimeSpan.FromMilliseconds(start+300L*i) };
        longRun.Add(good with { Shot=good.Shot with { Motion=sample } });
    }
    var active=longRun.Report.Current!;
    long retained=GC.GetTotalMemory(true)-initial;
    Check(active.Total==shotCount && active.Shots[0].Group==shotCount && active.Shots[^1].Number==1,
        "30k shots maintain sequence");
    longRun.End(now:start+300L*shotCount);
    await longRun.FlushAsync();
    var archive=new PracticeJournal(loadPath).Report.History.Single();
    Check(archive.Shots.Count==shotCount && archive.Shots[0].ElapsedMs==300L*(shotCount-1) && archive.Good==shotCount,
        "30k shots survive restart");
    var exportPath=Path.Combine(Path.ChangeExtension(loadPath,"runs"),"stress.csv");
    using(var writer=new StreamWriter(exportPath)) PracticeCsv.Write(writer,[archive]);
    Check(File.ReadLines(exportPath).Count()==shotCount+1,"30k shots export completely");
    Console.WriteLine($"ST-10 {watch.ElapsedMilliseconds}ms, managed heap delta at 30k shots {retained} bytes");
}
finally { RemoveStore(loadPath); }
var clicks=new ShootingGroups();
clicks.Match("ak",100);
clicks.Mouse(true,100);
clicks.Mouse(false,100);
Check(clicks.Match("ak",101)==(2,true) && clicks.Match("ak",102)==(2,true),
    "edge arriving in same millisecond breaks inference exactly once");

var gallery = System.Text.Json.JsonSerializer.Deserialize<PracticeRun[]>(
    File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "gallery.json")))!;
foreach (var (mapName, expectedGroups) in new[] { ("fast",46), ("5e_aimhub",42) })
{
    var rows = gallery.Single(r => r.Map == mapName).Shots;
    var bursts = BurstReview.Groups(rows).ToArray();
    Check(bursts.Length == expectedGroups && bursts.Sum(b => b.Count) == rows.Count,
        $"{mapName} gallery grouping and shot count");
    Check(bursts.All(b => b.Chronological().Select(i => rows[i].Number)
        .SequenceEqual(Enumerable.Range(rows[b.First].Number,b.Count))), $"{mapName} first shot to last");
    if (mapName == "5e_aimhub")
    {
        var group88 = bursts.Single(b => rows[b.First].Group == 88);
        Check(BurstReview.Matches(rows, group88, "m4a4", BurstReview.Results.Bad) &&
            BurstReview.Matches(rows, group88, "M4A1", BurstReview.Results.Default) &&
            !BurstReview.Matches(rows, group88, "AWP", BurstReview.Results.Bad), "burst matches display name and internal key");
        Check(bursts.Any(b => rows[b.First].Verdict == Verdict.Good && !BurstReview.Matches(rows,b,"",BurstReview.Results.Bad)),
            "bad-only omits successful first shots");
        Check(bursts.All(b => BurstReview.Matches(rows,b,"",BurstReview.Results.Default) ==
            (rows[b.First].Verdict is Verdict.Good or Verdict.Bad)), "default includes only graded openings");
        Check(bursts.All(b => BurstReview.Matches(rows,b,"",BurstReview.Results.Other) ==
            !BurstReview.Matches(rows,b,"",BurstReview.Results.Default)), "other complements graded openings");
        ShotRow[] legacy = [rows[0] with { Weapon="ak47", Group=0 }, rows[group88.First] with { Group=0 }];
        var old = BurstReview.Groups(legacy).Single();
        Check(BurstReview.Matches(legacy,old,"AK-47",BurstReview.Results.Other) && !BurstReview.Matches(legacy,old,"",BurstReview.Results.Default),
            "legacy weapon search never infers an opening verdict");
        Check(group88.Count == 15 && rows[group88.First] is { Number:116, Verdict:Verdict.Bad } &&
            rows[group88.Start].Number == 130, "group 88 opens with failed shot 116");
    }
}
