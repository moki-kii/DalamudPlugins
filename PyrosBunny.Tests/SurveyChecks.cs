using System.Numerics;
using PyrosBunny.Core;

internal static class SurveyChecks
{
    private sealed class Sim : INavmesh, ICarrot
    {
        public bool Available { get; set; } = true;
        public bool Ready => true;
        public bool Busy => Path.Count != 0;
        public bool MovementAllowed => true;
        public int Uses, Plans, Moves, FailPlans;
        public UseResult Result = UseResult.Sent;
        public List<Vector3> Path = [];
        public bool NoGround;
        public Vector3 FirstOffset;
        public List<(Vector3 From,Vector3 To)> Requests=[];
        public bool BadShift;
        public UseResult TryUse(Action beforeUse) { Uses++; if (Result==UseResult.Sent) beforeUse(); return Result; }
        public Vector3? Project(Vector3 p) => NoGround ? null : p;
        public Task<List<Vector3>> Find(Vector3 from,Vector3 to,CancellationToken token)
        {
            Requests.Add((from,to));
            Plans++;
            if (BadShift && Plans==5) return Task.FromResult<List<Vector3>>([from+Vector3.UnitX*30,to]);
            if (BadShift && Plans==6) return Task.FromResult<List<Vector3>>([to+Vector3.UnitY*4]);
            return Task.FromResult<List<Vector3>>(Plans<=FailPlans ? [from] : [Plans==1 ? to+FirstOffset : to]);
        }
        public void Move(List<Vector3> path) { Moves++; Path=path; }
        public List<Vector3> Waypoints() => Path;
        public void Stop() => Path=[];
    }

    public static void Run(Action<bool,string> check, Func<Vector3,Hint> simulate)
    {
        var start = new Vector3(124,707,256);
        (Survey,Hunt,Navigation,Sim) Setup(Vector3 p)
        {
            var hunt = new Hunt();
            var sim = new Sim();
            var nav = new Navigation(hunt,sim,()=>true);
            var survey = new Survey(hunt,nav,sim,sim);
            hunt.Update(795,true,p);
            nav.Tick(p,false,0);
            survey.Begin(p,0);
            return (survey,hunt,nav,sim);
        }
        foreach (var mode in new[]{"normal","detour","stop","lost","blocked","twice"})
        {
            var p=new Vector3(164.346f,710.591f,231.902f);
            var (survey,hunt,nav,sim)=Setup(p);
            sim.FailPlans=mode=="blocked" ? 12 : 4;
            sim.BadShift=mode=="detour";
            var moves=0;
            var resumed=false;
            for (long t=100;t<14000;t+=100)
            {
                nav.Tick(p,false,t);
                survey.Tick(p,false,t);
                if (sim.Uses==1 && hunt.Locator.Samples.Count==0)
                    survey.Observe(new(p,new(Bearing.SE,RangeBand.VeryFar),t));
                if (!sim.Busy) continue;
                var end=sim.Path[^1];
                if (Locator.Horizontal(end-p)>10)
                {
                    check(sim.Requests.Last().From==p && survey.Active,"Replan from actual position "+mode);
                    check(sim.Requests.Take(4).All(r=>Vector3.Distance(r.To,end)>=10),"Skip previous rejected probes "+mode);
                    resumed=true;
                    break;
                }
                check(Locator.Horizontal(end-p)>=5 && sim.Uses==1 && hunt.Locator.Samples.Count==1,
                    "Only short validated moves, no extra carrot "+mode);
                if (mode=="stop") { survey.End(); break; }
                if (mode=="lost") { hunt.Update(795,false,p); survey.Tick(p,false,t+1); break; }
                moves++;
                p=end;
                if (mode=="twice" && moves==1) sim.FailPlans=sim.Plans+4;
            }
            check(sim.Requests.Count>=5 && Locator.Horizontal(sim.Requests[4].To-sim.Requests[4].From)<=10,
                "After four incomplete plans switch to a nearby point "+mode);
            if (mode is "lost" or "stop") check(!survey.Active && !nav.Active && !sim.Busy,"Cancel relocation "+mode);
            else check(resumed && moves==(mode=="blocked" ? 0 : mode=="twice" ? 2 : 1),"Continue survey "+mode);
            if (mode=="detour") check(sim.Plans==8 && sim.Moves==2,"Reject long detour and wrong floor");
            survey.End();
        }
        IcePocketChecks(check);
        int completed = 0, max = 0, uses = 0;
        var rng=new Random(1407);
        foreach(var chest in Location.Load())
        for (int trial=0; trial<5; trial++)
        {
            Vector3 p = start;
            if(trial!=0) p += new Vector3(rng.Next(-25,26),0,rng.Next(-25,26));
            var (survey,hunt,nav,sim)=Setup(p);
            sim.FailPlans = trial==1 ? 1 : 0;
            bool found = false;
            for(long t=100;t<=90000 && survey.Active;t+=100)
            {
                int previous = sim.Uses;
                nav.Tick(p,false,t);
                survey.Tick(p,false,t);
                if (sim.Uses>previous)
                {
                    check(!nav.Active || nav.IsMoving,"Use only on a live route or while stationary");
                    if (Navigation.Arrived(p,chest.World))
                    {
                        check(hunt.Locator.Candidates.Count==1 && hunt.Locator.Candidates[0]==chest,"Unique match");
                        found = true;
                        survey.End("found");
                    }
                    else
                    {
                        var reading = new Observation(p,simulate(chest.World-p),t);
                        survey.Observe(reading);
                        survey.Observe(reading with {Milliseconds=t+5});
                        check(hunt.Locator.Candidates.Contains(chest),"True point retained");
                    }
                }
                if (sim.Path.Count>0)
                {
                    var dest = sim.Path[^1];
                    p = dest;
                    if (trial>1) p += new Vector3(rng.Next(-1,2),0,rng.Next(-1,2));
                    sim.Path=[];
                }
            }
            if (found) completed++;
            else Console.WriteLine($"Unfinished #{chest.Number} trial {trial}: {survey.Status}, {nav.Status}, {hunt.Locator.Candidates.Count} left");
            max = Math.Max(max,sim.Uses);
            uses += sim.Uses;
        }
        Console.WriteLine($"Survey: {completed}/150, avg uses {uses/150.0:F2}, max {max}");
        check(completed==150,"Simulated full searches");
        foreach(var test in new[]{"stop","disconnect","lost","locked","moving","cooldown","rejected","timeout",
                                    "unreachable","partial","cancelRoute","conflict","north","busy"})
        {
            var (survey,hunt,nav,sim)=Setup(start);
            var p=start;
            if(test=="north") { hunt.Update(795,false,start); hunt.Update(795,true,-start); }
            if(test=="busy") sim.Path=[start];
            if(test=="unreachable") sim.NoGround=true;
            if(test=="partial") sim.FailPlans=int.MaxValue;
            if(test=="cooldown") sim.Result=UseResult.Wait;
            if(test=="rejected") sim.Result=UseResult.Rejected;
            for(long t=100;t<=35000;t+=100)
            {
                if (test=="moving") p.X += 1;
                if (t==400 && test=="stop") survey.End();
                if (t==400 && test=="disconnect") sim.Available=false;
                if (t==400 && test=="lost") hunt.Update(795,false,start);
                var previous=sim.Uses;
                nav.Tick(p,test=="locked",t);
                survey.Tick(p,test=="locked",t);
                if (sim.Uses>previous && test is "unreachable" or "partial" or "cancelRoute" or "conflict")
                {
                    survey.Observe(new(p,new(Bearing.S,RangeBand.VeryFar),t));
                    if (test=="conflict") hunt.Observe(new(p,new(Bearing.N,RangeBand.Near),t+20));
                }
                if(test=="cancelRoute" && sim.Moves>0) survey.End();
            }
            check(!survey.Active && !nav.Active,"Halted on "+test);
            if (test=="timeout" || test=="rejected") check(sim.Uses==(test=="timeout"?3:2),"Bounded retries");
            if (test=="partial") check(sim.Plans is >12 and <=56 && sim.Moves==0,"Bound retries if all routes fail");
            if (test=="cancelRoute") check(sim.Moves==1 && !sim.Busy && sim.Uses==1,"Movement cancelled");
            if (test is "moving" or "stop" or "north" or "locked" or "disconnect" or "lost" or "busy")
                check(sim.Uses==0 && sim.Moves==0,"No action "+test);
        }
    }
    private static void IcePocketChecks(Action<bool,string> check)
    {
        // Captured vnavmesh request, last reachable polygon and start, X23.2 Y30.7.
        var start=new Vector3(159.704f,719.398f,387.380f);
        var request=new Vector3(85.457f,721.250f,463);
        var actual=new Vector3(88.500f,722,461.750f);
        var goal=Location.Load()[12];
        Hunt TwoLeft()
        {
            var h=new Hunt();
            h.Update(795,true,start);
            h.Observe(new(new(160,710,329),new(Bearing.SW,RangeBand.Far),1000));
            h.Observe(new(new(160,718,354),new(Bearing.W,RangeBand.Far),3000));
            h.Observe(new(start,new(Bearing.W,RangeBand.Far),5000));
            check(h.Locator.Candidates.Select(c=>c.Number).SequenceEqual([5,13]),"Two westbound choices");
            return h;
        }
        var hunt=TwoLeft();
        var mesh=new Sim {FirstOffset=actual-request};
        var nav=new Navigation(hunt,mesh);
        nav.StartProbe(request,start,6000);
        nav.Tick(start,false,6100);
        check(!nav.Active && nav.NoRoute && mesh.Moves==0,"Reject logged partial before movement");
        check(!float.IsFinite(ProbePlanner.Cost(request,start,hunt.Locator)) &&
               !float.IsFinite(ProbePlanner.Cost(actual,start,hunt.Locator)) &&
               float.IsFinite(ProbePlanner.Cost(actual+Vector3.UnitY*42,start,hunt.Locator)),
               "Exclude the low pocket only");

        foreach (var mode in new[]{"partial","height","late","timeout","takeover","normal"})
        {
            hunt=TwoLeft();
            mesh=new Sim {FirstOffset=mode switch {
                "partial"=>actual-request, "height"=>new(0,3.1f,0),
                "late" or "timeout" or "takeover"=>new(2,0,0), _=>default }};
            nav=new Navigation(hunt,mesh);
            var survey=new Survey(hunt,nav,mesh,mesh);
            void Tick(Vector3 pos,long t) { nav.Tick(pos,false,t); survey.Tick(pos,false,t); }
            survey.Begin(start,6000);
            Tick(start,6100);
            Tick(start,6200);
            check(nav.Target?.World==ProbePlanner.EastSlope,"Use ascent probe for #13 "+mode);
            Tick(start,6300);
            if (mode is "partial" or "height")
            {
                check(survey.Active && !nav.Active && mesh.Moves==0,"No motion on incomplete path "+mode);
                Tick(start,6400);
                Tick(start,6500);
                check(survey.Active && nav.Active && mesh.Plans==2 && mesh.Moves==1 &&
                    Vector3.Distance(mesh.Path[^1],ProbePlanner.EastSlope)>=10,"Change probe after rejection "+mode);
                continue;
            }
            // Simulate a delayed reply to a use just before movement finishes.
            var pos=ProbePlanner.EastSlope+new Vector3(mode=="normal"?0:3.3f,0,0);
            survey.Observe(new(start,new(Bearing.W,RangeBand.Far),6400));
            Tick(pos-Vector3.UnitZ*5,8500);
            check(mesh.Uses==2 && nav.Active,"Await in-motion reading "+mode);
            mesh.Path=mode=="takeover" ? [start] : [];
            Tick(pos,8600);
            if (mode=="takeover")
            {
                check(!survey.Active && mesh.Busy && mesh.Plans==1,"Leave foreign path alone");
                continue;
            }
            check(survey.Active && !nav.Active && mesh.Uses==2,"Wait for late hint "+mode);
            if (mode=="timeout")
            {
                Tick(pos,9900);
                check(mesh.Uses==2,"No duplicate before moving request expires");
                Tick(pos,10800);
                check(mesh.Uses==3,"Remeasure on actual ground when moving hint times out");
            }
            survey.Observe(new(pos,new(Bearing.NW,RangeBand.Far),mode=="timeout"?11000:8900));
            Tick(pos,11200);
            check(survey.Active && nav.Target==goal && mesh.Plans==2,"Continue to #13 "+mode);
        }
        Console.WriteLine("Ice pocket: partial paths, slope choice, delayed readings, timeout, takeover and #13 passed.");
    }
}
