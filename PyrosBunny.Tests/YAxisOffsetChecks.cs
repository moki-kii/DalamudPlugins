using System.Numerics;
using System.Runtime.InteropServices;
using PyrosBunny.Core;

internal static class YAxisOffsetChecks
{
    private static Vector3 Read(nint packet, int offset) =>
        Marshal.PtrToStructure<Vector3>(packet + offset);

    private static void Write(nint packet, int offset, Vector3 value) =>
        Marshal.StructureToPtr(value, packet + offset, false);

    private static void Clear(nint packet, int size) =>
        Marshal.Copy(new byte[size], 0, packet, size);

    public static void Run(Action<bool, string> check, Func<Vector3, Hint> simulate)
    {
        check(YAxisOffset.DefaultMeters == -7f && YAxisOffset.MinMeters == -15f &&
              YAxisOffset.MaxMeters == 15f && YAxisOffset.Epsilon == 0.0001f, "Y axis defaults");
        check(YAxisOffset.Normalize(-7f) == -7f && YAxisOffset.Normalize(-20f) == -15f &&
              YAxisOffset.Normalize(20f) == 15f && YAxisOffset.Normalize(-15f) == -15f &&
              YAxisOffset.Normalize(15f) == 15f && YAxisOffset.Normalize(0f) == 0f,
              "Y axis limit clamp");
        check(YAxisOffset.Normalize(float.NaN) == -7f && YAxisOffset.Normalize(float.PositiveInfinity) == -7f &&
              YAxisOffset.Normalize(float.NegativeInfinity) == -7f, "Y axis invalid configuration falls back to -7");

        // Travel covers the whole north survey and loot approach. A non-whitelisted
        // player nearby always means the real surface (0 m). Approaching/opening the
        // chest uses -2 m, and a confirmed reward immediately disables the offset.
        var travel = YAxisOffset.Decide(true, true, true, false, false, false, false, false, -7f);
        check(travel.Reason == YAxisOffsetReason.Travel && travel.Active && travel.Meters == -7f,
              "Configured -7m travel during north survey probes");
        var tuned = YAxisOffset.Decide(true, true, true, false, false, false, false, false, -99f);
        check(tuned.Active && tuned.Meters == -15f, "Travel offset uses configured meters and clamp");
        check(YAxisOffset.Decide(true, true, true, false, false, false, false, false, -2f).Meters == -2f &&
              YAxisOffset.Decide(true, true, true, true, false, true, false, false, -7f).Reason == YAxisOffsetReason.Travel &&
              YAxisOffset.Decide(true, true, true, true, false, true, false, false, -7f).Meters == -7f,
              "Configured travel offset persists while the chest is pending or spawning");
        var chest = YAxisOffset.Decide(true, true, true, true, false, true, true, false, -7f);
        check(chest.Reason == YAxisOffsetReason.AtChest && chest.Active && chest.Meters == -2f &&
              YAxisOffset.ChestMeters == -2f,
              "Chest approach, opening and verification use -2m regardless of travel setting");
        var nearbyTravel = YAxisOffset.Decide(true, true, true, false, false, false, false, true, -7f);
        var nearbyChest = YAxisOffset.Decide(true, true, true, true, false, true, true, true, -7f);
        check(nearbyTravel.Reason == YAxisOffsetReason.NearbyPlayer && !nearbyTravel.Active && nearbyTravel.Meters == 0f &&
              nearbyChest.Reason == YAxisOffsetReason.NearbyPlayer && !nearbyChest.Active && nearbyChest.Meters == 0f,
              "Any non-whitelisted nearby player restores real surface 0m during travel and at the chest");
        var afterReward = YAxisOffset.Decide(true, true, true, true, false, false, false, false, -7f);
        check(afterReward.Reason == YAxisOffsetReason.Inactive && !afterReward.Active && afterReward.Meters == 0f,
              "Offset returns to 0m after the reward is confirmed even when nobody is nearby");
        check(YAxisOffset.Decide(false, true, true, false, false, false, false, false, -7f) is
              { Reason: YAxisOffsetReason.Disabled, Active: false, Meters: 0f }, "Disabled by default choice");
        check(YAxisOffset.Decide(true, false, true, false, false, false, false, false, -7f) is
              { Reason: YAxisOffsetReason.Inactive, Active: false, Meters: 0f }, "Not used by south bunny");
        check(YAxisOffset.Decide(true, true, false, false, false, false, false, false, -7f) is
              { Reason: YAxisOffsetReason.Inactive, Active: false, Meters: 0f }, "Not used while idle or in FATE travel");
        check(YAxisOffset.Decide(true, true, true, false, true, false, false, false, -7f) is
              { Reason: YAxisOffsetReason.Inactive, Active: false, Meters: 0f }, "Stopped during island cycle");
        check(YAxisOffset.Decide(true, true, true, true, false, false, false, false, -7f) is
              { Reason: YAxisOffsetReason.Inactive, Active: false, Meters: 0f }, "Stopped after loot leaves the chest phases");

        check(YAxisNearbyRules.DefaultRadiusMeters == 100f && YAxisNearbyRules.NormalizeRadius(0f) == 1f &&
              YAxisNearbyRules.NormalizeRadius(-5f) == 1f && YAxisNearbyRules.NormalizeRadius(50f) == 50f &&
              YAxisNearbyRules.NormalizeRadius(500f) == 200f && YAxisNearbyRules.NormalizeRadius(float.NaN) == 100f &&
              YAxisNearbyRules.NormalizeRadius(float.PositiveInfinity) == 100f,
              "Nearby player scan radius defaults, clamps and rejects invalid values");
        var saved = new NearbyWhitelistEntry { ContentId = 1234, Name = "Old Name", HomeWorldId = 10, HomeWorldName = "World" };
        check(saved.DisplayName == "Old Name @ World" && saved.Matches(1234, "New Name", 99) &&
              !saved.Matches(4321, "Old Name", 10) && YAxisNearbyRules.IsWhitelisted([saved], 1234, "New Name", 99),
              "Whitelist content id wins across name and world changes");
        var fallback = new NearbyWhitelistEntry { Name = "Friend", HomeWorldId = 10, HomeWorldName = "World" };
        check(fallback.Matches(0, "Friend", 10) && !fallback.Matches(0, "Friend", 11) &&
              !fallback.Matches(0, "friend", 10) && !fallback.Matches(0, "Other", 10) &&
              new NearbyWhitelistEntry().Matches(0, "", 0) == false,
              "Whitelist without content id falls back to exact name and home world");
        check(YAxisNearbyRules.IsWhitelisted(null, 1234, "Old Name", 10) == false &&
              YAxisNearbyRules.IsWhitelisted([null!, saved, fallback], 1234, "Old Name", 10) &&
              !YAxisNearbyRules.IsWhitelisted([null!, saved], 4321, "Old Name", 10),
              "Whitelist lookup skips null entries and rejects non-members");

        var player = new Vector3(100f, 700f, 200f);
        check(YAxisOffset.IsPlausible(player, player) && YAxisOffset.IsPlausible(player + new Vector3(49f, 0, 0), player),
              "Plausible nearby position");
        check(!YAxisOffset.IsPlausible(player + new Vector3(50f, 0, 0), player) &&
              !YAxisOffset.IsPlausible(new Vector3(float.NaN, player.Y, player.Z), player) &&
              !YAxisOffset.IsPlausible(new Vector3(player.X, float.PositiveInfinity, player.Z), player) &&
              !YAxisOffset.IsPlausible(new Vector3(player.X, player.Y, 100000f), player),
              "Reject implausible position");

        nint packet = Marshal.AllocHGlobal(80);
        try
        {
            Vector3 original = player + new Vector3(1.5f, 1.25f, -0.75f);
            Vector3 sentinel = player + new Vector3(-4f, 2f, 3f);

            Clear(packet, 80);
            Marshal.WriteInt16(packet, 0, 0x1234);
            Write(packet, YAxisOffset.RegularPositionOffset, original);
            Write(packet, YAxisOffset.InstanceNewPositionOffset, sentinel);
            check(YAxisOffset.TryAdjust(packet, false, -7f, player), "Regular position packet adjusted");
            check(Read(packet, YAxisOffset.RegularPositionOffset) == original - new Vector3(0, 7f, 0),
              "Regular position changes only Y by -7m");
            check(Read(packet, YAxisOffset.InstanceNewPositionOffset) == sentinel &&
                  Marshal.ReadInt16(packet) == 0x1234, "Regular adjustment leaves opcode and trailing payload untouched");

            Clear(packet, 80);
            Write(packet, YAxisOffset.RegularPositionOffset, original);
            Write(packet, YAxisOffset.InstanceNewPositionOffset, sentinel);
            check(YAxisOffset.TryAdjust(packet, false, -100f, player) &&
                  Read(packet, YAxisOffset.RegularPositionOffset).Y == original.Y - 15f,
                  "Regular adjustment clamps beyond -15m");
            Clear(packet, 80);
            Write(packet, YAxisOffset.RegularPositionOffset, original);
            check(YAxisOffset.TryAdjust(packet, false, 100f, player) &&
                  Read(packet, YAxisOffset.RegularPositionOffset).Y == original.Y + 15f,
                  "Positive offset allowed up to +15m");
            foreach (var ignored in new[] { 0f, 0.00005f, -0.0001f, float.NaN, float.PositiveInfinity })
            {
                Clear(packet, 80);
                Write(packet, YAxisOffset.RegularPositionOffset, original);
                check(!YAxisOffset.TryAdjust(packet, false, ignored, player) &&
                      Read(packet, YAxisOffset.RegularPositionOffset) == original,
                      "Zero, tiny or invalid delta ignored: " + ignored);
            }
            Clear(packet, 80);
            Write(packet, YAxisOffset.RegularPositionOffset, original + new Vector3(50f, 0, 0));
            check(!YAxisOffset.TryAdjust(packet, false, -7f, player) &&
                  Read(packet, YAxisOffset.RegularPositionOffset) == original + new Vector3(50f, 0, 0),
                  "Far regular position left untouched");
            Clear(packet, 80);
            Write(packet, YAxisOffset.RegularPositionOffset, new Vector3(original.X, float.NaN, original.Z));
            check(!YAxisOffset.TryAdjust(packet, false, -7f, player) &&
                  float.IsNaN(Read(packet, YAxisOffset.RegularPositionOffset).Y), "Non-finite position untouched");
            check(!YAxisOffset.TryAdjust(0, false, -7f, player) && !YAxisOffset.TryAdjust(0, true, -7f, player),
                  "Null packet ignored");

            // The instance variant carries a second position copy that must agree with
            // the shifted primary copy for movement reconciliation on the server.
            Vector3 secondary = player + new Vector3(2f, 1.5f, -1f);
            Clear(packet, 80);
            Write(packet, YAxisOffset.InstancePositionOffset, original);
            Write(packet, YAxisOffset.InstanceNewPositionOffset, secondary);
            check(YAxisOffset.TryAdjust(packet, true, -7f, player), "Instance position packet adjusted");
            Vector3 primaryAdjusted = Read(packet, YAxisOffset.InstancePositionOffset);
            Vector3 secondaryAdjusted = Read(packet, YAxisOffset.InstanceNewPositionOffset);
            check(primaryAdjusted == original - new Vector3(0, 7f, 0), "Instance primary position shifted by -7m");
            check(secondaryAdjusted == new Vector3(secondary.X, primaryAdjusted.Y, secondary.Z),
                  "Instance secondary Y follows shifted primary, X/Z unchanged");

            Clear(packet, 80);
            Vector3 badSecondary = player + new Vector3(50f, 0, 0);
            Write(packet, YAxisOffset.InstancePositionOffset, original);
            Write(packet, YAxisOffset.InstanceNewPositionOffset, badSecondary);
            check(YAxisOffset.TryAdjust(packet, true, -5f, player) &&
                  Read(packet, YAxisOffset.InstancePositionOffset) == original - new Vector3(0, 5f, 0) &&
                  Read(packet, YAxisOffset.InstanceNewPositionOffset) == badSecondary,
                  "Implausible secondary copy left alone while primary still adjusted");
            Clear(packet, 80);
            Write(packet, YAxisOffset.InstancePositionOffset, original + new Vector3(0, 0, 100f));
            check(!YAxisOffset.TryAdjust(packet, true, -7f, player) &&
                  Read(packet, YAxisOffset.InstancePositionOffset) == original + new Vector3(0, 0, 100f),
                  "Implausible instance primary left untouched");
        }
        finally
        {
            Marshal.FreeHGlobal(packet);
        }

        NavigationRun(check);
        SurveyGuardRun(check);
        DynamicChestRun(check);
        AutoRoundRun(check, simulate);
    }

    private static void NavigationRun(Action<bool, string> check)
    {
        Vector3 start = new(124, 707, -256);
        Observation sample = new(start, new(Bearing.E, RangeBand.Far), 0);
        var lookup = new Hunt();
        lookup.Select(true);
        lookup.Update(795, true, start);
        lookup.Observe(sample);
        check(lookup.Locator.Candidates.Count > 0, "Northern observation leaves candidates");
        Location goal = lookup.Locator.Candidates[0];
        Vector3 target = goal.World;
        Vector3 midpoint = Vector3.Lerp(start, target, 0.5f);

        (Hunt, Navigation, NavigationChecks.Mesh) Setup()
        {
            var hunt = new Hunt();
            hunt.Select(true);
            hunt.Update(795, true, start);
            var mesh = new NavigationChecks.Mesh();
            var nav = new Navigation(hunt, mesh, () => true);
            nav.Tick(start, false, 0);
            nav.Observe(sample);
            return (hunt, nav, mesh);
        }

        // The option uses one ordinary vnavmesh request straight to the selected
        // point and accepts only a complete path; there is no north detour here.
        var (hunt, nav, mesh) = Setup();
        check(hunt.North && hunt.Guided && target.Z < 0, "Northern navigation fixture");
        nav.YAxisTravel = true;
        mesh.Request.SetResult([start, midpoint, target]);
        nav.Start(goal, start, 100);
        check(nav.Active && mesh.Starts == 1 && mesh.Moves == 0 && mesh.Destination == target &&
              mesh.Origin == start, "Direct mode requests vnavmesh to the target itself");
        nav.Tick(start, false, 110);
        check(nav.Active && mesh.Moves == 1 && mesh.Path.Count == 3 && mesh.Path[^1] == target &&
              nav.IsMoving, "Complete vnavmesh path starts moving without north processing");
        nav.Tick(midpoint, false, 500);
        check(nav.Active && mesh.Starts == 1 && mesh.Moves == 1 && !nav.Stalled,
              "Direct mode keeps following the same route");
        nav.Tick(target, false, 1000);
        check(!nav.Active && !nav.Stalled && mesh.Stops == 1,
              $"Reaching the exact target finishes normally active={nav.Active} stalled={nav.Stalled} stops={mesh.Stops} status={nav.Status} target={nav.Target}");

        // Incomplete routes are rejected before any movement begins.
        (hunt, nav, mesh) = Setup();
        nav.YAxisTravel = true;
        mesh.Request.SetResult([start, midpoint]);
        nav.Start(goal, start, 100);
        nav.Tick(start, false, 120);
        check(!nav.Active && nav.NoRoute && mesh.Moves == 0 && mesh.Stops <= 1,
              "Partial route rejected without movement");

        // Cancellation during planning and a stalled/missing path stop cleanly.
        (hunt, nav, mesh) = Setup();
        nav.YAxisTravel = true;
        nav.Start(goal, start, 100);
        var token = mesh.Token;
        nav.Tick(start, false, 20101);
        check(!nav.Active && token.IsCancellationRequested && mesh.Moves == 0 && mesh.Stops == 0,
              "Unfinished plan times out and cancels its request");

        (hunt, nav, mesh) = Setup();
        nav.YAxisTravel = true;
        mesh.Request.SetResult([start, target]);
        nav.Start(goal, start, 100);
        nav.Tick(start, false, 120);
        check(nav.Active && nav.IsMoving, "Route running before stall check");
        nav.Tick(start, false, 10200);
        check(!nav.Active && nav.Stalled && mesh.Stops == 1 && mesh.Moves == 1,
              "Stationary travel stops with stalled flag");

        // Turning the option off mid-travel must stop the plugin-owned route.
        (hunt, nav, mesh) = Setup();
        nav.YAxisTravel = true;
        mesh.Request.SetResult([start, midpoint, target]);
        nav.Start(goal, start, 100);
        nav.Tick(start, false, 120);
        check(nav.Active && nav.IsMoving, "Route running before option is disabled");
        nav.YAxisTravel = false;
        check(!nav.Active && mesh.Stops == 1 && mesh.Waypoints().Count == 0,
              "Disabling offset stops active direct route");

        // The runtime also syncs right after Survey.Tick. Ending the offset must
        // never cancel a normal route that Survey just started in that same tick
        // (for example, the return trip after the reward is confirmed).
        (hunt, nav, mesh) = Setup();
        nav.YAxisTravel = true;
        mesh.Request.SetResult([start, midpoint, target]);
        nav.Start(goal, start, 100);
        nav.Tick(start, false, 110);
        nav.Stop();
        hunt.Update(795, false, start);
        nav.ReturnHome(start, 200);
        check(nav.Active && hunt.State == HuntState.Waiting,
              $"Normal return route running after direct route ended state={hunt.State} active={nav.Active} status={nav.Status}");
        nav.YAxisTravel = false;
        check(nav.Active && mesh.Stops == 1,
              $"Disabling offset leaves normal route untouched active={nav.Active} stops={mesh.Stops} status={nav.Status}");

        // Enabling the option while an ordinary route is already running asks
        // Survey to plan again so the old detour is not mistaken for a direct route.
        (hunt, nav, mesh) = Setup();
        mesh.Request.SetResult([start, midpoint, target]);
        nav.Start(goal, start, 100);
        nav.Tick(start, false, 110);
        check(nav.Active && nav.IsMoving, "Normal route running before offset is enabled");
        nav.YAxisTravel = true;
        check(!nav.Active && mesh.Stops == 1 && nav.YAxisTravel,
              "Enabling offset stops the old ordinary route before direct replanning");
    }

    private static void SurveyGuardRun(Action<bool, string> check)
    {
        Vector3 p = Hunt.NorthSpawn;
        var hunt = new Hunt();
        hunt.Select(true);
        hunt.Update(795, true, p);
        var game = new RoundChecks.Game();
        var nav = new Navigation(hunt, game);
        var loot = new LootRun(hunt, nav, game, game);
        var survey = new Survey(hunt, nav, game, game, loot, game);
        List<NorthThreat> mobs = [];
        nav.Threats = () => mobs;
        nav.Bunny = () => p - Vector3.UnitZ * 2;
        mobs.Add(new(5, p - Vector3.UnitZ * 5, 2, true, Sense.Sight, 0, 13921, 12, 15, 6));

        // Same north guard that makes the regular survey escape; the option
        // leaves it out of the automatic travel path.
        survey.Begin(p, 0);
        survey.Tick(p, false, 100, true);
        check(nav.Escaping, "Regular north survey triggers guard with a nearby threat");
        survey.End();
        mobs.Clear();
        nav.Bunny = null;
        hunt.Observe(new(p, new(Bearing.W, RangeBand.Far), 1000));
        check(hunt.Locator.Samples.Count == 1, "North survey fixture records a clue");

        var hunt2 = new Hunt();
        hunt2.Select(true);
        hunt2.Update(795, true, p);
        hunt2.Observe(new(p, new(Bearing.W, RangeBand.Far), 1000));
        var directGame = new RoundChecks.Game();
        var direct = new Navigation(hunt2, directGame, () => true) { YAxisTravel = true };
        List<NorthThreat> nearby = [new(6, p - Vector3.UnitX * 6, 1, true)];
        direct.Threats = () => nearby;
        direct.Bunny = () => p - Vector3.UnitX * 2;
        var fast = new Survey(hunt2, direct, directGame, directGame);
        fast.Begin(p, 1100);
        for (long now = 1200; now <= 10000 && directGame.Routes == 0; now += 100)
        {
            direct.Tick(p, false, now);
            fast.Tick(p, false, now, true);
        }
        check(direct.Active && directGame.Routes > 0 && !direct.Escaping &&
              YAxisOffset.Decide(true, hunt2.North, fast.Active, fast.Finishing, false, false, false, false, -7f).Active,
              "Option keeps north survey travelling directly under a nearby threat");
        direct.YAxisTravel = false;
        check(!direct.Active && !directGame.Busy, "Option off stops survey direct travel immediately");
        var routesBeforeFallback = directGame.Routes;
        for (long now = 10100; now <= 11000 && !direct.Active; now += 100)
        {
            direct.Tick(p, false, now);
            fast.Tick(p, false, now);
        }
        check(direct.Active && fast.Active && !direct.YAxisDirectActive,
              "Nearby player appearing mid-probe stops direct travel and immediately resumes normal north routing or escape");
        direct.YAxisTravel = true;
        check(!direct.Active && !directGame.Busy,
              "Player leaving stops the ordinary route before switching back to straight travel");
        routesBeforeFallback = directGame.Routes;
        for (long now = 11100; now <= 13000 &&
             !(direct.Active && direct.YAxisDirectActive && directGame.Routes > routesBeforeFallback); now += 100)
        {
            direct.Tick(p, false, now);
            fast.Tick(p, false, now);
        }
        check(direct.Active && fast.Active && direct.YAxisDirectActive && directGame.Routes > routesBeforeFallback &&
              !direct.Escaping,
              "Nearby player leaving mid-probe switches back to direct travel without restarting the survey");
        fast.End();
    }

    private static void DynamicChestRun(Action<bool, string> check)
    {
        Vector3 p = Hunt.NorthSpawn;
        var hunt = new Hunt();
        hunt.Select(true);
        hunt.Update(795, true, p);
        var game = new RoundChecks.Game { Mounted = false };
        var nav = new Navigation(hunt, game, () => true);
        var loot = new LootRun(hunt, nav, game, game, dismountAtHome: () => false);
        var survey = new Survey(hunt, nav, game, game, loot, game);
        var nearby = false;
        var reasons = new List<YAxisOffsetReason>();
        var atChestAfterNearbyCleared = false;
        YAxisDecision Sync()
        {
            var policy = YAxisOffset.Decide(true, hunt.North, survey.Active, survey.Finishing, false,
                loot.ChestPending, loot.ChestEngaged, nearby, -7f);
            nav.YAxisTravel = policy.Active;
            if (policy.Reason == YAxisOffsetReason.AtChest && !nearby) atChestAfterNearbyCleared = true;
            if (reasons.Count == 0 || reasons[^1] != policy.Reason) reasons.Add(policy.Reason);
            return policy;
        }

        nav.Tick(p, false, 0);
        survey.Begin(p, 0);
        for (long now = 100; now < 1200; now += 100)
        {
            game.Update(now);
            var before = Sync();
            nav.Tick(p, false, now);
            survey.Tick(p, false, now);
            Sync();
            check(before.Reason == YAxisOffsetReason.Travel && before.Meters == -7f,
                  "Armed north survey probes use configured travel offset");
        }
        check(game.Uses == 1 && survey.Active && !survey.Finishing,
              "North chest fixture uses a real survey carrot use before discovery");

        survey.Discovered(true, 1200);
        hunt.Update(795, false, p);
        survey.GuidanceEnded(1200);
        game.Chests.Add(new Coffer(7, 2009531, p + new Vector3(5, 0, 0), true));
        var spawnPolicy = Sync();
        check(spawnPolicy.Reason == YAxisOffsetReason.Travel && spawnPolicy.Meters == -7f &&
              loot.ChestPending && !loot.ChestEngaged,
              "Pending spawned chest keeps -7m travel offset during confirmation delay");

        long clock = 1200;
        var directApproach = false;
        for (var i = 0; i < 20 && !directApproach; i++)
        {
            clock += 100;
            game.Update(clock);
            Sync();
            nav.Tick(p, false, clock);
            survey.Tick(p, false, clock);
            var after = Sync();
            if (loot.ChestEngaged && loot.ChestPending && after.Reason == YAxisOffsetReason.AtChest)
                check(after.Meters == -2f, "Chest approach uses -2m offset");
            directApproach = loot.ChestEngaged && loot.ChestPending && survey.Active &&
                nav.Active && nav.YAxisDirectActive;
        }
        check(directApproach && loot.ChestPending && loot.ChestEngaged,
              "Confirmed north chest starts straight approach with -2m offset");

        nearby = true;
        var nearPolicy = Sync();
        check(nearPolicy.Reason == YAxisOffsetReason.NearbyPlayer && nearPolicy.Meters == 0f &&
              !nav.Active && !game.Busy && !nav.YAxisTravel && nav.YAxisReplanPending,
              "Nearby non-whitelisted player mid-chest-approach switches to real surface and stops straight approach");

        var normalReplan = false;
        for (var i = 0; i < 12 && !normalReplan; i++)
        {
            clock += 100;
            game.Update(clock);
            var before = Sync();
            nav.Tick(p, false, clock);
            survey.Tick(p, false, clock);
            var after = Sync();
            check(before.Reason == YAxisOffsetReason.NearbyPlayer && before.Meters == 0f &&
                  after.Reason == YAxisOffsetReason.NearbyPlayer && after.Meters == 0f &&
                  !nav.YAxisTravel,
                  "Chest approach keeps real surface while nearby player remains");
            normalReplan = loot.ChestPending && loot.ChestEngaged && survey.Active && loot.Active &&
                nav.Active && !nav.YAxisDirectActive && game.Busy;
        }
        check(normalReplan,
              "Chest approach replans on the normal route instead of aborting when a player appears");

        nearby = false;
        var clearPolicy = Sync();
        check(clearPolicy.Reason == YAxisOffsetReason.AtChest && clearPolicy.Meters == -2f &&
              nav.YAxisTravel && !nav.Active && nav.YAxisReplanPending,
              "Player leaving mid-chest-approach stops ordinary route before restoring -2m offset");
        var directAgain = false;
        for (var i = 0; i < 12 && !directAgain; i++)
        {
            clock += 100;
            game.Update(clock);
            Sync();
            nav.Tick(p, false, clock);
            survey.Tick(p, false, clock);
            var after = Sync();
            if (loot.ChestPending)
                check(after.Reason == YAxisOffsetReason.AtChest && after.Meters == -2f && nav.YAxisTravel,
                      "Chest stage stays on -2m after nearby player leaves");
            directAgain = loot.ChestPending && loot.ChestEngaged && nav.Active && nav.YAxisDirectActive;
        }
        check(directAgain && loot.ChestPending && survey.Active,
              "Player leaving resumes straight chest approach at -2m without aborting loot");

        var offsetOffAfterReward = false;
        var opened = false;
        for (var i = 0; i < 40 && survey.Active && !offsetOffAfterReward; i++)
        {
            clock += 100;
            game.Update(clock);
            Sync();
            nav.Tick(p, false, clock);
            survey.Tick(p, false, clock);
            if (game.Opens > 0 && !opened)
            {
                opened = true;
                game.Chests.Clear();
                game.Gil += 10000;
            }
            var after = Sync();
            if (opened && loot.Active && loot.ChestPending)
                check(after.Reason == YAxisOffsetReason.AtChest && after.Meters == -2f,
                      "Opening and verifying the chest stay on -2m until reward is confirmed");
            offsetOffAfterReward = opened && loot.Active && !loot.ChestPending && !nav.YAxisTravel &&
                after.Reason == YAxisOffsetReason.Inactive && after.Meters == 0f;
            if (game.Busy && nav.YAxisDirectActive)
            {
                p = game.Route[^1];
            }
        }
        check(opened && offsetOffAfterReward && atChestAfterNearbyCleared && nav.YAxisDirectActive == false,
              "Confirmed chest reward returns to real surface while automatic return is still running");
        check(reasons.Contains(YAxisOffsetReason.Travel) && reasons.Contains(YAxisOffsetReason.AtChest) &&
              reasons.Contains(YAxisOffsetReason.NearbyPlayer) && reasons.Contains(YAxisOffsetReason.Inactive),
              "Dynamic north chest round observes travel, chest, nearby-player and post-reward offset states");
        survey.End();
    }

    private static void AutoRoundRun(Action<bool, string> check, Func<Vector3, Hint> simulate)
    {
        int done = 0, moving = 0;
        var northLocations = Location.Load(true).ToList();
        foreach (var target in northLocations)
        {
            var p = Hunt.NorthSpawn;
            bool dismount = target.Number % 2 == 0;
            int rolls = 0;
            var hunt = new Hunt();
            hunt.Select(true);
            hunt.Update(795, true, p);
            var game = new RoundChecks.Game { Mounted = false };
            var nav = new Navigation(hunt, game, () => true);
            nav.Tick(p, false, 0);
            var loot = new LootRun(hunt, nav, game, game, dismountAtHome: () => { rolls++; return dismount; });
            var survey = new Survey(hunt, nav, game, game, loot, game);
            survey.Begin(p, 0);
            var delayed = new Queue<(long When, Vector3 At)>();
            bool dug = false, offsetOnForTravel = false, offsetOnForChest = false, offsetOffForFinish = false;
            long appeared = 0;
            void SyncYAxis()
            {
                // BunnyRuntime syncs before navigation/survey work and again
                // immediately after Survey.Tick.
                var policy = YAxisOffset.Decide(true, true, survey.Active, survey.Finishing, false,
                    loot.ChestPending, loot.ChestEngaged, false, -7f);
                nav.YAxisTravel = policy.Active;
                if (policy.Reason == YAxisOffsetReason.Travel && policy.Meters == -7f && loot.Active) offsetOnForTravel = true;
                if (policy.Reason == YAxisOffsetReason.AtChest && policy.Meters == -2f) offsetOnForChest = true;
                if (policy.Reason == YAxisOffsetReason.Inactive && loot.Active) offsetOffForFinish = true;
            }
            for (long now = 100; now < 560000 && survey.Active; now += 100)
            {
                game.Update(now);
                var count = game.Uses;
                SyncYAxis();
                nav.Tick(p, false, now);
                survey.Tick(p, false, now);
                SyncYAxis();
                if (game.Uses > count)
                {
                    if (hunt.Locator.Candidates.Count == 1)
                        check(!nav.Active && Navigation.Arrived(p, hunt.Locator.Candidates[0].World),
                              "Direct-mode auto round stops moving once the candidate is locked");
                    delayed.Enqueue((now + 200, p));
                }
                if (delayed.TryPeek(out var msg) && now >= msg.When)
                {
                    delayed.Dequeue();
                    if (Vector3.Distance(msg.At, target.World) < 3.8f)
                    {
                        dug = true;
                        if (dismount) survey.Discovered(true, now);
                        hunt.Update(795, false, p);
                        survey.GuidanceEnded(now);
                        appeared = now + 500;
                    }
                    else survey.Observe(new(p, simulate(target.World - msg.At), now));
                }
                if (appeared == now)
                    game.Chests.Add(new Coffer(7, (uint)(2009530 + target.Number % 3), target.World, true));
                if (game.Opens > 0 && game.Chests.Count > 0)
                {
                    game.Chests.Clear();
                    game.Gil += 10000;
                }
                if (game.Busy)
                {
                    var to = game.Route[^1];
                    var delta = to - p;
                    p = delta.Length() <= 1.25f ? to : p + Vector3.Normalize(delta) * 1.25f;
                    if (p == to) game.Stop();
                }
            }
            bool success = dug && game.Opens == 1 && game.Returns == 1 && !survey.Active &&
                rolls == 1 && game.Mounted != dismount && game.Dismounts == (dismount ? 2 : 1) &&
                game.MountCalls == 2 && game.ReturnedMounted && survey.Returned &&
                !game.Busy && Vector3.Distance(p, Hunt.NorthSpawn) < 6 &&
                offsetOnForTravel && offsetOnForChest && offsetOffForFinish;
            if (!success)
                Console.WriteLine($"YAxis north #{target.Number:00} {survey.Status} {nav.Status} opens={game.Opens},returns={game.Returns}, " +
                    $"rolls={rolls},mounted={game.Mounted},dismounts={game.Dismounts},mounts={game.MountCalls},busy={game.Busy}, " +
                    $"travelOn={offsetOnForTravel},chestOn={offsetOnForChest},finishOff={offsetOffForFinish},p={p}");
            else done++;
            moving += game.OnMove;
        }
        Console.WriteLine($"North Y-axis direct mode full auto survey, open, reward and return: {done}/{northLocations.Count}, {moving} in-motion uses.");
        check(done == northLocations.Count && moving > 0, "All north targets complete a full automatic round in direct mode");
    }
}
