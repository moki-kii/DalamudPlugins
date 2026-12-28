using AutoGATE;
using System.Numerics;
using System.Buffers.Binary;
internal static class GridTests
{
    public static void Run(Action<bool,string> check)
    {
        foreach(float speed in new[]{6f,7.2f,7.8f})
        {
            var v=Vector3.UnitX*speed;
            var mark=v*(TakeoffPlan.Windup+.016f+Ballistics.Duration(0));
            bool Roll(Vector3 end,Vector3 velocity,float dt=.016f)=>
                FlowWindow.Predict(Vector3.Zero,end,mark,velocity,speed,dt,out _,out _);
            check(Roll(Vector3.UnitX,v),"连续起跳窗口");
            check(!Roll(Vector3.UnitZ,v) && !Roll(Vector3.UnitX,v*.6f) &&
                !Roll(Vector3.Zero,v) && !Roll(Vector3.UnitX,v,.08f),"拒绝偏航慢速及掉帧");
        }
        check(JumpGeometry.CrestWindow(3,1,.76f,out var hold,out var release) && release>hold &&
            !JumpGeometry.CrestWindow(3,1,.39f,out _,out _) &&
            !JumpGeometry.CrestWindow(3,1.8f,.7f,out _,out _),"平台边沿阻滞上限");
        var routes=LeapPath.Load();
        var ids=routes.Select(x=>x.Duty).Distinct().ToArray();
        check(ids.Length==27,"课程编号");
        foreach(var id in ids)
        {
            foreach(var mode in new[]{6f,7.2f,7.8f})
            {
            var graph=new CourseGraph(id,mode,routes);
            if(id==606)ReplayCourse.Run(graph,mode,check);
            if(id==608)
            {
                var silver=graph.Sites.Single(s=>s.Id==7668178) with {Tier=2};
                Vector3 gold=new(-14.455f,-44.933f,-103.556f);
                var escape=graph.Plan(gold,[silver],480,[]);
                Console.WriteLine($"STATUE {mode} count={escape.Count} length={escape.Steps.Length}");
                if(mode==7.2f)foreach(var s in escape.Steps)Console.WriteLine($"AFTER_GOLD {s.Action} {s.Point:F2}");
                check(CourseBarrier.Blocked(id,new(-11.4f,-48.44f,-99),new(-5.1f,-48.99f,-99.3f)) &&
                      CourseBarrier.Inside(id,new(-11.4f,-50.18f,-99.6f)) &&
                      !CourseBarrier.Inside(id,new(-5.1f,-69,-99.3f)),"雕像禁行分层");
                var prior=gold;
                foreach(var s in escape.Steps)
                {
                    check(!CourseBarrier.Blocked(id,prior,s.Point),"不得穿过雕像背后");
                    prior=s.Point;
                }
                check(escape.Count==1 && escape.Steps.Length>0 && escape.Steps[^1].Action==LeapAction.Finish,"金杯后可到终点");
            }
            var idsHere=graph.Sites.Select(x=>x.Id).ToHashSet();
            check(graph.Plan(new Vector3(999,999,999),[],0,[]).Steps.Length==0,"地图外不接管");
            var packet=new byte[200];
            var prizes=graph.Sites.Take(10).Select((p,i)=>p with {Tier=(byte)(i==0?1:i<4?2:3)}).ToArray();
            for(int i=0;i<10;i++){
                packet[79+i]=prizes[i].Tier;
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(96+4*i),prizes[i].Id+16);
            }
            var table=MedalTable.Decode(packet,idsHere);
            check(table?.Count==10 && prizes.All(p=>table[p.Id]==p.Tier),"奖杯表 "+id);
            packet[81]=9;
            check(MedalTable.Decode(packet,idsHere)==null,"坏等级 "+id);
            var direct=graph.Plan(graph.Start,[],0,[]);
            var trip=graph.Plan(graph.Start,prizes,540,[]);
            var tail=graph.Plan(graph.Start,graph.Sites.Skip(10).ToArray(),540,[]);
            Console.WriteLine($"GRID {id} speed={mode} reachable={graph.ReachableSites()} cells={graph.Count} jumps={graph.JumpLinks} direct={direct.Steps.Length} medals={trip.Count}+{tail.Count} time={trip.Seconds:F1}");
            check(graph.Sites.Length==16 && graph.JumpLinks>0 && direct.Steps.Length>0 && direct.Steps[^1].Action==LeapAction.Finish,"全图直达 "+id);
            check(trip.Count>0 && trip.Steps[^1].Action==LeapAction.Finish && trip.Steps.Count(x=>x.Action==LeapAction.Pickup)==trip.Count,"收集路线 "+id);
            check(trip.Steps.Where(x=>x.Action==LeapAction.Pickup).All(x=>prizes.Any(p=>p.Point==x.Point)),"只去实选奖杯");
            check(graph.Plan(graph.Start,prizes,0,[]).Count==0,"超时保终点");
            }
        }
    }
}
