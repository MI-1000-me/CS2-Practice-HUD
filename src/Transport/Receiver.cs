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
    internal DiagnosticLog? Log { get; }
    private readonly PracticeTrace? trace;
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
    internal Receiver(string name, string expectedPeer, ScoringRules? scoring = null, string? historyPath = null, DiagnosticLog? log = null)
    {
        Journal = new(historyPath);
        session = new(1280, Journal);
        Log = log;
        if (log != null)
        {
            trace = new(log);
            session.Settled += trace.Settled;
            log.Info("Storage", $"Loaded runs={Journal.Report.History.Count}", Journal.Warning == null ? "INFO" : "WARN");
            Journal.ArchiveCompleted += ok => log.Info("Storage", ok ? "History saved" : "History save failed", ok ? "INFO" : "ERROR");
        }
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
                Log?.Info("Transport", "Plugin connected");
                LastError = null;
                await Receive(pipe, stop);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                InvalidDataException or JsonException or OperationCanceledException)
            {
                if (!stop.IsCancellationRequested && LastError != ex.Message)
                    Log?.Info("Transport", $"Disconnected reason={ex.GetType().Name}", "WARN");
                LastError = ex.Message;
            }
            finally
            {
                peerPid = 0;
                Reset(LifeEnd.Disconnect, stop.IsCancellationRequested ? RunEnd.Exit : RunEnd.Interrupted, lostPipe: !stop.IsCancellationRequested);
            }
            if (!stop.IsCancellationRequested) await Task.Delay(250, stop);
        }
    }

    private void Reset(LifeEnd reason, RunEnd end = RunEnd.Interrupted, long? now = null, bool lostPipe = false)
    {
        session.EndLife(reason);
        if (Journal.Report.Current is { } run) trace?.End(run, reason, end, lostPipe);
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
            Apply(p, seq);
        }
    }

    internal void Apply(Packet p, long sequence = 0)
    {
        switch (p.Kind)
        {
            case Kind.Map when session.Map == null && !string.IsNullOrWhiteSpace(p.Map) && p.Map.Length <= 256:
                session.ConfirmLocalMap(p.Map);
                session.StartPractice();
                Journal.Begin(p.Map,p.Milliseconds);
                trace?.Begin(p, Journal.Report.Current!.Id, rules);
                break;
            case Kind.Spawn when session.Map != null:
                session.Spawn();
                trace?.Spawn(p);
                break;
            case Kind.Sample when session.Alive:
                var sample = new MotionSample(p.Tick, TimeSpan.FromMilliseconds(p.Milliseconds),
                    new(p.X, p.Y, p.Z), p.Grounded);
                if (!session.Accept(sample)) throw new InvalidDataException("Invalid sample");
                trace?.Sample(p, sequence, sample);
                break;
            case Kind.Shot when session.Alive && !string.IsNullOrWhiteSpace(p.Weapon):
                var motion = new MotionSample(p.Tick, TimeSpan.FromMilliseconds(p.Milliseconds),
                    new(p.X, p.Y, p.Z), p.Grounded);
                var active = rules;
                var decision = new Cs2WeaponAccuracyModel(active).Evaluate(p.Weapon, p.MaxSpeed, p.Telemetry);
                var shot = new Shot(motion, p.Weapon, decision.Limit, decision.Source, active.Policy, p.Telemetry);
                session.Fire(shot);
                trace?.Fire(p, shot, sequence);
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
