using System.Numerics;
sealed partial class Graph
{
    public static bool Probe;
    readonly Dictionary<int,Dictionary<int,(int A,int B,float Cost)>> gaps=new();
    void Gap(int from,int to,int i,int j,float d2,float dy)
    {
        if(!gaps.TryGetValue(from,out var map))gaps[from]=map=new();
        float cost=Math.Max(0,dy-1.79f)*3+Math.Max(0,MathF.Sqrt(d2)-.55f-top*.3545f*(1+MathF.Sqrt(Math.Max(0,1-dy/1.803f))));
        if(!map.TryGetValue(to,out var prior) || prior.Cost>cost)map[to]=(i,j,cost);
    }
    void Report(int start,int goal)
    {
        var q=new PriorityQueue<int,float>();
        q.Enqueue(start,0);
        var dist=new Dictionary<int,float>{{start,0}};
        var prev=new Dictionary<int,int>();
        while(q.TryDequeue(out int i,out float cost))
        {
            if(i==goal)break;
            if(cost>dist[i]) continue;
            void Try(int j,float delta)
            {
                float c=cost+delta+.001f;
                if(dist.TryGetValue(j,out float old)&&old<=c)return;
                prev[j]=i;dist[j]=c;q.Enqueue(j,c);
            }
            if(edges.TryGetValue(i,out var next))foreach(int j in next)Try(j,0);
            if(gaps.TryGetValue(i,out var options))foreach(var (j,v) in options)Try(j,v.Cost);
        }
        Console.WriteLine();
        if(!dist.ContainsKey(goal))Console.WriteLine("No link");
        for(int j=goal;prev.TryGetValue(j,out var i);j=i)
        {
            if(edges.TryGetValue(i,out var targets)&&targets.Contains(j))continue;
            var v=gaps[i][j];Console.WriteLine($"missing {P(v.A)} -> {P(v.B)} penalty={v.Cost}");
        }
    }
}
