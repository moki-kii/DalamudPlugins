using PyrosBunny.Core;
using System.Numerics;

internal static class NorthCastChecks
{
    private static void ReplaySilica(Action<bool,string> check)
    {
        // 2026-12-20 12:45:50 BossMod replay and local z3fc AP -> G0 path.
        var p=new Vector3(174.993f,679.688f,-507.308f);
        var centre=new Vector3(174.97522f,679.6826f,-507.31671f);
        var bee=new NorthThreat(0x4000C506,new(177.172f,679.688f,-509.453f),0.6f,true,Sense.Hawk,NameId:7833);
        Vector3 start=new(174.99f,679.75f,-507.31f),end=new(172.55f,679.75f,-514.41f);
        check(!new NorthAvoidance().IsClear(p,[start,end],[bee]),"Replay reproduces normal avoidance veto");
        foreach(var scenario in new[]{"bee","none","bystander","boundary","partial"})
        {
            var h=new Hunt();h.Select(true);h.Update(795,false,p);
            var w=new FateChecks.World{Mounted=false,Running=true,Job=27,Signals=new(centre,null,0)};
            w.Mobs.Add(new(8,h.EventId,7840,p+Vector3.UnitZ*2,1,North:true));
            var mesh=new NavigationChecks.Mesh();
            List<NorthThreat> threats=scenario=="none" ? [] : [bee];
            if(scenario=="bystander") threats.Add(bee with {Id=42,Pursuing=false,Position=end});
            var nav=new Navigation(h,mesh){Threats=()=>threats};
            var loop=new FateLoop(h,nav,w,w);
            loop.Start(p);
            void Tick(Vector3 at,long t){nav.Tick(at,false,t,true);loop.Tick(at,false,true,false,t);}
            Tick(p,0);
            check(Vector3.Distance(mesh.Destination,end)<0.1f,"Replay expected dodge heading");
            var req=mesh.Request;mesh.Request=new();
            req.SetResult(scenario=="boundary" ? [start,p+100*Vector3.UnitX,end] :
                scenario=="partial" ? [start] : [start,end]);
            Tick(p,100);
            if(scenario is "boundary" or "partial")
            {
                check(mesh.Moves==0,"Still reject invalid dodge "+scenario);
                loop.Stop();continue;
            }
            check(mesh.Moves==1 && nav.IsMoving,"Start silica dodge "+scenario);
            Tick(Vector3.Lerp(p,end,0.45f),500);
            check(nav.IsMoving && mesh.Stops==0,"Stay on dodge route "+scenario);
            Tick(end,1500);
            check(!nav.Active && loop.Enabled && Locator.Horizontal(end-centre)>6.3f &&
                loop.Status.Contains("范围外"),"Hold outside silica "+scenario);
            Console.WriteLine($"Silica 12:45:50 {scenario}: simulated move at 100ms, clearance from centre {Locator.Horizontal(end-centre):F2}y");
            loop.Stop();
            // Reuse this very navigator: the dodge exemption must not leak.
            threats.Clear();threats.Add(bee with {Pursuing=false});
            nav.Engage(end,p,2000);
            mesh.Request.SetResult([start,end]);nav.Tick(p,false,2100,true);
            check(mesh.Moves==1 && !nav.IsMoving,"Avoid bystander after dodge");
            nav.Stop();
        }
        foreach(var kind in new[]{"fight","buff","buffBystander","treasure"})
        {
            var h=new Hunt();h.Select(true);h.Update(795,kind=="treasure",p);
            var w=new FateChecks.World{Mounted=false,Running=true,Job=27};
            var nav=new Navigation(h,w){Threats=()=>[bee with {Pursuing=kind!="buffBystander"}]};
            if(kind=="treasure")
            {
                h.Observe(new(p,new(Bearing.E,RangeBand.VeryFar),0));
                nav.StartProbe(end,p,0);
            }
            else if(kind=="fight") nav.Engage(end,p,0);
            else
            {
                w.Signals=new(null,p+Vector3.Normalize(end-p)*14,4.5f);
                var loop=new FateLoop(h,nav,w,w);loop.Start(p);loop.Tick(p,false,true,false,0);
            }
            check(nav.Active,"Start "+kind);
            nav.Tick(p,false,100,true);
            check(w.Busy==(kind is "fight" or "buff"),"Scoped pursuit filter "+kind);
            nav.Stop();
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        ReplaySilica(check);
        foreach (var delegated in new[]{false,true})
        {
            var p=Hunt.NorthSpawn;
            var h=new Hunt();h.Select(true);h.Update(795,false,p);
            var w=new FateChecks.World{Job=31,Mounted=true,Delegated=delegated};
            var bee=new FateUnit(71,0,7833,p+Vector3.UnitX*7,0.6f,TargetId:FateChecks.World.Self,North:true);
            w.Mobs=[bee with {Id=72,TargetId=12,Position=p},bee with {Id=73,Name=7834,Position=p},bee];
            var nav=new Navigation(h,w);
            var loop=new FateLoop(h,nav,w,w);
            loop.Start(p);
            loop.Tick(p,false,true,false,100);
            check(!w.Mounted && w.Hits.Count==0,"Dismount for own hawk");
            loop.Tick(p,false,true,false,1300);
            check(w.Hits.SequenceEqual(new ulong[]{71}),"Waiting only clears own hawk");
            w.Running=true;
            w.Mobs.Add(new(81,h.EventId,7840,p+Vector3.UnitZ*2,1,North:true));
            loop.Tick(p,false,true,false,1600);
            check(w.Hits.Count==2 && w.Hits[^1]==71,"Hawk before FATE target");
            w.Signals=new(p,null,1);
            loop.Tick(p,false,true,false,1900);
            check(nav.Fighting && loop.Status.Contains("硅化"),"Silica before hawk");
            w.Signals=default;
            w.Mobs.Remove(bee);
            loop.Tick(p,false,true,false,2500);
            check(w.Hits[^1]==81 && loop.Enabled,"Resume FATE when hawk leaves");
            loop.Stop();
        }
        {
            var p=Hunt.NorthSpawn;
            var h=new Hunt();h.Select(true);h.Update(795,false,p);
            var w=new FateChecks.World{Job=19,Mounted=false};
            var bee=new FateUnit(91,0,7833,p+Vector3.UnitX*10,0.6f,TargetId:FateChecks.World.Self,North:true);
            w.Mobs=[bee];
            var nav=new Navigation(h,w);
            var loop=new FateLoop(h,nav,w,w);loop.Start(p);
            loop.Tick(p,false,true,false,0);
            check(nav.Fighting && nav.Target?.World==bee.Position,"Melee approaches attacking hawk in bounds");
            loop.Tick(p+Vector3.UnitX*8,false,true,false,600);
            check(!nav.Active && w.Hits.LastOrDefault()==91,"Melee attacks in reach");
            loop.Stop();
        }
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
