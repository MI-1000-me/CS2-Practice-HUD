using System.IO.Pipes;
using System.Diagnostics;
using PracticeHud.Core;
using PracticeHud.ServerPlugin;
using PracticeHud.Transport;

if (args is ["--publish-fixture", var token] && Guid.TryParseExact(token,"N",out var fixture))
{
    await ProcessChecks.Publish(fixture);
    return;
}

static void Assert(bool ok, string test)
{
    if (!ok) throw new Exception(test);
    Console.WriteLine("PASS " + test);
}
static Packet Make(Kind kind, int tick=1) => new(kind, tick, Environment.TickCount64);
static async Task Wait(Func<bool> condition, string test)
{
    var watch = Stopwatch.StartNew();
    while (!condition() && watch.ElapsedMilliseconds < 4000) await Task.Delay(10);
    Assert(condition(), test);
}

Assert(PracticeAddress.CanActivate("CS2", ["cs2.exe","-INSECURE"]), "practice launch accepted");
Assert(!PracticeAddress.CanActivate("cs2", []) &&
    !PracticeAddress.CanActivate("cs2", ["-allow_third_party_software"]) &&
    !PracticeAddress.CanActivate("cs2", ["-insecure-test"]), "missing or partial launch flag rejected");
Assert(!PracticeAddress.CanActivate("cs2", ["-insecure","-dedicated"]) &&
    !PracticeAddress.CanActivate("cs2", ["-insecure","-secure"]) &&
    !PracticeAddress.CanActivate("other", ["-insecure"]), "dedicated, conflicting or foreign process rejected");

Assert(PracticeAddress.IsLoopback("loopback:123",out _) &&
    !PracticeAddress.IsLoopback("192.168.0.1",out _) &&
    !PracticeAddress.IsLoopback("0.0.0.0",out _) &&
    !PracticeAddress.IsLoopback(null,out _), "local address filter");
// Regression: the local player spawned and died during map setup, before any movement sample.
var lifecycle = new MapLifecycle();
Assert(lifecycle.End(Kind.MapEnd)==null,"teardown before map confirmation is silent");
var setup = new Receiver();
setup.Apply(lifecycle.Observe("test",84)!);
setup.Apply(Make(Kind.Spawn,132));
setup.Apply(Make(Kind.Death,140));
Assert(lifecycle.Observe("test",150)==null,"cache last tick even with no samples");
var ended=lifecycle.End(Kind.MapEnd)!;
Assert(ended is { Kind:Kind.MapEnd, Tick:150 } && lifecycle.LastTick==-1 && lifecycle.Name==null,
    "map end uses cached tick and resets state");
setup.Apply(ended);
Assert(setup.State.Map==null && setup.Journal.Report.Current==null && setup.Journal.Report.History.Count==0,
    "no samples or shots at teardown leaves no empty run");
Assert(lifecycle.End(Kind.MapEnd)==null,"duplicate map end is silent");
Assert(lifecycle.Observe("test",0) is { Kind:Kind.Map, Tick:0 } &&
    lifecycle.End(Kind.Inactive) is { Kind:Kind.Inactive, Tick:0 },"map restart cannot reuse previous tick");
var map = Make(Kind.Map) with { Map = "test" };
var telemetry = new WeaponTelemetry(1,100,0.1f,0.002f,0.001f,0.15f,0.5f,0.1f,0.09f,1);
using (var bytes = new MemoryStream())
{
    var shot = Make(Kind.Shot) with { Weapon="awp", MaxSpeed=100, Telemetry=telemetry };
    await Wire.Write(bytes,1,shot,default);
    bytes.Position=0;
    Assert(await Wire.Read(bytes,1,default)==shot,"shot telemetry round trip");
}
Assert(new Cs2WeaponAccuracyModel(new()).Evaluate("awp",200,telemetry) ==
    new AccuracyDecision(34,RatingSource.Reference), "mode telemetry uses reference only");
var receiver = new Receiver();
try { receiver.Apply(Make(Kind.Sample)); throw new Exception(); }
catch (InvalidDataException) { Console.WriteLine("PASS reject sample before sync"); }
foreach (var message in new[] { map, map with { Milliseconds = Environment.TickCount64 - 2000 } })
{
    using var stream = new MemoryStream();
    await Wire.Write(stream, message == map ? 2 : 1, message, default);
    stream.Position = 0;
    try { await receiver.Receive(stream, default); throw new Exception(); }
    catch (InvalidDataException) { Console.WriteLine("PASS reject gap or stale data"); }
}
async Task Replay(params Packet[] messages)
{
    var source = new Publisher.Connection();
    foreach (var packet in messages) source.Send(packet);
    source.Queue.Writer.Complete();
    using var stream = new MemoryStream();
    await Publisher.Drain(source, stream, default);
    stream.Position = 0;
    try { await receiver.Receive(stream, default); }
    catch (EndOfStreamException) when (stream.Position == stream.Length) { }
}
await Replay(Make(Kind.Map) with {Map="training"}, Make(Kind.Spawn),
    Make(Kind.Sample) with {X=3, Y=4, Z=-9, Grounded=true},
    Make(Kind.Shot) with {Weapon="test", X=2, MaxSpeed=200});
Assert(receiver.State.Latest?.Velocity == new System.Numerics.Vector3(3,4,-9) &&
    receiver.State.LastShot?.MaxSpeed == 200, "queue, wire, same-tick event and history");
await Replay(Make(Kind.Death), Make(Kind.Heartbeat));
Assert(receiver.State.Map == "training" && receiver.State.Latest is null &&
    receiver.State.LastShot is null, "death and heartbeat");
await Replay(Make(Kind.Spawn, 2), Make(Kind.Sample, 2));
Assert(receiver.State.Latest?.Tick == 2, "respawn");
Assert(receiver.Journal.Report.Current is { Uncertain:1, Rate:null }, "keep practice across death");
await Replay(Make(Kind.MapEnd,3));
Assert(receiver.Journal.Report is { Current:null, History.Count:1 }, "archive at map end");
Assert(receiver.State is {Map:null, Alive:false, Latest:null, Feedback:null}, "map end");
await Replay(Make(Kind.Map) with {Map="training"}, Make(Kind.Spawn), Make(Kind.Inactive));
Assert(receiver.State is {Map:null, Alive:false, Latest:null, Feedback:null}, "loss of local eligibility");
using (var invalid = new MemoryStream(new byte[]{0xff,0xff,0xff,0x7f}))
{
    try { await Wire.Read(invalid, 1, default); throw new Exception(); }
    catch (InvalidDataException) { Console.WriteLine("PASS reject excessive frame size"); }
}
Assert(receiver.State.Score.Uncertain == 0 && receiver.Journal.Report.History[0].Uncertain == 1, "reset at next map, retain past death");
// 反复中断并重新同步，死亡结算一次，断开时丢弃未结算枪。
for (int cycle=0; cycle<64; cycle++)
{
    await Replay(Make(Kind.Map) with { Map="cycle"+cycle }, Make(Kind.Spawn),
        Make(Kind.Shot) with { Weapon="test" }, Make(Kind.Death), Make(Kind.Spawn,2),
        Make(Kind.Shot,2) with { Weapon="test" }, Make(Kind.Inactive), Make(Kind.Inactive));
    if (receiver.Journal.Report.Current != null || receiver.State.Map != null ||
        receiver.Journal.Report.History[0] is not { Total:1, Uncertain:1, Status:RunEnd.Interrupted })
        throw new Exception("interruption cycle "+cycle);
}
Assert(receiver.Journal.Report.History.Select(r=>r.Map).SequenceEqual(
    Enumerable.Range(34,30).Reverse().Select(i=>"cycle"+i)), "64 interruptions retain latest 30 distinct runs");
var burst = new Receiver();
Packet Moving(Kind k, int tick) => Make(k,tick) with {Grounded=true,X=95,Weapon="test",MaxSpeed=200};
Packet[] sequence = [map, Make(Kind.Spawn), Moving(Kind.Sample, 3),
    Moving(Kind.Shot, 3), Moving(Kind.Shot, 4), Moving(Kind.Sample, 5)];
foreach (var packet in sequence) burst.Apply(packet);
Assert(burst.State.Score.Bad == 1 && burst.State.Feedback?.Shot.Motion.Tick == 3 &&
    burst.State.Score.Last?.Verdict == PracticeHud.Core.Verdict.Excluded, "two shots without a display read");
var style = new HudStyle();
var display = new HudCenter(style);
var observed = new Receiver();
foreach (var packet in sequence)
{
    observed.Apply(packet);
    var live = observed.State;
    if (live.Latest is { } motion)
        display.Publish(motion, default, live.Score, live.Feedback, packet.Milliseconds);
}
var final = observed.State;
Assert(final.Score == burst.State.Score && final.Feedback == burst.State.Feedback &&
    display.Latest!.Frame is { Rate: "0.0%", Speed: "95.0 u/s" } frame &&
    frame.Keys[KeyState.LeftMouse].Color == style.Bad, "display reads do not change burst scoring");
Assert(final.Fresh(sequence[^1].Milliseconds + 399) && !final.Fresh(sequence[^1].Milliseconds + 400),
    "sample freshness boundary");
observed.Apply(Make(Kind.Inactive));
Assert(observed.Journal.Report.History[0] is { Bad:1, Excluded:1, Rate:0, Status:RunEnd.Interrupted }, "archive on connection loss");
Assert(!observed.State.Fresh(Environment.TickCount64) && observed.State.Feedback == null &&
    observed.State.Score == final.Score, "inactive clears feedback but preserves score");
var rendered = display.Latest!.Frame with { SampleMs = Environment.TickCount64 };
async Task<HudFrame?> RoundTrip(HudFrame? input)
{
    using var bytes = new MemoryStream();
    await WidgetWire.Write(bytes, input, default);
    bytes.Position = 0;
    return await WidgetWire.Read(bytes, default);
}
Assert(rendered.SameContent(await RoundTrip(rendered)), "widget render-only round trip");
Assert(await RoundTrip(null) == null && await RoundTrip(rendered with { SampleMs = 0 }) == null,
    "hide and stale widget messages");
Assert(rendered.Fresh(rendered.SampleMs+399) && !rendered.Fresh(rendered.SampleMs+400),
    "widget expiry follows sample time");
foreach (var invalid in new[] { rendered with { Keys=[new KeyTile("W","#FFFFFF")] },
    rendered with { Background = "invalid" } })
{
    try { await RoundTrip(invalid); throw new Exception(); }
    catch (InvalidDataException) { Console.WriteLine("PASS reject invalid widget data"); }
}
// ST-03/04: keep engine ticks fixed while only wall-clock delivery changes.
foreach (var delay in new[]{100,300,500})
{
    var queue=new Publisher.Connection();
    var target=new Receiver();
    foreach(var packet in new[]{Make(Kind.Map) with {Map="delay"},Make(Kind.Spawn),
        Moving(Kind.Sample,3),Moving(Kind.Shot,3),Moving(Kind.Sample,4)}) queue.Send(packet);
    queue.Queue.Writer.Complete();
    using var wire=new MemoryStream();
    await Publisher.Drain(queue,wire,default);
    await Task.Delay(delay);
    wire.Position=0;
    try { await target.Receive(wire,default); } catch(EndOfStreamException) { }
    Assert(target.Journal.Report.Current is { Total:1, Bad:1 }, $"delay {delay}ms retains exactly one settled shot");
}
var expired=new Publisher.Connection();
expired.Send(Make(Kind.Shot) with { Milliseconds=Environment.TickCount64-751 });
expired.Queue.Writer.Complete();
using (var stale=new MemoryStream())
{
    try { await Publisher.Drain(expired,stale,default); throw new Exception("sent stale packet"); }
    catch(IOException ex) { Assert(ex.Message=="Stale data" && stale.Length==0,"stale shot never written"); }
}

// ST-05/06: capacity boundary, preserve the prefix, never score a rejected shot.
var full=new Publisher.Connection();
full.Send(Make(Kind.Map) with {Map="full"});
full.Send(Make(Kind.Spawn));
for(int tick=1;tick<=252;tick++) full.Send(Moving(Kind.Sample,tick));
full.Send(Moving(Kind.Shot,252));
full.Send(Moving(Kind.Sample,253));
full.Send(Moving(Kind.Shot,254));
full.Send(Moving(Kind.Sample,255));
using (var wire=new MemoryStream())
{
    try { await Publisher.Drain(full,wire,default); throw new Exception("overflow not reported"); }
    catch(IOException ex) { Assert(ex.Message=="Queue full","overflow faults completed channel"); }
    wire.Position=0;
    var target=new Receiver();
    try { await target.Receive(wire,default); } catch(EndOfStreamException) { }
    Assert(target.State.Latest?.Tick==253 && target.State.LastShot?.Tick==252 &&
        target.Journal.Report.Current is { Total:1,Bad:1 }, "overflow keeps 256-frame prefix without extra shot");
}

// A stalled pipe write must not outlive its frame indefinitely even if the peer stays open.
var stalled=new Publisher.Connection();
using(var sink=new BlockedWrite())
using(var guard=new CancellationTokenSource(3000))
{
    stalled.Send(Make(Kind.Sample));
    var writing=Publisher.Drain(stalled,sink,guard.Token);
    await sink.Started.Task.WaitAsync(guard.Token);
    for(int i=0;i<257;i++) stalled.Send(Make(Kind.Sample));
    try { await writing; throw new Exception("stalled write returned success"); }
    catch(Exception ex) when (ex is IOException or OperationCanceledException)
    { Assert(ex is IOException { Message:"Pipe write timed out" } && !guard.IsCancellationRequested, "blocked writer terminates before external watchdog"); }
}

await LogChecks.Run(Assert);
if (args.Contains("--offline")) return;
if (OperatingSystem.IsWindows()) await ProcessChecks.Run(Assert);
var name = "HudTest." + Guid.NewGuid().ToString("N");
var peer = Process.GetCurrentProcess().ProcessName;
var host = new Receiver(name,peer);
var plugin = new Publisher();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var listen = host.Run(stop.Token);
var send = plugin.Run(stop.Token,name,peer);
try
{
    await Wait(() => plugin.Current != null,"local named pipe connection");
    var link = plugin.Current!;
    void Begin() {
        link.Send(Make(Kind.Map) with { Map = "test" });
        link.Send(Make(Kind.Spawn));
        link.Send(Make(Kind.Sample) with { X = 3, Y = 4, Z = -9, Grounded = true });
    }
    Begin();
    link.Send(Make(Kind.Shot) with { Weapon = "test", X = 2, MaxSpeed = 200 });
    await Wait(() => host.State.LastShot?.X == 2 && host.State.Latest?.Velocity.Z == -9,"XYZ and shot on same tick");
    link.Send(Make(Kind.Death));
    await Wait(() => host.State.Map == "test" && !host.State.Alive && host.State.LastShot == null,"death reset");
    link.Send(Make(Kind.Spawn,2));
    link.Send(Make(Kind.Sample,2));
    await Wait(() => host.State.Latest?.Tick == 2,"respawn");
    link.Send(Make(Kind.MapEnd,3));
    await Wait(() => host.State.Map == null,"map end");
    Begin();
    await Wait(() => host.State.Alive,"same map reload");
    // Keep the initial low-speed spawn sample outside the adjacent-tick scoring window.
    link.Send(Moving(Kind.Sample,3));
    link.Send(Moving(Kind.Shot,3));
    link.Send(Moving(Kind.Sample,4));
    link.Send(Moving(Kind.Shot,5));
    await Wait(() => host.State.LastShot?.Tick==5,"pending shot before pause");
    await Wait(() => host.State is {Map:null, Alive:false, Latest:null, Feedback:null},"silence timeout");
    Assert(host.Journal.Report.History[0] is { Total:1, Bad:1, Status:RunEnd.Interrupted },
        "timeout retains settled shot and drops pending shot");
    await Wait(() => plugin.Current != null && plugin.Current != link,"reconnect");
    link = plugin.Current!;
    Begin();
    await Wait(() => host.State.Latest != null,"fresh sync");
    // ST-08/09: force a bad sequence of samples, then sync the same map again.
    for (int n=0;n<3;n++)
    {
        link.Send(Make(Kind.Sample,1));
        await Wait(()=>plugin.Current!=null && plugin.Current!=link,"reconnect after duplicate tick "+n);
        link=plugin.Current!;
        Begin();
        await Wait(()=>host.State.Latest?.Tick==1 && host.State.Score.Bad==0 &&
            host.Journal.Report.Current?.Total==0,"fresh same-map session "+n);
    }
    link.Send(Make(Kind.Inactive));
    await Wait(() => host.State is {Map:null, Alive:false, Latest:null, Feedback:null},"local confirmation lost");
}
finally
{
    if (host.LastError != null) Console.WriteLine(host.LastError);
    if (plugin.LastError != null) Console.WriteLine(plugin.LastError);
    stop.Cancel();
    try { await Task.WhenAll(send,listen); } catch (OperationCanceledException) { }
}
Assert(host.State is {Map:null, Alive:false, Latest:null, Feedback:null},"shutdown");

if (OperatingSystem.IsWindows())
{
    await WidgetConnectionChecks.Run(Assert, rendered);
    var widgetName = "HudWidgetTest." + Guid.NewGuid().ToString("N");
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    var center = new HudCenter(style);
    var bridge = new WidgetBridge(center).Serve(timeout.Token, widgetName);
    try
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var client = new NamedPipeClientStream(".", widgetName, PipeDirection.In, PipeOptions.Asynchronous);
            await client.ConnectAsync(3000, timeout.Token);
            Assert(await WidgetWire.Read(client, timeout.Token) == null, "widget starts hidden");
            long now = Environment.TickCount64;
            var sample = final.Latest!.Value with { Time = TimeSpan.FromMilliseconds(now) };
            center.Publish(sample, default, final.Score, null, now);
            HudFrame? shown;
            do { shown = await WidgetWire.Read(client, timeout.Token); } while (shown == null);
            Assert(shown.Speed == "95.0 u/s" && shown.Rate == "0.0%", "widget receives live metrics");
            center.Hide();
            while (await WidgetWire.Read(client, timeout.Token) != null) { }
            Assert(true, "widget receives hide");
        }
    }
    finally
    {
        timeout.Cancel();
        try { await bridge; } catch (OperationCanceledException) { }
    }
}

sealed class BlockedWrite : MemoryStream
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> bytes,CancellationToken token=default)
    {
        Started.TrySetResult();
        await Task.Delay(Timeout.Infinite,token);
    }
}
