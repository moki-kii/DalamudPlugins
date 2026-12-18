using System.Numerics;

namespace PyrosBunny.Core;

internal enum UnitKind { Enemy, Rabbit, Player }
internal enum SyncState { Outside, Required, Ready }

internal readonly record struct FateUnit(ulong Id, uint Fate, uint Name, Vector3 Position, float Radius,
    UnitKind Kind=UnitKind.Enemy, ulong TargetId=0)
{
    public bool InArea => Id is not (0 or 0xE0000000) && Fate is 0 or Hunt.SouthFate &&
        (Fate==Hunt.SouthFate
            ? FateLoop.NearEvent(Position)
            : Vector3.DistanceSquared(Position,Hunt.SouthSpawn)<=65*65);

    // Sharing a FateId with the enemy does not make the escorted rabbit an enemy.
    public bool Enemy => InArea && Kind==UnitKind.Enemy &&
        (Name is 7765 or 7766 or 7767 || Fate==Hunt.SouthFate && Name==7817);
    public bool Friend => InArea && (Kind==UnitKind.Player || Kind==UnitKind.Rabbit && Name is 7248 or 11309);
    // Separate from the FATE whitelist. Only ordinary mobs targeting this player.
    public bool Threatens(ulong player) => player is not (0 or 0xE0000000) &&
        Id is not (0 or 0xE0000000) && Id!=player && Fate==0 && Kind==UnitKind.Enemy &&
        Name is not (0 or 7248 or 11309) && TargetId==player;
    public bool Lobster => Enemy && Name is 7767 or 7817;
}

internal readonly record struct FateTarget(FateUnit Enemy, FateUnit Guide)
{
    public static FateTarget Choose(IEnumerable<FateUnit> nearby, Vector3 me, float reach=0, ulong focus=0)
    {
        var units=nearby.Where(u=>u.Enemy || u.Friend)
            .OrderBy(u=>Vector3.DistanceSquared(u.Position,me)).ToArray();
        // Keep a usable target. On a kill, check nearby enemies before following any ally.
        if (reach>0)
        {
            FateUnit nearest=default;
            foreach (var unit in units)
            {
                if (!unit.Enemy || Vector3.Distance(me,unit.Position)>reach+unit.Radius) continue;
                if (unit.Id==focus) return new(unit,default);
                if (nearest.Id==0) nearest=unit;
            }
            if (nearest.Id!=0) return new(nearest,default);
        }
        FateUnit follow=default;
        foreach (var unit in units)
        {
            if (unit.Enemy) return new(unit,default);
            if (unit.TargetId!=0)
            {
                foreach (var target in units)
                    if (target.Id==unit.TargetId && target.Enemy) return new(target,unit);
            }
            // Do not get stuck on an idle player when the next wave starts.
            if (follow.Id==0 || follow.Kind==UnitKind.Player && unit.Kind==UnitKind.Rabbit)
                follow=unit;
        }
        return new(default,follow);
    }

    private const float FollowDistance=4;
    public static bool ShouldFollow(Vector3 me, FateUnit guide)
    {
        var distanceSq=Vector3.DistanceSquared(me,guide.Position);
        return guide.Kind==UnitKind.Rabbit ? distanceSq>=FollowDistance*FollowDistance
            : distanceSq>FollowDistance*FollowDistance;
    }

    public Vector3 Approach(Vector3 me)
    {
        if (Guide.Id==0) return Enemy.Position;
        if (Enemy.Id==0 || ShouldFollow(me,Guide) &&
            Vector3.DistanceSquared(Guide.Position,Enemy.Position)<Vector3.DistanceSquared(me,Enemy.Position))
        {
            var behind=FateMotion.Behind(me,Guide);
            if (Enemy.Id==0 || !Navigation.Arrived(me,behind)) return behind;
        }
        return Enemy.Position;
    }
}
