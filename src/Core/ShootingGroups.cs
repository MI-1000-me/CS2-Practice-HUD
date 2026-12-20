namespace PracticeHud.Core;

// Input events and shot callbacks share the local monotonic clock. Keep no input log on disk.
public sealed class ShootingGroups
{
    private readonly Queue<(long Time, long Press)> edges = new();
    private long serial, lastPress, lastShot = -1;
    private int group;
    private string? weapon;

    public void Mouse(bool down, long time)
    {
        lock (edges)
        {
            edges.Enqueue((time, down ? ++serial : 0));
            while (edges.Count > 128) edges.Dequeue();
        }
    }

    public void Break(bool newRun = false)
    {
        lock (edges)
        {
            edges.Clear();
            lastShot = -1;
            lastPress = 0;
            weapon = null;
            if (newRun) group = 0;
        }
    }

    public (int Group, bool Inferred) Match(string name, long time)
    {
        lock (edges)
        {
            long press = 0;
            bool changed = false;
            foreach (var edge in edges)
            {
                if (edge.Time > time) break;
                changed |= edge.Time > lastShot;
                press = edge.Press;
            }
            // Only infer nearby shots when no intervening button transition was observed.
            bool same = lastShot >= 0 && name == weapon && time >= lastShot &&
                (press != 0 ? press == lastPress : !changed && lastPress == 0 && time - lastShot < 250);
            if (!same) group++;
            lastPress = press;
            lastShot = time;
            weapon = name;
            return (group, press == 0);
        }
    }
}
