using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using PracticeHud.Shared;

namespace PracticeHud.ServerPlugin;

public sealed class PracticeHudPlugin : BasePlugin
{
    public override string ModuleName => "CS2 Practice HUD telemetry";
    public override string ModuleVersion => "0.1.2";
    public override string ModuleAuthor => "CS2 Practice HUD";

    private readonly ConcurrentQueue<GameMessage> _outbox = new();
    private CancellationTokenSource? _stop;
    private Task? _writer;
    private volatile bool _connected;
    private static readonly bool InClient = IsClient();
    private string _session = Guid.NewGuid().ToString("N");
    private long _sequence;
    private long _lastTick;
    private GameMessage? _lastSample;
    private string? _lastStatus;
    private long _nextStatus;

    private void Status(string status)
    {
        var now = Environment.TickCount64;
        if (status == _lastStatus || now < _nextStatus) return;
        _lastStatus = status;
        _nextStatus = now + 1000;
        Logger.LogInformation("PracticeHud state={State}", status);
    }

    public override void Load(bool hotReload)
    {
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _writer = Task.Run(() => WriteLoop(token));
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterEventHandler<EventWeaponFire>(OnWeaponFire);
        Logger.LogInformation("PracticeHud {Version} client={Client} hotReload={Reload}", ModuleVersion, InClient, hotReload);
    }

    public override void Unload(bool hotReload)
    {
        _stop?.Cancel();
        _stop?.Dispose();
        _stop = null;
    }

    private static bool IsClient()
    {
        using var process = Process.GetCurrentProcess();
        return process.ProcessName.Equals("cs2",StringComparison.OrdinalIgnoreCase)
            && !Environment.GetCommandLineArgs().Contains("-dedicated", StringComparer.OrdinalIgnoreCase);
    }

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

    private void EndSession()
    {
        if (_lastSample == null) return;
        _lastSample = null;
        _outbox.Clear();
        if (_connected) Enqueue(NewMessage("disconnect",_lastTick,0,false,"","") with {LocalPractice=false});
        _session = Guid.NewGuid().ToString("N");
    }

    private void OnTick()
    {
        if (!InClient || !_connected) { Status(InClient ? "host-disconnected" : "not-listen-client"); EndSession(); return; }
        var tick = Server.TickCount;
        if (tick < _lastTick) EndSession();
        if (tick == _lastTick) return;
        _lastTick = tick;
        var player = LocalPlayer(out var state);
        if (player == null) { Status(state); EndSession(); return; }
        if (player.PlayerPawn.Value is not { IsValid: true } pawn || pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
        { Status("waiting-alive-pawn"); EndSession(); return; }
        var v = pawn.AbsVelocity;
        if (v is null) { Status("velocity-unavailable"); EndSession(); return; }
        Status(state);
        var speed = Math.Sqrt(v.X * v.X + v.Y * v.Y);
        var grounded = (pawn.Flags & 1u) != 0 && pawn.MoveType == MoveType_t.MOVETYPE_WALK;
        var sample = NewMessage("speed_sample", tick, speed, grounded, "", player.SteamID.ToString());
        _lastSample = sample;
        Enqueue(sample);
        if (tick % 64 == 0) Enqueue(sample with { Kind = "heartbeat" });
    }

    private HookResult OnWeaponFire(EventWeaponFire e, GameEventInfo info)
    {
        if (!_connected || !InClient || _lastSample == null) return HookResult.Continue;
        var player = e.Userid;
        if (player is null || !player.IsValid || player.IsBot || LocalPlayer(out _)?.Slot != player.Slot)
            return HookResult.Continue;
        var pawn = player.PlayerPawn.Value;
        if (pawn is null || !pawn.IsValid || pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
            return HookResult.Continue;
        var v = pawn.AbsVelocity;
        if (v is null) return HookResult.Continue;
        var speed = Math.Sqrt(v.X * v.X + v.Y * v.Y);
        var active = pawn.WeaponServices?.ActiveWeapon.Value;
        if (active is not { IsValid: true }) return HookResult.Continue;
        var item = active.As<CCSWeaponBase>();
        var data = item.VData;
        if (data == null || data.WeaponType is not (CSWeaponType.WEAPONTYPE_PISTOL or
            CSWeaponType.WEAPONTYPE_SUBMACHINEGUN or CSWeaponType.WEAPONTYPE_RIFLE or
            CSWeaponType.WEAPONTYPE_SHOTGUN or CSWeaponType.WEAPONTYPE_SNIPER_RIFLE or
            CSWeaponType.WEAPONTYPE_MACHINEGUN)) return HookResult.Continue;
        var mode = (int)item.WeaponMode;
        var speeds = data.MaxSpeed.Values;
        var maximum = (uint)mode < (uint)speeds.Length ? speeds[mode] : 0;
        var shot = NewMessage("shot", Server.TickCount, speed,
            (pawn.Flags & 1u) != 0 && pawn.MoveType == MoveType_t.MOVETYPE_WALK,
            e.Weapon ?? "", player.SteamID.ToString()) with {
            MaxSpeed = float.IsFinite(maximum) && maximum > 0 ? maximum : 0 };
        if (_lastSample is { } previous && previous.Tick <= shot.Tick)
            Enqueue(previous with { Kind = "pre_shot_sample" });
        Enqueue(shot);
        return HookResult.Continue;
    }

    private GameMessage NewMessage(string kind, long tick, double speed, bool grounded, string weapon, string player)
        => new(Protocol.Version, kind, _session, Interlocked.Increment(ref _sequence),
            tick, Server.CurrentTime, speed, grounded, weapon, player, true, DateTime.UtcNow.Ticks);

    private void Enqueue(GameMessage message)
    {
        if (_outbox.Count > 1024) _outbox.TryDequeue(out _);
        _outbox.Enqueue(message);
    }

    private async Task WriteLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", Protocol.PipeName, PipeDirection.Out, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(1000, token);
                _outbox.Clear();
                _connected = true;
                await using var writer = new StreamWriter(pipe) { AutoFlush = true };
                while (pipe.IsConnected && !token.IsCancellationRequested)
                {
                    if (_outbox.TryDequeue(out var message))
                        await writer.WriteLineAsync(JsonSerializer.Serialize(message));
                    else
                        await Task.Delay(5, token);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception) { _connected = false; try { await Task.Delay(500, token); } catch (OperationCanceledException) { break; } }
            finally { _connected=false; }
        }
    }
}
