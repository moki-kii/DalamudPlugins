using System.Numerics;
using AutoGATE;

sealed partial class Graph
{
    readonly float top;
    readonly Dictionary<(int,int),(int A,int B,float Cost)> links=new();
    public Vector3 Start,End;
    public List<LeapStep> Steps=new();
    public List<LeapStep> Direct=new();
    bool Collect;
    void Candidate(int from,int to,int i,int j,float d2,float dy)
    {
        float score=d2+dy*dy*.65f+(dy < -2.5f ? 30 : 0);
        if(links.TryGetValue((from,to),out var prev) && prev.Cost<=score) return;
        if(dy< -8 && (d2<4 || !ClearDescent(P(i),P(j)))) return;
        links[(from,to)]=(i,j,score);
        Link(from,to);
    }

    Vector3 P(int i)=>grid.Points[i];
    bool ClearDescent(Vector3 a,Vector3 b)
    {
        float duration=.3545f*(1+MathF.Sqrt(1-(b.Y-a.Y)/1.803f));
        for(int n=1;n<40;n++)
        {
            float f=n/40f;
            var pos=Vector3.Lerp(a,b,f);
            float t=f*duration/.3545f-1;
            pos.Y=a.Y+1.803f*(1-t*t);
            if(grid.Snap(pos,.19f,.32f)>=0) return false;
        }
        return true;
    }
    IEnumerable<int> Around(int center)
    {
        int x=(int)MathF.Round(P(center).X/Grid.Step),z=(int)MathF.Round(P(center).Z/Grid.Step);
        for(int u=x-7;u<=x+7;u++)for(int v=z-7;v<=z+7;v++)
            if(grid.Cells.TryGetValue((u,v),out var col))
                foreach(int j in col)
                    if(Root(j)==Root(center) && Vector3.DistanceSquared(P(center),P(j))<4.5f) yield return j;
    }
    int Inset(int i,Vector3 dir,float depth)
    {
        int last=i;
        for(float d=.3f; d<=depth+.01f; d+=.3f)
        {
            int k=grid.Snap(P(i)+dir*d,.225f,.22f);
            if(k<0 || Root(k)!=Root(i) || Math.Abs(P(i).Y-P(k).Y)>.1f) break;
            last=k;
        }
        return last;
    }
    public AutoGATE.LeapPath.Bridge[] Bridges(LeapStep[] direct,LeapStep[] full)
    {
        HashSet<AutoGATE.LeapPath.Bridge> valid=[];
        foreach(var a in direct.Concat(full).Where(s=>s.Action is LeapAction.Walk or LeapAction.Jump).Select(s=>s.Point).Distinct())
        foreach(var b in full.Where(s=>s.Action is LeapAction.Walk or LeapAction.Jump).Select(s=>s.Point).Distinct())
        {
            float d=Vector3.Distance(a,b);
            if(valid.Contains(new(b,a)) || d<.1f || d>5 || Math.Abs(a.Y-b.Y)>.65f)continue;
            int root=Patch(a,.1f,.1f);
            if(root<0 || Patch(b,.1f,.1f)!=root)continue;
            int count=(int)Math.Ceiling(d/.15f);
            int i=1;
            for(;i<count;i++)
                if(Patch(Vector3.Lerp(a,b,i/(float)count),.22f,.18f)!=root)break;
            if(i==count)valid.Add(new(a,b));
        }
        return valid.ToArray();
    }
    void Walk(int a,int b)
    {
        if(a==b) return;
        var prev=new Dictionary<int,int>{{a,-1}};
        var q=new PriorityQueue<int,float>();
        q.Enqueue(a,0);
        while(q.TryDequeue(out int i,out _) && i!=b)
        {
            int x=(int)MathF.Round(P(i).X/Grid.Step),z=(int)MathF.Round(P(i).Z/Grid.Step);
            foreach(var (dx,dz) in new (int,int)[]{(0,1),(0,-1),(1,0),(-1,0)})
            {
                if(!grid.Cells.TryGetValue((x+dx,z+dz),out var c))continue;
                foreach(int j in c)
                    if(Math.Abs(P(i).Y-P(j).Y)<=.24f && Root(j)==Root(a) && prev.TryAdd(j,i))
                        q.Enqueue(j,Vector3.DistanceSquared(P(j),P(b)));
            }
        }
        var path=new List<int>();
        for(int k=b;k!=-1;k=prev[k]) path.Add(k);
        path.Reverse();
        for(int k=0;k<path.Count-1;)
        {
            int next=Math.Min(k+22,path.Count-1);
            for(;next>k+1;next--)
            {
                bool ok=true;
                for(int n=1;n<next-k;n++)
                {
                    var p=Vector3.Lerp(P(path[k]),P(path[next]),(float)n/(next-k));
                    int sample=grid.Snap(p,.23f,.23f);
                    if(sample<0 || Root(sample)!=Root(a)){ok=false;break;}
                }
                if(ok)break;
            }
            Steps.Add(new(LeapAction.Walk,P(path[next])));
            k=next;
        }
    }
    void Bake(int start,int end,Vector3[] items,List<int> order)
    {
        int at=grid.Snap(Start,2,1);
        Steps.Add(new(LeapAction.Start,P(at)));
        void Visit(int dest)
        {
            var routes=new Dictionary<int,(int Prev,float Cost)>{{Root(at),(-1,0)}};
            var q=new PriorityQueue<int,float>();
            q.Enqueue(Root(at),0);
            int goal=Root(dest);
            while(q.TryDequeue(out int i,out float cost))
            {
                if(i==goal) break;
                if(routes[i].Cost<cost || !edges.TryGetValue(i,out var next))continue;
                foreach(int j in next)
                {
                    var link=links[(i,j)];
                    float c=cost+(link.Cost<0?.2f:1+link.Cost*.08f);
                    if(grid.SlopeRoute && link.Cost>=0 && link.Cost<5)
                    {
                        var delta=P(link.A)-P(link.B);delta.Y=0;
                        if(delta.LengthSquared()<1.7f*1.7f && !Around(link.A).Any(u=>Around(link.B).Any(v=>
                        {
                            var diff=P(v)-P(u);
                            return diff.Y<=1.79f && diff.X*diff.X+diff.Z*diff.Z>=1.7f*1.7f;
                        })))c+=50;
                    }
                    if(routes.TryGetValue(j,out var v) && v.Cost<=c)continue;
                    routes[j]=(i,c); q.Enqueue(j,c);
                }
            }
            var path=new Stack<(int A,int B,float Cost)>();
            for(int j=goal;routes[j].Prev>=0;j=routes[j].Prev)
                path.Push(links[(routes[j].Prev,j)]);
            while(path.TryPop(out var link))
            {
                var (a,b,score)=link;
                if(score<0)
                {
                    Walk(at,a);
                    Steps.Add(new(LeapAction.Pad,P(b)));
                    at=b;
                    continue;
                }
                var d=P(b)-P(a); d.Y=0;
                var dir=d.LengthSquared()>.01f ? Vector3.Normalize(d) : Vector3.UnitZ;
                var launch=Inset(a,-dir,d.Length()<2?1.5f:.9f);
                float reach=top*.3545f*(1+MathF.Sqrt(1-(P(b).Y-P(a).Y)/1.803f));
                int land=Inset(b,dir,Math.Clamp(reach-d.Length()-.12f,0,.9f));
                if(P(land).Y-P(launch).Y>1.75f || P(land).Y-P(launch).Y< -8)
                {
                    land=b;
                    if(P(land).Y-P(launch).Y>1.75f || P(land).Y-P(launch).Y< -8) launch=a;
                }
                float Horizontal(int u,int v)=>Vector2.Distance(new(P(u).X,P(u).Z),new(P(v).X,P(v).Z));
                if(Horizontal(launch,land)<1.75f)
                {
                    float best=float.MaxValue;
                    for(int angle=0;angle<24;angle++)
                    {
                        float r=angle*MathF.PI/12;
                        var line=new Vector3(MathF.Cos(r),0,MathF.Sin(r));
                        int u=Inset(a,-line,1.5f),v=Inset(b,line,.9f);
                        float dy=P(v).Y-P(u).Y;
                        float gap=Horizontal(u,v);
                        if(dy>1.75f || dy< -8 || gap<1.75f)continue;
                        float cost=Math.Abs(gap-2.6f)+Vector3.Distance(P(u),P(a))*.15f;
                        if(cost>=best)continue;
                        best=cost;launch=u;land=v;
                    }
                }
                if(Horizontal(launch,land)<1.75f || P(land).Y-P(launch).Y>1.74f)
                {
                    var ends=Around(b).ToArray();
                    float best=float.PositiveInfinity;
                    foreach(int u in Around(a))
                    foreach(int v in ends)
                    {
                        float dy=P(v).Y-P(u).Y,gap=Horizontal(u,v);
                        if(dy>1.79f || dy< -8 || gap<1.7f || gap>top*.3545f*(1+MathF.Sqrt(1-dy/1.803f))+.8f)continue;
                        float cost=MathF.Abs(gap-2.7f)+Math.Max(0,dy-1.6f)*4+
                            .2f*(Vector3.Distance(P(u),P(a))+Vector3.Distance(P(v),P(b)));
                        if(cost>=best)continue;
                        var delta=P(v)-P(u);delta.Y=0;
                        if(Inset(u,Vector3.Normalize(delta),.3f)==u)
                        {
                            if(!grid.SlopeRoute && Horizontal(launch,land)>=1.2f)continue;
                            cost+=2;
                            if(cost>=best)continue;
                        }
                        best=cost;launch=u;land=v;
                    }
                }
                Walk(at,launch);
                if(Probe && Horizontal(launch,land)<1.35f)
                    Console.WriteLine($"SHORT {P(launch)} -> {P(land)} sizes={Around(a).Count()}/{Around(b).Count()}");
                if(Probe && (P(land).Y-P(launch).Y< -8 || Start.Y>100 && Math.Abs(P(land).Z-104)<7))
                    Console.WriteLine($"JUMP {P(launch)} -> {P(land)}");
                Steps.Add(new(LeapAction.Jump,P(land)));
                at=land;
            }
            Walk(at,dest); at=dest;
        }
        if(Collect) foreach(int index in order)
        {
            Visit(grid.Snap(items[index-1],.55f,.4f));
            Steps.Add(new(LeapAction.Pickup,items[index-1]));
        }
        Visit(grid.Snap(End,2,1));
        Steps.Add(new(LeapAction.Finish,End));
    }
}
