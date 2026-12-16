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
