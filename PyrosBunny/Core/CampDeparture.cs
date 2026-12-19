using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    private const string MelderLabel="魔素融合器";
    internal bool ToMelderActive=>Active && postLabel==MelderLabel;
    internal void ToMelder(Vector3 player,long now)=>
        Begin(new(0,MagiaTrip.Approach),player,now,true,MelderLabel);

    // A8 is surrounded by a small hole in z3fc. Leave on the landing side,
    // then turn east on the flat southern apron instead of clipping the rim.
    private Vector3? CampDeparture(Vector3 player,Vector3 goal,string? label)
    {
        var d=player-NorthRoutePlan.Camp;
        if (label is not ("南兔刷新点" or MelderLabel or "调查队修理工" or "文理融合器" or ShardLabel)
            || Locator.Horizontal(d)>14 || Math.Abs(d.Y)>4 || goal.X<NorthRoutePlan.Camp.X+16)
            return null;
        Vector3 offset;
        if (d.X>=5) return null;
        if (d.Z>=5) offset=new(11,0,9);
        else if (d.X<=-5) offset=new(-8,0,9);
        else if (d.Z<0 && -d.Z>Math.Abs(d.X))
            offset=d.X< -0.5f ? new(-8,0,-6) : new(8,0,-6);
        else if (d.X<0 && -d.X>d.Z) offset=new(-8,0,3);
        else offset=d.X>d.Z ? new(9,0,0) : new(0,0,9);
        var raw=NorthRoutePlan.Camp+offset;
        return mesh.Project(raw) is { } via && Vector3.Distance(via,raw)<1.5f &&
            !Arrived(player,via) ? via : null;
    }
}
