using System.Numerics;

namespace PyrosBunny.Core;

// One destination per engagement. Let the character finish casts and keep a usable
// position until the target moves out of range, even when the guide changes.
internal sealed class FatePosition(Random rng)
{
    private Vector3? point;
    private long until;

    public void Reset() => point=null;

    public Vector3? Destination(FateTarget pick, Vector3 player, float reach, long now,
        Func<Vector3,Vector3?> ground)
    {
        var enemy=pick.Enemy;
        var max=reach+enemy.Radius;
        var inRange=Vector3.Distance(player,enemy.Position)<=max;
        if (point.HasValue && (now>until || Vector3.Distance(point.Value,enemy.Position)>max))
            point=null;
        // Only sample a firing position if getting into range actually requires a move.
        if (inRange && (!point.HasValue || Navigation.Arrived(player,point.Value)))
        {
            point=null;
            return null;
        }
        if (point==null)
        {
            point=Sample(pick,player,reach,ground);
            until=now+6500;
        }
        // vnavmesh stops within its arrival tolerance. If that still leaves us
        // just outside skill range, close the last few yalms toward the enemy.
        if (!inRange && point is { } shortOfRange && Navigation.Arrived(player,shortOfRange))
        {
            point=enemy.Position;
            return enemy.Position;
        }
        return point ?? pick.Approach(player);
    }

    private Vector3? Sample(FateTarget pick, Vector3 player, float reach, Func<Vector3,Vector3?> ground)
    {
        var enemy=pick.Enemy;
        var guide=pick.Guide;
        var origin=guide.Id!=0 ? guide.Position : player;
        var baseAngle=MathF.Atan2(origin.Z-enemy.Position.Z,origin.X-enemy.Position.X);
        var radius=Math.Max(0,enemy.Radius);
        for (int i=0;i<8;i++)
        {
            var angle=baseAngle+(rng.NextSingle()-.5f)*MathF.Tau;
            var distance=radius+reach*rng.NextSingle();
            var test=enemy.Position+new Vector3(MathF.Cos(angle),0,MathF.Sin(angle))*distance;
            // Prefer positions close to the rabbit where the two ranges overlap.
            if (i<4 && guide.Id!=0 && Vector3.Distance(test,origin)>reach) continue;
            if (ground(test) is not { } candidate) continue;
            var actual=Vector3.Distance(candidate,enemy.Position);
            if (actual>=radius && actual<=radius+reach) return candidate;
        }
        return null;
    }
}
