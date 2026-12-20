namespace PracticeHud.Core;

// Input events and shot callbacks share the local monotonic clock. Keep no input log on disk.
public sealed class ShootingGroups
{
    private readonly Queue<(long Time, long Serial, bool Down)> edges = new();
    private long serial, lastEdge, lastPress, lastShot = -1;
    private int group;
    private string? weapon;

    public void Mouse(bool down, long time)
    {
        lock (edges)
        {
            edges.Enqueue((time, ++serial, down));
            while (edges.Count > 128) edges.Dequeue();
        }
    }

    public void Break(bool newRun = false)
    {
        lock (edges)
        {
            edges.Clear();
            lastShot = -1;
            lastPress = lastEdge = 0;
            weapon = null;
            if (newRun) group = 0;
        }
    }

    public (int Group, bool Inferred) Match(string name, long time)
    {
        lock (edges)
        {
            long press = 0;
            // More than one edge may share a Windows message timestamp.
            long observed = 0;
            foreach (var edge in edges)
            {
                if (edge.Time > time) break;
                observed = edge.Serial;
                press = edge.Down ? edge.Serial : 0;
            }
            // Only infer nearby shots when no intervening button transition was observed.
            bool same = lastShot >= 0 && name == weapon && time >= lastShot &&
                (press != 0 ? press == lastPress : observed == lastEdge && lastPress == 0 && time - lastShot < 250);
            if (!same) group++;
            lastEdge = observed;
            lastPress = press;
            lastShot = time;
            weapon = name;
            return (group, press == 0);
        }
    }
}
