using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PracticeHud.Diagnostics;

internal enum Source { Fire, Message, Damage }
internal sealed record Sample(Source Source, int Tick, uint Pawn, long Ms,
    string? Weapon=null, int? Mode=null, float? MaxSpeed=null,
    float? X=null, float? Y=null, float? Z=null, bool? Ground=null, float? Duck=null,
    bool? Ducked=null, bool? Ducking=null, bool? Scoped=null, float? Penalty=null,
    float? StandBase=null, float? CrouchBase=null, float? MoveBase=null,
    float? Total=null, float? Spread=null, float? Move=null, float? Air=null,
    int? AttackTick=null, float? Fraction=null, int? MessageTick=null,
    float? Recoil=null, bool? Extra=null, bool? InAir=null)
{
    public double? Speed => X is float x && Y is float y ? Math.Sqrt((double)x*x+(double)y*y) : null;
}

// Only retain numeric fields printed by protobuf. Missing fields must never become zeros.
// DebugString is diagnostic text, not a stable wire contract. Do not persist the raw message.
internal static class FireMessage
{
    private static readonly Regex Fields = new(
        @"(?m)^[ \t]*(\w+)[ \t]*:[ \t]*([^\s{}]+)", RegexOptions.CultureInvariant);
    private static readonly Regex Extra = new(@"(?m)^[ \t]*extra\s*\{",RegexOptions.CultureInvariant);

    internal enum Identity { Pawn, Controller, Missing, Invalid, Conflict, PawnIndexOnly, ControllerIndexOnly, Other, Oversize }

    // CS2 SDK public/entityhandle.h: CEHandleNetworkableInt carries 14 index + 10 serial bits.
    // v0.1.1 compared local Raw directly. Odd serials even changed the apparent 15-bit index.
    private const uint NetworkIndexMask = 0x3fff;
    private static uint? NetworkHandle(uint raw)
    {
        uint index = raw & 0x7fff; // CounterStrikeSharp Utilities.MaxEntityBits = 15
        if (index == 0 || index > NetworkIndexMask) return null;
        return index | (((raw >> 15) & 0x3ff) << 14);
    }

    public static Sample? Parse(string text, uint localPawn, int tick, long ms) =>
        Parse(text, localPawn, tick, ms, null, null, out _);

    public static Sample? Parse(string text, uint localPawn, int tick, long ms,
        uint? controller, uint? typedPlayer, out Identity identity)
    {
        identity = Identity.Oversize;
        if (text.Length > 16384) return null;
        var values = new Dictionary<string,string>();
        foreach (Match m in Fields.Matches(text))
        {
            string key=m.Groups[1].Value;
            if (key=="player" && values.ContainsKey(key)) { identity=Identity.Conflict; return null; }
            values[key]=m.Groups[2].Value;
        }
        uint? shooter=typedPlayer;
        if (values.TryGetValue("player",out var token))
        {
            if (!uint.TryParse(token,NumberStyles.None,CultureInfo.InvariantCulture,out var parsed))
            { identity=Identity.Invalid; return null; }
            if (shooter.HasValue && shooter!=parsed) { identity=Identity.Conflict; return null; }
            shooter=parsed;
        }
        if (shooter is not uint id) { identity=Identity.Missing; return null; }
        if (id >= 0xffffff || (id & NetworkIndexMask)==0 || NetworkHandle(localPawn) is not uint netPawn)
        { identity=Identity.Invalid; return null; }
        uint? netController = controller is uint raw ? NetworkHandle(raw) : null;
        if (id==netPawn) identity=Identity.Pawn;
        else if (id==netController) identity=Identity.Controller;
        else
        {
            identity=((id^netPawn)&NetworkIndexMask)==0 ? Identity.PawnIndexOnly :
                netController is uint c && ((id^c)&NetworkIndexMask)==0 ? Identity.ControllerIndexOnly : Identity.Other;
            return null;
        }
        float? F(string key) => float.TryParse(values.GetValueOrDefault(key),NumberStyles.Float,
            CultureInfo.InvariantCulture,out var n) && float.IsFinite(n) ? n : null;
        int? I(string key) => int.TryParse(values.GetValueOrDefault(key),NumberStyles.Integer,
            CultureInfo.InvariantCulture,out var n) ? n : null;
        bool? B(string key) => bool.TryParse(values.GetValueOrDefault(key),out var b) ? b : null;
        bool extra=Extra.IsMatch(text);
        return new(Source.Message,tick,localPawn,ms,Mode:I("mode"),Scoped:B("player_scoped"),
            Total:F("inaccuracy"),Spread:F("spread"),Move:extra?F("inaccuracy_move"):null,
            Air:extra?F("inaccuracy_air"):null,AttackTick:extra?I("attack_tick_count"):null,
            Fraction:extra?F("attack_tick_frac"):null,MessageTick:I("tick"),Recoil:F("recoil_index"),
            Extra:extra,InAir:B("player_inair"));
    }
}

internal sealed class Recording
{
    internal const int Capacity=8192;
    internal readonly List<Sample> Events=new();
    public int Fires {get;private set;}
    public int Messages {get;private set;}
    public int Damage {get;private set;}
    public int WithMove {get;private set;}
    public int Errors {get;set;}
    private readonly Dictionary<FireMessage.Identity,int> identities=new();
    public int Unidentified {get;private set;}
    public int ReadFailures {get;set;}
    public void ObserveIdentity(FireMessage.Identity identity)
    {
        identities[identity]=identities.GetValueOrDefault(identity)+1;
        if(identity is not (FireMessage.Identity.Pawn or FireMessage.Identity.Controller)) Unidentified++;
    }
    public string Summary => $"fire={Fires} msg={Messages} msg_move={WithMove} damage={Damage} unidentified={Unidentified} errors={Errors} read_fail={ReadFailures} " +
        string.Join(" ",identities.Select(p=>$"id_{p.Key}={p.Value}"));

    public bool Add(Sample s)
    {
        if (Events.Count>=Capacity) return false;
        Events.Add(s);
        if(s.Source==Source.Fire) Fires++;
        if(s.Source==Source.Damage) Damage++;
        if(s.Source==Source.Message) { Messages++; if(s.Move.HasValue) WithMove++; }
        return Events.Count<Capacity;
    }

    // One row per callback. Use receipt ticks for matching, never assume attack_tick == receipt_tick.
    // A duplicate or two possible shots must not inflate measured coverage.
    public string Write(TextWriter output)
    {
        var shots=Events.Where(e=>e.Source==Source.Fire).Select((s,i)=>(Shot:s,Id:i+1)).ToArray();
        var index=shots.ToLookup(s=>(s.Shot.Pawn,s.Shot.Tick));
        int[] ids=new int[Events.Count];
        var counts=new Dictionary<(int,Source),int>();
        int number=0;
        for(int i=0;i<Events.Count;i++)
        {
            var e=Events[i];
            if(e.Source==Source.Fire) { ids[i]=++number; continue; }
            int match=0;
            for(int delta=-1;delta<=1;delta++)
            foreach(var candidate in index[(e.Pawn,e.Tick+delta)])
            {
                if(Math.Abs(e.Ms-candidate.Shot.Ms)>100) continue;
                match=match==0 ? candidate.Id : -1;
            }
            ids[i]=match;
            if(match>0) counts[(match,e.Source)]=counts.GetValueOrDefault((match,e.Source))+1;
        }
        output.WriteLine("source,shot,match,last_observed_tick,elapsed_ms,weapon,mode,max_speed,vx,vy,vz,speed,grounded,duck_amount,ducked,ducking,scoped,accuracy_penalty,stand_base,crouch_base,move_base,inaccuracy,spread,move,air,attack_tick,attack_frac,message_tick,recoil,extra,in_air");
        int unique=0,move=0,damage=0;
        for(int i=0;i<Events.Count;i++)
        {
            var e=Events[i];
            int id=ids[i];
            string match=e.Source==Source.Fire?"anchor":id<0?"ambiguous":id==0?"unmatched":
                counts[(id,e.Source)]>1?"multiple":"unique";
            if(match=="unique" && e.Source==Source.Message){unique++; if(e.Move.HasValue) move++;}
            if(match=="unique" && e.Source==Source.Damage) damage++;
            object?[] fields=[e.Source,id>0?id:null,match,e.Tick,e.Ms-Events[0].Ms,e.Weapon,e.Mode,e.MaxSpeed,
                e.X,e.Y,e.Z,e.Speed,e.Ground,e.Duck,e.Ducked,e.Ducking,e.Scoped,e.Penalty,e.StandBase,
                e.CrouchBase,e.MoveBase,e.Total,e.Spread,e.Move,e.Air,e.AttackTick,e.Fraction,e.MessageTick,
                e.Recoil,e.Extra,e.InAir];
            output.WriteLine(string.Join(",",fields.Select(v=>Convert.ToString(v,CultureInfo.InvariantCulture))));
        }
        return $"{Summary} unique_msg={unique}/{Fires} unique_move={move}/{Fires} unique_damage={damage}/{Fires}";
    }

    public string Save(string folder,string reason)
    {
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,$"diag-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        string result;
        using(var stream=new FileStream(path+".csv",FileMode.CreateNew,FileAccess.Write,FileShare.Read))
        using(var output=new StreamWriter(stream,new UTF8Encoding(true))) result=Write(output);
        File.WriteAllText(path+".txt",$"{reason} {result}\n");
        return $"{reason} {result} {path}.csv";
    }
}

// This entire path is managed. Reading Server.TickCount at OnMapEnd previously crashed CS2.
// The writer owns the detached recording and never invokes engine or plugin APIs.
internal sealed class CaptureSession(string folder)
{
    public Recording? Current {get;private set;}
    public bool Ending {get;private set;}
    private Task<string>? saving;
    public bool Busy => Current!=null || saving is { IsCompleted:false };
    public string Status => Current?.Summary ?? (saving==null ? "idle" :
        saving.IsCompletedSuccessfully ? saving.Result : "正在保存");

    public void Start()
    {
        if (!Ending && !Busy) Current=new Recording();
    }
    public void MapEnd() { Ending=true; Finish("map-end"); }
    public void MapStart() { Finish("map-start"); Ending=false; }
    public void Unload()
    {
        Ending=true;
        Finish("unload");
        saving?.Wait(TimeSpan.FromSeconds(2));
    }

    public void Finish(string reason)
    {
        if(Current is not { } done) return;
        Current=null;
        saving=Task.Run(()=>{
            try { return done.Save(folder,reason); }
            catch(Exception ex) { return $"保存失败 {ex.GetType().Name}"; }
        });
    }
}
