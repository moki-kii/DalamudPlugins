using System.Numerics;
using PyrosBunny.Core;

internal static class NorthChecks
{
    public static void Run(Action<bool,string> check)
    {
        var h=new Hunt();
        var c=Hunt.NorthSpawn;
        h.Select(true);
        h.Update(795,false,c);
        var w=new FateChecks.World {Mounted=true};
        var n=new Navigation(h,w);
        var loop=new FateLoop(h,n,w,w);
        var p=c+110*Vector3.UnitX;
        loop.Start(p);
        loop.Tick(p,false,false,false,1000);
        loop.Tick(p,false,false,false,3000);
        n.Tick(p,false,3200);
        check(loop.Enabled && n.Active && w.Path.LastOrDefault()==c,"North starts before buff and FATE");
        n.Tick(c,false,4000);
        loop.Tick(c,false,false,false,4100);
        check(loop.Enabled && !n.Active,"North waits at anchor");
        w.Running=true;
        w.Sync=SyncState.Required;
        var mob=new FateUnit(50,1408,12345,c+Vector3.UnitX,1,North:true);
        w.Mobs=[mob,mob with {Id=51,Name=7248},mob with {Id=52,Fate=0},mob with {Id=53,Fate=1407}];
        check(w.Mobs.Count(u=>u.Enemy)==1 && !(mob with {North=false}).Enemy,"Only north combatants");
        loop.Tick(c,false,false,false,5000);
        loop.Tick(c,false,false,false,7000);
        check(!w.Mounted && w.SyncCalls==1 && w.Hits.Count==0,"Dismount and sync before attack");
        w.Sync=SyncState.Ready;
        loop.Tick(c,false,false,false,8000);
        check(w.Hits.SequenceEqual(new ulong[]{50}),"Attack north FATE unit");
        h.Update(795,true,c);
        loop.Tick(c,false,false,false,9000);
        check(loop.Enabled && h.Guided && w.Releases>0,"Guidance releases combat");
        var trigger=new BunnyTrigger(false,hunt:h);
        trigger.Observe(h.State,9000);
        trigger.StartCurrent(9000);
        check(trigger.Pending,"Already guided on start");
        h.Select(false);
        check(h.WrongRegion && !h.Guided && h.Locator.Candidates.All(a=>a.World.Z>0),"South pool isolated");
        h.Select(true);
        h.Update(795,false,c);
        loop.Stop();
        check(FateLoop.NearEvent(c+80*Vector3.UnitX,true) &&
            !FateLoop.NearEvent(c+81*Vector3.UnitX,true) && !FateLoop.NearEvent(c),"North cylinder");
        p=c-60*Vector3.UnitX;
        List<NorthThreat> threats=[];
        n.Threats=()=>threats;
        n.ReturnHome(p,10000);
        n.Tick(p,false,10100);
        check(w.Path.Count==1 && w.Path[0]==c,"Clear north route");
        threats.Add(new(1,c-30*Vector3.UnitX,1));
        n.Tick(p,false,10600);
        check(n.Active && !w.Busy,"Roamer interrupts existing route");
        n.Tick(p,false,10700);
        check(w.Busy && w.Path[^1]!=c && new NorthAvoidance().IsClear(p,w.Path,threats),"Verified bypass");
        var via=w.Path[^1];
        n.Tick(via,false,10800);
        n.Tick(via,false,10900);
        check(w.Path.LastOrDefault()==c,"Final target restored");
        n.Stop();
        threats.Clear();
        threats.Add(new(2,c,2));
        n.ReturnHome(p,12000);
        n.Tick(p,false,12100);
        check(n.Active && !w.Busy,"Destination covered by mob");
        threats.Clear();
        n.Tick(p,false,14200);
        n.Tick(p,false,14300);
        check(w.Busy && w.Path[^1]==c,"Replan after mob moves");
        n.Stop();
        var m=new NavigationChecks.Mesh();
        var nav=new Navigation(h,m);
        nav.ReturnHome(p,15000);
        m.Request.SetResult([c+4*Vector3.UnitY]);
        nav.Tick(p,false,15100);
        check(!nav.Active && nav.NoRoute && m.Moves==0,"Reject wrong floor");
        // Curved multi-segment route where a side mob blocks the direct chord to far bypasses.
        var curve=new NavigationChecks.Mesh();
        var curveNav=new Navigation(h,curve);
        var corner=c-30*Vector3.UnitX-40*Vector3.UnitZ;
        List<NorthThreat> curveMobs=[
            new(10,Vector3.Lerp(corner,c,0.5f),1),
            new(11,c-28*Vector3.UnitX-5*Vector3.UnitZ,10)
        ];
        curveNav.Threats=()=>curveMobs;
        curveNav.ReturnHome(p,15200);
        var firstReq=curve.Request;
        curve.Request=new();
        firstReq.SetResult([corner,c]);
        curveNav.Tick(p,false,15300);
        check(curveNav.Active && curve.Moves==0 && curve.Starts==2 && curve.Destination==corner,
            "Curved path stages at safe corner before far bypass");
        curve.Request.SetResult([corner]);
        curveNav.Tick(p,false,15400);
        check(curveNav.Active && curve.Moves==1 && curve.Waypoints().LastOrDefault()==corner,"Moves to safe corner");
        curveNav.Stop();
        // Partial bypass that makes safe forward progress is accepted; failed bypass tries next queued point immediately.
        var partMesh=new NavigationChecks.Mesh();
        var partNav=new Navigation(h,partMesh);
        List<NorthThreat> partMobs=[new(12,c-30*Vector3.UnitX,1)];
        partNav.Threats=()=>partMobs;
        partNav.ReturnHome(p,15500);
        var req1=partMesh.Request;
        partMesh.Request=new();
        req1.SetResult([c]);
        partNav.Tick(p,false,15550);
        check(partNav.Active && partMesh.Starts==2,"Bypass queued on block");
        var firstBypass=partMesh.Destination;
        var req2=partMesh.Request;
        partMesh.Request=new();
        req2.SetResult([]); // Disconnected rock polygon fails -> immediately tries next bypass candidate without 2s wait
        partNav.Tick(p,false,15600);
        check(partNav.Active && partMesh.Starts==3 && partMesh.Destination!=firstBypass && !partNav.WaitingOnThreat,
            "Failed bypass switches immediately to next candidate");
        var secondBypass=partMesh.Destination;
        var safePartial=Vector3.Lerp(p,secondBypass,0.8f); // >2.5m forward, >2.5m short of rock target
        partMesh.Request.SetResult([safePartial]);
        partNav.Tick(p,false,15650);
        check(partNav.Active && partMesh.Moves==1 && partMesh.Waypoints().LastOrDefault()==safePartial,
            "Accepts safe forward partial bypass");
        partNav.Stop();
        // Held bunny must be dug first: do NOT abort survey travel just because predicted next FATE spawn arrives.
        h.Update(795,true,p);
        h.Observe(new(p,new(Bearing.E,RangeBand.Near),15700));
        var clock=new SouthTiming(north:true);
        clock.Observe(0,1000,1000,900,900); // next spawn at 636_000 ms
        clock.GotBunny(15700);
        var waitMesh=new FateChecks.World();
        var waitNav=new Navigation(h,waitMesh){Timing=clock};
        var dest=c+Vector3.UnitX*10;
        List<NorthThreat> wall=[new(13,dest,1)];
        waitNav.Threats=()=>wall;
        waitNav.StartProbe(dest,p,595000); // Even past return deadline, still retries for held bunny
        for (long t=595200;t<=645000;t+=2100)
        {
            waitNav.Tick(p,false,t);
            waitNav.Tick(p,false,t+100);
        }
        check(waitNav.Active && !waitNav.NoRoute && waitNav.WaitingOnThreat,
            "Keeps retrying past predicted respawn time while holding bunny (up to 60s)");
        for (long t=647100;t<=675000;t+=2100)
        {
            waitNav.Tick(p,false,t);
            waitNav.Tick(p,false,t+100);
        }
        check(!waitNav.Active && waitNav.NoRoute,"Stops after 30 blocked retries (60s)");
        h.Update(795,false,c);
        h.Update(795,true,c);
        h.Observe(new(c,new(Bearing.W,RangeBand.Far),16000));
        threats.Add(new(3,c+Vector3.UnitX*5,1,true));
        check(n.TryRetreat(c,16100),"North pursuer retreat");
        n.Tick(c,false,16200);
        check(w.Busy && w.Path[^1].X<c.X,"Depart away from pursuer");
        n.Stop();
        w.Detour=threats[0].Position;
        check(n.TryRetreat(c,17000),"Retreat request");
        n.Tick(c,false,17100);
        check(!w.Busy && !n.Active,"Reject retreat path through pursuer");
        w.Detour=null;
        h.Update(795,false,c);
        h.Select(false);
        n.ChooseHome(false);
        n.Threats=()=>throw new Exception("Unexpected north scan");
        n.ReturnHome(Hunt.SouthSpawn,16000);
        n.Tick(Hunt.SouthSpawn,false,16100);
        check(w.Path.LastOrDefault()==Hunt.ReturnCenter,"South return restored");
        n.Stop();
        Console.WriteLine("North: waiting, sync, enemies, region separation, dynamic detour, retry and endpoint passed.");
    }
}
