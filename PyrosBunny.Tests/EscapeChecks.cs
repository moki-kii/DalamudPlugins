using System.Numerics;
using PyrosBunny.Core;

internal static class EscapeChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var p=Hunt.NorthSpawn;
        var hunt=new Hunt();
        hunt.Select(true);
        hunt.Update(795,true,p);
        var game=new RoundChecks.Game();
        var nav=new Navigation(hunt,game);
        var loot=new LootRun(hunt,nav,game,game);
        var s=new Survey(hunt,nav,game,game,loot,game);
        List<NorthThreat> mobs=[];
        nav.Threats=()=>mobs;
        s.Begin(p,0);
        mobs.Add(new(5,p-Vector3.UnitZ*5,2,true, Sense.Sight,0,13921,12,15,6));
        nav.Bunny=()=>p-Vector3.UnitZ*2;
        s.Tick(p,false,100,true);
        check(nav.Escaping && nav.Active,"Escapes before first hint");
        nav.Tick(p,false,200);
        check(game.Busy && Math.Abs(game.Route[^1].X-p.X)>18,"Dodge salt swallow line");
        var dir=Vector3.Normalize(game.Route[^1]-p);
        nav.Zones=()=>[new NorthZone(p+dir*10,2,3,0,0)];
        nav.Tick(p,false,300);
        s.Tick(p,false,300,true);
        check(nav.ExitingZone && nav.Target is { } exit && Vector3.Dot(exit.World-p,dir)>0 &&
            !NorthZone.Blocked(p,[exit.World],nav.Zones()),"Forward sidestep for blocked escape");
        nav.Zones=null;
        s.End();
        check(!game.Busy && !s.Active,"Stop cancels escape");
        nav.Bunny=null;
        mobs.Clear();
        hunt.Observe(new(p,new(Bearing.W,RangeBand.Far),1000));
        var samples=hunt.Locator.Samples.Count;
        check(samples==1,"North sample");
        s.Begin(p,1100);
        s.Tick(p,false,1250);
        nav.StartProbe(p+Vector3.UnitX*36,p,1300);
        nav.Tick(p,false,1400);
        var route=game.Route;
        mobs.Add(new(6,p-Vector3.UnitX*6,1,true));
        s.Tick(p,false,1600,true);
        check(nav.Escaping && game.Busy && game.Route==route,"Keep outbound path");
        nav.Zones=()=>[new NorthZone(p,2,4,0,0)];
        nav.Bunny=()=>p-Vector3.UnitX;
        nav.Tick(p,false,1700);
        s.Tick(p,false,1700,true);
        check(nav.Escaping && game.Busy && game.Route==route,"Do not interrupt safe forward escape through telegraph");
        nav.Zones=null;
        nav.Bunny=null;
        for (int i=1;i<=6;i++)
        {
            p=game.Route[^1];
            game.Stop();
            mobs[0]=mobs[0] with {Position=p-Vector3.UnitX*6};
            long t=1600+i*4000;
            nav.Tick(p,false,t);
            s.Tick(p,false,t,true);
            nav.Tick(p,false,t+100);
            check(game.Busy && nav.Escaping && game.Uses==0,"Continuous pursuit "+i);
        }
        mobs.Clear();
        s.Tick(p,false,27000,false);
        check(nav.Active && game.Busy && s.Status.Contains("连续脱战"),"Keeps moving during 2s calm debounce");
        s.Tick(p,false,28700,true);
        s.Tick(p,false,29000,false);
        s.Tick(p,false,30999,false);
        check(nav.Active && s.Status.Contains("连续脱战"),"Debounce reset without premature brake");
        s.Tick(p,false,31000,false);
        check(!nav.Active && s.Status.Contains("重新规划") && hunt.Locator.Samples.Count==samples,"Stops and resumes after 2s calm");
        s.End();
        mobs.Add(new(7,p+Vector3.UnitX*6,1,true));
        s.Begin(p,33000);
        s.Tick(p,false,33100,true);
        s.Tick(p,false,154000,true);
        check(loot.Skipping && s.Active,"Pursuit timeout returns");
        s.End();
        // Partial retreat that safely moves >=4m away from pursuer is accepted instead of stalling.
        var pm=new NavigationChecks.Mesh();
        var pn=new Navigation(hunt,pm);
        List<NorthThreat> pmobs=[new(8,p-Vector3.UnitX*6,1,true)];
        pn.Threats=()=>pmobs;
        check(pn.TryRetreat(p,160000),"Start partial retreat");
        var goal=pm.Destination;
        var partialEnd=Vector3.Lerp(p,goal,0.85f); // ~30.6m away, >5m short of 36m goal
        pm.Request.SetResult([partialEnd]);
        pn.Tick(p,false,160100);
        check(pn.Active && pn.Escaping && pm.Moves==1 && pm.Waypoints().LastOrDefault()==partialEnd,
            "Accepts safe partial retreat");
        pn.Stop();
        // When all long-radius goals fail completely, TryRetreat advances down to <30m radius instead of looping forever.
        var tried=new HashSet<Vector3>();
        var sawShorter=false;
        for (int i=0;i<12;i++)
        {
            pm.Request=new();
            check(pn.TryRetreat(p,161000+i*400),"Retreat attempt "+i);
            var g=pm.Destination;
            check(tried.Add(g),"Never repeats failed retreat goal "+i);
            if (Locator.Horizontal(g-p)<30f) { sawShorter=true; break; }
            pm.Request.SetResult([]);
            pn.Tick(p,false,161100+i*400);
            check(!pn.Active,"Failed empty retreat clears active");
        }
        check(sawShorter,"Falls back from 72m/48m to shorter retreat radius");
        pn.Stop();

        // Sight bystander facing away does not block long-distance retreat, and running along slight curve does not brake.
        {
            var rm=new NavigationChecks.Mesh();
            var rn=new Navigation(hunt,rm);
            var startPos=Hunt.NorthSpawn;
            // Pursuer west of player; sight bystander 7m east & 4m south facing south (+Z, Yaw=0, back toward eastbound road).
            List<NorthThreat> rmobs=[
                new(20, startPos - Vector3.UnitX * 6, 1, true),
                new(21, startPos + Vector3.UnitX * 7 + Vector3.UnitZ * 5, 1.5f, false, Sense.Sight, 0f)
            ];
            rn.Threats=()=>rmobs;
            check(rn.TryRetreat(startPos, 170000), "Long retreat clears sight bystander back");
            var longGoal=rm.Destination;
            check(Locator.Horizontal(longGoal - startPos) >= 45f, $"Uses long retreat leg ({Locator.Horizontal(longGoal - startPos):F1}m)");
            var curvedMid=Vector3.Lerp(startPos, longGoal, 0.5f) - Vector3.UnitZ * 2f;
            rm.Request.SetResult([curvedMid, longGoal]);
            rn.Tick(startPos, false, 170100);
            check(rn.Active && rn.Escaping && rm.Moves==1, "Starts long retreat leg");
            // While running with pursuer closing slightly behind, slight curve must NOT brake/stop retreat.
            var midPos=startPos + Vector3.Normalize(longGoal - startPos) * 15f;
            rmobs[0]=rmobs[0] with { Position = midPos - Vector3.UnitX * 5f };
            rn.Tick(midPos, false, 170300);
            check(rn.Active && rn.Escaping && rm.Stops==0 && rm.Path.Count>0, "Does not brake mid-retreat on small curve");
            rn.Stop();
        }

        // Boxed in by nearby unknown bystanders: emergency breakout must actually execute Move() and keep moving (not 0 moves).
        {
            var em=new NavigationChecks.Mesh();
            var en=new Navigation(hunt,em);
            var startPos=Hunt.NorthSpawn;
            List<NorthThreat> boxed=[
                new(30, startPos - Vector3.UnitX * 5, 1, true),
                new(31, startPos + Vector3.UnitZ * 8, 1, false),
                new(32, startPos - Vector3.UnitZ * 8, 1, false),
                new(33, startPos + Vector3.UnitX * 8 + Vector3.UnitZ * 6, 1, false),
                new(34, startPos + Vector3.UnitX * 8 - Vector3.UnitZ * 6, 1, false)
            ];
            en.Threats=()=>boxed;
            check(en.TryRetreat(startPos, 180000), "Emergency breakout starts when boxed in by bystander rings");
            var emGoal=em.Destination;
            check(emGoal.X > startPos.X, "Emergency breakout moves away from pursuer");
            em.Request.SetResult([emGoal]);
            en.Tick(startPos, false, 180100);
            check(en.Active && en.Escaping && em.Moves==1 && em.Stops==0,
                "Emergency breakout executes Move() instead of self-rejecting");
            var midOut=Vector3.Lerp(startPos, emGoal, 0.25f);
            en.Tick(midOut, false, 180300);
            check(en.Active && en.Escaping && em.Stops==0,
                "Emergency breakout keeps moving on 150ms safety recheck");
            en.Stop();
        }

        // Held bunny does NOT abandon survey just because predicted next North FATE spawn has passed.
        {
            var h2=new Hunt();
            h2.Select(true);
            var startPos=Hunt.NorthSpawn;
            h2.Update(795, true, startPos);
            var g2=new RoundChecks.Game();
            var clock2=new SouthTiming(north:true);
            clock2.Observe(0, 1000, 1000, 900, 900); // next spawn at 636_000
            clock2.GotBunny(626_000);
            var n2=new Navigation(h2, g2) { Timing = clock2 };
            var l2=new LootRun(h2, n2, g2, g2, timing: clock2);
            var s2=new Survey(h2, n2, g2, g2, l2, g2);
            s2.Begin(startPos, 631_000);
            s2.Tick(startPos, false, 631_200);
            s2.Tick(startPos, false, 646_000); // Past predicted respawn!
            check(s2.Active && !l2.Skipping, "Survey keeps digging held bunny past predicted respawn");
            s2.End();
        }

        Console.WriteLine("North escape: immediate, line dodge, keep route, 6 legs, stable disengage, restore, partial, radius fallback, continuous long leg, emergency breakout and timeout passed.");
    }
}