using System.Numerics;
using PyrosBunny.Core;

internal static class MobileChecks
{
    public static void Run(Action<bool,string> check)
    {
        var center=Hunt.SouthSpawn;
        Vector3 P(float x)=>center+Vector3.UnitX*x;
        var rabbit=new FateUnit(2,1407,7248,P(33),1,UnitKind.Rabbit);
        var crab=new FateUnit(3,1407,7765,P(16),1);
        var lobster=crab with {Name=7767,Id=4};
        foreach (uint job in new uint[]{19,20,21,22,23,24,25,27,28,30,31,32,33,34,35,37,38,39,40,41,42})
        {
            var hunt=new Hunt();
            hunt.Update(Hunt.Pyros,false,center);
            var w=new FateChecks.World {Job=job,Mounted=false,Running=true,Mobs=[rabbit,crab with {Position=P(32)}]};
            var nav=new Navigation(hunt,w);
            var loop=new FateLoop(hunt,nav,w,w);
            loop.Start(center);
            loop.Tick(center,false,false,false,0);
            nav.Tick(center,false,100);
            var route=w.Path;
            check(route.Count>0 && route[^1]==P(32),"Approach the actual enemy");
            w.Mobs=[rabbit,crab];
            var player=P(13);
            w.RequireCast=true;
            loop.Tick(player,false,true,false,500);
            check(w.MovingCalls==1 && w.Hits.Count==0 && w.Busy,"Keep moving if a cast is needed "+job);
            w.RequireCast=false;
            loop.Tick(player,false,true,false,800);
            check(w.Hits.SequenceEqual([3UL]) && nav.IsMoving && w.Path==route,"Instant on original route "+job);
            w.Mobs=[rabbit,lobster];
            loop.Tick(player,false,true,false,1200);
            check(w.Hits.Last()==4 && w.Busy,"Switch targets during movement");
            w.Mobs=[rabbit];
            loop.Tick(player,false,true,false,1500);
            loop.Tick(player,false,true,false,4000);
            check(!nav.Active && !w.Busy && loop.Enabled,"Stop after final lobster before FATE despawns");
            w.Mobs=[rabbit,lobster with {Id=5}];
            loop.Tick(player,false,true,false,4400);
            check(w.Hits.Last()==5,"Resume if an enemy reappears");
            w.Running=false;
            loop.Tick(player,false,false,false,5100);
            w.Mobs=[rabbit,crab with {Position=P(48)}];
            w.Running=true;
            loop.Tick(player,false,false,false,13000);
            check(nav.Fighting,"New event clears final-wave hold");
            loop.Stop();
        }
        foreach (bool accept in new[]{true,false})
        {
            var hunt=new Hunt();
            hunt.Update(Hunt.Pyros,false,center);
            var w=new FateChecks.World {Job=19,Running=true,Mounted=false,AcceptDash=accept,Mobs=[crab]};
            var nav=new Navigation(hunt,w);
            var loop=new FateLoop(hunt,nav,w,w);
            loop.Start(center);
            loop.Tick(center,false,true,false,100);
            nav.Tick(center,false,150);
            loop.Tick(center,false,true,false,200);
            check(w.DashCalls==1 && w.Busy!=accept && w.Hits.Count==(accept ? 0 : 1),"Only accepted dash replaces pursuit");
            loop.Tick(P(15),false,true,false,1000);
            check(w.Hits.Last()==3,"Attack after closing gap");
            loop.Stop();
        }
        check(FateMotion.CanLand(center,P(15),P(17),P(15)) &&
            !FateMotion.CanLand(center,P(-15),P(17),P(15)) &&
            !FateMotion.CanLand(P(60),P(76),P(77),P(74)) &&
            !FateMotion.CanLand(center,P(15)+Vector3.UnitY*5,P(17),P(15)) &&
            !FateMotion.CanLand(center,P(15),P(17),P(5)),"Reject unsafe or overshooting dash");
        check(FateMotion.Dash(31)==0 && FateMotion.Dash(23)==0 && FateMotion.Forward(16010)==10 &&
            FateMotion.Forward(24401)==15,"No blind reverse or unsupported movement skills");
    }
}
