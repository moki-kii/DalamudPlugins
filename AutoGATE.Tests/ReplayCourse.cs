using AutoGATE;
using System.Numerics;
using System.Globalization;

internal static class ReplayCourse
{
    public static void Run(CourseGraph graph,float pace,Action<bool,string> check)
    {
        using var reader=new StreamReader(typeof(ReplayCourse).Assembly.GetManifestResourceStream("Replay606.txt")!);
        var cups=new Dictionary<uint,byte>();
        var memory=new CourseFailures();
        int total=0,linked=0,stalls=0,hops=0,land=0,approaches=0,rolling=0,walks=0;
        while(reader.ReadLine() is {} line)
        {
            var a=line.Split(' ');
            float F(int index)=>float.Parse(a[index],CultureInfo.InvariantCulture);
            Vector3 P(int i)=>new(F(i),F(i+1),F(i+2));
            if(a[0]=="cup")
            {
                uint id=uint.Parse(a[1]);
                var site=graph.Sites.Single(s=>LeapPath.MatchCup(id,P(2),s.Point));
                cups.Add(site.Id,(byte)(id-2009587));
                continue;
            }
            if(float.Parse(a[^1][1..],CultureInfo.InvariantCulture)!=pace)continue;
            switch(a[0])
            {
                case "block":
                    memory.Record(P(1),P(4),0);
                    if(Vector3.Distance(P(4),graph.End)<.1f && FlowWindow.CanHop(P(1),P(4)))hops++;
                    break;
                case "stall":
                    check(FlowWindow.NearWalk(P(1),P(4)),"卡步位置重新评估");
                    stalls++;break;
                case "path":
                    total++;
                    var trip=graph.Plan(P(1),[],0,memory.Active(0));
                    if(trip.Steps.Length>0 && trip.Steps[^1].Action==LeapAction.Finish)linked++;
                    else Console.WriteLine($"UNLINKED {P(1)}");
                    break;
                case "land":
                    check(float.IsFinite(F(1)+F(2)),"历史落点");land++;break;
                case "walk":
                    check(float.IsFinite(Vector3.Distance(P(1),P(4))),"历史步行");walks++;break;
                case "approach":
                    // Recorded geometry, a simulated constant-speed approach, no collision oracle.
                    approaches++;
                    var end=P(4);
                    if(FlowWindow.Align(P(1),end,P(7),pace,out var q) && graph.Line(P(1),q) &&
                       graph.Line(q,end) && graph.Line(q,q+Vector3.Normalize(Ballistics.Flat(P(7)-P(1)))*.16f))end=q;
                    var delta=Ballistics.Flat(end-P(1));
                    for(float d=.6f;d<delta.Length();d+=pace/60)
                    {
                        var dir=Vector3.Normalize(delta);
                        var pos=Vector3.Lerp(P(1),end,d/delta.Length());
                        if(FlowWindow.Predict(pos,end,P(7),dir*pace,pace,1f/60,out _,out _))
                        {rolling++;break;}
                    }
                    break;
            }
        }
        check(linked==total,"606 回放断点连接失败");
        check(MedalTable.Complete(cups),"606 全部奖杯");
        check(memory.Active(19).Length==0,"失败记录过期");
        check(MedalTable.TierForCount(6)==3 && MedalTable.TierForCount(1)==1 &&
            MedalTable.TierForCount(3)==2 && MedalTable.TierForCount(5)==0,"乱序任务");
        if(pace==7.2f)check(hops>0 && stalls==17 && rolling>0,"终点短跳及走跳衔接");
        if(pace==6)check(rolling>0,"普通移动起跳");
        var actual=graph.Sites.Where(s=>cups.ContainsKey(s.Id)).Select(s=>s with {Tier=cups[s.Id]}).ToArray();
        var plan=graph.Plan(graph.Start,actual,540,[]);
        check(plan.Count==10 && plan.Steps[^1].Action==LeapAction.Finish,"606 开局十杯及终点");
        Console.WriteLine($"REPLAY606 speed={pace} cups={cups.Count} linked={linked}/{total} stalls={stalls} hops={hops} walk={walks} land={land} rolling={rolling}/{approaches}");
    }
}
