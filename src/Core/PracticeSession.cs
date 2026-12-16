namespace PracticeHud.Core;

public enum PracticeState { Idle, Running, Interrupted }
public enum LifeEnd { Death, MapEnd, Disconnect }
public sealed record EndedLife(LifeEnd Reason, MotionSample[] Samples);

// One instance per desktop processing loop. Only accept confirmed local sessions.
// The caller owns result storage and decides when to start a new practice.
public sealed class PracticeSession(int capacity)
{
    private readonly MotionHistory history = new(capacity);
    public string? Map { get; private set; }
    public bool Alive { get; private set; }
    public PracticeState Practice { get; private set; }
    public MotionSample? Latest => history.Latest;

    public void ConfirmLocalMap(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Map != null && Map != name)
            throw new InvalidOperationException("End the current map before switching.");
        Map = name;
    }

    public void Spawn() => Alive = Map != null;
    public void StartPractice()
    {
        if (Map != null) Practice = PracticeState.Running;
    }
    public void StopPractice() => Practice = PracticeState.Idle;
    public bool Accept(MotionSample sample) => Alive && history.TryAppend(sample);
    public MotionSample[] ReadRecent(TimeSpan duration) => history.ReadRecent(duration);

    public EndedLife? EndLife(LifeEnd reason)
    {
        if (!Enum.IsDefined(reason)) throw new ArgumentOutOfRangeException(nameof(reason));
        EndedLife? ended = Alive ? new(reason, history.ReadRecent(TimeSpan.FromSeconds(10))) : null;
        Alive = false;
        history.Clear();
        if (reason != LifeEnd.Death)
        {
            Map = null;
            if (reason == LifeEnd.MapEnd) StopPractice();
            else if (Practice == PracticeState.Running) Practice = PracticeState.Interrupted;
        }
        return ended;
    }
}
