using PyrosBunny.Core;
using System.Numerics;

internal static class TriggerChecks
{
    public static void Run(Action<bool,string> check)
    {
        DepartureDefense(check);
        var gate=new BunnyTrigger(false);
        gate.Observe(HuntState.Waiting,0);
        gate.Observe(HuntState.South,2000);
        check(!gate.Pending,"Default opt-in");
        gate.SetEnabled(true,2200);
        check(gate.Pending,"Explicit activation on current bunny");
        gate.Cancel();
        gate.Observe(HuntState.South,10000);
        check(!gate.Pending && gate.Enabled,"Skipped round stays skipped");
        gate.Observe(HuntState.Waiting,10100);
        gate.Observe(HuntState.South,10400);
        check(!gate.Pending,"Short status gap ignored");
        gate.Observe(HuntState.Waiting,11000);
        gate.Observe(HuntState.North,20000);
        check(!gate.Pending,"No north bunny");

        var loaded=new BunnyTrigger(true);
        loaded.Observe(HuntState.South,0);
        check(!loaded.Pending,"Reload with old buff");
        int launches=0;
        for(int round=0;round<4;round++)
        {
            long t=round*100000;
            loaded.Observe(HuntState.Waiting,t+100);
            loaded.Observe(HuntState.South,t+1500);
            check(loaded.Pending,"Armed new bunny");
            for(long elapsed=1500;elapsed<15000;elapsed+=100)
            {
                long now=t+elapsed;
                loaded.Observe(HuntState.South,now);
                var castingOrCombat=elapsed < 3300 || elapsed==4900;
                var navigationReady=elapsed>=4100;
                if(loaded.Tick(now,castingOrCombat,navigationReady,false))
                {
                    launches++;
                    check(elapsed==6200,"Require stable readiness after combat and nav load");
                }
            }
            check(launches==round+1 && !loaded.Pending,"Only one launch this round");
        }

        foreach (var failure in new[]{"disable","skip","zone","north","loss","manual","timeout"})
        {
            var trigger=new BunnyTrigger(true);
            trigger.Observe(HuntState.Waiting,0);
            trigger.Observe(HuntState.South,2000);
            check(!trigger.Tick(2100,false,true,false),"No immediate start");
            switch(failure)
            {
                case "disable": trigger.SetEnabled(false,2200); break;
                case "skip": trigger.Cancel(); break;
                case "zone": trigger.Observe(HuntState.Outside,2200); break;
                case "north": trigger.Observe(HuntState.North,2200); break;
                case "loss": trigger.Observe(HuntState.Waiting,2200); break;
                case "manual": trigger.Tick(2200,false,true,true); break;
                case "timeout": trigger.Tick(92100,false,false,false); break;
            }
            check(!trigger.Pending && !trigger.Tick(95000,false,true,false),"Cancel pending start "+failure);
        }
    }
    private static void DepartureDefense(Action<bool,string> check)
    {
        var p=Hunt.ReturnCenter;
        const ulong self=FateChecks.World.Self;
        var mob=new FateUnit(30,0,7799,p+Vector3.UnitX*12,1,UnitKind.Enemy,self);
        foreach(var mode in new[]{"loop","auto","oneShot","external","melee","cancel","lost","timeout","disengage","blocked","mounted","retarget","noAggro"})
        {
            var h=new Hunt();
            var w=new FateChecks.World {Mounted=mode=="mounted",Job=mode is "melee" or "cancel" or "lost" or "timeout" or "disengage" ? 19u : 31u,
                Delegated=mode=="external",Sync=SyncState.Outside};
            var nav=new Navigation(h,w);
            var loop=new FateLoop(h,nav,w,w);
            var gate=new BunnyTrigger(mode=="auto",new BunnyDefense(nav,w,w));
            h.Update(Hunt.Pyros,false,p);
            if (mode is not ("auto" or "oneShot")) loop.Start(p);
            gate.Observe(h.State,0,loop.Enabled);
            if(mode=="loop")
            {
                w.Running=true;
                w.Sync=SyncState.Ready;
                w.Mobs=[new FateUnit(88,1407,7765,p,1)];
                loop.Tick(p,false,true,false,1000);
                check(w.Hits.SequenceEqual([88UL]),"Event combat owns the first target");
                w.Hits.Clear();
                w.Actions.Clear();
                w.Running=false;
                w.Sync=SyncState.Outside;
            }
            h.Update(Hunt.Pyros,true,p);
            loop.LeaveEventCombat();
            if(mode=="loop") check(w.Releases==1,"Release the FATE target before defending");
            gate.Observe(h.State,1500,loop.Enabled);
            if (mode=="oneShot") gate.StartCurrent(1500);
            w.Mobs=[mob with {Id=1,TargetId=0,Position=p},mob with {Id=2,TargetId=42,Position=p},
                mob with {Id=3,Fate=1408},mob with {Id=4,Fate=1407,Name=7765},
                mob with {Id=5,Name=7248,Kind=UnitKind.Rabbit},mob with {Id=6,Kind=UnitKind.Player},
                mob with {Id=7,Position=p+Vector3.UnitX*50}];
            if (mode!="noAggro") w.Mobs.Add(mob);
            int starts=0;
            void Tick(long t,bool combat=true,Vector3? at=null)
            {
                var here=at??p;
                nav.Tick(here,false,t);
                if (gate.Tick(t,w.Occupied,nav.CanAutoStart,nav.Active && !nav.Defending,combat,here)) starts++;
                loop.Tick(here,false,combat,starts>0,t);
            }
            w.Occupied=mode=="blocked";
            Tick(1600);
            check(gate.Pending && starts==0 && w.SyncCalls==0,"Hold before survey "+mode);
            if (mode=="noAggro")
            {
                check(w.Hits.Count==0 && !nav.Active && !w.Busy,"Do not pull an idle or unrelated mob");
                continue;
            }
            if (mode is "cancel" or "lost" or "timeout" or "disengage" or "melee")
            {
                Tick(1800);
                check(nav.Defending && w.Busy && w.Hits.Count==0 && w.Path[^1]==mob.Position,"Approach without a carrot sample "+mode);
                if (mode=="disengage")
                {
                    Tick(1900,false);
                    check(gate.Pending && !nav.Active && !w.Busy && w.Releases==1,"Stop approaching on disengage");
                    Tick(2200,false);
                    Tick(2800,true);
                    Tick(3100,true);
                    check(gate.Pending && nav.Defending && starts==0,"Re-entering combat holds the same round");
                    Tick(3400,false);
                    Tick(3600,false);
                    Tick(4900,false);
                    check(starts==1 && !nav.Active && !w.Busy,"Start once after stable disengage");
                    continue;
                }
                if (mode=="cancel") gate.Cancel();
                if (mode=="lost") {h.Update(795,false,p);gate.Observe(h.State,1900,true);}
                if (mode=="timeout") Tick(91500);
                if (mode!="melee")
                {
                    check(!gate.Pending && !nav.Active && !w.Busy && starts==0 && w.Releases==1,"Release defense "+mode);
                    continue;
                }
                Tick(2400,true,mob.Position-Vector3.UnitX*3);
                check(!w.Busy && !nav.Active && w.Hits.SequenceEqual([mob.Id]),"Attack in melee range");
            }
            else
            {
                if(mode is "blocked" or "mounted")
                {
                    check(w.Hits.Count==0 && !w.Mounted,"No early action "+mode);
                    w.Occupied=false;
                    Tick(3300);
                }
                check(w.Hits.SequenceEqual([mob.Id]) && !nav.Active,"Select live attacker without a running FATE "+mode);
                check(w.Delegated ? w.Actions.Count==0 : w.Actions.SequenceEqual([2866u]),"Respect rotation mode "+mode);
            }
            if (mode=="retarget")
            {
                w.Mobs=[mob with {Id=31,Position=p+Vector3.UnitX},mob,mob with {Id=32}];
                Tick(3600);
                check(w.Hits[^1]==mob.Id,"Keep the current attacker");
                w.Mobs[1]=mob with {TargetId=42};
                Tick(4000);
                check(w.Hits[^1]==31 && w.Actions.All(a=>a==2866),"Switch to the next attacker without pulling");
            }
            w.Mobs.Clear();
            Tick(4500);
            check(gate.Pending && !nav.Active && starts==0 && w.Releases>0,"Wait for combat flag after kill "+mode);
            Tick(5000,false);
            Tick(6199,false);
            check(starts==0,"Stable start delay "+mode);
            Tick(6200,false);
            var hits=w.Hits.Count;
            w.Mobs.Add(mob);
            Tick(7000,true);
            check(starts==1 && !gate.Pending && w.Hits.Count==hits && !nav.Active,"Mid-route combat never re-arms "+mode);
        }
        Console.WriteLine("Departure defense: aggro, handoff, melee, delegation, cancellation and travel isolation passed.");
    }
}
