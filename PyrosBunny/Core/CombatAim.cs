using System.Numerics;

namespace PyrosBunny.Core;

internal readonly record struct CombatAim(FateUnit Target, int Hits)
{
    public const int Threshold=3;
    public bool Area => Hits>=Threshold;

    // Before falling back to single-target, also test AoEs with a different reach
    // from the repeatable starter. Do not run this pass for buffs or single attacks.
    public bool CheckOtherAreas(IReadOnlyList<FateUnit> units) =>
        !Area && units.Count(u=>u.Enemy)>=Threshold;
}

// The game's action sheet supplies cast type, target range, effect range and full line width.
// Aim at a real enemy, not an arbitrary point between them. Distances include enemy hitboxes.
internal readonly record struct AreaShape(int Cast, float Reach, float Radius, float Width=0)
{
    public bool Centered => Cast==2 && Reach==0;

    // AttackCore has validated this aggressor against the player's current target ID.
    // Count only that unit, without making outside mobs eligible for normal FATE selection.
    public CombatAim Defense(Vector3 player,FateUnit attacker)
    {
        var distance=Vector3.Distance(player,attacker.Position)-attacker.Radius;
        var limit=Centered ? Radius : Cast==2 ? Reach : Math.Min(Reach,Radius);
        return new(attacker,Cast is 2 or 3 or 4 && Radius>0 && distance<=limit ? 1 : 0);
    }

    public CombatAim Best(Vector3 player, FateUnit preferred, IReadOnlyList<FateUnit> units)
    {
        var best=new CombatAim(preferred,0);
        if (Cast is not (2 or 3 or 4) || Radius<=0 || !preferred.Enemy) return best;
        var origin=new Vector2(player.X,player.Z);
        if (Centered)
        {
            var count=0;
            var nearest=float.MaxValue;
            var target=preferred;
            foreach (var unit in units)
            {
                if (!unit.Enemy || !Inside(origin,unit)) continue;
                count++;
                var d=unit.Id==preferred.Id ? -1 : Vector3.DistanceSquared(unit.Position,player);
                if (d<nearest) { nearest=d; target=unit; }
            }
            return new(target,count);
        }
        foreach (var aim in units)
        {
            if (!aim.Enemy || Vector3.Distance(player,aim.Position)>Reach+aim.Radius) continue;
            var center=new Vector2(aim.Position.X,aim.Position.Z);
            var forward=center-origin;
            if (Cast!=2)
            {
                if (forward.LengthSquared()<0.001f) continue;
                forward=Vector2.Normalize(forward);
            }
            var hits=0;
            foreach (var unit in units)
            {
                if (!unit.Enemy) continue;
                if (Cast==2 ? Inside(center,unit) : Directed(origin,forward,unit)) hits++;
            }
            if (hits>best.Hits || hits==best.Hits && aim.Id==preferred.Id) best=new(aim,hits);
        }
        return best;
    }

    private bool Inside(Vector2 center,FateUnit unit)
    {
        var r=Radius+unit.Radius;
        return Vector2.DistanceSquared(center,new(unit.Position.X,unit.Position.Z))<=r*r;
    }

    private bool Directed(Vector2 origin,Vector2 forward,FateUnit unit)
    {
        var offset=new Vector2(unit.Position.X,unit.Position.Z)-origin;
        var along=Vector2.Dot(offset,forward);
        var side=MathF.Abs(offset.X*forward.Y-offset.Y*forward.X);
        if (Cast==4)
        {
            var dx=along-Math.Clamp(along,0,Radius);
            var dz=MathF.Max(0,side-Width/2);
            return dx*dx+dz*dz<=unit.Radius*unit.Radius;
        }
        // The sheet doesn't expose cone angles. Model a 90 degree sector with a rounded outer edge.
        if (side<=along) return Inside(origin,unit);
        var edge=Math.Clamp((side+along)/2,0,Radius/MathF.Sqrt(2));
        return (side-edge)*(side-edge)+(along-edge)*(along-edge)<=unit.Radius*unit.Radius;
    }
}
