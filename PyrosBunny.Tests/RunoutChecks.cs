using PyrosBunny.Core;
using System.Numerics;

internal static class RunoutChecks
{
    // 02:17:53.453, 2026-12-20. Real z3fc mesh paths captured with the
    // local atlas tool. The NPC position is the initial log sample only.
    private static void ReplayMinotaur(Action<bool,string> check)
    {
        var p=new Vector3(556.5373f,667.8127f,-414.41714f);
        var mob=new NorthThreat(1,new(544.1048f,668.1235f,-410.66733f),4,true,Sense.Sight,0.74f,NameId:7839);
        List<Vector3>[] routes=[
            [
                new(556.54f,668.12f,-414.42f),
                new(528.75f,668.00f,-363.75f),
                new(546.25f,669.75f,-343.50f),
                new(558.75f,668.50f,-341.75f),
                new(610.75f,660.25f,-337.75f),
                new(616.50f,657.75f,-329.50f),
                new(627.00f,656.75f,-312.25f),
                new(640.00f,663.00f,-192.00f),
                new(652.25f,670.25f,-157.50f),
                new(656.25f,672.75f,-145.50f),
                new(659.36f,676.46f,-109.89f)],
            [
                new(556.54f,668.12f,-414.42f),
                new(554.50f,668.25f,-416.00f),
                new(512.25f,668.25f,-483.50f),
                new(511.50f,667.75f,-490.25f),
                new(511.00f,668.75f,-495.75f),
                new(509.75f,669.50f,-520.75f),
                new(510.75f,668.25f,-524.75f),
                new(516.00f,667.00f,-535.00f),
                new(526.50f,670.00f,-553.50f),
                new(523.75f,672.25f,-602.25f),
                new(531.25f,673.50f,-625.25f),
                new(532.75f,673.50f,-627.75f),
                new(553.25f,673.25f,-647.75f),
                new(559.75f,673.50f,-651.50f),
                new(597.75f,673.50f,-664.75f),
                new(598.25f,674.00f,-665.00f),
                new(640.00f,672.25f,-691.75f),
                new(662.25f,667.50f,-716.75f),
                new(686.50f,663.25f,-741.50f),
                new(694.50f,662.00f,-749.25f),
                new(734.28f,661.75f,-794.22f)]];
        var h=new Hunt();h.Select(true);h.Update(795,true,p);
        h.Locator.Add(new(new(820,657,-396),new(Bearing.E,RangeBand.VeryNear),0));
        check(h.Locator.Candidates.Count==1 && h.Locator.Candidates[0].Number==30,"Replay N30");
        foreach (var i in new[]{0,1,2})
        {
            var mesh=new NavigationChecks.Mesh();
            var nav=new Navigation(h,mesh);
            List<NorthThreat> mobs=[mob];
            nav.Threats=()=>mobs;
            for(int k=0;k<=i;k++)
            {
                var t=k*300;
                check(nav.PlanRunout(p,t,mobs,p),"Minotaur plan "+k);
                var path=routes[k%2];
                check(Navigation.Arrived(mesh.Destination,path[^1]),"Minotaur exit "+k);
                check(!new NorthAvoidance().EvacuationClear(p,path,[mob]),"Old veto "+k);
                if (i==2) mobs.Add(new((ulong)(2+k),path[1],2,false,Sense.Sight));
                var req=mesh.Request;mesh.Request=new();
                req.SetResult(i==1 && k==0 ? [] : path);
                nav.Tick(p,false,t+100,true);
                if(k<i) check(!nav.Active && mesh.Moves==0,"Try alternate first");
                else
                {
                    nav.Tick(Vector3.Lerp(p,path[1],0.12f),false,t+270,true);
                    check(mesh.Moves==1 && nav.IsMoving && mesh.Stops==0,"Minotaur moving "+i);
                }
            }
        }
        Console.WriteLine("Runout 02:17:53 N30 / 7839 z3fc: exit 1, exit 3 after missing path, both sight-blocked fallback passed.");
    }

    internal static void Run(Action<bool,string> check,Func<Vector3,Vector3,List<Vector3>>? cached=null)
    {
        ReplayMinotaur(check);
        {
            // 23:05:22.579, z3fc mesh first bend toward exit four.
            Vector3 pos=new(151.55869f,676.7742f,-370.59714f);
            Vector3 bend=new(156.5f,670.25f,-340.25f);
            var hunt=new Hunt();hunt.Select(true);hunt.Update(795,true,pos);
            var mesh=new NavigationChecks.Mesh();
            List<NorthThreat> pack=[new(1,pos-Vector3.UnitZ*10,0.6f,true,Sense.Hawk)];
            List<NorthZone> circles=[];
            var nav=new Navigation(hunt,mesh){Threats=()=>pack,Zones=()=>circles};
            var survey=new Survey(hunt,nav,mesh,new RoundChecks.Game());
            survey.Begin(pos,0);
            survey.Tick(pos,false,100,true);
            var goal=Navigation.Runouts[3];
            check(mesh.Destination==goal,"Select #4 before sleeping dragon");
            void Reply(long now,params Vector3[] points)
            {
                var req=mesh.Request;mesh.Request=new();req.SetResult([..points]);
                nav.Tick(pos,false,now,true);
                survey.Tick(pos,false,now,true);
            }
            Reply(200,bend,goal);
            pack.Add(new(2,new(149.6742f,676.3852f,-365.5481f),5,true,Sense.SleepingDragon));
            nav.Tick(pos,false,400,true);survey.Tick(pos,false,400,true);
            check(nav.Escaping && mesh.Stops==0 && mesh.Starts==1,"New dragon cannot cancel #4");
            circles.Add(new(pos+Vector3.UnitZ*10,2,4,0,0));
            nav.Tick(pos,false,600,true);survey.Tick(pos,false,600,true);
            check(nav.ExitingZone && mesh.Destination!=goal,"Dodge on the way to #4");
            var exit=mesh.Destination;
            Reply(700,exit);
            circles.Clear();pos=exit;
            nav.Tick(pos,false,1200,true);survey.Tick(pos,false,1200,true);
            check(nav.Escaping && mesh.Destination==goal,"Dodge resumes #4");
            Reply(1300,bend,goal);
            check(nav.IsMoving && mesh.Path[^1]==goal,"Resume original exit despite chasers");
            survey.End();
            Console.WriteLine("Dragon 23:05:22: keep #4 through aggro, dodge, resume #4");
        }
        Vector3[] samples=[new(694.356f,676.415f,-109.893f),new(-429.546f,675.149f,-559.454f),
            new(699.283f,661.75f,-794.224f),new(124.878f,681.403f,-84.883f),new(-134.834f,666.844f,-219.785f),
            new(192.272f,676.347f,-374.366f),new(196.961f,676.274f,-376.628f)];
        var h=new Hunt();h.Select(true);h.Update(795,true,Hunt.NorthSpawn);
        {
            var p=new Vector3(20,675,-260);
            var north=p-Vector3.UnitZ*8;
            void Expect(Vector3 pursuer,int index,string reason)
            {
                var mesh=new NavigationChecks.Mesh();
                var nav=new Navigation(h,mesh);
                NorthThreat[] mobs=[new(1,pursuer,1,true,Sense.Sound)];
                nav.Threats=()=>mobs;
                check(nav.PlanRunout(p,0,mobs,p) && mesh.Destination==Navigation.Runouts[index],reason);
            }
            Expect(north,3,"Unmeasured uses nearest exit");
            h.Locator.Add(new(p,new(Bearing.W,RangeBand.VeryFar),0));
            check(h.Locator.Candidates.Count>1,"Multiple western goals");
            Expect(north,4,"Western cluster favors slightly farther western exit");
            h.Locator.Add(new(new(-600,670,-320),new(Bearing.W,RangeBand.VeryNear),1000));
            check(h.Locator.Candidates.Count==1,"Single western goal");
            Expect(north,4,"Single western chest avoids eastern detour");
            Expect(p-Vector3.UnitX*8,3,"Pursuer overrides western chest preference");
            h.Locator.Reset();
            h.Locator.Add(new(p,new(Bearing.E,RangeBand.VeryFar),0));
            check(h.Locator.Samples.Count==1,"Eastern sample accepted");
            Expect(north,3,"Eastern goals favor eastern exit within distance cap");
            h.Locator.Reset();
            Console.WriteLine("Runout ranking: unmeasured, cluster, single, blocked and east passed.");
        }
        for(int i=0;i<samples.Length;i++)
        {
            var p=samples[i];
            var goal=Navigation.Runouts[i<5?i:3];
            var away=i>=5 ? Vector3.Normalize(new Vector3(2,0,-1)) : Vector3.Normalize(p-goal);
            var m=new NavigationChecks.Mesh();
            var n=new Navigation(h,m);
            List<NorthThreat> mobs=[new(1,p+away*6,1,true,Sense.Sound),
                new(2,p-away*5,1,false,Sense.Hawk)];
            n.Threats=()=>mobs;
            void Move(long t)
            {
                var req=m.Request;m.Request=new();
                req.SetResult(cached?.Invoke(p,m.Destination)??[m.Destination]);
                n.Tick(p,false,t);
                check(m.Busy || m.Path.Count!=0,$"Move sample {i} {m.Destination} {n.Status}");
                check(Navigation.Arrived(m.Path[^1],m.Destination),"Complete ground route "+i);
                p=m.Path[^1];m.Stop();n.Tick(p,false,t+100);
            }
            check(n.PlanRunout(p,0,mobs,p) && m.Destination==goal,"Nearest exit "+i);
            Move(100);
            if(i==4)
            {
                for(int step=0;step<5;step++)
                {
                    mobs=step==2 ? [] : [new(1,p+Vector3.UnitX*7,1,true,Sense.Sound)];
                    check(n.PlanRunout(p,400+step*500,mobs,p) && m.Destination.X<p.X-10,"Keep west "+step);
                    Move(500+step*500);
                }
            }
            else
            {
                mobs=[new(1,p+Vector3.UnitX*6,1,true)];
                check(n.PlanRunout(p,500,mobs,p) && n.EscapeLeg=="就近撤离","Local replan "+i);
                n.Stop();
            }
        }
        {
            var p=samples[^1];
            var m=new NavigationChecks.Mesh();var n=new Navigation(h,m);
            List<NorthThreat> mobs=[new(1,p+Vector3.UnitX*5,1,true)];
            n.Threats=()=>mobs;
            var end=new Vector3(198.250f,676.250f,-377.250f);
            var tried=new HashSet<Vector3>();
            for(int i=0;i<2;i++)
            {
                check(n.PlanRunout(p,500*i,mobs,p) && tried.Add(m.Destination),"Switch incomplete goals");
                var req=m.Request;m.Request=new();req.SetResult([end]);
                n.Tick(p,false,500*i+100);
                check(!n.Active && m.Moves==0,"Reject 1.46y repeated edge");
            }
            check(n.PlanRunout(p,1000,mobs,p) && n.EscapeLeg=="侧向脱困","Step after repeated failures");
            m.Request.SetResult([m.Destination]);n.Tick(p,false,1100);
            check(m.Moves==1 && Vector3.Distance(p,m.Path[^1])<10,"Execute local step");
            n.Tick(p,false,3000);
            check(!n.Active,"Stall releases path");
            n.ResetRunout();
            check(n.PlanRunout(p,3100,mobs,p) && m.Destination==Navigation.Runouts[3],"Reset between chases");
        }
        {
            var p=samples[0];
            var m=new NavigationChecks.Mesh();var n=new Navigation(h,m);
            var mobs=new List<NorthThreat>{new(1,p+Vector3.UnitX*5,1,true)};
            n.Threats=()=>mobs;
            check(n.PlanRunout(p,0,mobs,p),"Sight setup");
            m.Request.SetResult([m.Destination]);n.Tick(p,false,100);
            mobs.Add(new(2,p-Vector3.UnitX*14-Vector3.UnitZ*5,1,false,Sense.Sight));
            n.Tick(p,false,300);
            check(n.Active && m.Moves==1 && m.Stops==0,"Keep accepted escape when a bystander turns");
        }
        Console.WriteLine($"Runout ({(cached==null?"mock":"z3fc")}): five exits, five westward legs, two 01:32 origins with simulated pursuit, repeated edge, stall and sight recheck passed.");
    }
}
