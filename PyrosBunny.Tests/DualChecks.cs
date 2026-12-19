using System.Numerics;
using PyrosBunny.Core;

internal static class DualChecks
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

    public static void Run(Action<bool, string> check)
    {
        // 1. Scheduler priority rules (South priority).
        var dual = new DualScheduler();
        check(!dual.ChooseNext(10_000), "Both unknown -> South");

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
        dual.ObserveFate(false, true, 10_000, 2000, 1990, 900, 890); // South next ~ 10_000 + 590s
        dual.ObserveFate(true, true, 10_000, 2000, 1960, 900, 860);  // North next ~ 10_000 + 560s (only 30s earlier)
        dual.ObserveFate(false, false, 20_000, 2010, 0, 0, 0);
        dual.ObserveFate(true, false, 20_000, 2010, 0, 0, 0);
        check(!dual.ChooseNext(20_000), "North only 30s earlier -> South wins");

        dual.Reset();
        dual.ObserveFate(false, true, 10_000, 2000, 1990, 900, 890); // South next +590s
        dual.ObserveFate(true, true, 10_000, 2000, 1900, 900, 800);  // North next +500s (90s earlier)
        dual.ObserveFate(false, false, 20_000, 2010, 0, 0, 0);
        dual.ObserveFate(true, false, 20_000, 2010, 0, 0, 0);
        check(dual.ChooseNext(20_000), "North 90s earlier -> North wins");

        foreach (var seconds in new[] { 44, 45, 46 })
        {
            var boundary = new DualScheduler();
            boundary.ObserveFate(false, true, 10000, 2000, 1990, 900, 890);
            boundary.ObserveFate(true, true, 10000, 2000, 1990 - seconds, 900, 890 - seconds);
            boundary.ObserveFate(false, false, 20000, 2010, 0, 0, 0);
            boundary.ObserveFate(true, false, 20000, 2010, 0, 0, 0);
            check(boundary.ChooseNext(20000) == (seconds >= 45), $"North lead {seconds}s");
        }

        // Only South timer known: > 3 min away goes North, <= 3 min stays South.
        dual.Reset();
        dual.ObserveFate(false, true, 10_000, 3000, 2990, 900, 890); // South next at 10_000 + 590_000 = 600_000
        dual.ObserveFate(false, false, 20_000, 3010, 0, 0, 0);
        check(dual.ChooseNext(20_000), "South > 3 min away and North unknown -> North");
        check(!dual.ChooseNext(450_000), "South <= 3 min away -> stay South");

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
