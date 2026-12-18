using System.Numerics;
using PyrosBunny.Core;

internal static class DirectChecks
{
    private sealed class EndpointRandom(bool upper) : Random
    {
        public int Draws;
        public override int Next(int minValue,int maxValue)
        {
            Draws++;
            return upper ? maxValue-1 : minValue;
        }
    }

    public static void Run(Action<bool,string> check)
    {
        var center=Hunt.SouthSpawn;
        var p=center+Vector3.UnitX*45;
        var rabbit=new FateUnit(1,1407,7248,center,1,UnitKind.Rabbit,5);
        var ally=new FateUnit(2,0,0,center,1,UnitKind.Player,5);
        var crab=new FateUnit(3,1407,7765,p+Vector3.UnitX*4,1);
        foreach (bool delegated in new[]{true,false})
        {
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,p);
            var w=new FateChecks.World {Running=true,Mounted=false,Job=31,Delegated=delegated,Mobs=[rabbit,ally]};
            var nav=new Navigation(h,w);
            var rng=new EndpointRandom(delegated);
            var delay=delegated ? 25000 : 15000;
            var loop=new FateLoop(h,nav,w,w,spread:()=>true,searchRandom:rng);
            void Tick(long t) { nav.Tick(p,false,t); loop.Tick(p,false,true,false,t); }
            loop.Start(p);
            Tick(0);
            Tick(6000);
            Tick(delay-1);
            check(!nav.Active && w.Hits.Count==0 && w.Sprints==0,"Do not chase allies in empty wave");
            Tick(delay);
            Tick(delay+100);
            check(rng.Draws==1,"One delay draw per empty wave");
            check(w.Busy && FateBoundary.Radius(w.Path.Last())<=10 && w.Path.Last()!=center,"Search on a dispersed central point");
            w.Mobs.Add(crab);
            Tick(delay+300);
            check(!nav.Active && w.Hits.Last()==3,"Interrupt search and fire immediately");
            w.Mobs=[crab with {Name=7767}];
            Tick(delay+700);
            w.Mobs=[rabbit,ally];
            Tick(delay+1000);
            Tick(delay+27000);
            check(!nav.Active && loop.Enabled,"No central search after lobster");
            loop.Stop();
        }

        foreach (var reach in new[]{3,25})
        {
            var pos=new FatePosition(new Random(730+reach));
            var crowd=new List<FateUnit>{ally with {Position=p}};
            var enemy=crab with {Position=p+Vector3.UnitX*2};
            var step=pos.Destination(enemy,p,reach,0,v=>v,crowd);
            check(step.HasValue && Vector3.Distance(step.Value,p)>=3 &&
                Vector3.Distance(step.Value,enemy.Position)<=reach+1,"Spread within attack range");
            pos.Reset();
            check(pos.Destination(enemy,p,reach,500,v=>v,crowd)==null,"No repeated sidesteps");
            check(pos.Destination(enemy,p,reach,9000,v=>null,crowd)==null,"Stay and attack when ground fails");
        }
        {
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,center);
            var w=new FateChecks.World {Running=true,Mounted=false,Job=31,Mobs=[rabbit,ally]};
            var nav=new Navigation(h,w);
            var loop=new FateLoop(h,nav,w,w);
            var boundary=center+new Vector3(20,4,0);
            loop.Start(boundary);
            loop.Tick(boundary,false,false,false,0);
            loop.Tick(boundary,false,false,false,26000);
            check(!nav.Active && !w.Busy,"Already central: do not wander");
            loop.Stop();
            var outside=center+Vector3.UnitX*20.1f;
            loop.Start(outside);
            loop.Tick(outside,false,false,false,30000);
            loop.Tick(outside,false,false,false,55000);
            nav.Tick(outside,false,55100);
            check(w.Busy,"Start search after wait");
            w.Sync=SyncState.Required;
            loop.Tick(outside,false,false,false,55200);
            check(!nav.Active && !w.Busy && w.SyncCalls==1,"Stop search on loss of sync");
            loop.Stop();
        }
        check(!FatePosition.Crowded(p,[ally with {Position=p+Vector3.UnitY*8}]) &&
            FatePosition.Crowded(p,[ally with {Position=p}]) && !FatePosition.Crowded(p,[rabbit with {Position=p}]),
            "Only player positions on same floor affect spacing");
        check(FateMotion.Dash(25)==0,"No travel to party members");
        var group=new List<FateUnit>();
        var enemyCenter=crab with {Position=center};
        for (int i=0;i<8;i++)
        {
            var pos=new FatePosition(new Random(i+23));
            var pt=pos.Destination(enemyCenter,p,25,0,v=>v,group)!.Value;
            check(group.All(a=>Vector3.Distance(a.Position,pt)>2),"Prefer unoccupied ground");
            group.Add(ally with {Id=(ulong)i+10,Position=pt});
        }
    }
}
