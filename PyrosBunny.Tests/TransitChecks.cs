using System.Numerics;
using PyrosBunny.Core;

internal sealed class TransitChecks : IWestGate
{
    private int opens, selects, confirms, a10Opens;
    private bool unlocked = true;
    private PyrosShard? lastOpen, lastSelect, lastConfirm;
    public bool Open(PyrosShard shard) { opens++; if (shard == PyrosShard.Northwest) a10Opens++; lastOpen = shard; return true; }
    public string Issue => "no entry";
    public bool Select(PyrosShard destination) { if (!unlocked) return false; selects++; lastSelect = destination; return true; }
    public bool Confirm(PyrosShard destination) { confirms++; lastConfirm = destination; return true; }

    private static void ReplayNorthwest(Action<bool,string> check)
    {
        foreach (var scenario in new[]{"clear","slimes","reaggro","extend"})
        {
            var start=Location.Load(true)[8].World;
            var h=new Hunt();
            h.Select(false);
            h.Update(795,false,start);
            var g=new RoundChecks.Game();
            var nav=new Navigation(h,g);
            var gate=new TransitChecks();
            var warp=new ShardWarper();
            check(warp.Start(PyrosShard.Northwest,PyrosShard.Camp,start,nav,g,0,"南兔",true),"N09 return start");
            WarpResult Tick(Vector3 position,long time,bool combat)
            {
                nav.Tick(position,false,time,combat);
                return warp.Tick(position,nav,g,g,gate,true,time,combat);
            }
            Tick(start,100,false);
            Tick(new(-311.85f,658.21f,-677.6f),3500,true);
            check(nav.HeadingToShard && g.Route.Count>0 && Vector3.Distance(g.Route[^1],NorthRoutePlan.Northwest)<4,"Keep course far from A10");
            Vector3 shard=new(-440.97f,671,-625.11f);
            Tick(shard,23000,scenario!="clear");
            long t=23000;
            if (scenario!="clear")
            {
                Tick(shard,23100,true);
                check(g.Mounted && g.Route.LastOrDefault()==ShardWarper.NorthwestExit && gate.opens==0,"N09 go southwest mounted");
                Vector3 cleared=new(-458.43f,673,-590.38f);
                var end=ShardWarper.NorthwestExit;
                t=27000;
                if (scenario=="extend")
                {
                    Tick(end,t,true);
                    Tick(end,t+100,true);
                    check(g.Route.Count>0 && g.Route[^1].Z>end.Z,"Extend south while still in combat");
                    end=cleared=g.Route[^1];
                    t+=1500;
                }
                Tick(cleared,t,false);
                if (scenario=="reaggro")
                {
                    Tick(cleared,t+800,true);
                    t+=1000;
                    Tick(cleared,t,false);
                }
                Tick(end,t+1900,false);
                check(warp.Active && !nav.Active && g.Mounted && gate.opens==0,"Wait for continuous calm "+scenario);
                Tick(end,t+2000,false);
                Tick(end,t+2100,false);
                check(nav.HeadingToShard && g.Route.Count>0 && Vector3.Distance(g.Route[^1],NorthRoutePlan.Northwest)<4,"Return to A10 "+scenario);
                t+=6500;
                Tick(shard,t,false);
            }
            check(g.Dismounts==1 && !g.Mounted,"Dismount once at shard "+scenario);
            Tick(shard,t+1300,false);
            Tick(shard,t+1900,false);
            Tick(shard,t+2300,false);
            check(gate.lastOpen==PyrosShard.Northwest && gate.lastConfirm==PyrosShard.Camp &&
                Tick(NorthRoutePlan.Camp,t+4000,false)==WarpResult.Reached,"Warp to camp "+scenario);
        }
        Console.WriteLine("Northwest 13:35:04 N09: clear, southwest pull, renewed aggro and extension -> A10 -> Camp passed");
    }

    public static void Run(Action<bool, string> check, Func<Vector3, Hint> simulate)
    {
        ReplayNorthwest(check);
        var northPoints = Location.Load(true);
        foreach (var test in new[] { "west", "locked", "timeout", "cancel", "east", "disabled", "alreadyWest", "south", "multiple" })
        {
            var h = new Hunt();
            h.Select(test != "south");
            var p = test == "alreadyWest" ? Survey.Northwest : h.Center;
            var chest = Location.Load(h.North)[test == "east" ? 20 : 0].World;
            h.Update(795, true, p);
            long stamp = -10000;
            if (test == "multiple") h.Observe(new(p, simulate(chest - p), stamp));
            else foreach (var offset in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
                h.Observe(new(chest + offset * 12, simulate(-offset * 12), stamp += 2000));
            var count = h.Locator.Candidates.Count;
            check(test == "multiple" ? count > 1 && h.Locator.Candidates.All(c => c.Number is >= 1 and <= 11) : count == 1, "Transit setup " + test);
            var g = new RoundChecks.Game();
            var n = new Navigation(h, g);
            var gate = new TransitChecks { unlocked = test != "locked" };
            var s = new Survey(h, n, g, g, new LootRun(h, n, g, g), g) { Gate = gate, UseWest = () => test != "disabled" };
            s.Begin(p, 0);
            bool central = false, continued = false;
            for (long t = 100; t < 36000 && s.Active; t += 100)
            {
                g.Update(t);
                n.Tick(p, false, t);
                s.Tick(p, false, t);
                if (g.Busy)
                {
                    if (Vector3.Distance(g.Route[^1], Survey.Central) > 5)
                    { continued = Vector3.Distance(g.Route[^1], chest) < 5; break; }
                    check(!central, "Transit only once");
                    central = true;
                    p = g.Route[^1];
                    g.Stop();
                }
                if (s.Warping(t))
                {
                    if (test == "cancel") { s.End(); check(!s.Warping(t), "stop clears warp"); break; }
                    if (test != "timeout" && gate.confirms > 0) p = Survey.Northwest;
                }
                if (test == "multiple" && g.Uses > 0 && p == Survey.Northwest) { continued = true; break; }
            }
            var expected = test is "west" or "locked" or "timeout" or "cancel" or "multiple";
            check(central == expected && gate.opens == (expected ? 1 : 0) && g.Dismounts == gate.opens, "Transit approach " + test + " " + s.Status);
            check(!expected || gate.lastOpen == PyrosShard.Central, "Transit opens Central shard " + test);
            check(gate.selects == (expected && gate.unlocked ? 1 : 0) && gate.confirms == (test is "west" or "timeout" or "multiple" ? 1 : 0), "Transit menu " + test);
            check(gate.selects == 0 || gate.lastSelect == PyrosShard.Northwest && (gate.confirms == 0 || gate.lastConfirm == PyrosShard.Northwest), "Transit selects Northwest " + test);
            check((test == "cancel" ? !s.Active : continued) && count == h.Locator.Candidates.Count, "Transit resume " + test + " " + s.Status);
        }

        // Verify exact partition rules for all 30 North Bunny points.
        foreach (var loc in northPoints)
        {
            var expectA10 = loc.Number is (>= 1 and <= 9) or 11;
            check(NorthRoutePlan.WantsOutboundWest(Hunt.NorthSpawn, [loc]) == expectA10,
                $"Outbound partition #{loc.Number:00}");
            check(NorthRoutePlan.ShouldReturnViaA10(loc.World) == expectA10,
                $"Return partition #{loc.Number:00}");
            var retWarp = NorthRoutePlan.ReturnWarp(loc.World, false);
            check(expectA10 ? retWarp == (PyrosShard.Northwest, PyrosShard.Central) : retWarp == null,
                $"Return warp target #{loc.Number:00}");
        }

        // NW multi-candidate set containing N16 + N09 must NOT warp via A10 and must prioritize NorthSplitProbe.
        {
            var h = new Hunt();
            h.Select(true);
            h.Update(795, true, Hunt.NorthSpawn);
            h.Observe(new(Hunt.NorthSpawn, new(Bearing.NW, RangeBand.Far), 1000));
            check(h.Locator.Candidates.Any(c => c.Number == 16) && h.Locator.Candidates.Any(c => c.Number == 9),
                "NW setup contains N09 and N16");
            check(!NorthRoutePlan.WantsOutboundWest(Hunt.NorthSpawn, h.Locator.Candidates),
                "NW with N16 does not trigger A10 transit");
            var ranked = ProbePlanner.Rank(Hunt.NorthSpawn, h.Locator);
            check(ranked.Count > 0 && Vector3.Distance(ranked.Peek(), NorthRoutePlan.NorthSplitProbe) < 1f,
                "NW prioritizes safe north split probe");
        }

        // Verified waypoints: N14 outbound via SouthWestGate, N27 outbound/return via EastMidGate, N23 return via SouthEastReturn.
        {
            var h = new Hunt();
            h.Select(true);
            h.Update(795, true, Hunt.NorthSpawn);
            var n14 = northPoints[13];
            var n27 = northPoints[26];
            var n23 = northPoints[22];
            check(NorthRoutePlan.OutboundWaypoint(Hunt.NorthSpawn, n14) == NorthRoutePlan.SouthWestGate, "N14 outbound via W_SW");
            check(NorthRoutePlan.OutboundWaypoint(Hunt.NorthSpawn, n27) == NorthRoutePlan.EastMidGate, "N27 outbound via W_E27");
            check(NorthRoutePlan.ReturnWaypoint(n27.World) == NorthRoutePlan.EastMidGate, "N27 return via W_E27");
            check(NorthRoutePlan.ReturnWaypoint(n23.World) == NorthRoutePlan.SouthEastReturn, "N23 return via W_SE");
            check(NorthRoutePlan.ReturnWaypoint(n14.World) == NorthRoutePlan.SouthWestGate, "N14 return via W_SW");
            check(NorthRoutePlan.ReturnWaypoint(northPoints[0].World) == null, "N01 uses A10 warp, not W_SW");

            // Check Navigation actually routes via EastMidGate first then to N27.
            foreach (var offset in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
                h.Observe(new(n27.World + offset * 12, simulate(-offset * 12), 1000));
            var g = new RoundChecks.Game();
            var nav = new Navigation(h, g);
            nav.Start(n27, Hunt.NorthSpawn, 2000);
            nav.Tick(Hunt.NorthSpawn, false, 2100);
            check(nav.Active && g.Busy && Vector3.Distance(g.Route[^1], NorthRoutePlan.EastMidGate) < 1f,
                "Navigation routes N27 via EastMidGate first");
            var mid = g.Route[^1];
            g.Stop();
            nav.Tick(mid, false, 2200);
            nav.Tick(mid, false, 2300);
            check(nav.Active && g.Busy && Vector3.Distance(g.Route[^1], n27.World) < 1f,
                "Navigation continues from EastMidGate to N27");
            nav.Stop();
        }

        // Return crystal warp (N01 -> A10 => A9 -> FN) and SkipNorth crystal warp (N06 -> A10 => A9 -> FN).
        foreach (var isSkip in new[] { false, true })
        {
            var h = new Hunt();
            h.Select(true);
            var start = northPoints[isSkip ? 5 : 0].World; // N06 or N01
            h.Update(795, isSkip, start);
            var g = new RoundChecks.Game { Mounted = true };
            var nav = new Navigation(h, g);
            var gate = new TransitChecks();
            var loot = new LootRun(h, nav, g, g) { Gate = gate, UseWest = () => true };
            if (isSkip) loot.SkipNorth("测试放弃", 0);
            else loot.LostBunny(0);
            var p = start;
            bool hitA10 = false, warpedToA9 = false;
            for (long t = 100; t < 50000 && loot.Active; t += 100)
            {
                g.Update(t);
                nav.Tick(p, false, t);
                loot.Tick(p, loot.Warping(t), t);
                if (g.Busy)
                {
                    if (Vector3.Distance(g.Route[^1], NorthRoutePlan.Northwest) < 5f) hitA10 = true;
                    p = g.Route[^1];
                    g.Stop();
                }
                if (loot.Warping(t) && gate.confirms > 0 && !warpedToA9)
                {
                    warpedToA9 = true;
                    p = NorthRoutePlan.Central;
                }
                if (isSkip && warpedToA9 && Vector3.Distance(p, Hunt.NorthSpawn) < 6f)
                    h.Update(795, false, p);
            }
            check(hitA10 && warpedToA9 && gate.lastOpen == PyrosShard.Northwest &&
                gate.lastSelect == PyrosShard.Central && gate.lastConfirm == PyrosShard.Central &&
                loot.Returned && Vector3.Distance(p, Hunt.NorthSpawn) < 6f,
                $"Return warp A10=>A9=>FN (skip={isSkip}) status={loot.Status}");
        }

        // Return warp failure fallback (missing destination -> ground return still succeeds).
        {
            var h = new Hunt();
            h.Select(true);
            var start = northPoints[0].World;
            h.Update(795, false, start);
            var g = new RoundChecks.Game { Mounted = true };
            var nav = new Navigation(h, g);
            var gate = new TransitChecks { unlocked = false };
            var loot = new LootRun(h, nav, g, g) { Gate = gate, UseWest = () => true };
            loot.LostBunny(0);
            var p = start;
            for (long t = 100; t < 60000 && loot.Active; t += 100)
            {
                g.Update(t);
                nav.Tick(p, false, t);
                loot.Tick(p, false, t);
                if (g.Busy) { p = g.Route[^1]; g.Stop(); }
            }
            check(gate.opens == 1 && gate.selects == 0 && loot.Returned && Vector3.Distance(p, Hunt.NorthSpawn) < 6f,
                "Return warp fallback to ground works");
        }

        // Camp repair warp pair: N01 repair => A10->Camp, then Camp->Central after repair.
        check(NorthRoutePlan.ReturnWarp(northPoints[0].World, true) == (PyrosShard.Northwest, PyrosShard.Camp),
            "N01 repair warps A10=>Camp");
        check(NorthRoutePlan.ReturnWarp(northPoints[9].World, true) == (PyrosShard.Northwest, PyrosShard.Camp),
            "N10 repair warps A10=>Camp");
        check(NorthRoutePlan.ReturnWarp(northPoints[13].World, true) == (PyrosShard.Central, PyrosShard.Camp),
            "N14 repair warps A9=>Camp");
        check(NorthRoutePlan.ReturnWarp(RepairTrip.Shop, false) == (PyrosShard.Camp, PyrosShard.Central),
            "Post-repair at camp warps Camp=>A9");

        // Return warp failure after 23s travel to A10 must NOT timeout into SkipNorth, repeat A10, or skip repair.
        foreach (var needRepair in new[] { false, true })
        {
            var h = new Hunt();
            h.Select(true);
            var start = northPoints[0].World;
            h.Update(795, false, start);
            var g = new RoundChecks.Game { Mounted = true };
            var nav = new Navigation(h, g);
            var gate = new TransitChecks { unlocked = false };
            var fakeRepair = new FakeRepair { LowestPercent = needRepair ? 15 : 100 };
            var repairTrip = new RepairTrip(fakeRepair, g);
            var loot = new LootRun(h, nav, g, g, repairTrip, repairEnabled: () => needRepair) { Gate = gate, UseWest = () => true };
            var survey = new Survey(h, nav, g, g, loot, g) { Gate = gate, UseWest = () => true };
            if (needRepair)
            {
                // Open chest at N01 so LootRun sets shop = true after verification.
                h.Update(795, true, start);
                g.Mounted = false;
                loot.Snapshot(start);
                g.Chests.Add(new Coffer(7, 2009530, start, true));
                loot.Begin(true, 0);
                h.Update(795, false, start);
            }
            else loot.LostBunny(0);

            var p = start;
            bool repaired = false;
            for (long t = 100; t < 120000 && loot.Active; t += 100)
            {
                g.Update(t);
                nav.Tick(p, false, t);
                survey.Tick(p, false, t);
                if (g.Opens > 0 && g.Chests.Count > 0) { g.Chests.Clear(); g.Gil += 10000; }
                if (g.Busy)
                {
                    var dest = g.Route[^1];
                    if (Vector3.Distance(dest, NorthRoutePlan.Northwest) < 5f)
                    {
                        // Move steadily so travel to A10 takes ~23s without tripping the 10s stall detector.
                        var delta = dest - p;
                        var step = Vector3.Distance(start, dest) / 260f;
                        p = delta.Length() <= step ? dest : p + Vector3.Normalize(delta) * step;
                        if (p == dest) g.Stop();
                    }
                    else
                    {
                        p = dest;
                        g.Stop();
                    }
                }
                if (fakeRepair.Done && !repaired) repaired = true;
            }
            check(gate.a10Opens == 1 && !loot.Skipping,
                $"23s failed warp does not repeat A10 or skip (repair={needRepair}) a10Opens={gate.a10Opens} status={loot.Status}");
            check(!needRepair || repaired,
                $"23s failed repair warp still completes ground repair (repaired={repaired}) status={loot.Status}");
            check(loot.Returned && Vector3.Distance(p, Hunt.NorthSpawn) < 6f,
                $"23s failed warp still finishes ground return (repair={needRepair}) status={loot.Status}");
        }

        // Moving carrot timeout (2.2s) must reset while traveling toward A9 in Phase.Transit.
        {
            var h = new Hunt();
            h.Select(true);
            var p = Hunt.NorthSpawn;
            h.Update(795, true, p);
            h.Observe(new(p, simulate(northPoints[0].World - p), -10000)); // Multi-candidate west set
            var g = new RoundChecks.Game { Mounted = true };
            var nav = new Navigation(h, g);
            var gate = new TransitChecks();
            var s = new Survey(h, nav, g, g, new LootRun(h, nav, g, g), g) { Gate = gate, UseWest = () => true };
            s.Begin(p, 0);
            for (long t = 100; t <= 10500 && s.Active; t += 100)
            {
                g.Update(t);
                nav.Tick(p, false, t);
                s.Tick(p, false, t);
                // Keep moving slowly toward A9 without delivering any carrot toast (simulating dropped reply).
                if (g.Busy)
                {
                    var delta = g.Route[^1] - p;
                    if (delta.Length() > 10f) p += Vector3.Normalize(delta) * 1.0f;
                }
            }
            check(g.Uses >= 3, $"Transit moving carrot retries after 2.2s timeout (uses={g.Uses})");
        }

        // SouthTiming estimates faster return from N07 when crystal warp is enabled.
        {
            var tGround = new SouthTiming();
            var tWarp = new SouthTiming(useWestTransit: () => true);
            var n07 = northPoints[6].World;
            check(tWarp.EstimatedReturnSeconds(n07, true) < tGround.EstimatedReturnSeconds(n07, true),
                "EstimatedReturnSeconds accounts for A10=>A9 warp");
        }

        Console.WriteLine("Transit: west/return/skip/repair crystal warps, 23s fallback, transit carrot retry, N01-N30 partition, NW N16 split, and verified waypoints passed.");
    }

    private sealed class FakeRepair : IRepair
    {
        public int? LowestPercent { get; set; } = 100;
        public bool Done { get; private set; }
        public bool OpenShop() => true;
        public RepairState Repair() { LowestPercent = 100; Done = true; return RepairState.Done; }
        public void Reset() { }
    }
}
