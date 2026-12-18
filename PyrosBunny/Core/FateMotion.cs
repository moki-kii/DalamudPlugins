using System.Numerics;

namespace PyrosBunny.Core;

internal static class FateMotion
{
    public static uint Dash(uint job)=>job switch
    {
        19=>16461, 21=>7386, 32=>36926, 37=>36934,
        20=>25762, 22=>36951, 30=>2262, 34=>7492, 41=>34646,
        35=>7506, 40=>24295, 25=>155,
        39=>24401, 38=>16010, 24=>37008, 42=>34684,
        _=>0
    };

    public static int Forward(uint action)=>action switch
    {
        16010=>10, 24401 or 37008 or 34684=>15, _=>0
    };

    public static uint Throw(uint job)=>job switch
    {
        19=>24,21=>46,32=>3624,37=>16143,22=>90,30=>2247,34=>7486,39=>24386,41=>34632,_=>0
    };

    public static bool CanLand(Vector3 from,Vector3 end,Vector3 enemy,Vector3 destination)
    {
        var before=Vector3.Distance(from,enemy);
        return before>=8 && FateBoundary.Inside(from,FateBoundary.Warning) &&
            FateBoundary.Inside(end,FateBoundary.Normal) && Math.Abs(end.Y-from.Y)<=3 &&
            Vector3.Distance(end,enemy)<=before-5 &&
            Vector3.Distance(end,destination)<=Vector3.Distance(from,destination)-2;
    }

    // Stay on the approach side of the rabbit. Bias the offset towards the centre.
    public static Vector3 Behind(Vector3 player,FateUnit guide)
    {
        if (guide.Kind!=UnitKind.Rabbit) return guide.Position;
        var back=player-guide.Position;
        back.Y=0;
        var distance=back.Length();
        if (distance<0.01f) return guide.Position;
        var inward=Hunt.SouthSpawn-guide.Position;
        inward.Y=0;
        var direction=back/distance;
        if (inward.LengthSquared()>1) direction=Vector3.Normalize(direction+0.6f*Vector3.Normalize(inward));
        return FateBoundary.Inward(guide.Position+direction*Math.Clamp(distance-3,0,2.8f));
    }

    public static bool BehindGuide(Vector3 player,FateUnit guide,Vector3 point)
    {
        if (guide.Kind!=UnitKind.Rabbit) return true;
        var back=player-guide.Position;
        back.Y=0;
        return Vector3.Dot(back,point-guide.Position)>=0;
    }
}
