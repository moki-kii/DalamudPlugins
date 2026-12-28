using System.IO.Compression;
using System.Numerics;
using System.Buffers.Binary;

namespace AutoGATE;

internal readonly record struct Prize(uint Id,Vector3 Point,byte Tier)
{
    public int Value=>Tier switch {1=>500,2=>300,_=>100};
}
internal static class MedalTable
{
    public static bool Complete(Dictionary<uint,byte> entries)=>entries.Count==10 &&
        entries.Values.Count(x=>x==1)==1 && entries.Values.Count(x=>x==2)==3 && entries.Values.Count(x=>x==3)==6;

    public static int TierForCount(int required)=>required switch {1=>1,3=>2,6=>3,_=>0};

    // A complete table has ten distinct placements in the current layout.
    public static Dictionary<uint,byte>? Decode(ReadOnlySpan<byte> data,HashSet<uint> ids)
    {
        if(ids.Count!=16)return null;
        Dictionary<uint,byte>? result=null;
        for(int offset=20;offset+40<=data.Length;offset+=4)
        {
            if(!ids.Contains(BinaryPrimitives.ReadUInt32LittleEndian(data[offset..])-16))continue;
            var table=new Dictionary<uint,byte>();
            for(int j=0;j<10;j++)
            {
                var id=BinaryPrimitives.ReadUInt32LittleEndian(data[(offset+4*j)..])-16;
                var tier=data[offset-17+j];
                if(!ids.Contains(id) || tier is <1 or >3 || !table.TryAdd(id,tier))break;
            }
            if(!Complete(table))continue;
            if(result!=null && table.Any(k=>result.GetValueOrDefault(k.Key)!=k.Value))return null;
            result=table;
        }
        return result;
    }
}

internal sealed class CourseFailures
{
    readonly Dictionary<(Vector3 From,Vector3 To),double> recent=new();
    public void Clear()=>recent.Clear();
    public void Record(Vector3 from,Vector3 to,double now)
    {
        recent[(from,to)]=now;
        if(recent.Count>24)recent.Remove(recent.MinBy(x=>x.Value).Key);
    }
    public (Vector3 From,Vector3 To)[] Active(double now)=>recent.Where(x=>now-x.Value<18)
        .OrderByDescending(x=>x.Value).Take(8).Select(x=>x.Key).ToArray();
}

internal static class CourseBarrier
{
    // 608, upper layer only. The statue mesh returns floor samples behind its collision wall.
    public static bool Inside(uint duty,Vector3 p)=>duty==608 &&
        (p.X is >-10.9f and <7.3f && p.Z is >-105 and <-86.65f && p.Y is >-51 and <-40 ||
         p.X is >-11.87f and <-10.3f && p.Z is >-100.4f and <-98.6f && p.Y is >-50.65f and <-47.95f);

    public static bool Blocked(uint duty,Vector3 a,Vector3 b)
    {
        if(duty!=608 || Math.Max(a.Y,b.Y)<-51 || Math.Min(a.Z,b.Z)>=-86.65f)return false;
        if(Inside(duty,b))return true;
        bool outside=!Inside(duty,a);
        int n=(int)MathF.Ceiling(Vector3.Distance(a,b)/.20f);
        for(int i=1;i<n;i++)
        {
            if(!Inside(duty,Vector3.Lerp(a,b,i/(float)n)))outside=true;
            else if(outside)return true;
        }
        return false;
    }
}

internal sealed class CourseGraph
{
    internal readonly record struct Link(int To,LeapAction Action,float Cost,float Seconds);
    internal readonly record struct Trip(LeapStep[] Steps,int Value,float Seconds,int Count);
    readonly List<Vector3> xyz=[];
    readonly List<List<Link>> edges=[];
    readonly Dictionary<(int,int),List<int>> columns=new();
    readonly Dictionary<Vector3,int> nodes=[];
    readonly int[] root;
    readonly int[] depth;

    // Grid distance to the closest exposed side, capped on broad terraces.
    int[] Clearance(int count)
    {
        int[] margin=new int[count];
        Array.Fill(margin,6);
        var queue=new Queue<int>();
        for(int i=0;i<count;i++)
            if(edges[i].Count<4){margin[i]=0;queue.Enqueue(i);}
        while(queue.TryDequeue(out var i))
            foreach(var e in edges[i])
                if(margin[e.To]>margin[i]+1)
                {margin[e.To]=margin[i]+1;queue.Enqueue(e.To);}
        return margin;
    }

    int Interior(int start,int rim,int initial)
    {
        int best=initial;
        float score=float.PositiveInfinity;
        var a=xyz[start];var b=xyz[rim];
        int x=Cell(b.X),z=Cell(b.Z);
        for(int u=x-4;u<=x+4;u++)
        for(int v=z-4;v<=z+4;v++)
        {
            if(!columns.TryGetValue((u,v),out var col))continue;
            foreach(int i in col)
            {
                if(root[i]!=root[rim] || Math.Abs(xyz[i].Y-b.Y)>.24f)continue;
                float d=D(a,xyz[i]),offset=D(b,xyz[i]);
                float spare=speed*Ballistics.Duration(xyz[i].Y-a.Y)-d;
                if(d<1.25f || offset>1.24f || !float.IsFinite(spare) || spare<-.05f)continue;
                float cost=1.8f*Math.Max(0,3-depth[i])+Math.Max(0,.52f-spare)*6+offset*.24f+d*.14f;
                if(cost>=score || !Line(b,xyz[i]))continue;
                score=cost;best=i;
            }
        }
        return best;
    }

    float Risk(int from,int to)
    {
        var a=xyz[from];var b=xyz[to];
        float dist=D(a,b),dy=b.Y-a.Y;
        int k=to<depth.Length?to:Snap(b,.34f,.34f);
        float margin=k<0?0:depth[k]*.30f;
        float spare=speed*Ballistics.Duration(dy)-dist;
        if(!float.IsFinite(spare))return 60;
        float cost=Math.Max(0,.72f-margin)*7+Math.Max(0,.6f-spare)*6+
            MathF.Pow(Math.Max(0,dist-3.25f),2)*1.7f+Math.Max(0,Math.Abs(dy)-1.30f)*2+MathF.Pow(Math.Max(0,-dy-2.2f),2)*2;
        if(dist>3.1f)
        {
            int first=Snap(a,.4f,.35f);
            for(int n=2;n<=6;n++)
            {
                int mid=Snap(Vector3.Lerp(a,b,n/8f),.32f,1.25f);
                if(mid>=0 && depth[mid]>=1 && (first<0 || root[mid]!=root[first]) &&
                   (k<0 || root[mid]!=root[k])){cost+=9;break;}
            }
        }
        return cost;
    }
    readonly float speed;
    public readonly uint Duty,Filter;
    public readonly Vector3 Start,End;
    public readonly Prize[] Sites=new Prize[16];
    public int Count=>xyz.Count;
    public readonly int JumpLinks;
    static int Cell(float x)=>(int)MathF.Round(x/.3f);
    static float D(Vector3 a,Vector3 b)=>JumpRecorder.Horizontal(a,b);
    int Add(Vector3 p)
    {
        if(nodes.TryGetValue(p,out int id))return id;
        int n=xyz.Count;nodes[p]=n;xyz.Add(p);edges.Add([]);return n;
    }
    int Root(int i)
    {
        while(root[i]!=i){root[i]=root[root[i]];i=root[i];}
        return i;
    }
    int Snap(Vector3 p,float range=.26f,float height=.28f)
    {
        int id=-1,x=Cell(p.X),z=Cell(p.Z),r=(int)MathF.Ceiling(range/.3f);
        float best=float.MaxValue;
        for(int i=x-r;i<=x+r;i++)
        for(int j=z-r;j<=z+r;j++)
        {
            if(!columns.TryGetValue((i,j),out var set))continue;
            foreach(int k in set)
            {
                var q=xyz[k];
                float h=Math.Abs(q.Y-p.Y);
                if(h>height || D(p,q)>range || CourseBarrier.Inside(Duty,q))continue;
                float score=Vector3.DistanceSquared(q,p)+h*h*2;
                if(score<best){id=k;best=score;}
            }
        }
        return id;
    }
    void Connect(int a,int b,LeapAction action,float cost,bool measured=false)
    {
        if(a==b || a<0 || b<0 || action!=LeapAction.Pad && CourseBarrier.Blocked(Duty,xyz[a],xyz[b]))return;
        float seconds=Math.Max(.005f,cost);
        if(action==LeapAction.Jump && !measured)cost+=Risk(a,b);
        edges[a].Add(new(b,action,Math.Max(.005f,cost),seconds));
    }
    void Walk(int a,int b,float penalty=0)
    {
        float cost=Vector3.Distance(xyz[a],xyz[b])/speed+penalty;
        Connect(a,b,LeapAction.Walk,cost);Connect(b,a,LeapAction.Walk,cost);
    }
    internal bool Line(Vector3 a,Vector3 b)
    {
        if(CourseBarrier.Blocked(Duty,a,b))return false;
        int n=(int)MathF.Ceiling(D(a,b)/.16f);
        if(n>54)return false;
        int patch=-1;
        for(int i=0;i<=n;i++)
        {
            int k=Snap(Vector3.Lerp(a,b,i/(float)Math.Max(1,n)),.235f,.22f);
            if(k<0 || patch>=0 && root[k]!=patch)return false;
            patch=root[k];
        }
        return true;
    }
    int Anchor(Vector3 p)
    {
        if(nodes.TryGetValue(p,out int known))return known;
        int k=Snap(p,.53f,.53f),n=Add(p);
        if(k>=0)Walk(n,k);
        return n;
    }

    public CourseGraph(uint duty,float pace,LeapPath[] routes)
    {
        speed=Math.Clamp(pace,6,7.8f);
        using var input=typeof(CourseGraph).Assembly.GetManifestResourceStream("CourseGrid.zip")!;
        using var archive=new ZipArchive(input,ZipArchiveMode.Read);
        var entry=archive.GetEntry(duty.ToString()) ?? throw new InvalidDataException("地图未收录");
        using var reader=new BinaryReader(entry.Open());
        Vector3 V()=>new(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        Duty=reader.ReadUInt32();Filter=reader.ReadUInt32();Start=V();End=V();
        if(Duty!=duty)throw new InvalidDataException();
        for(int i=0;i<16;i++)Sites[i]=new(reader.ReadUInt32(),V(),0);
        var pads=new (Vector3 a,Vector3 b)[reader.ReadInt32()];
        for(int i=0;i<pads.Length;i++)pads[i]=(V(),V());
        int total=(int)(entry.Length-292-pads.Length*24)/6;
        for(int i=0;i<total;i++)
        {
            int x=reader.ReadInt16(),y=reader.ReadInt16(),z=reader.ReadInt16();
            var key=(x/30,z/30);
            if(!columns.TryGetValue(key,out var list))columns[key]=list=[];
            list.Add(Add(new(x/100f,y/100f,z/100f)));
        }
        int cells=Count;
        root=Enumerable.Range(0,cells).ToArray();
        for(int i=0;i<cells;i++)
        {
            var a=xyz[i];
            foreach(var key in new[]{(Cell(a.X)+1,Cell(a.Z)),(Cell(a.X),Cell(a.Z)+1)})
                if(columns.TryGetValue(key,out var col))
                    foreach(int j in col)
                        if(Math.Abs(a.Y-xyz[j].Y)<=.24f && !CourseBarrier.Blocked(Duty,a,xyz[j]) && !CourseBarrier.Inside(Duty,a)){Walk(i,j);root[Root(i)]=Root(j);}
        }
        for(int i=0;i<cells;i++)root[i]=Root(i);
        depth=Clearance(cells);
        // Keep alternative approaches to each platform, grouped by direction.
        var bins=new Dictionary<(int,int),List<int>>();
        var candidates=new Dictionary<(int,int,int),(int a,int b,float score)>();
        void Consider(int i,int j,float d,float rise)
        {
            if(rise>1.76f || rise< -14f || d<1.2f || d>speed*Ballistics.Duration(rise)+.28f)return;
            var delta=xyz[j]-xyz[i];
            var key=(root[i],root[j],(int)MathF.Round(MathF.Atan2(delta.Z,delta.X)*2));
            float score=Math.Abs(d-2.6f)+Math.Abs(rise)*.25f+Math.Max(0,d-speed*Ballistics.Duration(rise)+.6f)*4;
            if(!candidates.TryGetValue(key,out var old) || old.score>score)candidates[key]=(i,j,score);
        }
        for(int i=0;i<cells;i++)
        {
            if(edges[i].Count>=4 || CourseBarrier.Inside(Duty,xyz[i]))continue;
            var a=xyz[i];int x=(int)MathF.Floor(a.X/8),z=(int)MathF.Floor(a.Z/8);
            for(int u=x-1;u<=x+1;u++)
            for(int v=z-1;v<=z+1;v++)
            {
                if(!bins.TryGetValue((u,v),out var list))continue;
                foreach(int j in list)
                {
                    if(root[i]==root[j])continue;
                    var b=xyz[j];float d=D(a,b);
                    if(d>8)continue;
                    Consider(i,j,d,b.Y-a.Y);Consider(j,i,d,a.Y-b.Y);
                }
            }
            if(!bins.TryGetValue((x,z),out var bucket))bins[(x,z)]=bucket=[];
            bucket.Add(i);
        }
        foreach(var c in candidates.Values)
        {
            var a=xyz[c.a];var b=xyz[c.b];
            var dir=Vector3.Normalize(Ballistics.Flat(b-a));
            int from=Snap(a-dir*.45f,.26f,.16f),to=Snap(b+dir*.32f,.24f,.16f);
            if(from<0 || root[from]!=root[c.a])from=c.a;
            if(to<0 || root[to]!=root[c.b])to=c.b;
            if(D(xyz[from],xyz[to])>speed*Ballistics.Duration(xyz[to].Y-xyz[from].Y)+.4f)to=c.b;
            to=Interior(from,c.b,to);
            dir=Vector3.Normalize(Ballistics.Flat(xyz[to]-xyz[from]));
            var start=xyz[from];var land=xyz[to];
            float air=Ballistics.Duration(land.Y-start.Y);
            if(!float.IsFinite(air) || D(start,land)>speed*air+.40f || !Line(start,a) || !Line(b,land))continue;
            bool clear=true;
            for(int k=1;k<10;k++)
            {
                float f=k*.1f;var p=Vector3.Lerp(start,land,f);
                p.Y=start.Y+Ballistics.Rise(f*air);
                if(Snap(p,.19f,.105f)>=0 || Snap(p+Vector3.UnitY*1.3f,.20f,.30f)>=0)
                {clear=false;break;}
            }
            if(!clear)continue;
            // Estimate runway on this platform before committing to a long or uphill edge.
            float reserve=speed*air-D(start,land);
            float runway=reserve<.45f ? .9f : .48f;
            float risk=Line(start-dir*runway,start) ? 0 : reserve<.45f ? 5f : 1.4f;
            if(reserve<0)risk+=3;
            Connect(from,to,LeapAction.Jump,air+.62f+c.score*.07f+risk);JumpLinks++;
        }
        foreach(var pair in pads)
        {
            int a=Snap(pair.a,1,.85f),b=Snap(pair.b,1.5f,1.2f);
            if(a<0 || b<0)continue;
            int trigger=Add(pair.a);Walk(a,trigger);Connect(trigger,b,LeapAction.Pad,1.8f);
        }
        // Retain measured trajectories, including deep drops and narrow steps.
        var sets=routes.Where(r=>r.Duty==Duty && r.Filter==Filter).ToArray();
        if(sets.Length==0)throw new InvalidDataException("课程编号不一致");
        float limit=Math.Max(speed,sets.Min(r=>r.Speed));
        foreach(var r in sets.Where(r=>r.Speed<=limit))
        {
            int last=Anchor(r.Steps[0].Point);
            foreach(var s in r.Steps.Skip(1))
            {
                if(s.Action==LeapAction.Pickup)continue;
                int n=Anchor(s.Point);
                if(s.Action is LeapAction.Jump or LeapAction.Pad)
                    Connect(last,n,s.Action,s.Action==LeapAction.Pad?1.7f:1.02f);
                else if(D(xyz[last],s.Point)<14 && Math.Abs(xyz[last].Y-s.Point.Y)<4)
                    Walk(last,n);
                last=n;
            }
            if(Vector3.Distance(Start,r.Steps[0].Point)<.1f)Walk(Anchor(Start),Anchor(r.Steps[0].Point));
            if(Vector3.Distance(End,r.Steps[^1].Point)<.1f)Walk(last,Anchor(End));
            foreach(var bridge in r.Bridges)Walk(Anchor(bridge.A),Anchor(bridge.B));
        }
        if(Duty==608)
        {
            // 3-3, successive platforms from the 28 Dec run. Reverse links still require live checks.
            void Stair(Vector3[] steps)
            {
                int prior=-1;
                foreach(var point in steps)
                {
                    int n=Anchor(point);
                    if(prior>=0)
                    {
                        Connect(prior,n,LeapAction.Jump,1.16f,true);
                        Connect(n,prior,LeapAction.Jump,1.18f,true);
                    }
                    prior=n;
                }
            }
            Stair([new(-12.42f,-54.083f,-98.11f),new(-12.60f,-52.433f,-100.90f),
                new(-14.26f,-50.933f,-101.76f),new(-12.63f,-50.183f,-98.89f),
                new(-12.25f,-48.433f,-98.25f),new(-13.13f,-47.183f,-100.35f),
                new(-13.95f,-46.433f,-101.89f),new(-14.46f,-44.933f,-103.56f)]);
            Stair([new(2.68f,-53.933f,-72.76f),new(4.14f,-53.183f,-70.25f),
                new(5.30f,-51.433f,-69.82f),new(3.93f,-50.183f,-71.48f),
                new(3.04f,-49.433f,-72.90f),new(2.04f,-47.933f,-74.30f),
                new(.23f,-48.308f,-76.96f),new(.58f,-46.808f,-79.765f)]);
        }
        Anchor(Start);Anchor(End);
        foreach(var site in Sites)Anchor(site.Point);
    }

    internal int ReachableSites()
    {
        var incoming=Enumerable.Range(0,Count).Select(_=>new List<int>()).ToArray();
        for(int i=0;i<Count;i++)foreach(var e in edges[i])incoming[e.To].Add(i);
        bool[] Reach(int start,bool reverse)
        {
            var seen=new bool[Count];seen[start]=true;
            var pending=new Queue<int>();pending.Enqueue(start);
            while(pending.TryDequeue(out int i))
                foreach(int j in reverse ? incoming[i] : edges[i].Select(e=>e.To))
                    if(!seen[j]){seen[j]=true;pending.Enqueue(j);}
            return seen;
        }
        var from=Reach(nodes[Start],false);
        var to=Reach(nodes[End],true);
        return Sites.Count(p=>from[nodes[p.Point]] && to[nodes[p.Point]]);
    }

    public Trip Plan(Vector3 position,Prize[] wanted,float budget,(Vector3 From,Vector3 To)[] avoid)
    {
        int origin=nodes.TryGetValue(position,out int k)?k:Snap(position,1.45f,.68f);
        if(origin<0)return new([],0,0,0);
        var prizes=wanted.Where(w=>Sites.Any(p=>w.Id==p.Id && Vector3.Distance(p.Point,w.Point)<.15f))
            .DistinctBy(p=>p.Id).OrderByDescending(p=>p.Value).Take(10).ToArray();
        int n=prizes.Length;
        int[] stops=[origin,..prizes.Select(p=>nodes[Sites.First(s=>s.Id==p.Id).Point]),nodes[End]];
        var trees=new (float[] cost,int[] prev,LeapAction[] how)[n+1];
        var denied=new HashSet<(int,int)>();
        foreach(var (a,b) in avoid)
        {
            for(int i=0;i<Count;i++)
            {
                if(Vector3.DistanceSquared(xyz[i],a)>1.44f)continue;
                foreach(var e in edges[i])
                    if(Vector3.DistanceSquared(xyz[e.To],b)<.85f)denied.Add((i,e.To));
            }
        }
        for(int source=0;source<=n;source++)
        {
            var dist=new float[Count];Array.Fill(dist,float.PositiveInfinity);
            var prev=new int[Count];var how=new LeapAction[Count];
            // Select a safe path by cost, then budget by travel time without the safety penalties.
            var seconds=new float[Count];Array.Fill(seconds,float.PositiveInfinity);seconds[stops[source]]=0;
            trees[source]=(seconds,prev,how);
            var q=new PriorityQueue<int,float>();q.Enqueue(stops[source],0);dist[stops[source]]=0;
            var pending=stops.ToHashSet();
            while(q.TryDequeue(out int a,out float cost))
            {
                if(cost>dist[a])continue;
                if(pending.Remove(a) && pending.Count==0)break;
                foreach(var e in edges[a])
                {
                    // A costly connection is still preferable to disconnecting the finish.
                    float c=cost+e.Cost+(denied.Contains((a,e.To)) ? 9f : 0f);
                    if(c>=dist[e.To])continue;
                    dist[e.To]=c;seconds[e.To]=seconds[a]+e.Seconds;prev[e.To]=a;how[e.To]=e.Action;q.Enqueue(e.To,c);
                }
            }
        }
        int stride=n+1,size=(1<<n)*stride;
        var times=new float[size];Array.Fill(times,float.PositiveInfinity);times[0]=0;
        var back=new int[size];
        int best=-1,reward=-1;float duration=float.PositiveInfinity;
        for(int mask=0;mask<(1<<n);mask++)
        {
            int value=0;
            for(int j=0;j<n;j++)if((mask&(1<<j))!=0)value+=prizes[j].Value;
            for(int i=0;i<=n;i++)
            {
                int at=mask*stride+i;
                float elapsed=times[at];
                if(!float.IsFinite(elapsed))continue;
                float finish=elapsed+trees[i].cost[stops[^1]];
                if(float.IsFinite(finish) && (mask==0 || finish<=budget) &&
                   (value>reward || value==reward && finish<duration))
                {best=at;reward=value;duration=finish;}
                for(int j=1;j<=n;j++)
                {
                    int bit=1<<(j-1);
                    if((mask&bit)!=0)continue;
                    int next=(mask|bit)*stride+j;
                    float t=elapsed+trees[i].cost[stops[j]]+.55f;
                    if(t<times[next] && t<=budget){times[next]=t;back[next]=at;}
                }
            }
        }
        if(best<0)return new([],0,0,0);
        var order=new Stack<int>();order.Push(n+1);
        for(int i=best;i>0;i=back[i])order.Push(i%stride);
        int start=0;
        List<LeapStep> result=[];
        if(Vector3.Distance(position,xyz[origin])>.27f)result.Add(new(LeapAction.Walk,xyz[origin]));
        foreach(int end in order)
        {
            var chain=new List<LeapStep>();
            var tree=trees[start];
            for(int node=stops[end];node!=stops[start];node=tree.prev[node])
                chain.Add(new(tree.how[node],xyz[node]));
            chain.Reverse();
            Vector3 last=xyz[stops[start]];
            for(int j=0;j<chain.Count;j++)
            {
                if(chain[j].Action==LeapAction.Walk)
                {
                    int tail=j;
                    while(tail+1<chain.Count && tail-j<24 && chain[tail+1].Action==LeapAction.Walk)tail++;
                    while(tail>j && (!Line(last,chain[tail].Point) || avoid.Any(pair=>
                        Vector3.DistanceSquared(last,pair.From)<1 && Vector3.DistanceSquared(chain[tail].Point,pair.To)<1)))tail--;
                    j=tail;
                }
                last=chain[j].Point;result.Add(chain[j]);
            }
            if(result.Count>0 && result[^1].Action==LeapAction.Walk && result[^1].Point==xyz[stops[end]])
                result.RemoveAt(result.Count-1);
            result.Add(new(end<=n?LeapAction.Pickup:LeapAction.Finish,xyz[stops[end]]));
            start=end;
        }
        return new(result.ToArray(),reward,duration,order.Count-1);
    }
}
