using System.Numerics;
using PyrosBunny.Core;

internal static partial class SenseChecks
{
    private sealed class UnusedCarrot : ICarrot
    {
        public UseResult TryUse(Action beforeUse)=>throw new InvalidOperationException();
    }

    public static void Traffic(Action<bool,string> check)
    {
        var tracker=new NorthTraffic();
        // PyrosAtlas mobs.csv track 30. Use the pause at 80500 ms as an estimated home.
        var tree=new NorthThreat(30,new(93.983f,686.242f,-477.983f),1.9f,Detection:Sense.Sound,NameId:7834);
        Vector3 home=new(124.346f,684.082f,-464.591f);
        check(tracker.Observe(tree with {InCombat=true,TargetId=101},home,75750)==null,"Other player pulling tree");
        NorthThreat? Frame(long ms,float x,float y,float z)=>
            tracker.Observe(tree with {Position=new(x,y,z)},home,ms);
        check(Frame(76000,91.946f,686.392f,-477.969f)==null,"Ignore brief combat flicker far from home");
        check(Frame(76500,93.467f,686.302f,-476.870f)==null,"Far tree returning");
        check(Frame(78500,109.511f,685.510f,-470.452f)==null,"Tree outside lead");
        var near=Frame(79000,113.925f,685.156f,-468.706f);
        var quiet=new QuietWalk{Mode=new Mode()};
        check(near is {Returning:true} && near.Value.Position==home &&
            quiet.Prepare(home+Vector3.UnitX*15,[near.Value]) && quiet.Active,"Quiet before arrival");
        check(Frame(80500,124.346f,684.082f,-464.591f) is {Returning:false},"Tree reset");
        var sight=tree with {Id=16,Detection=Sense.Sight,NameId=7830};
        check(tracker.Observe(sight with {InCombat=true},home,90000)==null,"Unresolved combat target ignored");
        var closing=sight with {Position=home-Vector3.UnitX*6};
        check(tracker.Observe(closing,home,91000)==null,"Returning sight");
        check(tracker.Observe(closing,home,91500)!=null,"Stationary sight");
        check(tracker.Observe(sight with {Pursuing=true,InCombat=true},home,91600) is {Pursuing:true},"Aggro changed to me");
        var gap=sight with {InCombat=true,TargetId=0xE0000000};
        check(tracker.Observe(gap,home,91800) is {Pursuing:true},"Brief missing target retains own chase");
        check(tracker.Observe(gap,home,92300)==null,"Own chase memory expires");
        tracker.Observe(sight with {Pursuing=true,InCombat=true},home,92500);
        check(tracker.Observe(gap with {TargetId=0x40000012},home,92600)==null &&
            tracker.Observe(gap,home,92700)==null,"Switch to pet immediately clears own chase");
        check(tracker.Observe(tree with {InCombat=true},default,100000)==null &&
            tracker.Observe(tree,default,100200)==null &&
            tracker.Observe(tree,default,100350)!=null,"Missing origin fallback after confirmation");

        // 13:40:54 logged coordinates. Combat and target states are synthetic.
        Vector3 from=new(168.2101f,680.05664f,-426.60535f);
        Vector3 block=new(165.53975f,679.9528f,-427.11816f);
        var swarm=Enumerable.Range(0,8).Select(i=>new NorthThreat((ulong)(200+i),block+Vector3.UnitX*i/3,
            0.6f,Detection:Sense.Hawk,NameId:7833,TargetId:i%2==0 ? 0UL : 0x40000015UL,InCombat:true)).ToArray();
        var threats=swarm.Select(t=>tracker.Observe(t,default,110000)).OfType<NorthThreat>().ToList();
        var walk=new QuietWalk{Mode=new Mode()};
        var route=new List<Vector3>{from-Vector3.UnitX*20};
        check(threats.Count==0 && walk.Prepare(from,threats) && !walk.Active &&
            new NorthAvoidance().IsClear(from,route,threats),"Combat pack does not slow or block");
        check(NorthZone.Blocked(from,route,[new(from-Vector3.UnitX*10,2,6,0,0,7833,13925)]),"Ignored pack still casts");
        var idle=tracker.Observe(swarm[0] with {InCombat=false},default,110450);
        check(idle.HasValue && walk.Prepare(from,[idle.Value]) && walk.Active &&
            !new NorthAvoidance{CanWalk=true}.IsClear(from,route,[idle.Value]),"Calm mob restores quiet and contact clearance");
        check(tracker.Observe(swarm[1] with {Pursuing=true},default,110500) is {Pursuing:true},"One pursuer restored immediately");

        var walkHunt=new Hunt();
        walkHunt.Select(true);
        walkHunt.Update(795,true,from);
        walkHunt.Observe(new(from,new(Bearing.E,RangeBand.Near),0));
        var walkMesh=new NavigationChecks.Mesh();
        var walkNav=new Navigation(walkHunt,walkMesh){Threats=()=>threats};
        walkNav.Quiet.Mode=new Mode();
        List<string> trace=[];
        walkNav.AvoidLog=trace.Add;
        walkNav.Quiet.OnEnter=(mob,at)=>walkNav.LogAvoid("静步",mob,at,200);
        walkNav.StartProbe(route[0],from,0);
        walkMesh.Request.SetResult(route);
        walkMesh.Request=new();
        walkNav.Tick(from,false,100);
        check(walkMesh.Moves==1 && !walkNav.Quiet.Active && trace.Count==0,"No detour through combat pack");
        threats.Add(idle!.Value);
        walkNav.Tick(from,false,300);
        check(trace.Any(x=>x.Contains("静步")) && trace.Any(x=>x.Contains("路线避让") && x.Contains("7833/")) &&
            walkMesh.Stops==1,"Restored threat triggers quiet and detour diagnostics");
        walkNav.Stop();
        Console.WriteLine("Traffic 13:40:54: logged coordinates, simulated pack, quiet and detour diagnostics passed");

        // Track 16 casting 13921 at someone else at 53250 ms.
        var line=new NorthZone(new(13.657f,686.392f,-472.160f),12,15,6,-1.8575f);
        check(line.Contains(line.Center-Vector3.UnitX*8) && !line.Contains(line.Center+Vector3.UnitX*8),"Water cannon");
        var p=tree.Position;
        var goal=p+Vector3.UnitX*35;
        var circle=new NorthZone(p+Vector3.UnitX*12,2,6,0,0);
        check(NorthZone.Blocked(p,[goal],[circle]) && !NorthZone.Blocked(p,[goal],[circle with {Center=goal}]),"Lookahead");
        check(NorthZone.Blocked(circle.Center,[goal],[circle,line with {Center=goal-Vector3.UnitX*9-Vector3.UnitZ*4,Yaw=0}]),"No crossing second zone");
        var h=new Hunt();
        h.Select(true);
        h.Update(795,true,p);
        h.Observe(new(p,new(Bearing.E,RangeBand.Near),0));
        var mesh=new NavigationChecks.Mesh();
        List<NorthZone> zones=[];
        var nav=new Navigation(h,mesh){Zones=()=>zones,Threats=()=>[]};
        List<string> reasons=[];
        nav.AvoidLog=reasons.Add;
        nav.StartProbe(goal,p,0);
        mesh.Request.SetResult([goal]);
        mesh.Request=new();
        nav.Tick(p,false,100);
        check(mesh.Moves==1,"Moving before cast");
        zones.Add(circle);
        nav.Tick(p,false,200);
        check(reasons.Count==1 && reasons[0].Contains("范围拦路"),"Record zone cause");
        check(nav.Active && mesh.Stops==1 && !nav.IsMoving,"Stop before circle");
        nav.Tick(p,false,400);
        check(mesh.Starts==1,"No path spam");
        zones.Clear();
        nav.Tick(p,false,600);
        check(mesh.Starts==2 && mesh.Destination==goal,"Resume goal");
        nav.Stop();
        h=new Hunt();
        h.Select(true);
        h.Update(795,true,p);
        mesh=new();
        nav=new(h,mesh){Zones=()=>zones,Threats=()=>[]};
        var survey=new Survey(h,nav,mesh,new UnusedCarrot());
        survey.Begin(p,0);
        zones.Add(circle with {Center=p});
        survey.Tick(p,false,100);
        check(nav.ExitingZone && !zones[0].Contains(mesh.Destination),"Escape before first carrot");
        mesh.Request.SetResult([mesh.Destination]);
        mesh.Request=new();
        nav.Tick(p,false,200);
        check(mesh.Moves==1,"Exit path accepted");
        nav.Tick(mesh.Destination,false,600);
        var outside=mesh.Destination;
        nav.Bunny=()=>p;
        survey.Tick(outside,false,650);
        check(nav.ExitingZone && Vector3.Dot(mesh.Destination-outside,outside-p)>0,
            "Keep pulling forward while only bunny remains in telegraph");
        nav.Bunny=()=>outside;
        zones.Clear();
        survey.Tick(outside,false,850);
        check(survey.Active && !nav.ExitingZone,"Resume survey after dodge");
        var watcher=new NorthThreat(50,outside+Vector3.UnitX*4,1,Detection:Sense.Sight,Yaw:MathF.PI/2);
        nav.Threats=()=>[watcher];
        survey.Tick(outside,false,1200);
        check(nav.ExitingZone && mesh.Destination.X<outside.X-3,"Step away before nearby sight mob turns");
        var safe=mesh.Destination;
        mesh.Request.SetResult([safe]);
        nav.Tick(outside,false,1300);
        nav.Tick(safe,false,2200);
        survey.Tick(safe,false,2200);
        var avoid=new NorthAvoidance();
        bool CanPass(long time)=>avoid.IsClear(safe,[outside],nav.ApplyTurns(safe,[watcher],time));
        check(avoid.IsClear(safe,[outside],[watcher]) && !CanPass(17199) && CanPass(17200),
            "Back-facing sight mob gets exactly 15s after the actual step");
        nav.RememberTurn(watcher,18000);
        nav.ApplyTurns(safe,[watcher with {Position=watcher.Position+Vector3.UnitX*8}],18100);
        check(CanPass(18200),"Moving away clears remembered sight mob early");
        survey.End();
        Console.WriteLine("Traffic: track 30 tree return, 16 water cannon, projected zones, stop/resume and idle dodge");
    }
}
