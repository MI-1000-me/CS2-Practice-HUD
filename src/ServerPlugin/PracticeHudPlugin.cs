using System.Diagnostics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using PracticeHud.Transport;
using Microsoft.Extensions.Logging;

namespace PracticeHud.ServerPlugin;

public sealed class PracticeHudPlugin : BasePlugin
{
    public override string ModuleName => "CS2 Practice HUD telemetry v3";
    public override string ModuleVersion => "0.3.2";
    public override string ModuleAuthor => "CS2 Practice HUD";
    private readonly Publisher publisher = new();
    private readonly CancellationTokenSource stop = new();
    private Publisher.Connection? link;
    private readonly MapLifecycle map = new();
    private int slot = -1;
    private bool alive, ending;
    private long heartbeat;

    public override void Load(bool hotReload)
    {
        using var process = Process.GetCurrentProcess();
        if (!PracticeAddress.CanActivate(process.ProcessName, Environment.GetCommandLineArgs()))
        {
            Logger.LogWarning("Practice HUD disabled. Requires a local CS2 client launched with -insecure.");
            return;
        }
        Logger.LogInformation("Practice HUD {Version} (v3) ready. Waiting for desktop and local practice.", ModuleVersion);
        RegisterListener<Listeners.OnMapStart>(_ => { End(Kind.MapEnd); ending = false; });
        RegisterListener<Listeners.OnMapEnd>(OnMapEnd);
        RegisterListener<Listeners.OnTick>(Tick);
        RegisterEventHandler<EventPlayerDeath>((e, info) =>
        {
            if (!ending && map.Name != null && e.Userid is { IsValid:true, IsBot:false } player && player.Slot == slot) SetAlive(false);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((e, info) =>
        {
            if (!ending && map.Name != null && e.Userid is { IsValid:true, IsBot:false } player && player.Slot == slot &&
                LocalPlayer(out _)?.Slot == slot) SetAlive(true);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventWeaponFire>(Shot);
        _ = Task.Run(() => publisher.Run(stop.Token));
    }

    public override void Unload(bool hotReload) => stop.Cancel();

    private static CCSPlayerController? LocalPlayer(out string state)
    {
        state = "no-human";
        CCSPlayerController? local = null;
        foreach (var player in Utilities.GetPlayers())
        {
            if (!player.IsValid || player.IsBot || player.IsHLTV) continue;
            if (local != null) { state = "multiple-humans"; return null; }
            var address = player.IpAddress;
            if (!PracticeAddress.IsLoopback(address, out state)) return null;
            local = player;
        }
        return local;
    }

    private void OnMapEnd()
    {
        // 地图销毁时再读 Server.TickCount 曾导致原生访问冲突。这里只使用托管缓存。
        ending = true;
        End(Kind.MapEnd);
    }

    private void Notify(Kind kind) =>
        link?.Send(new Packet(kind, map.LastTick, Environment.TickCount64));

    private void End(Kind reason)
    {
        var terminal = map.End(reason);
        alive = false;
        slot = -1;
        heartbeat = 0;
        if (terminal != null) link?.Send(terminal);
    }

    private void SetAlive(bool value)
    {
        if (map.Name == null || alive == value) return;
        alive = value;
        Notify(value ? Kind.Spawn : Kind.Death);
    }

    private void Tick()
    {
        var current = publisher.Current;
        if (current != link)
        {
            link = null;
            End(Kind.Inactive);
            link = current;
        }
        if (link == null || ending) return;
        int tick = Server.TickCount;
        if (tick == map.LastTick) return;
        var player = LocalPlayer(out _);
        var name = Server.MapName;
        if (player == null || tick < 0 || string.IsNullOrWhiteSpace(name))
        {
            End(Kind.Inactive);
            return;
        }
        if (map.Name != null && (tick < map.LastTick || map.Name != name)) End(Kind.MapEnd);
        if (map.Name != null && slot != player.Slot) End(Kind.Inactive);
        if (map.Observe(name, tick) is { } opened)
        {
            slot = player.Slot;
            link.Send(opened);
        }
        if (player.PlayerPawn.Value is not { IsValid:true } pawn ||
            pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
        {
            SetAlive(false);
            if (Environment.TickCount64 >= heartbeat)
            {
                Notify(Kind.Heartbeat);
                heartbeat = Environment.TickCount64 + 250;
            }
            return;
        }
        var v = pawn.AbsVelocity;
        if (v == null) { End(Kind.Inactive); return; }
        SetAlive(true);
        link.Send(new Packet(Kind.Sample, tick, Environment.TickCount64,
            X:v.X, Y:v.Y, Z:v.Z, Grounded:Grounded(pawn)));
    }

    private static bool Grounded(CCSPlayerPawn pawn) =>
        (pawn.Flags & 1u) != 0 && pawn.MoveType == MoveType_t.MOVETYPE_WALK;

    private HookResult Shot(EventWeaponFire e, GameEventInfo info)
    {
        if (ending || !alive || link == null || publisher.Current != link ||
            e.Userid is not { IsValid:true, IsBot:false } player || player.Slot != slot ||
            LocalPlayer(out _)?.Slot != slot || string.IsNullOrEmpty(e.Weapon))
            return HookResult.Continue;
        var pawn = player.PlayerPawn.Value;
        if (pawn == null || !pawn.IsValid || pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
            return HookResult.Continue;
        var v = pawn.AbsVelocity;
        if (v == null) return HookResult.Continue;
        var active = pawn.WeaponServices?.ActiveWeapon.Value;
        if (active is not { IsValid: true }) return HookResult.Continue;
        var item = active.As<CCSWeaponBase>();
        var data = item.VData;
        if (data == null || data.WeaponType is not (CSWeaponType.WEAPONTYPE_PISTOL or
            CSWeaponType.WEAPONTYPE_SUBMACHINEGUN or CSWeaponType.WEAPONTYPE_RIFLE or
            CSWeaponType.WEAPONTYPE_SHOTGUN or CSWeaponType.WEAPONTYPE_SNIPER_RIFLE or
            CSWeaponType.WEAPONTYPE_MACHINEGUN)) return HookResult.Continue;
        var mode = (int)item.WeaponMode;
        static float? Valid(float value) => float.IsFinite(value) && value >= 0 ? value : null;
        float? ReadMode(ReadOnlySpan<float> values) =>
            (uint)mode < (uint)values.Length ? Valid(values[mode]) : null;
        var maximum = ReadMode(data.MaxSpeed.Values) ?? 0;
        var telemetry = new PracticeHud.Core.WeaponTelemetry(mode, maximum,
            ReadMode(data.InaccuracyMove.Values), ReadMode(data.InaccuracyStand.Values),
            ReadMode(data.InaccuracyCrouch.Values), ReadMode(data.CycleTime.Values),
            Valid(item.AccuracyPenalty), Valid(data.RecoveryTimeStand),
            Valid(data.RecoveryTimeCrouch), Valid(item.FlRecoilIndex));
        link.Send(new Packet(Kind.Shot, Server.TickCount, Environment.TickCount64,
            X:v.X, Y:v.Y, Z:v.Z, Grounded:Grounded(pawn), Weapon:e.Weapon,
            MaxSpeed:maximum, Telemetry:telemetry));
        return HookResult.Continue;
    }
}
