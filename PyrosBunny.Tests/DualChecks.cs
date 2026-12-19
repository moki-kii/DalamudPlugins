using System.Numerics;
using PyrosBunny.Core;

internal static partial class DualChecks
{
    private sealed class MockGate : IWestGate
    {
        public readonly List<(string Action, PyrosShard Shard)> Log = [];
        public bool Unlocked { get; set; } = true;
        public string Issue => "locked";
        public bool Open(PyrosShard shard) { Log.Add(("open", shard)); return true; }
        public bool Select(PyrosShard dest) { if (!Unlocked) return false; Log.Add(("select", dest)); return true; }
        public bool Confirm(PyrosShard dest) { Log.Add(("confirm", dest)); return true; }
    }

    private static void CheckRedirection(Action<bool,string> check)
    {
        foreach (var lost in new[]{false,true})
        foreach (var scenario in new[]{"ground","shard","arrival","combat","transient","committed","pursuit","gateChase","respawn","pastHome"})
        {
            bool via=scenario is "shard" or "committed" or "gateChase";
            var h=new Hunt();h.Select(true);
            var p=Location.Load(true)[via ? 0 : 25].World;
            h.Update(795,true,p);
            var g=new RoundChecks.Game{Mounted=false};
            var nav=new Navigation(h,g);
            var gate=new MockGate();
            var d=new DualScheduler();
            d.ObserveFate(true,true,0,1000,723,900,623);
            d.ObserveFate(true,false,100,1000,0,0,0);
            d.ObserveFate(false,true,0,1000,941,900,841);
            var loot=new LootRun(h,nav,g,g,dismountAtHome:()=>true)
            {
                Scheduler=d,Gate=gate,UseWest=()=>via,
                PrepareNextRegion=now=>{
                    var next=d.ChooseNext(now);
                    if (next==h.North) return false;
                    h.Select(next);nav.ChooseHome(false);d.MarkSwitched(now);return true;
                }
            };
            loot.Snapshot(p);if(!lost) g.Chests.Add(new Coffer(7,2009530,p,true));
            if (lost)
            {
                h.Update(795,false,p);
                g.Mounted=true;
                loot.LostBunny(0);
                nav.Threats=()=>throw new Exception("Lost bunny southbound scan");
            }
            else { loot.Begin(true,0);h.Update(795,false,p); }
            long t=0;
            void Step(bool combat=false)
            {
                t+=100;g.Update(t);nav.Tick(p,false,t);loot.Tick(p,false,t,combat);
                if(g.Opens>0 && g.Chests.Count!=0){g.Chests.Clear();g.Gil+=10000;}
            }
            while(!g.Busy && t<20000) Step(lost && scenario is "pursuit" or "gateChase");
            nav.Threats=null;
            check(!h.North && g.Busy && g.Mounted && nav.HeadingToShard==via,"Southbound "+scenario);
            if (scenario=="committed")
            {
                p=NorthRoutePlan.Northwest;g.Stop();
                while(!loot.Warping(t) && t<30000) Step();
                check(loot.Warping(t),"Warp submitted");
            }
            if (lost) for(int i=0;i<21;i++) Step(scenario is "pursuit" or "gateChase");
            if (scenario=="arrival") {p=Hunt.ReturnCenter;g.Stop();}
            d.ObserveFate(false,false,t,1010,0,0,0);Step();
            check(!h.North && loot.Active,"One FATE miss does not redirect "+scenario);
            for(int i=0;i<9;i++) Step();
            var chase=scenario is "pursuit" or "gateChase" or "respawn" or "pastHome";
            var route=g.Route;
            d.ObserveFate(false,scenario=="transient",t,1011,941,900,830);Step(chase);
            if (chase)
            {
                check(!h.North && g.Busy && route==g.Route && g.Mounted,"Continue original route in combat "+scenario);
                if (scenario is "gateChase" or "pastHome")
                {
                    p=scenario=="gateChase" ? NorthRoutePlan.Northwest : Hunt.ReturnCenter;
                    var pursuer=p+Vector3.UnitZ*5;
                    nav.Threats=()=>[new NorthThreat(91,pursuer,1,true)];
                    g.Stop();Step(true);Step(true);
                    check(g.Busy && g.Route[^1].Z<p.Z,"Exit points away from pursuer "+scenario);
                    check(g.Busy && !nav.HeadingToShard && gate.Log.Count==0 && g.Mounted,"No waiting under attack "+scenario);
                }
                if (scenario=="respawn")
                {
                    d.ObserveFate(false,true,t,1013,1013,900,900);
                    for(int i=0;i<25;i++) Step();
                    check(!h.North && g.Busy && g.Route==route,"New South event cancels turn");
                    continue;
                }
                for(int i=0;i<18;i++) Step();
                Step(true);
                for(int i=0;i<20;i++) Step();
                check(!h.North && loot.Active && g.Mounted,"Require continuous two-second calm "+scenario);
                Step();
                check(h.North && !nav.Active && g.Mounted,"Reverse after stable calm "+scenario);
                continue;
            }
            if (scenario=="transient")
            {
                check(!h.North && nav.Active && g.Busy,"Transient miss stays south");continue;
            }
            if (scenario=="committed")
            {
                check(!h.North && loot.Warping(t),"Do not interrupt pending transfer");
                p=NorthRoutePlan.Camp;Step();Step();
            }
            check(h.North && loot.Active && !nav.Active && !g.Busy,"Redirect without completing old trip "+scenario);
            if (scenario!="committed") check(g.Dismounts==0 && g.Mounted,"Keep existing mount "+scenario);
            if (scenario=="combat")
            {
                g.Dismount();
                for(int i=0;i<9;i++) Step(true);
                check(g.Busy && !g.Mounted,"Move through combat");
                Step();
            }
            if (scenario=="committed")
            {
                var deadline=t+8000;
                while(!loot.Warping(t) && t<deadline) Step();
                check(loot.Warping(t) && gate.Log.Contains(("select",PyrosShard.Central)),
                    "Already at Camp, transfer to Central before riding");
                p=NorthRoutePlan.Central;Step();
            }
            var until=t+8000;
            while(!g.Busy && t<until) Step();
            check(g.Busy && g.Mounted && (scenario=="shard" ? nav.HeadingToShard : g.Route[^1]==Hunt.NorthSpawn),
                "Mounted new north leg "+scenario+" "+loot.Status);
            if (!via)
            {
                p=Hunt.NorthSpawn;g.Stop();Step();
                check(loot.Returned && !loot.Active,"Complete north trip "+scenario);
            }
        }

        foreach (var warp in new[]{false,true})
        {
            var h=new Hunt();h.Select(true);var p=Hunt.ReturnCenter;h.Update(795,false,p);
            var g=new RoundChecks.Game();
            var nav=new Navigation(h,g);
            var loop=new FateLoop(h,nav,g,new FateChecks.World()){Gate=new MockGate(),UseWarp=()=>warp,WarpMesh=g};
            loop.Start(p);
            for(long t=100;t<=4000;t+=100)
            {
                if(t==300) g.Dismount(); // asynchronous flag after the first route started
                g.Update(t);nav.Tick(p,false,t);loop.Tick(p,false,false,false,t);
            }
            check(g.MountCalls==1 && g.Mounted && g.Busy && nav.HeadingToShard==warp,
                "Recheck stale mounted flag on north approach "+warp);
        }
        Console.WriteLine("North redirect: opened and lost, pursuit through shard/home, stable calm, combat reset, respawn, ground, shard, arrival, combat, transient miss, pending warp and delayed dismount (warp/ground) passed.");
    }

    public static void Run(Action<bool, string> check)
    {
        CheckPlateau(check);
        CheckRedirection(check);
        CheckSouthTurns(check);
        // 1. Scheduler priority rules (South priority).
        var dual = new DualScheduler();
        check(!dual.ChooseNext(10_000), "Both unknown -> South");

        foreach (var north in new[]{false,true})
        {
            long period=north ? 636 : 638;
            var timer=dual.Clock(north);
            timer.Observe(120000,2120,2000,900,780);
            timer.GotBunny(150000);
            check(timer.Due==period*1000,"Regional period even on late entry");
            timer.Reset();
            timer.Observe(610000,2610,0,900,290);
            check(timer.PredictedNext==period*1000,"Countdown survives 600s using remaining time");
            timer.Observe(period*1000,2000+period,2000,900,900-period);
            check(timer.PredictedNext==null,"Expired regional prediction");
        }
        dual.Reset();
        Console.WriteLine("Spawn predictions: south 638s, north 636s, late entry, duration fallback, expiry passed.");
        // Live FATE priority: South beats North on ties; North wins when alone.
        dual.ObserveFate(true, true, 10_000, 1000, 990, 900, 890);
        check(dual.ChooseNext(10_000), "Only North running -> North");
        dual.ObserveFate(false, true, 10_000, 1000, 995, 900, 895);
        check(!dual.ChooseNext(10_000), "Both running -> South wins");
        dual.ObserveFate(false, false, 11_000, 1001, 0, 0, 0);
        check(dual.ChooseNext(11_000), "South ended, North still running -> North");
        dual.ObserveFate(true, false, 12_000, 1002, 0, 0, 0);

        // Both timers known: North must lead South by >= 45s.
        dual.Reset();
        dual.ObserveFate(false, true, 10_000, 2000, 1990, 900, 890); // South next ~ 10_000 + 628s
        dual.ObserveFate(true, true, 10_000, 2000, 1960, 900, 860);  // North next ~ 10_000 + 596s (only 32s earlier)
        dual.ObserveFate(false, false, 20_000, 2010, 0, 0, 0);
        dual.ObserveFate(true, false, 20_000, 2010, 0, 0, 0);
        check(!dual.ChooseNext(20_000), "North only 32s earlier -> South wins");

        dual.Reset();
        dual.ObserveFate(false, true, 10_000, 2000, 1990, 900, 890); // South next +628s
        dual.ObserveFate(true, true, 10_000, 2000, 1900, 900, 800);  // North next +536s (92s earlier)
        dual.ObserveFate(false, false, 20_000, 2010, 0, 0, 0);
        dual.ObserveFate(true, false, 20_000, 2010, 0, 0, 0);
        check(dual.ChooseNext(20_000), "North 92s earlier -> North wins");

        foreach (var seconds in new[] { 44, 45, 46 })
        {
            var boundary = new DualScheduler();
            boundary.ObserveFate(false, true, 10000, 2000, 1990, 900, 890);
            boundary.ObserveFate(true, true, 10000, 2000, 1992 - seconds, 900, 892 - seconds);
            boundary.ObserveFate(false, false, 20000, 2010, 0, 0, 0);
            boundary.ObserveFate(true, false, 20000, 2010, 0, 0, 0);
            check(boundary.ChooseNext(20000) == (seconds >= 45), $"North lead {seconds}s");
        }

        // Only South timer known: > 3 min away goes North, <= 3 min stays South.
        dual.Reset();
        dual.ObserveFate(false, true, 10_000, 3000, 2990, 900, 890); // South next at 638_000
        dual.ObserveFate(false, false, 20_000, 3010, 0, 0, 0);
        check(dual.ChooseNext(20_000), "South > 3 min away and North unknown -> North");
        check(!dual.ChooseNext(458_000), "South <= 3 min away -> stay South");

        // Switch cooldown prevents thrashing.
        dual.MarkSwitched(20_000);
        check(!dual.ShouldSwitchIdle(false, 22_000), "Switch cooldown holds for 5s");
        check(dual.ShouldSwitchIdle(false, 26_000), "Switch allowed after 5s cooldown");

        // 2. Cross-region crystal warp routing with all 4 shards.
        var southPts = Location.Load(false);
        var northPts = Location.Load(true);
        check(NorthRoutePlan.ReturnWarp(southPts[15].World, false, true) == (PyrosShard.Observatory, PyrosShard.Central),
            "S16 -> North warps Observatory=>Central");
        check(NorthRoutePlan.ReturnWarp(Hunt.ReturnCenter, false, true) == (PyrosShard.Camp, PyrosShard.Central),
            "HS -> North warps Camp=>Central");
        check(NorthRoutePlan.ReturnWarp(northPts[0].World, false, false) == (PyrosShard.Northwest, PyrosShard.Camp),
            "N01 -> South warps Northwest=>Camp");
        check(NorthRoutePlan.ReturnWarp(northPts[9].World, false, false) == (PyrosShard.Northwest, PyrosShard.Camp),
            "N10 -> South warps Northwest=>Camp");
        check(NorthRoutePlan.ReturnWarp(Hunt.NorthSpawn, false, false) == null,
            "FN -> South uses ground (A9->HS)");
        check(NorthRoutePlan.ReturnWarp(southPts[15].World, true, false) == (PyrosShard.Observatory, PyrosShard.Camp),
            "S16 repair warps Observatory=>Camp");

        // 3. End-to-end LootRun switch: open South S16 with PauseAtChest ON -> North live -> skip wait -> warp A11=>A9 -> FN.
        {
            var h = new Hunt();
            h.Select(false);
            var s16 = southPts[15].World;
            h.Update(795, true, s16);
            var g = new RoundChecks.Game { Mounted = false };
            var nav = new Navigation(h, g);
            var gate = new MockGate();
            var sched = new DualScheduler();
            sched.ObserveFate(false, true, 0, 5000, 4990, 900, 890);
            sched.GotBunny(false, 0);
            sched.ObserveFate(false, false, 100, 5000, 0, 0, 0);
            sched.ObserveFate(true, true, 100, 5000, 4995, 900, 895); // North is live!

            bool switched = false;
            var loot = new LootRun(h, nav, g, g, pause: () => true, timing: sched.South)
            {
                Gate = gate,
                UseWest = () => true,
                PrepareNextRegion = now =>
                {
                    var next = sched.ChooseNext(now);
                    if (next == h.North) return false;
                    h.Select(next);
                    switched = true;
                    return true;
                }
            };
            loot.Snapshot(s16);
            g.Chests.Add(new Coffer(7, 2009530, s16, true));
            loot.Begin(true, 0);
            h.Update(795, false, s16);

            var p = s16;
            bool warped = false;
            for (long t = 100; t < 45000 && loot.Active; t += 100)
            {
                g.Update(t);
                nav.Tick(p, false, t);
                loot.Tick(p, loot.Warping(t), t);
                if (g.Opens > 0 && g.Chests.Count > 0) { g.Chests.Clear(); g.Gil += 10000; }
                if (g.Busy) { p = g.Route[^1]; g.Stop(); }
                if (loot.Warping(t) && !warped && gate.Log.Any(x => x == ("confirm", PyrosShard.Central)))
                {
                    warped = true;
                    p = NorthRoutePlan.Central;
                }
            }
            check(switched && h.North && loot.Plan == null, "S16 open switched to North and skipped PauseAtChest");
            check(gate.Log.Contains(("open", PyrosShard.Observatory)) && gate.Log.Contains(("select", PyrosShard.Central)),
                "S16 cross-region warp used Observatory=>Central");
            check(loot.Returned && Vector3.Distance(p, Hunt.NorthSpawn) < 6f,
                $"S16 arrived at NorthSpawn after cross-region warp, status={loot.Status}");
        }

        // 4. End-to-end LootRun switch: open North N01 -> South live -> warp A10=>A8 -> HS.
        foreach (var cancelTransfer in new[] { false, true })
        {
            var h = new Hunt();
            h.Select(true);
            var n01 = northPts[0].World;
            h.Update(795, true, n01);
            var g = new RoundChecks.Game { Mounted = false };
            var nav = new Navigation(h, g);
            var gate = new MockGate();
            var loot = new LootRun(h, nav, g, g, pause: () => true)
            {
                Gate = gate,
                UseWest = () => true,
                PrepareNextRegion = _ => { h.Select(false); return true; }
            };
            nav.Threats=()=>throw new Exception("Post-chest rush must not scan threats on the shard leg");
            loot.Snapshot(n01);
            g.Chests.Add(new Coffer(7, 2009530, n01, true));
            loot.Begin(true, 0);
            loot.CancelRegionTransfer();
            check(loot.Active, "Cancelling the loop preserves the current dig");
            h.Update(795, false, n01);

            var p = n01;
            bool warped = false;
            for (long t = 100; t < 45000 && loot.Active; t += 100)
            {
                g.Update(t);
                nav.Tick(p, false, t);
                loot.Tick(p, loot.Warping(t), t);
                if (g.Opens > 0 && g.Chests.Count > 0) { g.Chests.Clear(); g.Gil += 10000; }
                if (cancelTransfer && g.Busy && nav.HeadingToShard)
                {
                    loot.CancelRegionTransfer();
                    nav.Tick(p, false, t + 100);
                    loot.Tick(p, false, t + 100);
                    break;
                }
                if (g.Busy) { p = g.Route[^1]; g.Stop(); }
                if (loot.Warping(t) && !warped && gate.Log.Any(x => x == ("confirm", PyrosShard.Camp)))
                {
                    warped = true;
                    p = NorthRoutePlan.Camp;
                }
            }
            if (cancelTransfer)
            {
                check(!h.North && !loot.Active && !nav.Active && !g.Busy && gate.Log.Count == 0,
                    "Stopping after the coffer cancels cross-region travel");
                continue;
            }
            check(!h.North && gate.Log.Contains(("open", PyrosShard.Northwest)) && gate.Log.Contains(("select", PyrosShard.Camp)),
                "N01->South warp used Northwest=>Camp");
            check(loot.Returned && Vector3.Distance(p, Hunt.ReturnCenter) < 6f,
                $"N01 arrived at ReturnCenter after cross-region warp, status={loot.Status}");
        }

        // Switching hunt region must not remove the exit leg at a southern chest.
        foreach (var number in new[] { 9, 18 })
        foreach (var warp in new[] { false, true })
        {
            var h = new Hunt();
            var p = southPts[number - 1].World;
            h.Update(795, false, p);
            var w = new FateChecks.World { Mounted = true };
            var nav = new Navigation(h, w);
            h.Select(true);
            nav.ChooseHome(false);
            var loop = new FateLoop(h, nav, w, w) { Gate = new MockGate(), UseWarp = () => warp, WarpMesh = w };
            loop.Start(p);
            loop.Tick(p, false, false, false, 100);
            var exit = number == 9 ? Navigation.Exit9 : Navigation.Step18;
            check(w.Busy && w.Path[^1] == exit && (number == 9 || w.Path[0] == Navigation.Top18),
                $"S{number} descends before north travel, warp={warp}");
            w.Stop();
            nav.Tick(exit, false, 200);
            nav.Tick(exit, false, 300);
            var destination = warp ? NorthRoutePlan.Observatory : Hunt.NorthSpawn;
            check(w.Busy && Vector3.Distance(w.Path[^1], destination) < 4,
                $"S{number} continues after descent, warp={warp}");
            loop.Stop();
            nav.Tick(exit, false, 400);
            check(!loop.Enabled && !nav.Active && !w.Busy, $"S{number} stops during approach, warp={warp}");
        }

        // Stop both a pending path request and an active one without stopping another user's path.
        foreach (var state in new[] { "pending", "moving", "replaced" })
        {
            var h = new Hunt();
            h.Select(true);
            var p = Hunt.ReturnCenter;
            h.Update(795, false, p);
            var w = new FateChecks.World { Mounted = true };
            var nav = new Navigation(h, w);
            var gate = new MockGate();
            var loop = new FateLoop(h, nav, w, w) { Gate = gate, UseWarp = () => true, WarpMesh = w };
            loop.Start(p);
            loop.Tick(p, false, false, false, 100);
            if (state != "pending") nav.Tick(p, false, 200);
            check(nav.HeadingToShard && w.Busy == (state != "pending"), $"Shard approach setup {state}");
            if (state == "replaced") w.Move([Hunt.SouthSpawn]);
            loop.Stop();
            nav.Tick(p, false, 300);
            loop.Tick(p, false, false, false, 300);
            check(!nav.Active && !loop.Enabled && gate.Log.Count == 0 &&
                (state == "replaced" ? w.Path.SequenceEqual(new[] { Hunt.SouthSpawn }) : !w.Busy),
                $"Cancel shard approach {state}");
        }

        // 5. FateLoop approaching across regions uses Camp=>Central warp from HS to FN, and respects post-FATE Idle window.
        {
            var h = new Hunt();
            h.Select(true);
            var p = Hunt.ReturnCenter;
            h.Update(795, false, p);
            var w = new FateChecks.World { Mounted = true };
            var nav = new Navigation(h, w);
            var gate = new MockGate();
            var loop = new FateLoop(h, nav, w, w) { Gate = gate, UseWarp = () => true, WarpMesh = w };
            loop.Start(p);
            bool warped = false;
            for (long t = 100; t < 30000 && loop.Enabled; t += 100)
            {
                nav.Tick(p, false, t);
                loop.Tick(p, loop.Warping(t), false, false, t);
                if (w.Busy) { p = w.Path[^1]; w.Stop(); }
                if (loop.Warping(t) && !warped && gate.Log.Any(x => x == ("confirm", PyrosShard.Central)))
                {
                    warped = true;
                    p = NorthRoutePlan.Central;
                }
                if (loop.Idle(t) && Vector3.Distance(p, Hunt.NorthSpawn) < 10f) break;
            }
            check(warped && gate.Log.Contains(("open", PyrosShard.Camp)) && gate.Log.Contains(("select", PyrosShard.Central)),
                "FateLoop cross-region approach used Camp=>Central");
            check(Vector3.Distance(p, Hunt.NorthSpawn) < 10f && loop.Idle(40000),
                $"FateLoop reached FN and became idle, status={loop.Status}");
        }

        Console.WriteLine("Dual bunny: 44/45/46s priority, S09/S18 descent, cancellation, 4-shard cross-region warps, post-chest switch and FateLoop approach passed.");
    }
}
