using System.Diagnostics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.UserMessages;
using Microsoft.Extensions.Logging;
using PracticeHud.ServerPlugin;

namespace PracticeHud.Diagnostics;

public sealed class AccuracyProbe : BasePlugin
{
    public override string ModuleName => "Practice HUD Diagnostics";
    public override string ModuleVersion => "0.1.2";
    private readonly CaptureSession session=new(Folder);
    private Recording? recording => session.Current;
    private bool ending => session.Ending;
    private int slot=-1, tick=-1, messageId=-1;
    private long nextCheck;
    private string? map;
    private static readonly string Folder=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CS2PracticeHud","Diagnostics");

    public override void Load(bool hotReload)
    {
        using var proc=Process.GetCurrentProcess();
        if(!PracticeAddress.CanActivate(proc.ProcessName,Environment.GetCommandLineArgs())) return;
        AddCommand("css_diag_start","Start a local accuracy capture",Start);
        AddCommand("css_diag_status","Show diagnostic coverage",Status);
        AddCommand("css_diag_stop","Stop and save local CSV",Stop);
        RegisterListener<Listeners.OnMapStart>(_=>session.MapStart());
        RegisterListener<Listeners.OnMapEnd>(session.MapEnd);
        RegisterListener<Listeners.OnTick>(Tick);
        RegisterEventHandler<EventWeaponFire>(Fire);
        RegisterEventHandler<EventBulletDamage>(Damage);
        try
        {
            int id=UserMessage.FindIdByName("CMsgTEFireBullets");
            if(id>0)
            {
                HookUserMessage(id,Message,HookMode.Pre);
                messageId=id;
            }
        }
        catch(Exception ex){ Logger.LogWarning("Fire message unavailable: {Type}",ex.GetType().Name); }
        Logger.LogInformation("Diagnostics idle, message={Id}. Use css_diag_start in local practice.",messageId);
    }

    public override void Unload(bool hotReload)
    {
        session.Unload();
    }

    private static bool DesktopRunning()
    {
        var hosts=Process.GetProcessesByName("PracticeHud.Desktop");
        foreach(var host in hosts) host.Dispose();
        return hosts.Length!=0;
    }

    private static CCSPlayerController? Local()
    {
        CCSPlayerController? local=null;
        foreach(var p in Utilities.GetPlayers())
        {
            if(!p.IsValid || p.IsBot || p.IsHLTV) continue;
            if(local!=null || !PracticeAddress.IsLoopback(p.IpAddress,out _)) return null;
            local=p;
        }
        return local;
    }

    private bool Allowed(CCSPlayerController? caller) =>
        !ending && Local() is { } local && (caller==null || caller.Slot==local.Slot);

    private void Start(CCSPlayerController? caller,CommandInfo cmd)
    {
        if(!Allowed(caller)) { if(caller==null) cmd.ReplyToCommand("[Diag] 请先进入本地练习地图，确保只有一名本机玩家"); return; }
        if(session.Busy) { Status(caller,cmd); return; }
        if(DesktopRunning()){cmd.ReplyToCommand("[Diag] 请先从托盘退出正式 HUD"); return;}
        var local=Local();
        if(local==null || string.IsNullOrWhiteSpace(Server.MapName)) return;
        slot=local.Slot;
        map=Server.MapName;
        tick=Server.TickCount;
        nextCheck=Environment.TickCount64+1000;
        session.Start();
        cmd.ReplyToCommand($"[Diag] 记录开始。FireBullets ID={messageId} (-1 表示不可用)");
    }

    private void Status(CCSPlayerController? caller,CommandInfo cmd)
    {
        if(!Allowed(caller)) return;
        var text=session.Status;
        cmd.ReplyToCommand($"[Diag] {text}");
    }

    private void Stop(CCSPlayerController? caller,CommandInfo cmd)
    {
        if(!Allowed(caller)) return;
        Finish("manual");
        Status(caller,cmd);
    }

    private void Finish(string reason) => session.Finish(reason);

    private void Tick()
    {
        if(ending || recording==null) return;
        try
        {
            var now=Server.TickCount;
            if(now<tick || map!=Server.MapName || Local()?.Slot!=slot){ Finish("inactive"); return; }
            tick=now;
            if(Environment.TickCount64>=nextCheck)
            {
                nextCheck=Environment.TickCount64+1000;
                if(DesktopRunning()) Finish("desktop");
            }
        }
        catch(Exception){ Finish("environment-error"); }
    }

    private HookResult Capture(Func<CCSPlayerController,CCSPlayerPawn,Sample?> read)
    {
        if(ending || recording is not { } active) return HookResult.Continue;
        try
        {
            var player=Local();
            if(player==null || player.Slot!=slot || Server.MapName!=map){ Finish("inactive"); return HookResult.Continue; }
            if(player.PlayerPawn.Value is { IsValid:true } pawn && read(player,pawn) is { } sample &&
               !active.Add(sample)) Finish("capacity");
        }
        catch(Exception ex)
        {
            if(++active.Errors==1) Logger.LogWarning("Diagnostic read failed: {Type}",ex.GetType().Name);
            Finish("read-error");
        }
        return HookResult.Continue;
    }

    private HookResult Fire(EventWeaponFire e,GameEventInfo _) => Capture((player,pawn)=>{
        if(e.Userid is not { IsValid:true } shooter || shooter.Slot!=player.Slot ||
            pawn.WeaponServices?.ActiveWeapon.Value is not { IsValid:true } active) return null;
        var gun=active.As<CCSWeaponBase>();
        var data=gun.VData;
        if(data==null || data.WeaponType is not (CSWeaponType.WEAPONTYPE_PISTOL or
            CSWeaponType.WEAPONTYPE_SUBMACHINEGUN or CSWeaponType.WEAPONTYPE_RIFLE or
            CSWeaponType.WEAPONTYPE_SHOTGUN or CSWeaponType.WEAPONTYPE_SNIPER_RIFLE or
            CSWeaponType.WEAPONTYPE_MACHINEGUN)) return null;
        int mode=(int)gun.WeaponMode;
        float? Read(ReadOnlySpan<float> values) => (uint)mode<values.Length && float.IsFinite(values[mode]) ? values[mode] : null;
        var v=pawn.AbsVelocity;
        var m=pawn.MovementServices?.As<CCSPlayer_MovementServices>();
        var weapon=e.Weapon;
        if(string.IsNullOrEmpty(weapon) || !weapon.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')) weapon="unknown";
        return new Sample(Source.Fire,tick,pawn.EntityHandle.Raw,Environment.TickCount64,
            weapon,mode,Read(data.MaxSpeed.Values),v?.X,v?.Y,v?.Z,
            (pawn.Flags&1u)!=0 && pawn.MoveType==MoveType_t.MOVETYPE_WALK,
            m?.DuckAmount,m?.Ducked,m?.Ducking,pawn.IsScoped,gun.AccuracyPenalty,
            Read(data.InaccuracyStand.Values),Read(data.InaccuracyCrouch.Values),Read(data.InaccuracyMove.Values),
            Recoil:gun.FlRecoilIndex);
    });

    private HookResult Message(UserMessage msg) => Capture((player,pawn)=>{
        var active=recording!;
        uint? shooter=null;
        try { if(msg.HasField("player")) shooter=msg.ReadUInt("player"); }
        catch(Exception) { active.ReadFailures++; } // Keep the text fallback for unsupported API versions.
        var sample=FireMessage.Parse(msg.DebugString,pawn.EntityHandle.Raw,tick,Environment.TickCount64,
            player.EntityHandle.Raw,shooter,out var identity);
        active.ObserveIdentity(identity);
        return sample;
    });

    private HookResult Damage(EventBulletDamage e,GameEventInfo _) => Capture((player,pawn)=>{
        if(e.Attacker is not { IsValid:true } attacker || attacker.Slot!=player.Slot) return null;
        // Typed event getters may supply zero defaults. Keep these separate from protobuf evidence.
        return new Sample(Source.Damage,tick,pawn.EntityHandle.Raw,Environment.TickCount64,
            Total:e.InaccuracyTotal,Move:e.InaccuracyMove,Air:e.InaccuracyAir,AttackTick:e.AttackTickCount,
            Fraction:e.AttackTickFrac,Recoil:e.RecoilIndex,InAir:e.InAir);
    });
}
