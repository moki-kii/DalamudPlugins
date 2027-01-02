using System.Numerics;
namespace CarrotHunt;

// Rounded survey coordinates only. See README for dataset provenance.
// EnabledOptional controls the four North Horn points that need extra care. Existing callers that
// do not pass a selection keep all 25 points; the plugin passes its persisted, default-off choice.
[Flags]
internal enum OptionalSpot
{
    None = 0,
    NorthFloatingIslandA = 1 << 0,
    NorthFloatingIslandB = 1 << 1,
    NorthFloatingIslandC = 1 << 2,
    NorthTower = 1 << 3,
    All = NorthFloatingIslandA | NorthFloatingIslandB | NorthFloatingIslandC | NorthTower,
}

internal readonly record struct OptionalSpotInfo(OptionalSpot Flag, int Number, Vector3 Position, string Name, string MapHint);

internal static class Spots
{
    public static readonly OptionalSpotInfo[] Optional =
    [
        new(OptionalSpot.NorthFloatingIslandA, 3, new(-581, 161, 795), "浮岛 A", "北区约 9.9, 37.8"),
        new(OptionalSpot.NorthFloatingIslandB, 25, new(-956, 158, 720), "浮岛 B", "北区约 2.3, 35.7"),
        new(OptionalSpot.NorthFloatingIslandC, 20, new(-604, 160, 939), "浮岛 C（#20）", "北区约 1.9, 37.3"),
        new(OptionalSpot.NorthTower, 4, new(287, 143, -367), "高塔", "北区约 27.0, 14.2"),
    ];

    public static Vector3[] For(uint zone) => For(zone, OptionalSpot.All);

    public static Vector3[] For(uint zone, OptionalSpot enabled)
    {
        Vector3[] all = zone switch
        {
            1252 => [
            new(477, 96, 139),
            new(-439, 116, 184),
            new(466, 70, 563),
            new(284, 56, 587),
            new(-576, 162, 669),
            new(-807, 107, 888),
            new(249, 56, 791),
            new(772, 70, 531),
            new(846, 98, 777),
            new(650, 108, 141),
            new(827, 108, -156),
            new(-273, 75, 850),
            new(-728, 81, 329),
            new(-174, 121, 108),
            new(-401, 3, -518),
            new(-710, 3, -452),
            new(-744, 96, 84),
            new(-85, 3, -796),
            new(-554, 111, -366),
            new(-844, 84, -37),
            new(720, 120, 271),
            new(865, 96, -215),
            new(-490, 3, -741),
            new(-702, 201, 719),
            new(-772, 5, -694),
            ],
            1346 => [
            new(-259, 4, 54),
            new(-254, 54, -739),
            new(-581, 161, 795),
            new(287, 143, -367),
            new(757, 69, -79),
            new(-848, 114, 197),
            new(-561, 51, -447),
            new(626, 61, -846),
            new(8, 4, -36),
            new(-609, 59, 374),
            new(-857, 71, 380),
            new(226, 90, 904),
            new(-815, 6, -561),
            new(-500, 48, -868),
            new(108, 22, -556),
            new(-808, 6, -879),
            new(960, 97, -879),
            new(-124, 77, 777),
            new(-35, 73, -860),
            new(-604, 160, 939),
            new(882, 54, 116),
            new(923, 80, -277),
            new(-130, 8, -171),
            new(854, 70, -343),
            new(-956, 158, 720),
            ],
            _ => []
        };
        if (zone != 1346) return all;
        return [.. all.Where((_, index) => index switch
        {
            2 => (enabled & OptionalSpot.NorthFloatingIslandA) != 0,
            3 => (enabled & OptionalSpot.NorthTower) != 0,
            19 => (enabled & OptionalSpot.NorthFloatingIslandC) != 0,
            24 => (enabled & OptionalSpot.NorthFloatingIslandB) != 0,
            _ => true,
        })];
    }
}
