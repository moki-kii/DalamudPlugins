using PyrosBunny.Core;
using System.Numerics;

internal static class NorthCastChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var centre=Hunt.NorthSpawn;
        foreach(var test in new[]{"dodge","buff","both","melee","far","casting","edge","delegated","inside","south"})
        {
            var h=new Hunt();h.Select(test!="south");
            var p=test=="edge" ? centre+74*Vector3.UnitX : h.Center;
            h.Update(795,false,p);
            var w=new FateChecks.World{Mounted=false,Running=true,Job=test=="melee" ? 19u : 31u,
                Delegated=test=="delegated",Casting=test=="casting",Occupied=test=="casting"};
            var enemy=new FateUnit(8,h.EventId,h.North?7840u:7765u,p+Vector3.UnitZ*2,1,North:h.North);
            w.Mobs.Add(enemy);
            var nav=new Navigation(h,w);
            var loop=new FateLoop(h,nav,w,w);
            loop.Start(p);
            void Tick(long t) { nav.Tick(p,false,t);loop.Tick(p,false,true,false,t); }
            bool dodge=test is "dodge" or "both" or "casting" or "edge" or "south";
            var hit=p-Vector3.UnitX;
            var rabbit=p-Vector3.UnitX*(test=="far"?60:test=="inside"?4:15);
            w.Signals=new(dodge?hit:null,dodge && test!="both"?null:rabbit,4.5f);
            Tick(100);Tick(200);
            if (test is "far" or "inside" or "south")
            {
                check(!nav.Active && w.Hits.Count>0,"Do not chase "+test);
                continue;
            }
            check(w.Busy && loop.Enabled && FateBoundary.Inside(w.Path[^1],75,true),"Valid mechanic leg "+test+" "+loop.Status);
            var end=w.Path[^1];
            if (dodge) check(Locator.Horizontal(end-hit)>6,"Escape actual ground circle "+test);
            else check(Locator.Horizontal(end-rabbit)<9,"Reach rabbit before buff");
            if (test=="melee" || test=="casting") check(w.Hits.Count==0,"Do not cast while repositioning");
            else if(test=="delegated") check(w.Hits.Count>0 && w.MovingCalls==0,"Retain delegated target");
            else check(w.MovingCalls>0 && w.Hits.Count>0,"Ranged moving damage "+test);
            p=end;w.Stop();w.Occupied=w.Casting=false;Tick(500);
            check(!nav.Active && loop.Enabled,"Hold safe position "+test);
            w.Signals=default;Tick(1100);Tick(1300);
            check(loop.Enabled && (test!="melee" || nav.Fighting),"Resume normal engagement "+test);
        }
        Console.WriteLine("North mechanics: ground AoE, simultaneous buff, melee/ranged, external, casts, boundaries, missed window, south isolation passed.");
    }
}
