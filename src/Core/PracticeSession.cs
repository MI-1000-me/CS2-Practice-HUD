namespace PracticeHud.Core;

public enum PracticeState { Idle, Running, Interrupted }
public enum LifeEnd { Death, MapEnd, Disconnect }
public sealed record EndedLife(LifeEnd Reason, MotionSample[] Samples);

// One instance per desktop processing loop. Only accept confirmed local sessions.
// The caller owns result storage and decides when to start a new practice.
public sealed class PracticeSession
{
    private readonly MotionHistory history;
    private readonly ShotAnalysis analysis;
    private readonly List<Assessment> records = new();
    public PracticeSession(int capacity, PracticeJournal? journal = null)
    {
        history = new(capacity);
        analysis = new(history);
        if (journal == null) analysis.Settled += records.Add;
        else analysis.Settled += journal.Add;
    }
    public event Action<Assessment> Settled
    {
        add => analysis.Settled += value;
        remove => analysis.Settled -= value;
    }
    public Score Score => analysis.Score;
    public Assessment? Feedback => analysis.Feedback;
    public IReadOnlyList<Assessment> Records => records.AsReadOnly();
    public void Fire(Shot shot)
    {
        if (Alive && Practice == PracticeState.Running) analysis.Fire(shot);
    }
    public string? Map { get; private set; }
    public bool Alive { get; private set; }
    public PracticeState Practice { get; private set; }
    public MotionSample? Latest => history.Latest;

    public void ConfirmLocalMap(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Map != null && Map != name)
            throw new InvalidOperationException("End the current map before switching.");
        if (Map == null) analysis.ResetScore();
        Map = name;
    }

    public void Spawn() => Alive = Map != null;
    public void StartPractice()
    {
        if (Map != null) Practice = PracticeState.Running;
    }
    public void StopPractice()
    {
        Practice = PracticeState.Idle;
        analysis.End(false);
        history.Clear();
    }

    public bool Accept(MotionSample sample)
    {
        if (!Alive || !history.TryAppend(sample)) return false;
        analysis.Observe(sample);
        return true;
    }
    public MotionSample[] ReadRecent(TimeSpan duration) => history.ReadRecent(duration);

    public EndedLife? EndLife(LifeEnd reason)
    {
        if (!Enum.IsDefined(reason)) throw new ArgumentOutOfRangeException(nameof(reason));
        EndedLife? ended = Alive ? new(reason, history.ReadRecent(TimeSpan.FromSeconds(10))) : null;
        analysis.End(reason == LifeEnd.Death);
        Alive = false;
        history.Clear();
        if (reason != LifeEnd.Death)
        {
            Map = null;
            if (reason == LifeEnd.MapEnd) Practice = PracticeState.Idle;
            else if (Practice == PracticeState.Running) Practice = PracticeState.Interrupted;
        }
        return ended;
    }
}
