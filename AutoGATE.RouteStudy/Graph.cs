using System.Numerics;

// Optimistic connectivity only. A component is a patch of walkable samples.
// Edges ignore head clearance, run-up space and minimum jump distance.
sealed partial class Graph
{
    readonly Grid grid;
    readonly int[] parent;
    readonly Dictionary<int,HashSet<int>> edges=new();
    int Root(int i) => parent[i]==i ? i : parent[i]=Root(parent[i]);
    int Patch(Vector3 p,float radius=.55f,float vertical=.4f)
    {
        int i=grid.Snap(p,radius,vertical);
        return i<0 ? -1 : Root(i);
    }
    void Link(int from,int to)
    {
        if(from<0 || to<0 || from==to) return;
        if(!edges.TryGetValue(from,out var list)) edges[from]=list=[];
        list.Add(to);
    }
    public Graph(Grid g,float speed)
    {
        grid=g;
        top=speed;
        parent=Enumerable.Range(0,g.Points.Count).ToArray();
        var rim=new List<int>();
        (int,int)[] directions=[(1,0),(-1,0),(0,1),(0,-1)];
        foreach(var ((x,z),column) in g.Cells)
        foreach(var i in column)
        {
            int count=0;
            foreach(var (dx,dz) in directions)
            {
                if(!g.Cells.TryGetValue((x+dx,z+dz),out var other)) continue;
                foreach(int j in other)
                {
                    if(MathF.Abs(g.Points[i].Y-g.Points[j].Y)>.24f) continue;
                    parent[Root(i)]=Root(j);
                    count++;
                    break;
                }
            }
            if(count<4) rim.Add(i);
        }
        // Bin by elevation as well, so stacked platforms stay independent.
        static int Bin(float x)=>(int)MathF.Floor(x/8);
        var bins=new Dictionary<(int,int,int),List<int>>();
        foreach(int i in rim)
        {
            var a=g.Points[i];
            int x=Bin(a.X),y=Bin(a.Y),z=Bin(a.Z),from=Root(i);
            for(int u=x-1;u<=x+1;u++)
            for(int v=y-g.MaxDrop/8;v<=y+g.MaxDrop/8;v++)
            for(int w=z-1;w<=z+1;w++)
            {
                if(!bins.TryGetValue((u,v,w),out var bucket)) continue;
                foreach(int j in bucket)
                {
                    var d=g.Points[j]-a;
                    if(MathF.Abs(d.Y)>g.MaxDrop) continue;
                    int to=Root(j);
                    if(from==to) continue;
                    float dist2=d.X*d.X+d.Z*d.Z;
                    if(dist2>64) continue;
                    if(Probe){ Gap(from,to,i,j,dist2,d.Y); Gap(to,from,j,i,dist2,-d.Y); }
                    if(Reach(d.Y,dist2,speed)) Candidate(from,to,i,j,dist2,d.Y);
                    if(Reach(-d.Y,dist2,speed)) Candidate(to,from,j,i,dist2,-d.Y);
                }
            }
            if(!bins.TryGetValue((x,y,z),out var here)) bins[(x,y,z)]=here=[];
            here.Add(i);
        }
    }
    static bool Reach(float dy,float dist2,float speed)
    {
        if(dy>1.79f) return false;
        float range=speed*.3545f*(1+MathF.Sqrt(1-dy/1.803f));
        return dist2<=(range+.55f)*(range+.55f);
    }
    Dictionary<int,int> Distances(int start)
    {
        var d=new Dictionary<int,int>();
        if(start<0) return d;
        var queue=new Queue<int>();
        queue.Enqueue(start); d[start]=0;
        while(queue.TryDequeue(out var i))
            if(edges.TryGetValue(i,out var targets))
                foreach(int j in targets)
                    if(d.TryAdd(j,d[i]+1)) queue.Enqueue(j);
        return d;
    }
    public string Check(Vector3 start,Vector3 goal,Vector3[] items,List<(Vector3 In,Vector3 Out)> devices)
    {
        int s=Patch(start,2,1),e=Patch(goal,2,1);
        int direct=Distances(s).GetValueOrDefault(e,-1);
        int connected=0;
        foreach(var (a,b) in devices)
        {
            int from=Patch(a,1.5f,1),to=Patch(b,1,1);
            if(from<0 || to<0) continue;
            Link(from,to); connected++;
            links[(from,to)]=(grid.Snap(a,1.5f,1),grid.Snap(b,1,1),-1);
        }
        var d=Distances(s);
        int best=d.GetValueOrDefault(e,-1);
        if(best<0 && Probe) Report(s,e);
        if(best<0 && top>7.7f)
        {
            var can=new HashSet<int>{e};
            for(int count=-1;count!=can.Count;)
            {
                count=can.Count;
                foreach(var (k,vs) in edges) if(vs.Overlaps(can))can.Add(k);
            }
            Console.WriteLine();
            float min=100; Vector3 left=default,right=default;
            var targets=Enumerable.Range(0,grid.Points.Count).Where(i=>can.Contains(Root(i))).GroupBy(i=>((int)Math.Floor(P(i).X/10),(int)Math.Floor(P(i).Z/10))).ToDictionary(g=>g.Key,g=>g.ToArray());
            foreach(var i in Enumerable.Range(0,grid.Points.Count).Where(i=>d.ContainsKey(Root(i))))
            {
                int x=(int)Math.Floor(P(i).X/10),z=(int)Math.Floor(P(i).Z/10);
                for(int u=x-1;u<=x+1;u++)for(int v=z-1;v<=z+1;v++)
                if(targets.TryGetValue((u,v),out var group))foreach(int j in group)
                {
                    var r=P(j)-P(i);
                    float c=new Vector2(r.X,r.Z).Length()+Math.Max(0,r.Y-1.75f)*4+Math.Max(0,-r.Y-8);
                    if(c<min){min=c;left=P(i);right=P(j);}
                }
            }
            Console.WriteLine($"BRIDGE {left} {right} {min}");
            Console.WriteLine($"gap {start} -> {goal} "+string.Join(" ",devices.Select(t=>$"{t.In}/{d.ContainsKey(Patch(t.In,1.5f,1))}->{t.Out}/{can.Contains(Patch(t.Out,1,1))}"))+" "+string.Concat(items.Select(p=>d.ContainsKey(Patch(p))?'S':can.Contains(Patch(p))?'E':'?')));
        }
        // Only visit candidates from which the goal is still reachable.
        var options=items.Select((p,i)=>(Index:i,Node:Patch(p))).Where(t=>d.ContainsKey(t.Node)
            && Distances(t.Node).ContainsKey(e)).ToList();
        var order=new List<int>();
        int cost=0;
        while(options.Count>0)
        {
            options.RemoveAll(t=>!d.ContainsKey(t.Node));
            if(options.Count==0) break;
            var next=options.MinBy(t=>d[t.Node]);
            cost+=d[next.Node]; order.Add(next.Index+1);
            options.Remove(next); d=Distances(next.Node);
        }
        if(best>=0)
        {
            Start=start; End=goal;
            Bake(s,e,items,order);
            Direct=Steps; Steps=[]; Collect=true;
            Bake(s,e,items,order);
        }
        return $"plain={direct} devices={connected}/{devices.Count} finish={best} via={cost+d.GetValueOrDefault(e,-1)} pickups={order.Count} [{string.Join(',',order)}]";
    }
}
