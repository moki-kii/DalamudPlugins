using System.Numerics;
using PyrosBunny.Core;

internal static partial class DualChecks
{
    private static void CheckSouthTurns(Action<bool,string> check)
    {
        foreach(var origin in new[]{"startup","opened","lost"})
        foreach(var test in new[]{"end","earlyNorth","transient","live","shard","committed","combat","single"})
        {
            var tag=origin+" "+test;
            var fixedNorth=test=="single";
            bool startup=origin=="startup",warp=test is "shard" or "committed";
            var p=Location.Load(false)[15].World;
            if(fixedNorth) p=Location.Load(true)[25].World;
            var h=new Hunt();h.Select(startup || fixedNorth);h.Update(795,!startup,p);
            var d=new DualScheduler();
            d.ObserveFate(false,true,0,2000,1950,900,850);
            d.ObserveFate(false,false,0,2000,0,0,0);
            d.ObserveFate(false,false,100,2000,0,0,0);
            void North(bool live)=>d.ObserveFate(true,live,0,2000,test=="earlyNorth"?1700:1995,900,895);
            North(true);
            var gate=new MockGate();
            var g=new RoundChecks.Game{Mounted=origin!="opened"};
            var nav=new Navigation(h,g);
            var loot=new LootRun(h,nav,g,g)
            {
                Scheduler=d,Gate=gate,UseWest=()=>warp,
                PrepareNextRegion=now=>{
                    if (fixedNorth) return false;
                    var next=d.ChooseNext(now);
                    if (h.North==next) return false;
                    h.Select(next);nav.ChooseHome(false);d.MarkSwitched(now);return true;
                }
            };
            var loop=new FateLoop(h,nav,g,new FateChecks.World())
                {Gate=gate,WarpMesh=g,UseWarp=()=>warp,RegionTravel=loot};
            if(startup) loop.Start(p);
            else
            {
                if(origin=="opened")
                {
                    loot.Snapshot(p);g.Chests.Add(new Coffer(7,2009530,p,true));
                    loot.Begin(true,0);
                }
                h.Update(795,false,p);
                if(origin=="lost") loot.LostBunny(0);
            }
            long t=0;
            void Step(bool combat=false)
            {
                t+=100;g.Update(t);nav.Tick(p,false,t,combat);
                if(loot.Active) loot.Tick(p,false,t,combat);
                if(startup) loop.Tick(p,false,combat,loot.Active,t);
                if(g.Opens>0 && g.Chests.Count>0){g.Chests.Clear();g.Gil+=10000;}
            }
            while(!g.Busy && t<15000) Step();
            check(h.North && g.Busy && nav.HeadingToShard==warp,"Northward start "+tag);
            if(test=="committed")
            {
                p=NorthRoutePlan.Observatory;g.Stop();
                while(!loop.Warping(t) && !loot.Warping(t) && t<22000) Step();
                check(loop.Warping(t)||loot.Warping(t),"Sent warp "+tag);
            }
            var routesBefore=g.Routes;
            if(test is "live" or "combat" or "single")
            {
                p=new(165,665,-320);
                d.ObserveFate(false,true,t,2010,2010,900,900);
                Step(test=="combat");
            }
            else
            {
                North(false);Step();
                var continuing=test=="committed" ? loop.Warping(t)||loot.Warping(t) : g.Busy;
                check(h.North && continuing && routesBefore==g.Routes && !d.ShouldSwitchIdle(true,t+6000),"One miss "+tag);
                for(int i=0;i<9;i++) Step();
                North(test=="transient");Step();
            }
            if(test is "transient" or "earlyNorth" || fixedNorth)
            {
                check(h.North && g.Busy && routesBefore==g.Routes,"Keep north "+tag);
                continue;
            }
            if(test=="committed")
            {
                check(h.North && (loop.Warping(t)||loot.Warping(t)),"Defer switch "+tag);
                p=NorthRoutePlan.Central;Step();Step();
            }
            check(!h.North && loot.Returning && !g.Busy,"Switch south "+tag);
            nav.Threats=()=>throw new Exception("Southward avoidance "+tag);
            while(!g.Busy && t<32000) Step(test=="combat");
            check(g.Busy && g.Route[^1]==Hunt.ReturnCenter && !nav.HeadingToShard,"South leg "+tag+" "+loot.Status);
            if(test=="shard") check(gate.Log.Count==0,"Cancelled before warp "+tag);
            p=Hunt.ReturnCenter;g.Stop();
            for(int i=0;i<10 && loot.Active;i++) Step();
            check(loot.Returned && !loot.Active && (!startup || loop.Enabled),"Arrival "+tag);
        }
        var forecast=new DualScheduler();
        for(int i=0;i<5;i++) forecast.ObserveFate(true,false,i*1000,2000,0,0,0);
        check(!forecast.RedirectSouth(5000),"Unseen north FATE is not a defeat");
        Console.WriteLine("South turn: startup/opened/lost, two misses, earlier north, live south, combat, shard, committed transfer and single mode passed.");
    }
}
