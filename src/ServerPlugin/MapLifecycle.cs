using PracticeHud.Transport;

namespace PracticeHud.ServerPlugin;

// This state must be usable after the engine has already torn down the map.
// In 0.3.1 reading Server.TickCount from OnMapEnd crashed CS2 in NativeAPI.GetTickCount.
internal sealed class MapLifecycle
{
    public string? Name { get; private set; }
    public int LastTick { get; private set; } = -1;

    public Packet? Observe(string name, int tick)
    {
        LastTick = tick;
        if (Name != null) return null;
        Name = name;
        return new Packet(Kind.Map, tick, Environment.TickCount64, name);
    }

    public Packet? End(Kind reason)
    {
        if (Name == null) return null;
        var terminal = new Packet(reason, LastTick, Environment.TickCount64);
        Name = null;
        LastTick = -1;
        return terminal;
    }
}
