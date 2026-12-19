using System.Numerics;
using PyrosBunny.Core;

static class NavigationChecks
{
    internal class Mesh : INavmesh
    {
        public bool Available { get; set; } = true;
        public bool Ready { get; set; } = true;
        public bool Busy { get; set; }
        public bool MovementAllowed { get; set; } = true;
        public TaskCompletionSource<List<Vector3>> Request = new();
        public Vector3 Origin, Destination;
        public CancellationToken Token;
        public int Starts, Moves, Stops;
        public List<Vector3> Path = [];
        public Vector3? Project(Vector3 point) => point;
        public Task<List<Vector3>> Find(Vector3 from, Vector3 to, CancellationToken token)
        {
            Origin = from;
            Token = token;
            Destination = to;
            Starts++;
            return Request.Task;
        }
        public void Move(List<Vector3> path) { Path = path; Moves++; }
        public List<Vector3> Waypoints() => Path;
        public void Stop() { Stops++; Path = []; }
    }

    public static void Run(Action<bool,string> check)
    {
        Vector3 start = new(124,707,256);
        (Hunt,Navigation,Mesh,Location) Setup()
        {
            var h = new Hunt();
            var m = new Mesh();
            var n = new Navigation(h,m);
            h.Update(795,true,start);
            n.Tick(start,false,0);
            n.Observe(new(start,new(Bearing.E,RangeBand.Far),0));
            return (h,n,m,h.Locator.Candidates[0]);
        }

        StallRecovery(check,start);
        var (hunt,nav,mesh,point) = Setup();
        nav.SetAuto(true);
        nav.Go(start,0);
        check(mesh.Starts == 0 && !nav.Active,"No automatic guess");
        nav.Start(point,start,1);
        check(mesh.Destination == point.World && mesh.Starts == 1 && mesh.Moves == 0, "Exact 3D target");
        nav.SetAuto(false);
        check(mesh.Token.IsCancellationRequested,"Stop cancels calculation");
        mesh.Request.SetResult([point.World]);
        nav.Tick(start,false,200);
        check(mesh.Moves == 0 && mesh.Stops == 0 && !nav.Active,"Late result ignored");

        // Generate observations around a real target until only one point remains.
        foreach (var automatic in new[]{true,false})
        {
            var h = new Hunt();
            var m = new Mesh();
            var n = new Navigation(h,m);
            var target = h.Locator.Candidates[0];
            h.Update(795,true,start);
            n.SetAuto(automatic);
            long clock = 0;
            foreach (var bearing in new[]{Bearing.E,Bearing.N,Bearing.W,Bearing.S})
            {
                var radians = (int)bearing * MathF.PI/4;
                var sample = target.World - new Vector3(MathF.Sin(radians),0,-MathF.Cos(radians))*20;
                n.Tick(sample,false,clock);
                n.Observe(new(sample,new(bearing,RangeBand.VeryNear),clock));
                if (h.Locator.Candidates.Count == 1) break;
                check(m.Starts == 0,"Multiple candidates");
                clock+=2000;
            }
            check(h.Locator.Candidates.Count == 1 && m.Starts == (automatic ? 1 : 0),"Auto setting");
            if (!automatic) n.Go(start,clock);
            check(m.Destination == target.World,"Unique target chosen");
            n.Clear();
        }

        foreach (var scenario in new[]{"unavailable","notReady","busy","disabled","blocked","arrived","invalid"})
        {
            (hunt,nav,mesh,point) = Setup();
            mesh.Available = scenario != "unavailable";
            mesh.Ready = scenario != "notReady";
            mesh.Busy = scenario == "busy";
            mesh.MovementAllowed = scenario != "disabled";
            nav.Tick(start,scenario == "blocked",1);
            nav.Start(scenario=="invalid"?default:point,scenario=="arrived"?point.World:start,2);
            check(mesh.Starts==0 && !nav.Active,scenario);
        }

        foreach(var scenario in new[]{"busyDuringPlanning","fault","empty","partial","timeout","moved","combat","lost","reset"})
        {
            (hunt,nav,mesh,point) = Setup();
            nav.Start(point,start,0);
            mesh.Busy = scenario == "busyDuringPlanning";
            if (scenario=="fault") mesh.Request.SetException(new Exception("no path"));
            else if (scenario!="timeout") mesh.Request.SetResult(scenario switch {
                "empty" => [], "partial" => [start], _ => [point.World] });
            if (scenario=="lost") hunt.Update(795,false,start);
            if (scenario=="reset") nav.Clear();
            nav.Tick(scenario=="moved"?start+new Vector3(10,0,0):start,scenario=="combat",scenario=="timeout"?21000:100);
            check(!nav.Active && mesh.Moves == 0 && mesh.Stops == 0,scenario);
        }

        foreach(var scenario in new[]{"stop","arrival","combat","stuck","changed","ended","lost","conflict","zone","reset"})
        {
            (hunt,nav,mesh,point) = Setup();
            nav.Start(point,start,0);
            mesh.Request.SetResult([start,point.World]);
            nav.Tick(start,false,100);
            check(mesh.Moves == 1 && nav.Active,"Started " + scenario);
            switch (scenario)
            {
                case "stop": nav.Stop(); break;
                case "changed": mesh.Path = [start]; break;
                case "ended": mesh.Path.Clear(); break;
                case "lost": hunt.Update(795,false,start); break;
                case "zone": hunt.Update(827,true,start); break;
                case "conflict": nav.Observe(new(start,new(Bearing.W,RangeBand.Near),2000)); break;
                case "reset": nav.Clear(); break;
            }
            nav.Tick(scenario=="arrival"?point.World:start,scenario=="combat",scenario=="stuck"?11000:3000);
            check(!nav.Active && mesh.Stops == (scenario is "changed" or "ended" ? 0 : 1),"Stop " + scenario);
            nav.Tick(start,false,30000);
            check(mesh.Starts==1 && mesh.Moves==1,"No restart " + scenario);
        }
    }
    private static void StallRecovery(Action<bool,string> check,Vector3 start)
    {
        foreach (var scenario in new[]{"jump","stuck","stop","takeover","blocked","lost","busy","rejected",
            "arrive","progress","repair","chest","fight","snow","platform","pending","cancelRetry"})
        {
            var p=scenario=="snow" ? new Vector3(-25,682.7f,275) : start;
            var h=new Hunt();
            var m=new Mesh();
            var attempts=0;
            var occupied=false;
            var n=new Navigation(h,m,()=>{ attempts++; return scenario!="rejected"; },()=>occupied);
            h.Update(Hunt.Pyros,scenario=="platform",p);
            switch (scenario)
            {
                case "repair": n.ToRepair(p,0); break;
                case "chest": n.ApproachChest(p+Vector3.UnitZ*20,p,0); break;
                case "fight": n.Engage(p+Vector3.UnitX*10,p,0); break;
                case "platform":
                    var shelf=Location.Load()[17];
                    h.Observe(new(shelf.World+Vector3.UnitZ*30,new(Bearing.N,RangeBand.Near),0));
                    n.Start(shelf,p,0);
                    break;
                default: n.ReturnHome(p,0); break;
            }
            var destination=m.Destination;
            var original=n.Target;
            if (scenario=="pending")
            {
                n.Tick(p,false,4000);
                check(attempts==0 && n.Active && m.Moves==0,"Pathfinding time is not movement");
                n.Stop();
                continue;
            }
            m.Request.SetResult([destination]);
            n.Tick(p,false,100);
            n.Tick(p,false,3099);
            check(m.Moves==1 && attempts==0 && n.IsMoving,"No jump before 3000ms "+scenario);
            if (scenario=="progress") p+=Vector3.UnitX*2;
            if (scenario=="busy") occupied=true;
            n.Tick(p,false,3100);
            if (scenario is "progress" or "busy")
            {
                check(attempts==0,"No jump while moving or occupied "+scenario);
                occupied=false;
                n.Tick(p,false,6100);
                check(attempts==1,"Stall detection resumes "+scenario);
                continue;
            }
            check(attempts==1 && m.Stops==0 && m.Starts==1 && n.Active && !n.IsMoving,
                "Keep moving forward while jumping "+scenario);
            if (scenario=="jump")
            {
                p+=Vector3.UnitX*3;
                n.Tick(p,false,3500);
                n.Tick(p,false,4800);
                check(n.IsMoving && attempts==1 && m.Starts==1 && m.Stops==0,"Clear obstacle on original path");
                n.Tick(p,false,6500);
                check(attempts==2,"New obstacle after real horizontal progress");
                continue;
            }
            if (scenario is "stop" or "takeover" or "blocked" or "lost" or "arrive")
            {
                if (scenario=="stop") n.Stop();
                if (scenario=="takeover") m.Path=[RepairTrip.Shop];
                if (scenario=="lost") h.Update(827,false,p);
                n.Tick(scenario=="arrive"?destination:p,scenario=="blocked",4500);
                check(!n.Active && attempts==1 && m.Starts==1 && m.Stops==(scenario=="takeover"?0:1),
                    "No delayed restart after "+scenario);
                continue;
            }
            m.Request=new();
            if (scenario!="rejected")
            {
                n.Tick(p+Vector3.UnitY*2,false,3650);
                occupied=true;
                n.Tick(p+Vector3.UnitY*2,false,4500);
                check(attempts==1 && m.Starts==1 && m.Stops==0,"Never reroute mid-jump "+scenario);
                occupied=false;
            }
            p+=Vector3.UnitX*.2f;
            n.Tick(p,false,4600);
            check(attempts==1 && m.Stops==1 && m.Starts==2 && m.Origin==p && m.Destination==destination &&
                n.Target==original,"Retry same leg once from landing position "+scenario);
            if (scenario=="cancelRetry")
            {
                n.Stop();
                m.Request.SetResult([destination]);
                n.Tick(p,false,4800);
                check(m.Token.IsCancellationRequested && !n.Active && m.Moves==1,"Cancel pending retry");
                continue;
            }
            m.Request.SetResult([destination]);
            n.Tick(p,false,4700);
            n.Tick(p,false,7800);
            check(n.IsMoving && attempts==1 && m.Moves==2 && m.Starts==2,"No repeated jumps "+scenario);
            n.Tick(p,false,15000);
            check(n.Stalled && !n.Active && attempts==1,"Persistent stall uses existing timeout "+scenario);
            if(scenario=="stuck")
            {
                n.ReturnHome(p,15100);
                n.Tick(p,false,15200);
                n.Tick(p,false,18300);
                check(attempts==1 && n.IsMoving,"Outer return retry cannot loop jumps at same rock");
            }
        }
        Console.WriteLine("Stall recovery: 3s boundary, one jump, landing, reroute, cancellation, special legs passed.");
    }
}
