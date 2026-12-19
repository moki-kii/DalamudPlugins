using System.Numerics;

namespace PyrosBunny.Core;

internal enum UnitKind { Enemy, Rabbit, Player }
internal enum SyncState { Outside, Required, Ready }

internal readonly record struct FateUnit(ulong Id, uint Fate, uint Name, Vector3 Position, float Radius,
    UnitKind Kind=UnitKind.Enemy, ulong TargetId=0,bool North=false)
{
    public bool InArea => Id is not (0 or 0xE0000000) &&
        (North ? Fate==Hunt.NorthFate && FateLoop.NearEvent(Position,true) : Fate is 0 or Hunt.SouthFate &&
        (Fate==Hunt.SouthFate
            ? FateLoop.NearEvent(Position)
            : Vector3.DistanceSquared(Position,Hunt.SouthSpawn)<=65*65));

    // Sharing a FateId with the enemy does not make the escorted rabbit an enemy.
    public bool Enemy => InArea && Kind==UnitKind.Enemy &&
        (North ? Name is not (0 or 7248 or 11309) : Name is 7765 or 7766 or 7767 || Fate==Hunt.SouthFate && Name==7817);
    public bool Player => Kind==UnitKind.Player && Id is not (0 or 0xE0000000) && FateBoundary.Inside(Position,FateBoundary.Event,North);
    // Separate from the FATE whitelist. Only ordinary mobs targeting this player.
    public bool Threatens(ulong player) => player is not (0 or 0xE0000000) &&
        Id is not (0 or 0xE0000000) && Id!=player && Fate==0 && Kind==UnitKind.Enemy &&
        Name is not (0 or 7248 or 11309) && TargetId==player;
    public bool Lobster => !North && Enemy && Name is 7767 or 7817;
}

internal static class FateTarget
{
    public static FateUnit Choose(IEnumerable<FateUnit> nearby, Vector3 me, float reach=0, ulong focus=0)
    {
        FateUnit nearest=default, reachable=default;
        float best=float.MaxValue, bestReach=float.MaxValue;
        foreach (var unit in nearby)
        {
            if (!unit.Enemy) continue;
            var d=Vector3.Distance(me,unit.Position);
            if (d<best) { nearest=unit; best=d; }
            if (reach<=0 || d>reach+unit.Radius) continue;
            if (unit.Id==focus) return unit;
            if (d<bestReach) { reachable=unit; bestReach=d; }
        }
        return reachable.Id!=0 ? reachable : nearest;
    }
}
