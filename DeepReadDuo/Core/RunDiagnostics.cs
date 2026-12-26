namespace DeepReadDuo.Core;

// Only this projection is serialized. Object IDs stay in the per-capture alias table.
public sealed record RunEntry(string Kind,string Detail,uint Code=0,string From="",string To="",long Value=0,int AgeMs=0);
public sealed record RunBatch(string Marker,int SchemaVersion,string CaptureId,long Frame,long AtMsFromStart,
    long AtUtcMs,string? LocalSlot,string? Boss,IReadOnlyList<RunEntry> Events);
public sealed record DriveSample(Planar Next,float Left,float Forward,uint MoveMode,float Reference);
public sealed record FieldObject(string Ref,uint Oid,float X,float Z,float Angle,uint Cast,float Remaining,
    float GroundX,float GroundZ,string Target);
public sealed record FieldSignal(uint Kind,uint Code,string Source,float X,float Z);
public sealed record RotationSample(uint Candidate,uint Action,uint NextGcd,string Target,string Rotation,string Reason,
    float? NativeGcd,float? EstimatedGcd,bool Corrected,float Remaining,float Ahead,long CallMs);
public sealed record FrameDetail(string Mode,uint Duty,bool InCombat,bool Loading,bool EventsActive,
    string? Selected,string Decision,bool Manual,DriveSample? Drive,string Travel,RotationSample? Rotation,
    IReadOnlyList<FieldObject>? Objects,IReadOnlyList<FieldSignal>? Signals,long? RotationAgeMs=null);

public sealed class RunDiagnostics
{
    private readonly Dictionary<ulong,string> aliases=new();
    private readonly Dictionary<string,(RunEntry entry,long when)> prior=new();
    private readonly List<RunEntry> pending=[];
    private readonly Dictionary<string,uint> hp=new();
    private long last;
    public bool Enabled {get;private set;}
    public int Dropped {get;private set;}
    public int Total {get;private set;}
    public void Reset(bool enabled)
    {
        Enabled=enabled; Dropped=Total=0; last=0;
        prior.Clear(); pending.Clear(); aliases.Clear(); hp.Clear();
    }
    public static int Amount(ushort value,byte high,byte flags)=>value+((flags&64)!=0?high*65536:0);
    public void Add(RunEntry e)
    {
        if(!Enabled) return;
        if(pending.Count>=256) { Dropped++; return; }
        pending.Add(e); Total++;
    }
    public void Change(string key,RunEntry e,long now,int repeat=0)
    {
        if(!Enabled) return;
        if(prior.TryGetValue(key,out var prev) && prev.entry==e && (repeat==0 || now-prev.when<repeat)) return;
        prior[key]=(e,now);
        Add(e);
    }
    public RunEntry[] Take()
    {
        var rows=pending.ToArray();pending.Clear();return rows;
    }
    public void Update(ObservationSnapshot s,ArenaFrame? frame)
    {
        if(!Enabled) return;
        if(last!=0 && s.CollectedAtMs-last>200) Add(new("gap","framework-ms",Value:s.CollectedAtMs-last));
        last=s.CollectedAtMs;
        if(s.Target is {} t) aliases[t.GameObjectId]="B";
        foreach(var p in s.Players)
        {
            if(!p.IsLocal && !s.Party.Valid) continue;
            var role=p.IsLocal?"L":"P";
            if(p.GameObjectId!=0) aliases[p.GameObjectId]=role;
            if(!p.IsVisible && p.IsAlive) continue;
            if(hp.TryGetValue(role,out var previous) && previous!=p.CurrentHp)
                Add(new("hp",p.IsAlive?"delta":"dead",p.CurrentHp,To:role,Value:(long)p.CurrentHp-previous));
            hp[role]=p.CurrentHp;
        }
        if(frame!=null)
            foreach(var actor in frame.Actors)
                if(actor.Id!=0 && aliases.Count<4096 && !aliases.ContainsKey(actor.Id)) aliases[actor.Id]="N"+aliases.Count;
    }
    public string Role(ulong id)=>id is 0 or 0xE0000000 ? "" : aliases.GetValueOrDefault(id,"?");
    private static float R(float v)=>float.IsFinite(v)?MathF.Round(v,3):0;
    public FieldObject[]? Objects(ArenaFrame? f)=>f?.Actors.Where(a=>a.Cast!=0 || a.Oid!=0x233C)
        .Select(a=>new FieldObject(Role(a.Id),a.Oid,R(a.Pos.X),R(a.Pos.Z),R(a.Angle),a.Cast,R(a.Remaining),
            R(a.Ground.X),R(a.Ground.Z),Role(a.Target))).ToArray();
    public FieldSignal[]? Signals(ArenaFrame? f)=>f?.Events.Select(e=>new FieldSignal(e.Kind,e.Id,Role(e.Source),R(e.Pos.X),R(e.Pos.Z))).ToArray();
}