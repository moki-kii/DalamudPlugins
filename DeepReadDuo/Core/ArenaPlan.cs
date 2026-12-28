namespace DeepReadDuo.Core;

public sealed record SceneActor(ulong Id, uint Entity, uint Oid, Planar Pos, float Angle,
    uint Cast, Planar Ground, ulong Target = 0, float Remaining = 0)
{
    public float Along(Planar p) => (p.X-Pos.X)*MathF.Sin(Angle)+(p.Z-Pos.Z)*MathF.Cos(Angle);
    public float Side(Planar p) => (p.X-Pos.X)*MathF.Cos(Angle)-(p.Z-Pos.Z)*MathF.Sin(Angle);
    public bool Cross(Planar p,float width) => Math.Min(Math.Abs(Along(p)),Math.Abs(Side(p))) < width;
}
public sealed record SceneEvent(uint Kind,uint Id,ulong Source,Planar Pos);
public sealed record ArenaFrame(IReadOnlyList<SceneActor> Actors,IReadOnlyList<SceneEvent> Events);
public sealed record ArenaDecision(string Code,string Text,Planar? Goal = null)
{
    public bool HoldOffense { get; init; }
    public bool KeepPosition { get; init; }
    public bool AllowFlightDetour { get; init; }
    public bool DirectOnly { get; init; }
    public float CastWindow { get; init; }=float.PositiveInfinity;
    public bool AllowsAction(uint id,float castSeconds) =>
        castSeconds<=CastWindow && (!KeepPosition || id is not
            (92 or 94 or 96 or 112 or 155 or 2262 or 7386 or 7419 or 7492 or 7493 or 7506 or 7515
             or 11389 or 11401 or 16010 or 16461 or 16480 or 18325 or 24295 or 24401 or 24402
             or 24403 or 25753 or 25762 or 25777 or 25835 or 34646 or 34684 or 36926 or 36934
             or 36951 or 37008 or 44932));
    public static readonly ArenaDecision Idle = new("", "等待机制");
}

// 当前帧仅计算本机职责。每次施法、实际事件和消失分别推进，不用录像秒数驱动。
public sealed partial class ArenaPlan
{
    private BossProfile boss = null!;
    private ObservationSnapshot s = null!;
    private ArenaFrame scene = null!;
    private ObservedPlayer me = null!, partner = null!;
    private SceneActor[] casts = [];
    private TetherProjection lines = null!;
    private Planar center, self, other, enemy;
    private float reach;
    private int side;
    private long generation, time, last;
    private bool edgeFire;
    private Planar? swordCorner;
    private ulong actor, localId, partnerId;
    private DuoSlot slot;
    private readonly Dictionary<uint,long> seen = new();
    private readonly Dictionary<ulong,Planar> bubbles = new();
    private readonly Dictionary<ulong,Planar> cracks = new();
    private readonly Queue<uint> song = new();
    private long lastSong;
    private uint opener;
    private long opened;
    private Planar? tide;
    private uint tideFirst;
    private long tideEnd;
    private long shackleAt;
    private long markerAt;
    private ulong marked;
    private int phase;
    private int hits;
    private readonly List<Planar> flight = new();
    private uint flightCast;
    private long flightAt;
    private bool flightPending;
    private Planar? lastGoal;
    private string lastCode = "";
    private Func<SceneActor,bool>? immediate;
    private Func<Planar,bool> clear = null!;
    private int checks;
    public void Reset()
    {
        seen.Clear(); bubbles.Clear(); cracks.Clear(); song.Clear(); flight.Clear();
        last = opened = markerAt = tideEnd = shackleAt = lastSong = flightAt = 0;
        opener = tideFirst = flightCast = 0; flightPending = false;
        phase = hits = slash = 0; edgeFire=false; swordCorner=null;
        clones.Clear(); carpetUntil=0; departed=false; halves.Clear(); previousArrow=0; clonesAt=slashAt=0; curseGoal=null;
        fableCut=null; fableCutAt=0;
        b2Rail=default;
        tide = lastGoal = null;
        lastCode = ""; marked = 0;
    }
    public ArenaDecision Evaluate(ObservationSnapshot snap, ArenaFrame? frame, DisplacementGuard guard, Func<Planar,bool> safe, Func<SceneActor,bool>? immediate=null,float meleeReach=0)
    {
        s = snap; this.immediate=immediate;
        if (frame == null || !s.ModuleActive || !s.Match.Matched || s.Match.Profile is not {} b ||
            s.ModuleType != b.ModuleType || s.Target is not {IsAlive:true} t || t.BaseId != b.Oid ||
            !string.IsNullOrEmpty(s.ReadError) || !string.IsNullOrEmpty(s.TargetReadError) || !string.IsNullOrEmpty(s.IpcError) ||
            !s.Party.Valid || !s.Party.Ready || s.Players.Count != 2 || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot != s.Party.LocalSlot.Value.Other())
        { Reset(); return ArenaDecision.Idle; }
        boss = b; scene = frame; clear = safe; checks = 0;
        me = s.Players[0].IsLocal ? s.Players[0] : s.Players[1];
        partner = s.Players[0].IsLocal ? s.Players[1] : s.Players[0];
        if (!me.IsLocal || partner.IsLocal || me.GameObjectId == 0 || partner.GameObjectId == 0 ||
            me.GameObjectId == partner.GameObjectId || me.ContentId == partner.ContentId ||
            partner.ContentId != s.Party.Partner?.ContentId || partner.GameObjectId != s.Party.Partner.GameObjectId ||
            s.Players.Any(p=> !p.IsAlive || !p.IsVisible || !p.Position.Inside(b, -6)) || !t.Position.Inside(b,-6))
        { Reset(); return ArenaDecision.Idle; }
        time = s.CollectedAtMs;
        if (generation != s.SessionGeneration || actor != t.GameObjectId || localId != me.GameObjectId ||
            partnerId != partner.GameObjectId || slot != s.Party.LocalSlot || time < last || time-last > 800) Reset();
        generation = s.SessionGeneration; actor = t.GameObjectId; last = time;
        localId = me.GameObjectId; partnerId = partner.GameObjectId; slot = s.Party.LocalSlot.Value;
        self = me.Position; other = partner.Position; enemy = t.Position;
        reach=t.IsTargetable && float.IsFinite(meleeReach) ? meleeReach : 0;
        center = new(b.Center.X,b.Center.Y); side = slot == DuoSlot.One ? 1 : -1;
        lines = TetherProjectionBuilder.Build(s);
        casts = frame.Actors.Where(x=>x.Cast != 0).OrderBy(x=>x.Remaining).ToArray();
        foreach (var c in casts)
        {
            if (!Recent(c.Cast, 900))
            {
                if (c.Cast == 45809) bubbles.Clear();
                if (c.Cast == 45812) cracks.Clear();
                if (c.Cast == 45771) song.Clear();
                if (c.Cast is 45461 or 45462) { hits=slash=0; halves.Clear(); previousArrow=0; }
                if (c.Cast==47024) { clones.Clear(); clonesAt=carpetUntil=0; departed=false; }
                if (c.Cast is 45426 or 45427 or 47025 or 47026)
                { departed=false; flight.Clear(); flightCast = c.Cast; flightAt = time; flightPending = false; flight.Add(c.Pos); }
            }
            seen[c.Cast] = time;
        }
        foreach (var e in frame.Events)
        {
            if (e.Kind == 34 && (e.Source == localId || e.Source == partnerId) &&
                (b.Key==BossKey.Darya && e.Id==(uint)Encounters.Sea.IconID.TankLaserLockon || b.Key==BossKey.PariOfPlenty && e.Id==(uint)Encounters.Pari.IconID.Stack))
            {
                if (markerAt!=0 && time-markerAt < 250 && marked != e.Source) marked = 0;
                else marked = e.Source;
                markerAt = time;
            }
            if (e.Kind==413 && b.Key==BossKey.LoneSwordmaster && scene.Actors.Any(o=>o.Id==e.Source && o.Oid==0x1EBF72))
            {
                if(e.Id==0x00010002) edgeFire=true;
                if(e.Id==0x00040008) edgeFire=false;
            }
            if (e.Kind == 0 && e.Id is 45473 or 45475) hits++;
        }
        var choice = b.Key switch
        {
            BossKey.Darya => Sea(guard),
            BossKey.LoneSwordmaster => Sword(),
            BossKey.PariOfPlenty => Flame(),
            _ => ArenaDecision.Idle
        };
        if (edgeFire && !FieldClear(self) && choice.Goal==null) choice=Find("B7","离开边火",FieldClear);
        if (choice.Code.Length==0 && !Safe(self)) choice=Find("避险","离开当前危险区",_=>true);
        lastGoal = choice.Goal; lastCode = choice.Code;
        return choice;
    }

    private bool Recent(uint cast,long ms) => seen.TryGetValue(cast,out var at) && time-at <= ms;
    private bool Has(params uint[] ids) => casts.Any(x=>ids.Contains(x.Cast));
    private bool Hit(params uint[] ids) => scene.Events.Any(e=>e.Kind == 0 && ids.Contains(e.Id));
    private bool Status(ObservedPlayer p,uint id) => p.Statuses?.Any(x=>x.Id == id) == true;
    private bool PairLine(ushort id) => lines.Complete && lines.Edges.Any(e=>e.Id==id) &&
        lines.Edges.Where(e=>e.Id==id).All(e=>(e.Source,e.Target) is (DuoRole.Local,DuoRole.Partner) or (DuoRole.Partner,DuoRole.Local));
    private Planar At(float x,float z) => new(center.X+x, center.Z+z);
    private static Planar Mix(Planar a,Planar b,float t) => new(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
    private static float Segment(Planar p,Planar a,Planar b)
    {
        var len = a.DistanceTo(b);
        return len < .01f ? p.DistanceTo(a) : p.DistanceTo(Mix(a,b,Math.Clamp(((p.X-a.X)*(b.X-a.X)+(p.Z-a.Z)*(b.Z-a.Z))/(len*len),0,1)));
    }
    private static Cardinal From(Planar p,Planar source) =>
        Math.Abs(source.X-p.X)>Math.Abs(source.Z-p.Z) ? (source.X>p.X ? Cardinal.East : Cardinal.West) :
        source.Z>p.Z ? Cardinal.South : Cardinal.North;
    public bool FieldClear(Planar p)
    {
        float x=p.X-center.X,z=p.Z-center.Z;
        return !edgeFire || !(x>-.5f && z<-9.5f || x>9.5f && z>-.5f || x<.5f && z>9.5f || x<-9.5f && z<.5f);
    }
    private bool Safe(Planar p) => p.Inside(boss,1.25f) && FieldClear(p) && ++checks <= 400 && clear(p);
    private ArenaDecision Point(string code,string text,Planar p) =>
        Safe(p) ? new(code,text,p) : new(code,"目标未通过场地检查");
    private ArenaDecision Find(string code,string text,Func<Planar,bool> legal,Planar? prefer=null,bool fixedOrder=false)
    {
        // 相同集合点采用同一世界坐标顺序。个人躲避保留上帧仍然有效的落点。
        var aim = prefer ?? self;
        if (!fixedOrder && lastCode==code && lastGoal is {} old && legal(old) &&
            (old.DistanceTo(aim)<2 || code=="B2" && old.DistanceTo(self)<10) && Safe(old))
            return new(code,text,old);
        var options = new List<(Planar P,float Cost)>();
        for (int x=-18;x<=18;x+=2)
        for (int z=-18;z<=18;z+=2)
        {
            var p = At(x,z);
            if (legal(p)) options.Add((p,p.DistanceTo(aim)+(fixedOrder ? 0 : p.DistanceTo(self)*.12f)));
        }
        options.Sort((a,b)=>a.Cost!=b.Cost ? a.Cost.CompareTo(b.Cost) :
            a.P.X!=b.P.X ? b.P.X.CompareTo(a.P.X) : a.P.Z.CompareTo(b.P.Z));
        foreach (var o in options)
        {
            if (checks >= 400) break;
            if (Safe(o.P)) return new(code,text,o.P);
        }
        return new(code,"未找到可用落点");
    }
    private ArenaDecision Escape(string code,string text,Func<Planar,bool> ok) =>
        ok(self) && Safe(self) ? new(code,text) : Find(code,text,ok);
    private ArenaDecision Split(string code,string text,float distance,Func<Planar,bool> ok)
    {
        if (self.DistanceTo(other)>distance && ok(self) && Safe(self)) return new(code,"保持分散");
        var dir = self.DistanceTo(other) < .5f ? At(14*side,0) : Mix(other,self,1+distance/Math.Max(1,self.DistanceTo(other)));
        return Find(code,text,p=>ok(p) && p.DistanceTo(other)>distance,dir);
    }
    // Search from the near side of the hitbox, never relaxing the mechanic predicate.
    private Planar? MeleePoint(Func<Planar,bool> legal,float maxTravel=float.PositiveInfinity)
    {
        if (reach<=1 || self.DistanceTo(enemy)<=reach && legal(self) && Safe(self)) return null;
        float start=MathF.Atan2(self.Z-enemy.Z,self.X-enemy.X);
        for(int i=0;i<32;i++)
        {
            float angle=start+((i+1)/2)*(i%2==0?1:-1)*MathF.PI/16;
            var p=new Planar(enemy.X+(reach-.6f)*MathF.Cos(angle),enemy.Z+(reach-.6f)*MathF.Sin(angle));
            float travel=self.DistanceTo(p);
            if(travel<=maxTravel && legal(p) && Safe(p)) return p;
        }
        return null;
    }

    private ArenaDecision Transfer(string code,bool holderLocal,bool change,Func<Planar,bool> ok)
    {
        var holder = holderLocal ? self : other;
        if (holder.DistanceTo(enemy)<1) return new(code,"线段过短，等待端点");
        if (change && !holderLocal && holder.DistanceTo(enemy)>2.2f)
        {
            // 截线窄于网格对角线，先直接在真实线段上按更密比例取点。
            foreach (var f in new[] { .45f, .55f, .38f, .62f, .70f, .32f, .78f })
            {
                var mid=Mix(enemy,holder,f);
                if (mid.DistanceTo(enemy)>.8f && mid.DistanceTo(holder)>1 && ok(mid) && Safe(mid))
                    return new(code,"进首领与持线人之间截线",mid);
            }
        }
        if (change && !holderLocal)
        {
            var tight=Find(code,"进首领与持线人之间截线",
                p=>ok(p) && Segment(p,enemy,holder)<.55f && p.DistanceTo(enemy)>.8f && p.DistanceTo(holder)>1,
                Mix(enemy,holder,.48f));
            if (tight.Goal.HasValue) return tight;
            return Find(code,"进首领与持线人之间截线",
                p=>ok(p) && Segment(p,enemy,holder)<1.1f && p.DistanceTo(enemy)>.8f && p.DistanceTo(holder)>1,
                Mix(enemy,holder,.48f));
        }
        if (!change && reach>1 && self.DistanceTo(enemy)>reach)
        {
            // Keep the holder on the original ray. The partner must not cut across it en route.
            bool CanClose(Planar p)
            {
                if (!ok(p)) return false;
                if (holderLocal) return Segment(p,enemy,self)<.15f && Segment(other,enemy,self)>2;
                for(int i=0;i<=12;i++)
                    if (Segment(Mix(self,p,i/12f),enemy,other)<2.6f) return false;
                return true;
            }
            if (MeleePoint(CanClose) is {} close)
                return new ArenaDecision(code,holderLocal?"沿原线靠近首领":"避开搭档的线靠近首领",close)
                    {KeepPosition=true,CastWindow=0,DirectOnly=true};
        }
        if (!holderLocal) return Escape(code,"避开搭档的线",p=>ok(p) && Segment(p,enemy,holder)>2);
        var outward = Mix(enemy,self,Math.Max(1,9f/enemy.DistanceTo(self)));
        if (!change && ok(self) && Safe(self)) return new(code,"留线并避险");
        return Find(code,change ? "沿线退外让搭档接" : "持线避险",p=>ok(p) && p.DistanceTo(enemy)>5,outward);
    }
}
