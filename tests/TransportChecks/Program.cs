using System.Diagnostics;
using PracticeHud.ServerPlugin;
using PracticeHud.Transport;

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

Assert(PracticeAddress.IsLoopback("loopback:123",out _) &&
    !PracticeAddress.IsLoopback("192.168.0.1",out _) &&
    !PracticeAddress.IsLoopback("0.0.0.0",out _) &&
    !PracticeAddress.IsLoopback(null,out _), "local address filter");
var map = Make(Kind.Map) with { Map = "test" };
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
await Replay(Make(Kind.MapEnd,3));
Assert(receiver.State is {Map:null, Alive:false, Latest:null, Feedback:null}, "map end");
await Replay(Make(Kind.Map) with {Map="training"}, Make(Kind.Spawn), Make(Kind.Inactive));
Assert(receiver.State is {Map:null, Alive:false, Latest:null, Feedback:null}, "loss of local eligibility");
using (var invalid = new MemoryStream(new byte[]{0xff,0xff,0xff,0x7f}))
{
    try { await Wire.Read(invalid, 1, default); throw new Exception(); }
    catch (InvalidDataException) { Console.WriteLine("PASS reject excessive frame size"); }
}
Assert(receiver.State.Score.Uncertain == 1 && receiver.State.Score.Rate == null, "death retained across map end");
var burst = new Receiver();
burst.Apply(Make(Kind.Map) with {Map="training"});
burst.Apply(Make(Kind.Spawn));
Packet Moving(Kind k, int tick) => Make(k,tick) with {Grounded=true,X=95,Weapon="test",MaxSpeed=200};
burst.Apply(Moving(Kind.Sample, 3));
burst.Apply(Moving(Kind.Shot, 3));
burst.Apply(Moving(Kind.Shot, 4));
burst.Apply(Moving(Kind.Sample, 5));
Assert(burst.State.Score.Bad == 1 && burst.State.Feedback?.Shot.Motion.Tick == 3 &&
    burst.State.Score.Last?.Verdict == PracticeHud.Core.Verdict.Excluded, "two shots without a display read");
if (args.Contains("--offline")) return;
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
    await Wait(() => host.State is {Map:null, Alive:false, Latest:null, Feedback:null},"silence timeout");
    await Wait(() => plugin.Current != null && plugin.Current != link,"reconnect");
    link = plugin.Current!;
    Begin();
    await Wait(() => host.State.Latest != null,"fresh sync");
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
