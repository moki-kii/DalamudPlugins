using System.Numerics;

namespace AutoGATE;

internal sealed record BirdSite(uint Marker,string Name,Vector3 Desk);
internal readonly record struct BirdHazard(
    ulong Id, uint BaseId, Vector3 Position, double FirstSeen, double LastSeen,
    bool Casting, uint CastActionId, float CastElapsed, float CastTotal,
    float Radius, bool Active, bool ObservedSpawn=false, bool OnPillar=false)
{
    public double Remaining => Casting && CastTotal > 0 ? Math.Max(0, CastTotal - CastElapsed) : double.NaN;
    public double Age(double now) => Math.Max(0, now - FirstSeen);
}

internal static class Bird
{
    public const uint BombBaseId = 3782;
    public static readonly BirdSite Mountain=new(4982056,"科瑞尔山",new(-17.2731f,3.28303f,-83.2335f));
    public static readonly BirdSite Pillar=new(4982059,"巨人柱",new(49.6006f,3.99973f,45.0887f));
    public static BirdSite? Site(uint marker,int location)=>marker switch
    {
        4982056 or 4982057=>Mountain,
        4982059 or 4982058=>Pillar,
        0 when location==3=>Mountain,
        0 when location==1=>Pillar,
        _=>null
    };
    public static bool SummitSprint(LeapPath path,int index) =>
        path.Duty==Pillar.Marker && index>=0 && index==path.Steps.Length-3 && path.Steps[index].Action==LeapAction.Jump;

    public static bool Attendant(uint id)=>id is 1010447 or 1010473;
    public static bool Chick(uint id)=>id is 1010449 or 1010450 or >=1010466 and <=1010470;
    public static LeapPath[] Load()
    {
        using var input=typeof(Bird).Assembly.GetManifestResourceStream("BirdPaths.json")!;
        return System.Text.Json.JsonSerializer.Deserialize<LeapPath[]>(input,new System.Text.Json.JsonSerializerOptions{IncludeFields=true})!;
    }

    // Legacy stand-off kept for compatibility; active 3782 bombs use BombRadius with timing windows.
    public const float Margin=4.5f;
    public const float BombRadius=3.6f;
    public const float VerticalWindow=2.6f;
    public const double StaleNoCastSeconds=6.5;
    public static float Distance(Vector3 p,Vector3 bomb)
        => Math.Abs(p.Y-bomb.Y)>3 ? float.PositiveInfinity : JumpRecorder.Horizontal(p,bomb);
    public static float Distance(Vector3 p,BirdHazard bomb)
        => Math.Abs(p.Y-bomb.Position.Y)>VerticalWindow ? float.PositiveInfinity : JumpRecorder.Horizontal(p,bomb.Position);

    // Mountain 3782: visual impact around 3.82 s from first object observation.
    // The object may persist for ~15 s. Never infer a fuse for a late join.
    public const double MountainFuse=3.82, DangerStart=3.30, DangerEnd=4.30;
    // An unknown spawn can only be older than our continuous observation.
    // Never expire it on the basis of a projected future arrival time.
    public static bool Spent(BirdHazard b) =>
        b.BaseId==BombBaseId && !b.OnPillar && !b.Casting &&
        b.Age(b.LastSeen)>(b.ObservedSpawn ? DangerEnd : 4.85);
    public static bool Timed(BirdHazard b) =>
        b.BaseId==BombBaseId && !b.OnPillar && b.ObservedSpawn && !b.Casting;
    public static double ImpactIn(BirdHazard b,double now) =>
        Timed(b) ? MountainFuse-b.Age(now) : b.Remaining-Math.Max(0,now-b.LastSeen);
    private static bool Overlap(double age,double duration) =>
        age<=DangerEnd && age+Math.Max(0,duration)>=DangerStart;

    public static bool WillDetonateSoon(BirdHazard bomb, double transitSeconds, double now)
    {
        if(!bomb.Active || Spent(bomb)) return false;
        if(bomb.Casting && bomb.CastTotal > 0)
        {
            double remain = bomb.Remaining;
            // Safe to cross if detonation is well after we finish crossing.
            return remain-Math.Max(0,now-bomb.LastSeen) <= Math.Max(1.35, transitSeconds + 0.85);
        }
        if(Timed(bomb))return Overlap(bomb.Age(now),transitSeconds);
        // Preserve conservative handling on the pillar and for uncertain spawns.
        // Only allow early transit on newly appeared bombs. Unknown
        // age, near-expiry and over-age objects stay hazardous until removed.
        if(bomb.BaseId==BombBaseId)
            return !bomb.ObservedSpawn || !bomb.OnPillar || bomb.Age(now)+Math.Max(0,transitSeconds)>=4.5;
        return bomb.Age(now)<=StaleNoCastSeconds;
    }

    // Suppress a landing when both it and the next exit remain in the blast.
    // Only wait on a platform which is itself outside the danger zone.
    public static bool Trapped(Vector3 from,Vector3 landing,Vector3 exit,BirdHazard h,double arrival,double leave)
    {
        if(!h.Active || Spent(h) || !Timed(h) && !(h.Casting && h.CastTotal>0))return false;
        float r=(h.Radius>0?h.Radius:BombRadius)+.18f;
        if(Distance(from,h)<=r || Distance(landing,h)>r)return false;
        double impact=ImpactIn(h,arrival);
        double needed=Distance(exit,h)<=r ? leave+1.1 : leave;
        return impact>=-.48 && impact<=needed+.52;
    }

    public static bool ApproachBlocked(Vector3 pos,Vector3[] points,int first,
        IReadOnlyList<BirdHazard> hazards,double time,float speed)
    {
        if((uint)first>=(uint)points.Length)return true;
        int count=first+1;
        if(count<points.Length && JumpRecorder.Horizontal(pos,points[first])<1.35f)count++;
        return ChainThreat(pos,new ArraySegment<Vector3>(points,0,count),first,hazards,time,speed);
    }

    public static bool ChainThreat(Vector3 pos,IReadOnlyList<Vector3> points,int first,
        IReadOnlyList<BirdHazard> hazards,double time,float speed)
    {
        for(int i=first;i<points.Count;i++)
        {
            var next=points[i];
            foreach(var h in hazards)if(Threat(pos,next,h,false,time,speed))return true;
            time+=JumpRecorder.Horizontal(pos,next)/Math.Max(1,speed);
            pos=next;
        }
        return false;
    }

    public static bool Threat(Vector3 from,Vector3 to,Vector3 bomb,bool jump)
    {
        if(Distance(to,bomb)<=Margin || Distance(from,bomb)<=Margin)return true;
        if(jump)return false;
        var line=Ballistics.Flat(to-from);
        float t=Math.Clamp(Vector3.Dot(bomb-from,line)/Math.Max(line.LengthSquared(),.001f),0,1);
        return Distance(Vector3.Lerp(from,to,t),bomb)<=Margin;
    }

    public static bool Threat(Vector3 from,Vector3 to,BirdHazard bomb,bool jump,double now,float speed=6f)
    {
        if(!bomb.Active)return false;
        if(jump)
        {
            var launch=Ballistics.Launch(from,to,speed);
            return JumpThreat(from,launch,to,bomb,now,speed);
        }
        double transit = Math.Max(.15,JumpRecorder.Horizontal(from,to)/Math.Max(1f,speed))+.12;
        if(Timed(bomb))
        {
            // Check only the portion of this walk inside the explosion window.
            // Include input delay and time to leave a waypoint after arrival.
            double age=bomb.Age(now);
            if(!Overlap(age,transit+.45))return false;
            float f0=(float)Math.Clamp((DangerStart-age-.12)/transit,0,1);
            float f1=(float)Math.Clamp((DangerEnd-age)/(transit-.12),0,1);
            var delta=to-from;
            to=from+delta*f1;
            from+=delta*f0;
        }
        else if(!WillDetonateSoon(bomb, transit, now)) return false;
        float r = bomb.Radius > 0 ? bomb.Radius : BombRadius;
        if(Distance(to,bomb)<=r || Distance(from,bomb)<=r) return true;

        var line=Ballistics.Flat(to-from);
        float t=Math.Clamp(Vector3.Dot(bomb.Position-from,line)/Math.Max(line.LengthSquared(),.001f),0,1);
        return Distance(Vector3.Lerp(from,to,t),bomb)<=r;
    }

    // The cast endpoint is a proxy for the explosion until measured in game.
    public static bool JumpThreat(Vector3 from,Vector3 launch,Vector3 to,BirdHazard bomb,double now,float speed)
    {
        if(!bomb.Active)return false;
        float flight=Ballistics.Duration(to.Y-launch.Y);
        if(!float.IsFinite(flight) || speed<=0)return Distance(from,bomb)<=BombRadius;
        float run=JumpRecorder.Horizontal(from,launch);
        float runTime=run/speed + speed/60f + TakeoffPlan.Windup;
        if(!WillDetonateSoon(bomb,runTime+flight+(Timed(bomb)?.45:0),now))return false;
        float radius=bomb.Radius>0 ? bomb.Radius : BombRadius;
        double impact=ImpactIn(bomb,now);
        bool Hit(Vector3 p,float eta,bool landing=false)
        {
            if(Timed(bomb))
                return Overlap(bomb.Age(now)+eta-.1,landing?.55:.2) && Distance(p,bomb)<=radius+.15f;
            if(double.IsFinite(impact) && (impact<eta-.50 || impact>eta+(landing?.85:.45)))return false;
            return Distance(p,bomb)<=radius+.15f;
        }
        int samples=Math.Max(1,(int)Math.Ceiling(run/.20f));
        for(int i=0;i<=samples;i++)
        {
            float f=i/(float)samples;
            if(Hit(Vector3.Lerp(from,launch,f),runTime*f))return true;
        }
        var arc=new Arc(launch,Ballistics.Flat(to-launch)/flight,flight);
        for(int i=1;i<=40;i++)
        {
            float t=flight*i/40;
            if(Hit(arc.Point(t),runTime+t,i==40))return true;
        }
        return false;
    }

    public static float Clearance(Vector3 point,List<Vector3> hazards)
    {
        float d=20;
        foreach(var b in hazards)d=Math.Min(d,Distance(point,b));
        return d;
    }

    public static float Clearance(Vector3 point,IReadOnlyList<BirdHazard> hazards,double now)
    {
        float d=20;
        foreach(var b in hazards)
        {
            if(!WillDetonateSoon(b, 0.4, now)) continue;
            float r = b.Radius > 0 ? b.Radius : BombRadius;
            float dist = Distance(point,b);
            if(float.IsFinite(dist)) d=Math.Min(d, dist - r);
        }
        return d;
    }

    public static bool Escape(Vector3 from,Vector3 to,List<Vector3> hazards)
    {
        float start=Clearance(from,hazards);
        if(Clearance(to,hazards)<start+.35f)return false;
        foreach(var bomb in hazards)
        {
            if(Distance(from,bomb)<=Margin)
            {
                if(Vector3.Dot(Ballistics.Flat(from-bomb),to-from)<-.01f)return false;
            }
            else if(Threat(from,to,bomb,false))return false;
        }
        return true;
    }

    public static bool Escape(Vector3 from,Vector3 to,IReadOnlyList<BirdHazard> hazards,double now)
    {
        double transit=JumpRecorder.Horizontal(from,to)/6+.12;
        float start=Clearance(from,hazards,now);
        float end=Clearance(to,hazards,now+transit);
        if(end < start + .35f && end < 0.4f) return false;
        foreach(var bomb in hazards)
        {
            if(!WillDetonateSoon(bomb,transit+.4,now))continue;
            float r = bomb.Radius > 0 ? bomb.Radius : BombRadius;
            if(Distance(from,bomb)<=r)
            {
                if(Vector3.Dot(Ballistics.Flat(from-bomb.Position),to-from)<-.05f) return false;
            }
            else if(Threat(from,to,bomb,false,now) || Distance(to,bomb)<=r) return false;
        }
        return true;
    }

    // Prefer moving forward or sideways toward the next waypoint instead of retreating backwards.
    public static float ScoreEscape(Vector3 from,Vector3 candidate,Vector3 goal,IReadOnlyList<BirdHazard> hazards,double now)
    {
        if(!Escape(from,candidate,hazards,now)) return float.NegativeInfinity;
        float clearance = Math.Min(2.4f, Clearance(candidate,hazards,now+JumpRecorder.Horizontal(from,candidate)/6+.12));
        float progress = JumpRecorder.Horizontal(from,goal) - JumpRecorder.Horizontal(candidate,goal);
        float moveDist = JumpRecorder.Horizontal(from,candidate);
        float progressWeight = progress >= 0 ? 0.55f * progress : 0.90f * progress;
        return clearance + progressWeight - 0.08f * moveDist;
    }
}
