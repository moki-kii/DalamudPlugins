using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    // z3fc: west side of the hornets, and the north shoulder of the N25 approach.
    internal static readonly Vector3 HiveWest=new(149,679.87f,-424);
    internal static readonly Vector3 RidgeNorth=new(245,679.92f,-516);
    private static readonly Vector3 Rock=new(247.60512f,681.7572f,-507.4745f);
    private sealed record Corridor(List<Vector3> Direct,Vector3 Via,bool Ridge,long Until)
    {
        public List<Vector3>? First;
    }
    private Corridor? corridor;
    private bool hiveCompared;

    internal static float RockDistance(Vector3 a,IReadOnlyList<Vector3> path)
    {
        var best=float.MaxValue;
        foreach (var b in path)
        {
            var d=b-a;
            d.Y=0;
            var t=Math.Clamp(Vector3.Dot(Rock-a,d)/Math.Max(d.LengthSquared(),0.0001f),0,1);
            var point=Vector3.Lerp(a,b,t);
            if (Math.Abs(point.Y-Rock.Y)<6) best=Math.Min(best,Locator.Horizontal(point-Rock));
            a=b;
        }
        return best;
    }

    // Sample both polylines with the same walk transition rules as live movement.
    // Speeds are mounted medians in the local Pyros recording.
    internal static float TravelSeconds(Vector3 a,IReadOnlyList<Vector3> path,IReadOnlyList<NorthThreat> mobs,bool walking)
    {
        float seconds=0;
        foreach (var b in path)
        {
            var length=Locator.Horizontal(b-a);
            var count=Math.Max(1,(int)MathF.Ceiling(length));
            for (int i=0;i<count;i++)
            {
                var point=Vector3.Lerp(a,b,(i+0.5f)/count);
                var near=false;
                foreach (var mob in mobs)
                    if (QuietWalk.Near(point,mob,walking)) { near=true; break; }
                walking=near;
                seconds+=length/count/(near ? 3.235f : 8.73f);
            }
            a=b;
        }
        return seconds;
    }

    private bool ConsiderCorridor(Vector3 player,List<Vector3> path,long now,bool initial)
    {
        if (!North || leg!=Leg.Direct || Fighting || retreat || Defending || mechanic || guardTarget!=0 ||
            relocation || preciseDig || MakingSpace || DragonPass || exitingZone || path.Count==0 || postLabel==RunoutLabel) return false;
        var goal=path[^1];
        var ridge=initial && !Arrived(player,RidgeNorth) && Locator.Horizontal(goal-Rock)>10 &&
            RockDistance(player,path)<4.5f;
        if (!ridge)
        {
            // On the long return the pack is not loaded at the crystal. Compare once
            // on approach, before the first hearing circle, not on every scan.
            if (bypass!=null || hiveCompared || Threats==null ||
                player.X is <115 or >220 || goal.X is <60 or >230 ||
                !(player.Z is >=-555 and <=-463 && goal.Z>=-382 ||
                  player.Z is >=-388 and <=-190 && goal.Z<=-465) || Quiet.Mode?.Walking==null) return false;
            var mobs=RouteThreats(player,now);
            if (!mobs.Any(t=>t.Detection==Sense.Hawk && !t.Pursuing &&
                t.Position.X is >115 and <225 && t.Position.Z is >-475 and <-375)) return false;
            if (player.Z>-345 && !mobs.Any(t=>t.Detection==Sense.Hawk && !t.Pursuing &&
                t.Position.X is >135 and <195 && t.Position.Z is >-460 and <-423)) return false;
            hiveCompared=true;
        }
        var via=ridge ? RidgeNorth : HiveWest;
        var direct=new List<Vector3>(path);
        if (!initial && !ReleaseLeg()) return true;
        corridor=new(direct,via,ridge,now+1600);
        start=player;
        started=now;
        Status=ridge ? "预检北区石沿北侧路线。" : "比较蜂群直穿与西侧空地耗时。";
        QueryCorridor(player,via);
        return true;
    }

    private void QueryCorridor(Vector3 from,Vector3 to)
    {
        cancel=new();
        try { pending=mesh.Find(from,to,cancel.Token); }
        catch (Exception) { pending=Task.FromResult<List<Vector3>>([]); }
    }

    // Serialize both requests through the normal cancellation slot. A failed
    // optional leg returns the original route to all standard safety checks.
    private bool ContinueCorridor(Vector3 player,long now)
    {
        var plan=corridor!;
        if (pending is {IsCompleted:false} && now<plan.Until) return true;
        var part=now<plan.Until && pending is {IsCompletedSuccessfully:true} ? pending.Result : null;
        CancelQuery();
        pending=Task.FromResult(plan.Direct);
        var requested=plan.First==null ? plan.Via : plan.Direct[^1];
        if (part is not {Count:>0} || part.Any(v=>!float.IsFinite(v.LengthSquared())) ||
            Vector3.Distance(part[^1],requested)>1.5f || Vector3.Distance(player,start)>1.5f) return false;
        if (plan.First==null)
        {
            plan.First=new(part);
            QueryCorridor(part[^1],plan.Direct[^1]);
            return true;
        }
        var via=new List<Vector3>(plan.First);
        via.AddRange(Vector3.DistanceSquared(via[^1],part[0])<0.01f ? part.Skip(1) : part);
        var threats=RouteThreats(player,now);
        var check=new NorthAvoidance{CanWalk=Quiet.Mode?.Walking!=null};
        var directBlocked=!check.IsClear(player,plan.Direct,threats);
        var clear=check.IsClear(player,via,threats);
        var directTime=TravelSeconds(player,plan.Direct,threats,Quiet.Active);
        var viaTime=TravelSeconds(player,via,threats,Quiet.Active);
        bool use;
        if (plan.Ridge)
        {
            // Even if a distant target is blocked, keep the bend and let normal
            // live avoidance handle the obstruction after the ridge.
            var distance=Locator.Horizontal(player-Rock);
            use=RockDistance(player,via)>=Math.Min(5f,distance)-0.05f &&
                viaTime<directTime+20;
        }
        else use=clear && (directBlocked || viaTime+0.5f<directTime);
        if (use) pending=Task.FromResult(via);
        AvoidLog?.Invoke($"北区{(plan.Ridge ? "石沿" : "蜂群")} · 从 {player} 到 {requested} · 原路 {directTime:F1} 秒 绕行 {viaTime:F1} 秒 · 选择{(use ? "绕行" : "原路")}");
        return false;
    }
}
