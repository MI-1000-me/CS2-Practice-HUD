using System.IO.Pipes;
using System.Text.Json;
using PracticeHud.Core;

namespace PracticeHud.Transport;

public sealed record LiveState(string? Map, bool Alive, MotionSample? Latest, Packet? LastShot)
{
    public bool Fresh(long now) => Map != null && Alive && Latest is { } sample &&
        now - (long)sample.Time.TotalMilliseconds is >= 0 and < 400;
    public Score Score { get; init; } = new();
    public Assessment? Feedback { get; init; }
    public static readonly LiveState Offline = new(null, false, null, null);
}

// One background reader owns all mutable state. Consumers get immutable snapshots only.
public sealed class Receiver
{
    private readonly PracticeSession session;
    public PracticeJournal Journal { get; }
    private volatile LiveState state = LiveState.Offline;
    public LiveState State => state;
    private volatile int peerPid;
    public int PeerPid => peerPid;
    public volatile string? LastError;
    private readonly string pipeName;
    private readonly string peer;
    private volatile ScoringRules rules;
    public ScoringRules Rules { get => rules; set => rules = value; }
    public Receiver(ScoringRules? rules = null, string? historyPath = null) : this(Wire.Name, "cs2", rules, historyPath) { }
    internal Receiver(string name, string expectedPeer, ScoringRules? scoring = null, string? historyPath = null)
    {
        Journal = new(historyPath);
        session = new(1280, Journal);
        (pipeName, peer, rules) = (name, expectedPeer, scoring ?? new());
    }

    public async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                if (!Wire.CheckPeer(pipe, peer, out int pid)) throw new InvalidDataException();
                peerPid = pid;
                LastError = null;
                await Receive(pipe, stop);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                InvalidDataException or JsonException or OperationCanceledException) { LastError = ex.Message; }
            finally
            {
                peerPid = 0;
                Reset(LifeEnd.Disconnect, stop.IsCancellationRequested ? RunEnd.Exit : RunEnd.Interrupted);
            }
            if (!stop.IsCancellationRequested) await Task.Delay(250, stop);
        }
    }

    private void Reset(LifeEnd reason, RunEnd end = RunEnd.Interrupted, long? now = null)
    {
        session.EndLife(reason);
        if (reason == LifeEnd.Death) Journal.Groups.Break();
        else Journal.End(end,now);
        state = new(session.Map, false, null, null) { Score = session.Score };
    }

    internal async Task Receive(Stream pipe, CancellationToken stop)
    {
        long previous = -1;
        for (long seq = 1; ; seq++)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
            if (session.Map != null) deadline.CancelAfter(1000);
            var p = await Wire.Read(pipe, seq, deadline.Token);
            if (p.Milliseconds < previous || p.Tick < 0 ||
                Environment.TickCount64 - p.Milliseconds is < 0 or > Wire.MaxAgeMs)
                throw new InvalidDataException("Stale packet");
            previous = p.Milliseconds;
            Apply(p);
        }
    }

    internal void Apply(Packet p)
    {
        switch (p.Kind)
        {
            case Kind.Map when session.Map == null && !string.IsNullOrWhiteSpace(p.Map) && p.Map.Length <= 256:
                session.ConfirmLocalMap(p.Map);
                session.StartPractice();
                Journal.Begin(p.Map,p.Milliseconds);
                break;
            case Kind.Spawn when session.Map != null:
                session.Spawn();
                break;
            case Kind.Sample when session.Alive:
                if (!session.Accept(new MotionSample(p.Tick, TimeSpan.FromMilliseconds(p.Milliseconds),
                    new(p.X, p.Y, p.Z), p.Grounded))) throw new InvalidDataException("Invalid sample");
                break;
            case Kind.Shot when session.Alive && !string.IsNullOrWhiteSpace(p.Weapon):
                var motion = new MotionSample(p.Tick, TimeSpan.FromMilliseconds(p.Milliseconds),
                    new(p.X, p.Y, p.Z), p.Grounded);
                var active = rules;
                var decision = new Cs2WeaponAccuracyModel(active).Evaluate(p.Weapon, p.MaxSpeed, p.Telemetry);
                session.Fire(new Shot(motion, p.Weapon, decision.Limit, decision.Source, active.Policy, p.Telemetry));
                state = state with { LastShot = p, Score = session.Score, Feedback = session.Feedback };
                return;
            case Kind.Death when session.Map != null: Reset(LifeEnd.Death); return;
            case Kind.MapEnd: Reset(LifeEnd.MapEnd,RunEnd.MapEnd,p.Milliseconds); return;
            case Kind.Inactive: Reset(LifeEnd.Disconnect); return;
            case Kind.Heartbeat when session.Map != null && !session.Alive: return;
            default: throw new InvalidDataException("Invalid transition");
        }
        state = new(session.Map, session.Alive, session.Latest, state.LastShot)
            { Score = session.Score, Feedback = session.Feedback };
    }
}
