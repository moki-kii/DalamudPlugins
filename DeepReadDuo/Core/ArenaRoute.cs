namespace DeepReadDuo.Core;

// 场内直线优先，遇到残火时按 1 米八邻域找路。走出已有危险区时不能增加危险重叠数。
public sealed class ArenaRoute
{
    private readonly BossProfile boss;
    public Func<Planar,bool>? AdditionalClear {get;set;}
    private readonly SceneActor[] hazards;
    private readonly float first, gap;
    private readonly Planar? origin;
    private readonly IReadOnlyList<Planar> trail;
    private static bool Persistent(SceneActor x)=>x.Oid is (uint)Encounters.Sword.OID.EchoingHushPuddle or (uint)Encounters.Pari.OID.SparkPuddle or (uint)Encounters.Sea.OID.AquaSpearVoidzone;
    public bool Immediate(SceneActor x)=>Persistent(x) || !float.IsFinite(x.Remaining) || x.Remaining<=first+1.2f;
    public ArenaRoute(BossProfile profile,ArenaFrame frame,Planar? origin=null,IReadOnlyList<Planar>? trail=null)
    {
        boss=profile; this.origin=origin; this.trail=trail ?? Array.Empty<Planar>();
        hazards=frame.Actors.Where(x=>x.Oid is (uint)Encounters.Sword.OID.EchoingHushPuddle or (uint)Encounters.Pari.OID.SparkPuddle or (uint)Encounters.Sea.OID.AquaSpearVoidzone ||
            x.Cast is (uint)Encounters.Sea.AID.NearTide or (uint)Encounters.Sea.AID.FarTide or
                (uint)Encounters.Sea.AID.Watersong1 or (uint)Encounters.Sea.AID.Watersong2 or
                (uint)Encounters.Sea.AID.Watersong3 or (uint)Encounters.Sea.AID.Watersong4 or
                (uint)Encounters.Sea.AID.AquaBall or (uint)Encounters.Sea.AID.AquaSpear or (uint)Encounters.Sea.AID.CeaselessCurrentFirst or (uint)Encounters.Sea.AID.CeaselessCurrentRest or (uint)Encounters.Sea.AID.SurgingCurrent or (uint)Encounters.Sword.AID.EchoingHush1 or (uint)Encounters.Sword.AID.EchoingHush or (uint)Encounters.Sword.AID.WolfsCrossing or (uint)Encounters.Sword.AID.EchoingEight or (uint)Encounters.Sword.AID.MawOfTheWolfCast or
                (uint)Encounters.Pari.AID.ImpassionedSparks3 or (uint)Encounters.Pari.AID.BurningPillar or (uint)Encounters.Pari.AID.BurningGleam or (uint)Encounters.Pari.AID.BurningGleam1 or (uint)Encounters.Pari.AID.BurningGleam2 or (uint)Encounters.Pari.AID.RightFireflightFourLongNights or (uint)Encounters.Pari.AID.LeftFireflightFourLongNights).ToArray();
        first=hazards.Where(x=>!Persistent(x) && float.IsFinite(x.Remaining)).Select(x=>x.Remaining).DefaultIfEmpty(0).Min();
        var last=hazards.Where(x=>!Persistent(x) && Immediate(x) && float.IsFinite(x.Remaining))
            .Select(x=>x.Remaining).DefaultIfEmpty(first).Max();
        gap=hazards.Where(x=>!Immediate(x)).Select(x=>x.Remaining-last).DefaultIfEmpty(0).Min();
    }
    // The overlay and the planner share geometry. Never expose a live planner delegate to the UI.
    public byte[,] Sample()
    {
        var cells=new byte[40,40];
        for(int x=0;x<40;x++)
        for(int z=0;z<40;z++)
        {
            Planar p=new(boss.Center.X-19.5f+x,boss.Center.Y-19.5f+z);
            cells[x,z]=(byte)(Danger(p,true,stage:1)>0?2:Danger(p,true,stage:2)>0?1:0);
        }
        return cells;
    }
    public bool Safe(Planar p)
    {
        if (!p.Inside(boss,1.25f)) return false;
        if (Danger(p,true)==0) return true;
        // 临时落点必须能赶上首波，且首波结束后留有能直达的下一波安全点。
        if (gap<=1.2f || origin==null || origin.Value.DistanceTo(p)>Math.Max(.55f,(first-.25f)*5.5f) ||
            Danger(p,true,stage:1)!=0) return false;
        float limit=Math.Min(24,(gap-.55f)*5.5f);
        for(int i=0;i<16;i++)
        {
            float angle=i*MathF.PI/8;
            for(float d=1;d<=limit;d+=1)
            {
                var q=new Planar(p.X+MathF.Cos(angle)*d,p.Z+MathF.Sin(angle)*d);
                if (!q.Inside(boss,1.25f) || Danger(q,true,stage:3)>0) break;
                if (Danger(q,true,stage:2)==0) return true;
            }
        }
        return false;
    }
    private bool Hit(SceneActor o,Planar p,bool tight=false)=>o.Oid switch
    {
        (uint)Encounters.Sword.OID.EchoingHushPuddle => p.DistanceTo(o.Pos)<(tight ? 8.15f : 8.5f),
        (uint)Encounters.Pari.OID.SparkPuddle => p.DistanceTo(o.Pos)<(tight ? 10.15f : 10.5f),
        (uint)Encounters.Sea.OID.AquaSpearVoidzone => Math.Abs(o.Side(p))<(tight ? 4.15f : 4.6f) && Math.Abs(o.Along(p))<(tight ? 4.15f : 4.6f),
        _=>o.Cast switch
        {
            (uint)Encounters.Sea.AID.AquaSpear=>Math.Abs(o.Along(p))<4.5f && Math.Abs(o.Side(p))<4.5f,
            (uint)Encounters.Sea.AID.CeaselessCurrentFirst or (uint)Encounters.Sea.AID.CeaselessCurrentRest=>Math.Abs(o.Along(p))<4.5f && Math.Abs(o.Side(p))<20.5f,
            (uint)Encounters.Sea.AID.SurgingCurrent=>o.Along(p)>Math.Abs(o.Side(p))-.5f,
            (uint)Encounters.Sea.AID.NearTide=>o.Ground.DistanceTo(p)<10.5f,
            (uint)Encounters.Sea.AID.FarTide=>o.Ground.DistanceTo(p)>9.5f,
            (uint)Encounters.Sea.AID.Watersong1 or (uint)Encounters.Sea.AID.Watersong2 or
            (uint)Encounters.Sea.AID.Watersong3 or (uint)Encounters.Sea.AID.Watersong4 =>
                o.Along(p) is >=-.5f and <=40.5f && Math.Abs(o.Side(p))<4.5f,
            (uint)Encounters.Sea.AID.AquaBall=>o.Ground.DistanceTo(p)<5.6f,
            (uint)Encounters.Sword.AID.EchoingHush or (uint)Encounters.Sword.AID.EchoingHush1=>o.Ground.DistanceTo(p)<8.6f,
            (uint)Encounters.Sword.AID.WolfsCrossing or (uint)Encounters.Sword.AID.EchoingEight=>o.Cross(p,4.6f),
            (uint)Encounters.Sword.AID.MawOfTheWolfCast=>o.Along(p)>-.8f,
            (uint)Encounters.Pari.AID.BurningGleam or (uint)Encounters.Pari.AID.BurningGleam1 or (uint)Encounters.Pari.AID.BurningGleam2=>o.Cross(p,5.5f),
            (uint)Encounters.Pari.AID.ImpassionedSparks3=>o.Pos.DistanceTo(p)<8.6f,
            (uint)Encounters.Pari.AID.BurningPillar=>o.Pos.DistanceTo(p)<10.6f,
            (uint)Encounters.Pari.AID.RightFireflightFourLongNights or (uint)Encounters.Pari.AID.LeftFireflightFourLongNights=>
                Math.Abs(o.Along(p))<2.8f,
            _=>false
        }
    };
    private int Danger(Planar p,bool endpoint,float arrival=0,int stage=0)
    {
        int n=AdditionalClear?.Invoke(p)==false?1:0;
        for(int i=0;i<trail.Count;i++)
            if(p.DistanceTo(trail[i])<5.8f) n++;
        foreach (var o in hazards)
        {
            if (!Persistent(o))
            {
                if (stage==3 || stage==1 && !Immediate(o) || stage==2 && Immediate(o)) continue;
                if (!endpoint && o.Remaining>arrival+.65f) continue;
            }
            if (Hit(o,p)) n++;
        }
        return n;
    }
    private static float PersistentDepth(SceneActor o,Planar p,bool tight)
    {
        if (o.Oid==(uint)Encounters.Sea.OID.AquaSpearVoidzone)
        {
            float r=tight ? 4.15f : 4.6f;
            float dx=r-Math.Abs(o.Side(p)), dz=r-Math.Abs(o.Along(p));
            return dx>0 && dz>0 ? Math.Min(dx,dz) : 0;
        }
        float rad=o.Oid==(uint)Encounters.Sword.OID.EchoingHushPuddle ? (tight ? 8.15f : 8.5f) :
            o.Oid==(uint)Encounters.Pari.OID.SparkPuddle ? (tight ? 10.15f : 10.5f) : 0;
        return rad>0 ? Math.Max(0,rad-p.DistanceTo(o.Pos)) : 0;
    }
    private bool Segment(Planar routeStart,Planar a,Planar b,float travelled,bool tight,bool allowPersistentBrush,out float brush)
    {
        brush=0;
        var dist=a.DistanceTo(b);
        var count=Math.Max(1,(int)MathF.Ceiling(dist*(tight ? 3f : 2f)));
        var stepLen=dist/count;
        var prev=a;
        for(var i=1;i<=count;i++)
        {
            var t=i/(float)count;
            var p=new Planar(a.X+(b.X-a.X)*t,a.Z+(b.Z-a.Z)*t);
            var arrival=(travelled+dist*t)/5.5f;
            if (AdditionalClear?.Invoke(p)==false && AdditionalClear?.Invoke(prev)!=false) return false;
            // Leaving a circle underfoot is allowed. Re-entry, cutting a chord or
            // moving deeper into an old circle is forbidden even on fallback routes.
            for(int j=0;j<trail.Count;j++)
            {
                var center=trail[j];
                float before=prev.DistanceTo(center);
                if (before<5.6f)
                {
                    if(p.DistanceTo(center)<=before) return false;
                }
                else if (p.DistanceTo(center)<5.6f) return false;
            }
            int prevP=0,curP=0,prevT=0,curT=0;
            foreach (var o in hazards)
            {
                if (Persistent(o))
                {
                    float dPrev=PersistentDepth(o,prev,tight);
                    float dCur=PersistentDepth(o,p,tight);
                    if (!allowPersistentBrush && dCur>0 && (dPrev<=0 || dCur>dPrev-.02f)) return false;
                    if (dPrev>0) prevP++;
                    if (dCur>0) curP++;
                    continue;
                }
                if (o.Remaining>arrival+.65f) continue;
                var curHit=Hit(o,p,tight);
                if (curHit && !Hit(o,routeStart,tight)) return false;
                if (Hit(o,prev,tight)) prevT++;
                if (curHit) curT++;
            }
            if (curT>prevT) return false;
            if (curP>prevP && !allowPersistentBrush) return false;
            if (allowPersistentBrush && curP>0) brush+=stepLen*curP;
            prev=p;
        }
        return true;
    }

    private Planar? Search(Planar a,Planar b,float step,float margin,bool tight,bool allowPersistentBrush,int budget)
    {
        if (!allowPersistentBrush && Segment(a,a,b,0,tight,false,out _)) return b;
        var queue=new PriorityQueue<(int X,int Z),float>();
        var closed=new HashSet<(int,int)>();
        var walk=new Dictionary<(int,int),float> { [(0,0)]=0 };
        var score=new Dictionary<(int,int),float> { [(0,0)]=0 };
        var brushAt=new Dictionary<(int,int),float> { [(0,0)]=0 };
        var parent=new Dictionary<(int,int),(int,int)>();
        Planar World((int x,int z) k)=>new(a.X+k.x*step,a.Z+k.z*step);
        queue.Enqueue((0,0),0);
        float reach=step*1.45f;
        while(queue.TryDequeue(out var k,out _))
        {
            if (!closed.Add(k)) continue;
            if (--budget<0) break;
            var p=World(k);
            if (p.DistanceTo(b)<reach && Segment(a,p,b,walk[k],tight,allowPersistentBrush,out var tailBrush))
            {
                while(k!=(0,0))
                {
                    if (Segment(a,a,World(k),0,tight,allowPersistentBrush,out var directBrush) &&
                        directBrush<=brushAt[k]+.05f) return World(k);
                    k=parent[k];
                }
                return null;
            }
            for(int x=-1;x<=1;x++)
            for(int z=-1;z<=1;z++)
            {
                if (x==0 && z==0) continue;
                var j=(k.X+x,k.Z+z);
                if (closed.Contains(j)) continue;
                var len=step*(x*z==0?1f:1.414214f);
                var q=World(j);
                if (!q.Inside(boss,margin) || !Segment(a,p,q,walk[k],tight,allowPersistentBrush,out var segBrush)) continue;
                var w=walk[k]+len;
                var br=brushAt[k]+segBrush;
                var s=w+br*8f;
                if (score.TryGetValue(j,out var old) && old<=s) continue;
                walk[j]=w; brushAt[j]=br; score[j]=s; parent[j]=k;
                queue.Enqueue(j,s+q.DistanceTo(b));
            }
        }
        return null;
    }

    public Planar? ReturnAroundTrail(Planar from,Planar target,float radius,bool ranged)
    {
        float reach=radius+(ranged?19:2);
        float start=MathF.Atan2(from.Z-target.Z,from.X-target.X);
        for(int i=0;i<32;i++)
        {
            float angle=start+((i+1)/2)*(i%2==0?1:-1)*MathF.PI/16;
            var p=new Planar(target.X+reach*MathF.Cos(angle),target.Z+reach*MathF.Sin(angle));
            if(Safe(p)) return p;
        }
        return null;
    }

    public Planar? Next(Planar a, Planar b)
    {
        if (!a.Inside(boss) || !Safe(b) || a.DistanceTo(b)<.55f) return null;
        if (Search(a,b,1f,1.25f,false,false,900) is {} normal) return normal;
        if (Search(a,b,.5f,.85f,true,false,2600) is {} fine) return fine;
        if (hazards.Any(Persistent))
            return Search(a,b,1f,.85f,true,true,2500);
        return null;
    }
}
