using System.Numerics;

namespace PyrosBunny.Core;

internal static class FateBoundary
{
    public const float Normal=75, Warning=78, Event=80;
    public static float Radius(Vector3 p)=>Locator.Horizontal(p-Hunt.SouthSpawn);
    public static bool Inside(Vector3 p,float radius)=>
        Radius(p)<=radius && MathF.Abs(p.Y-Hunt.SouthSpawn.Y)<=30;

    // Place the character on the centre side of the hitbox. Only use the
    // 75-78 band when a short weapon cannot reach the enemy from 75.
    public static Vector3 Inward(Vector3 p,float reach=0)
    {
        var r=Radius(p);
        if (r<=Normal) return p;
        var radius=reach>0 ? Math.Clamp(r-reach+0.8f,Normal,Warning-0.2f) : Normal;
        var result=Vector3.Lerp(Hunt.SouthSpawn,p,radius/r);
        result.Y=p.Y;
        return result;
    }

    // The cylinder is convex. Check all corners before submitting a polyline.
    // A route starting beyond the guard must head inward until it re-enters.
    public static bool SafePath(Vector3 player,IReadOnlyList<Vector3> path)
    {
        var limit=Math.Max(Warning,Radius(player));
        var height=Math.Max(30,MathF.Abs(player.Y-Hunt.SouthSpawn.Y));
        foreach (var p in path)
        {
            var r=Radius(p);
            var y=MathF.Abs(p.Y-Hunt.SouthSpawn.Y);
            if (r>limit || y>height) return false;
            limit=Math.Max(Warning,r);
            height=Math.Max(30,y);
        }
        return path.Count>0 && Inside(path[^1],Warning);
    }
}
