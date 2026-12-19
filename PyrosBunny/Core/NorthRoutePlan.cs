using System.Numerics;

namespace PyrosBunny.Core;

internal enum PyrosShard { Camp, Central, Northwest, Observatory }

internal static class NorthRoutePlan
{
    // Verified Pyros (territory 795) planevent.lgb EObj coordinates & IDs.
    public const uint CampId = 2009615, CentralId = 2009616, NorthwestId = 2009617, ObservatoryId = 2009618;
    public static readonly Vector3 Camp = new(-253.4939f, 680.7149f, 146.8296f);
    public static readonly Vector3 Central = new(127.8968f, 659.8738f, -196.1028f);
    public static readonly Vector3 Northwest = new(-443.3249f, 671.1866f, -622.6487f);
    public static readonly Vector3 Observatory = new(125.687f, 753.7045f, 795.3022f);

    // Verified navmesh junction waypoints from z3fc paths.json:
    // - SouthWestGate: shared vertex of FN-N13[8], A9-N14[3], A9-N15[7] (zero-sight southern corridor)
    // - NorthSplitProbe: FN-N18[1] quiet-walk point to separate N16 from N06/N09 safely
    // - EastMidGate: shared vertex of FN-N26[5] and A9-N27[17] (avoids dragon/mandragora/marid on N27)
    // - SouthEastReturn: FN-N23[14] southern shoreline point (prevents N23-FN from entering dragon canyon)
    public static readonly Vector3 SouthWestGate = new(52.8f, 675.3f, -228.8f);
    public static readonly Vector3 NorthSplitProbe = new(188.0f, 680.0f, -567.0f);
    public static readonly Vector3 EastMidGate = new(461.0f, 661.0f, -466.5f);
    public static readonly Vector3 SouthEastReturn = new(285.3f, 668.3f, -208.3f);

    private static readonly Vector3 N10 = new(-233.8513f, 668.9334f, -374.3894f);
    private static readonly Vector3 N23 = new(432.8823f, 660.4274f, -228.2652f);
    private static readonly Vector3 N27 = new(543.4789f, 668.9618f, -559.8126f);

    public static uint ShardBaseId(PyrosShard shard) => shard switch
    {
        PyrosShard.Camp => CampId,
        PyrosShard.Central => CentralId,
        PyrosShard.Northwest => NorthwestId,
        _ => ObservatoryId
    };

    public static Vector3 ShardPosition(PyrosShard shard) => shard switch
    {
        PyrosShard.Camp => Camp,
        PyrosShard.Central => Central,
        PyrosShard.Northwest => Northwest,
        _ => Observatory
    };

    public static string ShardName(PyrosShard shard) => shard switch
    {
        PyrosShard.Camp => "北点",
        PyrosShard.Central => "耐热实验场",
        PyrosShard.Northwest => "碳酸岩挖掘场",
        _ => "龙星观测站"
    };

    public static bool IsNorthwestTransit(int number) => number is (>= 1 and <= 9) or 11;

    // Only send players across A9 => A10 for N01..N09, N11, or a pure western multi-candidate
    // set (N01..N11 with at least one A10 target). Never drag N12..N16 through A10.
    public static bool WantsOutboundWest(Vector3 player, IReadOnlyList<Location> candidates)
    {
        if (player.X <= 0 || candidates.Count == 0) return false;
        if (candidates.Count == 1) return IsNorthwestTransit(candidates[0].Number);
        bool hasTransit = false;
        foreach (var c in candidates)
        {
            if (c.Number is < 1 or > 11) return false;
            if (IsNorthwestTransit(c.Number)) hasTransit = true;
        }
        return hasTransit;
    }

    // When "NW" leaves both N16 and N06/N09 from FN, probe north in the quiet colossus corridor
    // instead of walking west into the blue swallows.
    public static bool NeedsNorthSplitProbe(Vector3 player, IReadOnlyList<Location> candidates) =>
        candidates.Count > 1 &&
        Locator.Horizontal(player - Hunt.NorthSpawn) < 80f &&
        candidates.Any(c => c.Number == 16) &&
        candidates.Any(c => IsNorthwestTransit(c.Number));

    // Matches N01..N09 and N11 (and nearby mid-run positions) while excluding N10 and N12..N16.
    public static bool ShouldReturnViaA10(Vector3 player) =>
        player.Z < 0 && (player.X < -280f || (player.X < -200f && player.Z < -450f));

    // Unified crystal warp planner for return, repair, and cross-region travel.
    public static (PyrosShard From, PyrosShard To)? ReturnWarp(Vector3 player, bool repair, bool targetNorth = true)
    {
        if (repair)
        {
            if (Vector3.Distance(player, Camp) <= 120f) return null;
            if (ShouldReturnViaA10(player) || Locator.Horizontal(player - N10) <= 45f)
                return (PyrosShard.Northwest, PyrosShard.Camp);
            if (player.Z < 0) return (PyrosShard.Central, PyrosShard.Camp);
            if (Vector3.Distance(player, Observatory) <= 280f)
                return (PyrosShard.Observatory, PyrosShard.Camp);
            return null;
        }
        if (targetNorth)
        {
            if (ShouldReturnViaA10(player)) return (PyrosShard.Northwest, PyrosShard.Central);
            if (player.Z >= 0)
            {
                var dObs = Vector3.Distance(player, Observatory);
                var dCamp = Vector3.Distance(player, Camp);
                return (dObs < dCamp ? PyrosShard.Observatory : PyrosShard.Camp, PyrosShard.Central);
            }
            return null;
        }
        // Going to South Bunny (HS): warp A10 => Camp (A8 -> HS = 445m) from western north zone.
        // From central/eastern north zone, ground via A9 -> HS (512m) is already safe and skips a load screen.
        if (ShouldReturnViaA10(player) || Locator.Horizontal(player - N10) <= 45f)
            return (PyrosShard.Northwest, PyrosShard.Camp);
        return null;
    }

    public static Vector3? OutboundWaypoint(Vector3 player, Location target)
    {
        if (target.Number is 10 or 12 or 14 or 15 && player.X > 30f &&
            Locator.Horizontal(player - SouthWestGate) > 20f)
            return SouthWestGate;
        if (target.Number == 27 && player.X < 440f &&
            Locator.Horizontal(player - EastMidGate) > 20f)
            return EastMidGate;
        return null;
    }

    public static Vector3? ReturnWaypoint(Vector3 player)
    {
        if (Locator.Horizontal(player - N23) <= 45f && Locator.Horizontal(player - SouthEastReturn) > 20f)
            return SouthEastReturn;
        if (Locator.Horizontal(player - N27) <= 45f && Locator.Horizontal(player - EastMidGate) > 20f)
            return EastMidGate;
        if (player.X < 20f && player.Z is > -430f and < -150f && !ShouldReturnViaA10(player) &&
            Locator.Horizontal(player - SouthWestGate) > 25f)
            return SouthWestGate;
        return null;
    }
}
