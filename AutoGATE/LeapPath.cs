using System.Numerics;

namespace AutoGATE;

internal enum LeapAction : byte { Start, Walk, Jump, Pad, Pickup, Finish }
internal readonly record struct LeapStep(LeapAction Action,Vector3 Point);
internal sealed record LeapPath(uint Zone,uint Duty,uint Filter,float Speed,bool Collect,LeapStep[] Steps)
{
    public static Vector3 Portal(uint zone)=>zone switch
    {
        792=>new(-65.56f,-59.86f,-56.36f),899=>new(6.01f,141.2f,6.49f),_=>new(0,28.65f,6)
    };

    public static bool AtEntrance(uint zone,Vector3 pos)
    {
        var p=Portal(zone);
        return zone==1098
            ? Math.Abs(pos.X)<10 && pos.Z is >=2 and <=31 && Math.Abs(pos.Y-p.Y)<1.5f
            : zone is 792 or 899 && Vector3.Distance(pos,p)<12 && Math.Abs(pos.Y-p.Y)<3;
    }

    public static Vector3 EntryLeg(uint zone,Vector3 pos)
    {
        var delta=Ballistics.Flat(Portal(zone)-pos);
        return pos+delta*(4/Math.Max(4,delta.Length()));
    }

    public static bool CanFinishWalking(Vector3 pos,Vector3 goal,bool launched)=>
        launched && Math.Abs(pos.Y-goal.Y)<.32f &&
        JumpRecorder.Horizontal(pos,goal) is >=.85f and <=1.65f;

    public int LandedJump(Vector3 pos)
    {
        for(int i=1;i+1<Steps.Length;i++)
            if(Steps[i].Action==LeapAction.Jump && Math.Abs(Steps[i].Point.Y-pos.Y)<.32f &&
                JumpRecorder.Horizontal(pos,Steps[i].Point)<.62f)return i;
        return -1;
    }

    public readonly record struct Bridge(Vector3 A,Vector3 B);
    public Bridge[] Bridges {get;init;}=[];
    public bool DeepDrop => Zone==1098 && Duty is 927 or 928 or 929;
    public float MinHeight => DeepDrop ? -16f : -8f;
    public bool CanBypass(int current,int candidate)
    {
        if(current<0 || candidate<=current || candidate>=Steps.Length)return false;
        for(int i=current;i<=candidate;i++)
            if(Steps[i].Action is not (LeapAction.Walk or LeapAction.Start))return false;
        return true;
    }

    // Passage is inferred only from a measured arrival, never from an unwalkable target.
    public int Arrival(Vector3 pos,int current,bool displaced,bool fell)
    {
        if(current<0 || current>=Steps.Length)return -1;
        if(displaced)
        {
            int pad=-1;float best=2.1f;
            for(int i=0;i<Steps.Length;i++)
            {
                if(Steps[i].Action!=LeapAction.Pad || Math.Abs(pos.Y-Steps[i].Point.Y)>1)continue;
                var d=Vector3.Distance(pos,Steps[i].Point);
                if(d<best){best=d;pad=i;}
            }
            if(pad>=0)return Math.Min(Steps.Length-1,pad+1);
        }
        var here=Steps[current];
        if(!fell && !displaced && (here.Action!=LeapAction.Walk || Vector3.Distance(pos,here.Point)<1.5f))return -1;
        int first=fell ? 0 : current+1;
        int last=displaced || fell ? Steps.Length-1 : Math.Min(current+12,Steps.Length-1);
        float score=float.MaxValue;int result=-1;
        for(int i=first;i<=last;i++)
        {
            var s=Steps[i];
            if(!fell && !displaced && s.Action==LeapAction.Pad)break;
            float dy=Math.Abs(s.Point.Y-pos.Y),flat=Vector2.Distance(new(pos.X,pos.Z),new(s.Point.X,s.Point.Z));
            if(dy>(fell?.85f:.58f) || flat>(fell?2.1f:displaced?1.5f:.88f))continue;
            float value=flat+dy*1.8f+Math.Abs(i-current)*.004f;
            if(value<score){score=value;result=i;}
        }
        return result==current ? -1 : result;
    }

    public static bool OwnsPath(IReadOnlyList<Vector3>? remaining,Vector3 goal,int issued) =>
        remaining is {Count:>0} && remaining.Count<=issued &&
        Vector3.DistanceSquared(remaining[^1],goal)<.01f;

    public static bool ContinueWalk(int left,float gap,double elapsed,double idle) =>
        float.IsFinite(gap) && elapsed<=5 && idle<=.9 && (left>0 || elapsed<=.25);

    public static bool ReachedPickup(float distance,float dy) =>
        distance<.28f && Math.Abs(dy)<.55f;

    public static bool Passed(Vector3 from,Vector3 goal,Vector3 pos)
    {
        var line=goal-from;line.Y=0;
        var extra=pos-goal;extra.Y=0;
        return line.LengthSquared()>.04f && extra.Length()<1.2f && Math.Abs(pos.Y-goal.Y)<.58f &&
            Vector3.Dot(extra,line)>=0 && Vector3.Cross(extra,Vector3.Normalize(line)).Length()<.43f;
    }

    public static bool LikelyPickup(bool seen,bool active,bool nearby,double sinceTouch,int misses)
        =>seen && !active && nearby && sinceTouch>=0 && sinceTouch<2 && misses>=2;

    public static bool MatchCup(uint id,Vector3 pos,Vector3 anchor) =>
        TrophyObject(id,JumpRecorder.Horizontal(pos,anchor)) && Math.Abs(pos.Y-anchor.Y)<=.62f;

    public static bool TrophyObject(uint id,float gap) =>
        id is 2009588 or 2009589 or 2009590 && gap<=.35f;

    // Union of directed routes with short walk bridges checked again on live terrain.
    // Excluding pickup nodes also removes the long round trips leading to them.
    public LeapStep[] PlanFrom(LeapPath direct, Vector3 start, HashSet<Vector3> targets,
        HashSet<(Vector3 From,Vector3 To)> blocked)
    {
        if(direct.Zone!=Zone || direct.Duty!=Duty || direct.Filter!=Filter || direct.Speed!=Speed)
            return [];
        if(targets.Count==0 && blocked.Count==0)
        {
            int index=Array.FindIndex(direct.Steps,s=>s.Point==start);
            if(index>=0)return direct.Steps[(index+1)..];
        }
        var edges=new Dictionary<Vector3,List<LeapStep>>();
        foreach(var path in new[]{direct,this})
        {
            var from=path.Steps[0].Point;
            foreach(var next in path.Steps.Skip(1))
            {
                if(next.Action==LeapAction.Pickup && !targets.Contains(next.Point))
                {
                    // A just-collected pickup can still be the current origin.
                    if(next.Point==start && from!=start && !blocked.Contains((start,from)))
                    {
                        if(!edges.TryGetValue(start,out var leave))edges[start]=leave=[];
                        leave.Add(new(LeapAction.Walk,from));
                    }
                    continue;
                }
                if(!blocked.Contains((from,next.Point)) && next.Point!=from)
                {
                    if(!edges.TryGetValue(from,out var list))edges[from]=list=[];
                    list.Add(next);
                }
                if(next.Action is LeapAction.Walk or LeapAction.Pickup &&
                   Math.Abs(from.Y-next.Point.Y)<.55f && Vector3.DistanceSquared(from,next.Point)<16 &&
                   from!=next.Point && !blocked.Contains((next.Point,from)))
                {
                    if(!edges.TryGetValue(next.Point,out var back))edges[next.Point]=back=[];
                    back.Add(new(LeapAction.Walk,from));
                }
                from=next.Point;
            }
        }
        // Only cross between routes on the same sampled, continuously supported floor.
        foreach(var (a,b) in Bridges)
        {
            if(!edges.TryGetValue(a,out var forward) || !edges.TryGetValue(b,out var reverse))continue;
            if(!blocked.Contains((a,b)))forward.Add(new(LeapAction.Walk,b));
            if(!blocked.Contains((b,a)))reverse.Add(new(LeapAction.Walk,a));
        }
        // Only an edge to Finish, never a bypass of a live pickup. WalkSurface
        // verifies the segment at runtime and a failed edge stays excluded.
        if(Zone==1098 && Duty==929 && Filter==0x421C3)
        {
            Vector3 exit=new(-7.423f,69f,-205.474f);
            var end=direct.Steps[^1];
            if(end.Action==LeapAction.Finish && Math.Abs(end.Point.Y-exit.Y)<.1f &&
                Vector3.Distance(exit,end.Point)<7.6f && edges.TryGetValue(exit,out var legs) &&
                !blocked.Contains((exit,end.Point)))legs.Add(end);
        }
        List<LeapStep>? Leg(Vector3 origin,Vector3 end)
        {
            var q=new PriorityQueue<Vector3,float>();
            var dist=new Dictionary<Vector3,float>{{origin,0}};
            var prev=new Dictionary<Vector3,(Vector3 From,LeapStep Step)>();
            q.Enqueue(origin,0);
            while(q.TryDequeue(out var here,out var cost))
            {
                if(cost>dist[here])continue;
                if(here==end)
                {
                    List<LeapStep> leg=[];
                    while(here!=origin){var link=prev[here];leg.Add(link.Step);here=link.From;}
                    leg.Reverse();return leg;
                }
                if(!edges.TryGetValue(here,out var options))continue;
                foreach(var next in options)
                {
                    if(next.Action==LeapAction.Finish && next.Point!=end)continue;
                    float price=next.Action==LeapAction.Pad ? 1 :
                        Vector3.Distance(here,next.Point)+(next.Action==LeapAction.Jump?2:.04f);
                    float value=cost+price;
                    if(dist.TryGetValue(next.Point,out var old) && old<=value)continue;
                    dist[next.Point]=value;prev[next.Point]=(here,next);q.Enqueue(next.Point,value);
                }
            }
            return null;
        }
        List<LeapStep> result=[];
        var cursor=start;
        var finish=direct.Steps[^1];
        foreach(var target in Steps.Where(s=>s.Action==LeapAction.Pickup && targets.Contains(s.Point)))
        {
            if(result.Any(s=>s.Action==LeapAction.Pickup && s.Point==target.Point))continue;
            if(Leg(cursor,target.Point) is not {} leg || Leg(target.Point,finish.Point)==null)continue;
            result.AddRange(leg);
            if(leg.Count==0 || leg[^1].Action!=LeapAction.Pickup)result.Add(target);
            cursor=target.Point;
        }
        if(Leg(cursor,finish.Point) is not {} tail)return [];
        result.AddRange(tail);
        if(result.Count>0 && result[^1].Action!=LeapAction.Finish)result.Add(finish);
        return result.ToArray();
    }

    // Sylphstep 1-3. Only splice the known route revision. Coordinates are
    // stationary starts and confirmed landings, never midair or respawn frames.
    internal LeapPath WithObservedLines()
    {
        if(Zone!=1098 || Duty!=929 || Filter!=0x421C3 || Speed!=6 ||
            Steps.Length!=(Collect?271:166))return this;
        static LeapStep W(float x,float y,float z)=>new(LeapAction.Walk,new(x,y,z));
        static LeapStep J(float x,float y,float z)=>new(LeapAction.Jump,new(x,y,z));
        var result=Steps.ToList();
        bool Replace(int index,int last,Vector3 anchor,params LeapStep[] line)
        {
            if(Vector3.Distance(Steps[index].Point,anchor)>.04f ||
                Steps[index..(last+1)].Any(s=>s.Action is not (LeapAction.Walk or LeapAction.Jump)))return false;
            result.RemoveRange(index,last-index+1);
            result.InsertRange(index,line);
            return true;
        }
        // Apply in descending order. Keep trophy, launch pad and finish nodes intact.
        if(Collect)
        {
            if(!Replace(240,244,new(-15.9f,70.39f,-204),
                W(-16.532f,70.626f,-204.182f),
                J(-13.532f,71.880f,-204.516f),
                W(-13.285f,71.930f,-204.555f),
                J(-7.423f,69.000f,-205.474f)))return this;
            if(!Replace(227,238,new(-22.5f,65.8f,-194.4f),
                W(-21.743f,65.786f,-194.051f),
                J(-25.239f,66.889f,-196.507f),
                J(-23.207f,67.654f,-198.914f),
                J(-20.726f,68.279f,-199.447f),
                J(-19.265f,69.383f,-201.811f),
                J(-16.532f,70.626f,-204.182f)))return this;
        }
        // The successful second ascent uses an extra platform before the fork.
        if(!Replace(Collect?207:138,Collect?211:142,new(-37.5f,64f,-177.9f),
            W(-40.17f,63.06f,-176.62f),W(-38.04f,63.86f,-175.91f),
            W(-37.334f,64.115f,-176.057f),
                J(-34.882f,64.440f,-177.450f),
                J(-32.954f,65.779f,-179.175f),
                J(-31.917f,66.871f,-182.074f)))return this;
        if(Collect)
        {
            if(!Replace(203,206,new(-48,61.2f,-181.2f),
                W(-48.745f,61.550f,-181.822f),
                J(-43.590f,61.259f,-179.140f),
                J(-40.726f,62.837f,-177.025f)))return this;
            if(!Replace(197,201,new(-42.6f,59.157f,-189.3f),
                W(-42.8f,58.41f,-192.43f),
                W(-44.011f,58.814f,-192.057f),
                J(-45.890f,59.372f,-188.317f),
                J(-45.813f,60.072f,-185.824f),
                J(-45.165f,60.444f,-183.327f),
                J(-48.476f,61.561f,-181.764f)))return this;
        }
        else if(!Replace(130,137,new(-42.6f,59.157f,-189.3f),
            W(-42.8f,58.41f,-192.43f),W(-43.3f,58.79f,-191.44f),
            W(-43.605f,58.876f,-191.323f),
            J(-45.265f,59.372f,-188.384f),
            J(-45.542f,60.072f,-186.003f),
            J(-44.116f,60.444f,-183.224f),
            J(-43.232f,61.259f,-179.905f),
            J(-41.512f,62.671f,-176.728f)))return this;
        // Both climbs crossed these five platforms in the same order.
        if(!Replace(Collect?187:120,Collect?196:129,new(-32.1f,51.8f,-183),
            W(-30.008f,51.769f,-181.858f),
            J(-29.363f,52.476f,-186.805f),
            J(-30.662f,53.435f,-189.628f),
            J(-32.774f,54.774f,-191.663f),
            J(-36.569f,55.972f,-193.101f),
            J(-40.418f,57.689f,-192.657f)))return this;
        // Take the deep drop from the observed upper shoulder rather than the lip.
        if(!Replace(Collect?101:49,Collect?102:50,new(33,44.71f,-114.6f),
            W(32.364f,44.737f,-113.243f)))return this;
        // The observed high shelf reconnects to the flat basin before the pad.
        if(Collect && !Replace(76,82,new(-17.4f,19.01f,-84.9f),
            W(-16.426f,19.196f,-83.944f),J(-11.665f,17.578f,-89.179f),
            J(-3.834f,10.361f,-91.752f)))return this;
        // Approach from the flat shoulder before the downhill lip.
        if(!Replace(Collect?9:8,Collect?11:10,new(24.9f,15.49f,-41.7f),
            W(24.831f,15.725f,-40.323f),J(23.10f,16.663f,-44.40f)))return this;
        return this with {Steps=result.ToArray()};
    }

    public static LeapPath[] Load(bool observed=true)
    {
        using var stream=typeof(LeapPath).Assembly.GetManifestResourceStream("LeapPaths.gz")!;
        using var unzip=new System.IO.Compression.GZipStream(stream,System.IO.Compression.CompressionMode.Decompress);
        var paths=System.Text.Json.JsonSerializer.Deserialize<LeapPath[]>(unzip,new System.Text.Json.JsonSerializerOptions{IncludeFields=true})!;
        return observed ? paths.Select(p=>p.WithObservedLines()).ToArray() : paths;
    }

    public int Nearest(Vector3 pos,int hint) => Locate(pos,hint,3f,.65f,-1);

    public int Locate(Vector3 pos,int hint,float maxHorizontal,float maxVertical,int exclude)
    {
        int index=-1;
        float best=maxHorizontal*maxHorizontal;
        for(int i=0;i<Steps.Length;i++)
        {
            if(i==exclude)continue;
            var delta=Steps[i].Point-pos;
            if(Math.Abs(delta.Y)>maxVertical)continue;
            float flat2=delta.X*delta.X+delta.Z*delta.Z;
            float score=flat2+delta.Y*delta.Y*3+Math.Min(1,Math.Abs(i-hint)*.025f);
            if(score<best){best=score;index=i;}
        }
        // Also project onto walkable segments so mid-segment starts do not miss.
        for(int i=1;i<Steps.Length;i++)
        {
            if(i==exclude || Steps[i].Action is LeapAction.Jump or LeapAction.Pad)continue;
            var a=Steps[i-1].Point;
            var b=Steps[i].Point;
            var ab=b-a;
            float len2=ab.X*ab.X+ab.Z*ab.Z;
            if(len2<.04f)continue;
            float t=Math.Clamp(((pos.X-a.X)*ab.X+(pos.Z-a.Z)*ab.Z)/len2,0,1);
            var proj=Vector3.Lerp(a,b,t);
            var delta=proj-pos;
            if(Math.Abs(delta.Y)>maxVertical)continue;
            float flat2=delta.X*delta.X+delta.Z*delta.Z;
            float score=flat2+delta.Y*delta.Y*3+Math.Min(1,Math.Abs(i-hint)*.025f);
            if(score<best){best=score;index=i;}
        }
        return index;
    }
}

// Keep a short-lived record of directed, failed lines across restarts in the same instance.
internal sealed class WalkFailures
{
    private readonly List<(Vector3 Start,Vector3 Goal,double Until)> entries=[];
    public void Clear()=>entries.Clear();
    public void Add(Vector3 start,Vector3 goal,double t)
    {
        if(JumpRecorder.Horizontal(start,goal)<.12f)return;
        entries.RemoveAll(e=>e.Until<=t || Vector3.Distance(e.Start,start)<.2f && Vector3.Distance(e.Goal,goal)<.15f);
        if(entries.Count>=32)entries.RemoveAt(0);
        entries.Add((start,goal,t+18));
    }
    public bool Contains(Vector3 start,Vector3 end,double t)
    {
        var v=Ballistics.Flat(end-start);
        if(v.LengthSquared()<.01f)return false;
        foreach(var e in entries)
        {
            if(e.Until<=t || Math.Abs(start.Y-e.Start.Y)>.75f)continue;
            var direction=Ballistics.Flat(e.Goal-e.Start);
            if(Vector3.Dot(Vector3.Normalize(v),Vector3.Normalize(direction))<.88f)continue;
            var u=Ballistics.Flat(e.Start-start);
            float f=Vector3.Dot(u,v)/v.LengthSquared();
            if(f<0 && u.Length()>.34f || f>1)continue;
            if((u-Math.Clamp(f,0,1)*v).Length()<.30f)return true;
        }
        return false;
    }
    public static IEnumerable<Vector3> Bends(Vector3 from,Vector3 goal)
    {
        var line=Ballistics.Flat(goal-from);
        if(line.LengthSquared()<.09f || line.LengthSquared()>100)yield break;
        var side=Vector3.Normalize(Vector3.Cross(Vector3.UnitY,line));
        foreach(float width in new[]{.48f,.8f,1.2f,1.6f})
        foreach(float f in new[]{.35f,.65f,0f})
        foreach(int sign in new[]{1,-1})
            yield return Vector3.Lerp(from,goal,f)+side*(width*sign);
    }
}
