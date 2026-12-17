using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    // The low side of the snow shelf at X21.0 Y27.0. A Detour edge here
    // connects the lower and upper surfaces even though a mounted player can stick.
    private static readonly Vector3 SnowEdge=new(-23f,683f,276f);
    internal static readonly Vector3 SnowWest=new(-38f,681.9f,282f);
    internal static readonly Vector3 SnowNorth=new(-34f,683.1f,255f);
    private bool bypassed;

    private static bool NearSnow(Vector3 p)
    {
        var d=p-SnowEdge;
        return Math.Abs(d.Y)<=7 && d.X*d.X+d.Z*d.Z<=121;
    }

    internal static bool CrossesSnow(Vector3 from,IReadOnlyList<Vector3> path)
    {
        // Test the full segments. Long smoothed paths can straddle the lip
        // without a waypoint in the blocked area.
        foreach(var to in path)
        {
            var delta=to-from;
            var len=delta.X*delta.X+delta.Z*delta.Z;
            var offset=SnowEdge-from;
            var t=len<0.0001f ? 0 : Math.Clamp((offset.X*delta.X+offset.Z*delta.Z)/len,0f,1f);
            if (NearSnow(from+t*delta)) return true;
            from=to;
        }
        return false;
    }

    private bool HomeRoute => postLabel=="南兔刷新点" && leg==Leg.Direct;

    private void BypassSnow(Vector3 player,long now)
    {
        if (bypassed) { Stop("返程绕行路线仍经过石沿，已停止。"); return; }
        bypassed=true;
        if (player.Z<265 || Arrived(player,SnowWest))
            RouteLeg(player,SnowNorth,Leg.SnowNorth,now);
        else
            RouteLeg(player,SnowWest,Leg.SnowWest,now);
    }

    private bool TickSnow(Vector3 player,long now)
    {
        var west=leg==Leg.SnowWest;
        if (pending!=null || !Arrived(player,west?SnowWest:SnowNorth)) return false;
        if (!ReleaseLeg()) return true;
        if (west) RouteLeg(player,SnowNorth,Leg.SnowNorth,now);
        else RouteLeg(player,Target!.Value.World,Leg.Direct,now);
        return true;
    }
}
