using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    // Pyros #09. The ground component connects OUT of the raised shelf only.
    // Lip, Takeoff and Landing are on three verified ground polygons of z3fc.
    internal static readonly Vector3 Lip = new(-106.8f,759.89f,680.9f);
    internal static readonly Vector3 Takeoff = new(-97.5f,758.90f,684.4f);
    internal static readonly Vector3 Landing = new(-103.3f,762.43f,686.35f);
    private static readonly Vector3 Ninth = new(-105.5926f,762.684f,686.5082f);
    // #08 also sits above the mesh. Its southeast approach needs no jump.
    private static readonly Vector3 Eighth = new(-150.4335f,762.666f,451.7729f);
    internal static readonly Vector3 EightBase = new(-148.46f,760.75134f,453.1f);
    internal static readonly Vector3 Step18 = new(156.5f,753.42f,829.5f);
    internal static readonly Vector3 Top18 = new(156.5f,754.83f,835.25f);
    internal static readonly Vector3 Exit9 = new(-105,759.99f,679);
    private static readonly Vector3 Eighteen = new(157.0789f,754.6462f,841.5557f);
    private bool IsEighteen(Location p) => (p.Number==18 || postLabel=="本轮宝箱") && Vector3.Distance(p.World,Eighteen)<1.5f;
    private static bool OnEighteen(Vector3 p) => Vector3.Distance(p,Eighteen)<8.2f && p.Y>754 && p.Z>834;
    private Vector3 down;
    internal static Vector3 ReturnStart(Vector3 player) =>
        Vector3.Distance(player,Ninth)<5 && player.Y>761 ? Exit9 : OnEighteen(player) ? Step18 : player;

    private bool BeginDescent(Vector3 player,long now)
    {
        down=ReturnStart(player);
        if (down==player) return false;
        var nine=down==Exit9;
        if (mesh.Project(down) is not { } floor || Vector3.Distance(floor,down)>0.9f ||
            !nine && (mesh.Project(Top18) is not { } top || Vector3.Distance(top,Top18)>0.9f))
        { Stop("平台出口网格已变化，请手动下台。"); return true; }
        leg=Leg.Descend;
        since=now;
        endpoint=floor;
        mesh.Move(nine || player.Z<836 ? [floor] : [Top18,floor]);
        Status=nine ? "从 #09 北侧下台。" : "沿 #18 北侧高地原路下台。";
        return true;
    }

    private bool Descend(Vector3 player,long now)
    {
        if (endpoint.HasValue)
        {
            var path=mesh.Waypoints();
            if (path.Count>0 && !Owns(path)) { endpoint=null; Stop("下台路线已由其他任务接管。"); return true; }
            if (path.Count==0) endpoint=null;
        }
        if (Vector3.Distance(player,down)<1.8f && Math.Abs(player.Y-down.Y)<0.95f)
        {
            if (!ReleaseLeg()) return true;
            RouteLeg(player,Target!.Value.World,Leg.Direct,now);
        }
        else if (now-since>5500) Stop("下台超时，请手动离开平台。");
        return true;
    }

    private enum Leg { Direct, Lip, Check, Takeoff, Align, Cross, Finish, Eight, Step18, Descend, CampDrop, SnowWest, SnowNorth }
    private Leg leg;
    private long since;
    private bool jumped;
    public bool CheckAtLip => leg == Leg.Check;
    private bool IsEight(Location point) => (point.Number==8 || postLabel=="本轮宝箱") &&
        Vector3.Distance(point.World,Eighth)<1.5f;
    internal static bool AtEightBase(Vector3 player,Vector3 target) =>
        Vector3.Distance(target,Eighth)<1.5f && Vector3.Distance(player,EightBase)<0.85f &&
        Vector3.Distance(player,target)<=3.8f;
    private bool IsNine(Location point) => (point.Number==9 || postLabel=="本轮宝箱") &&
        Vector3.Distance(point.World,Ninth)<1.5f;

    private string LegName(Location p) => leg switch
    {
        Leg.SnowWest => "X21.0 Y27.0 石沿西侧",
        Leg.SnowNorth => "X21.0 Y27.0 石沿北侧",
        Leg.Lip => "#09 平台北侧",
        Leg.Takeoff => "#09 东侧起跳点",
        Leg.Step18 => "#18 北侧起跳点",
        Leg.Eight => "#08 东南侧近点",
        _ => Label(p)
    };

    private bool realignedNine;
    private static bool OnNinth(Vector3 p) =>
        p.Y is >=760.65f and <=763.8f && Locator.Horizontal(p-Ninth)<=7;

    private void BeginLedge(Vector3 player,long now)
    {
        realignedNine=false;
        if (postLabel!=null || Vector3.Distance(player,Takeoff)<2)
            RouteLeg(player,Takeoff,Leg.Takeoff,now);
        else
            RouteLeg(player,Lip,Leg.Lip,now);
    }

    private void RouteLeg(Vector3 player,Vector3 to,Leg next,long now)
    {
        if (mesh.Busy) { Stop("其他任务正在寻路，已停止。"); return; }
        leg=next;
        start=player;
        started=now;
        Status=next==Leg.Finish ? "已登上平台，正在接近目标。" : $"正在规划到{LegName(Target!.Value)}的路线。";
        if (Vector3.Distance(player,to)<0.75f && next is Leg.Lip or Leg.Takeoff or Leg.Step18) return;
        cancel=new();
        pending=mesh.Find(player,to,cancel.Token);
    }

    private bool ReleaseLeg()
    {
        retryAfter=null;
        if (endpoint.HasValue)
        {
            if (Owns(mesh.Waypoints())) mesh.Stop();
            endpoint=null;
        }
        if (!mesh.Busy) return true;
        Stop("路线被接管，已停止分段寻路。");
        return false;
    }

    private bool TickLedge(Vector3 player,long now)
    {
        if (leg is Leg.SnowWest or Leg.SnowNorth) return TickSnow(player,now);
        if (leg==Leg.CampDrop) return TickCampDrop(player,now);
        if (leg==Leg.Descend) return Descend(player,now);
        if (leg==Leg.Finish) return false;
        bool is18=IsEighteen(Target!.Value);
        var from=is18?Step18:Takeoff;
        var to=is18?Top18:Landing;
        var label=is18?"#18":"#09";
        if (leg==Leg.Eight)
        {
            if (!AtEightBase(player,Target!.Value.World)) return false;
            Stop("已到 #08 东南侧近点。");
            return true;
        }
        if (leg is Leg.Lip or Leg.Takeoff or Leg.Step18)
        {
            if (pending!=null) return false;
            var lip=leg==Leg.Lip;
            var distance=Vector3.Distance(player,lip?Lip:from);
            // A stopped #09 approach may finish a little short. The north bend is only
            // a waypoint. At takeoff, Alignment must still pass the tighter distance check.
            var stoppedTolerance=is18 ? 1.5f : lip ? 2f : 3f;
            if (distance>(lip?0.95f:0.8f) && (distance>stoppedTolerance || mesh.Busy)) return false;
            if (!ReleaseLeg()) return true;
            leg=lip?Leg.Check:Leg.Align;
            since=now;
            Status=lip?"已到 #09 北侧，准备绕向东侧。":$"已到 {label} 起跳点，核对平台高度。";
            return true;
        }
        if (leg==Leg.Check)
        {
            if (mesh.Busy || Vector3.Distance(player,Lip)>3) { Stop("位置已改变，已取消平台路线。"); return true; }
            if (now-since>=400) RouteLeg(player,Takeoff,Leg.Takeoff,now);
            return true;
        }
        if (leg==Leg.Align)
        {
            if (now-since<450) return true;
            var offset=Vector3.Distance(player,from);
            if (!is18 && (offset>1.5f || MathF.Abs(player.Y-from.Y)>0.8f))
            {
                if (mesh.Busy) { Stop("#09 起跳前路线已被接管。"); return true; }
                if (offset<=3 && !realignedNine)
                {
                    realignedNine=true;
                    RouteLeg(player,Takeoff,Leg.Takeoff,now);
                    return true;
                }
                Stop($"#09 偏离东侧起跳点 {offset:F1} 码，请重新接近。");
                return true;
            }
            // Never substitute a blind straight segment for an arbitrary partial path.
            if (mesh.Busy || jump==null || offset>1.5f ||
                mesh.Project(from) is not { } lower || !float.IsFinite(lower.LengthSquared()) || Vector3.Distance(lower,from)>0.8f)
            {
                Stop(is18 ? "#18 起跳位置或网格不符，请手动上平台。" : "#09 东侧起跳点不可用，请检查寻路状态和地面网格。");
                return true;
            }
            // Only #09 requires the non-walkable shelf. Keep the same tight 3D tolerance.
            var landing=is18 ? mesh.Project(to) : mesh.ProjectLanding(to);
            if (landing is not { } upper || !float.IsFinite(upper.LengthSquared()) || Vector3.Distance(upper,to)>0.8f)
            {
                Stop(is18 ? "#18 起跳位置或网格不符，请手动上平台。" :
                    $"#09 台面落点校验失败（{landing?.ToString() ?? "无网格"}），请手动上平台。");
                return true;
            }
            start=player;
            since=now;
            jumped=false;
            leg=Leg.Cross;
            endpoint=upper;
            mesh.Move([upper]);
            Status=$"尝试跳上 {label} 平台。";
            return true;
        }
        var elapsed=now-since;
        if (endpoint.HasValue)
        {
            var remaining=mesh.Waypoints();
            if (remaining.Count>0 && !Owns(remaining))
            { endpoint=null; Stop("路线已被接管，取消跳跃。"); return true; }
            if (remaining.Count==0) endpoint=null;
            else if (!jumped && elapsed<=600 && (elapsed>=180 || Locator.Horizontal(player-start)>0.4f)
                     && Vector3.Distance(player,from)<2.5f && player.Y<from.Y+1.1f)
                jumped=jump!();
            if (elapsed>1550 || (elapsed>600 && !jumped) || Vector3.Distance(player,to)<1.0f)
                if (!ReleaseLeg()) return true;
        }
        if (elapsed<1800) return true;
        if (!ReleaseLeg()) return true;
        if (is18 ? !OnEighteen(player) : !OnNinth(player))
        { Stop($"{label} 未能登上，请手动上平台后输入 /tz auto。"); return true; }
        if (Arrived(player,Target!.Value.World)) Stop($"已到 {label} 平台。");
        else RouteLeg(player,Target.Value.World,Leg.Finish,now);
        return true;
    }
}
