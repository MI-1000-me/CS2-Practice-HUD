using System.Numerics;

namespace PracticeHud.Core;

// Time is monotonic within one life. The transport chooses its source.
public readonly record struct MotionSample(long Tick, TimeSpan Time, Vector3 Velocity, bool Grounded)
{
    public double Speed => Math.Sqrt((double)Velocity.X * Velocity.X + (double)Velocity.Y * Velocity.Y);
}

// Owned by the processing loop. UI code must not read this mutable buffer directly.
public sealed class MotionHistory
{
    private static readonly TimeSpan Retention = TimeSpan.FromSeconds(10);
    private readonly MotionSample[] slots;
    private int next;

    public MotionHistory(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        slots = new MotionSample[capacity];
    }

    public int Count { get; private set; }
    public MotionSample? Latest => Count == 0 ? null : At(Count - 1);

    // Index zero is always the oldest valid sample.
    internal MotionSample At(int index) => slots[(next + slots.Length - Count + index) % slots.Length];

    public bool TryAppend(MotionSample sample)
    {
        if (sample.Time < TimeSpan.Zero || sample.Tick < 0 ||
            !float.IsFinite(sample.Velocity.X) || !float.IsFinite(sample.Velocity.Y) ||
            !float.IsFinite(sample.Velocity.Z)) return false;
        if (Latest is { } last && (sample.Tick <= last.Tick || sample.Time < last.Time))
            return false;

        while (Count > 0 && sample.Time - At(0).Time >= Retention) Count--;
        slots[next] = sample;
        next = (next + 1) % slots.Length;
        Count = Math.Min(Count + 1, slots.Length);
        return true;
    }

    // Return an independent, chronological copy of (latest - duration, latest].
    public MotionSample[] ReadRecent(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero || duration > Retention)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (Latest is not { } last) return [];
        int start = Count - 1;
        while (start > 0 && last.Time - At(start - 1).Time < duration) start--;
        var copy = new MotionSample[Count - start];
        for (int i = 0; i < copy.Length; i++) copy[i] = At(start + i);
        return copy;
    }

    public void Clear() => (next, Count) = (0, 0);
}
