using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Survey
{
    private readonly Dictionary<ulong,Vector3> origins=new();
    private long escapeAt,calmSince=-1,nextEscape,scanEscape;
    private int legs;
    public Action<string>? ChaseLog {get;set;}
    private Vector3 lastScanPlayer;
    private long lastScanTime;
    private float scanSpeed;
    private void ResetEscape()
    {
        origins.Clear();
        nav.ResetRunout();
        legs=0;
        escapeAt=nextEscape=scanEscape=0;
        calmSince=-1;
    }

    // The offset can be restored while the ordinary nearby-player avoidance is
    // retreating, guarding a dig spot, taking cover from a zone, or starting a
    // west transit. Those strategies are owned by the surface path only. Drop
    // their transient state and let Plan start straight travel to the target.
    private void ResumeYAxisTravel(Vector3 player,long now)
    {
        if (!nav.YAxisTravel || !hunt.North) return;
        var retreating=phase==Phase.Retreat;
        var guarding=phase==Phase.Guard;
        var transiting=phase==Phase.Transit && !sentWest;
        var dodging=dodgingZone || turnStep;
        if (!retreating && !guarding && !transiting && !dodging) return;
        if (transiting)
        {
            triedWest=true;
            outbound=null;
            departed=false;
        }
        if (nav.Active) nav.Stop("");
        ResetGuard();
        ResetEscape();
        movingRequest=-1;
        dodgingZone=turnStep=false;
        turningMob=default;
        dodgeHeading=default;
        nextDodge=turnAfter=0;
        lastExit=null;
        nav.ClearTurns();
        nav.ConsumeYAxisReplan();
        if (hunt.Locator.Samples.Count==0) Settle(player,now);
        else
        {
            phase=Phase.Plan;
            Status="已切换为 Y 轴偏移，恢复直线寻路。";
        }
    }

    // Only called in a guided survey. FATE combat and post-discovery loot own their own states.
    private bool Escape(Vector3 player,long now,bool combat)
    {
        if (nav.Threats==null || fightingGuard!=0) return false;
        if (!combat && phase!=Phase.Retreat && now<scanEscape) return false;
        scanEscape=now+150;
        var elapsed=now-lastScanTime;
        if (elapsed>=80)
        {
            scanSpeed=lastScanTime>0 && elapsed<=1000 ? Locator.Horizontal(player-lastScanPlayer)*1000/elapsed : -1;
            lastScanPlayer=player;
            lastScanTime=now;
        }
        var mobs=nav.Threats();
        var chasing=mobs.Where(t=>t.Pursuing).ToArray();
        if (phase!=Phase.Retreat)
        {
            if (chasing.Length==0) return false;
            ResetEscape();
            escapeAt=now;
            movingRequest=-1;
            alternate=false;
            phase=Phase.Retreat;
        }
        foreach (var t in chasing)
            if (origins.TryAdd(t.Id,t.Position))
            {
                var offset=player-t.Position;
                var angle=MathF.Atan2(offset.X,offset.Z)-t.Yaw;
                var degrees=MathF.Acos(Math.Clamp(MathF.Cos(angle),-1,1))*180/MathF.PI;
                ChaseLog?.Invoke($"新增追兵 {t.NameId} {t.Detection} · 玩家 {player} · 怪物 {t.Position} · 边缘距离 {Locator.Horizontal(offset)-t.HitboxRadius:F1} · 朝向 {t.Yaw:F2} rad · 偏角 {degrees:F1}° · 静步 {nav.Quiet.Mode?.Walking} · 速度 {(scanSpeed<0 ? "未知" : $"{scanSpeed:F1} 码/秒")}");
            }
        if (!combat && chasing.Length==0)
        {
            if (calmSince<0) calmSince=now;
            if (now-calmSince<2000) { Status="北兔撤离，保持移动确认连续脱战 2 秒。"; return true; }
            if (nav.Active) nav.Stop("");
            ResetEscape();
            guardSince=-1;
            if (hunt.Locator.Samples.Count==0) Settle(player,now);
            else { phase=Phase.Plan; Status="已稳定脱战，保留测量结果重新规划。"; }
            return true;
        }
        calmSince=-1;
        if (now-escapeAt>=120000 && !nav.ExtendingWest && loot!=null)
        { SkipChest("持续追击超过 2 分钟，放弃本箱",now); return true; }
        var origin=chasing.Length==0 ? origins.Values.FirstOrDefault(player) :
            origins[chasing.MinBy(t=>Locator.Horizontal(t.Position-player)).Id];
        if (nav.Active && !nav.Escaping)
        {
            if (nav.HeadingToShard || !nav.KeepEscape(player,mobs)) nav.Stop("");
            else legs=1;
        }
        if (!nav.Active && now>=nextEscape)
        {
            if (nav.PlanRunout(player,now,mobs,origin))
            {
                legs++;
                nextEscape=now+250;
            }
            else nextEscape=now+250;
        }
        else if (nav.Active && nav.Escaping && nav.IsMoving)
            nextEscape=0;
        var cast=chasing.FirstOrDefault(t=>t.Cast!=0).Cast;
        Status=$"北兔撤离 · 追兵 {chasing.Length} · 距引怪点 {MathF.Floor(Locator.Horizontal(player-origin)/10)*10:F0}+ 码 · 第 {legs} 段 · {nav.EscapeLeg}" +
            (cast!=0 ? $" · 读条 {cast}" : "") + (nav.Active ? "" : " · 正在寻找安全路线");
        return true;
    }
}

internal sealed partial class Navigation
{
    private const string EscapeLabel="北兔撤离";
    public Func<Vector3?>? Bunny {get;set;}
    public bool Escaping=>retreat;
    private int escapeChoice;
    private long lastEscapePlan=-10000;
    private Vector3 retreatFailedAt, lastEscapeDir;
    private readonly List<Vector3> retreatFailed=[];
    private bool emergencyRetreat;

    private bool AcceptPartialRetreat(Vector3 player, List<Vector3>? path, Vector3 requested,long now)
    {
        if (!retreat || !North || path is not { Count: >0 } || Arrived(path[^1], requested)) return false;
        if (shortExit || RepeatedEnd(path[^1],now)) return false;
        if (Math.Abs(path[^1].Y-requested.Y)>4f || Locator.Horizontal(path[^1]-player)<4f) return false;
        if (Threats!=null)
        {
            var threats=RunoutThreats(Threats());
            avoidance.CanWalk=false;
            if (!EscapePath(player, path, threats)) return false;
        }
        Target=new(0, path[^1]);
        return true;
    }

    private void RecordRetreatFailure(Vector3 player, Vector3 goal)
    {
        if (Locator.Horizontal(player-retreatFailedAt)>=4f)
        {
            retreatFailed.Clear();
            retreatFailedAt=player;
        }
        if (!retreatFailed.Any(p=>Vector3.DistanceSquared(p,goal)<4)) retreatFailed.Add(goal);
    }
    internal static bool InCast(NorthThreat mob,Vector3 p)
    {
        var d=p-mob.Position;
        if (!mob.Pursuing || mob.Cast==0 || mob.Length<=0 || Math.Abs(d.Y)>8) return false;
        var along=d.X*MathF.Sin(mob.Yaw)+d.Z*MathF.Cos(mob.Yaw);
        return mob.Shape switch
        {
            4 or 12 => along>=-1 && along<=mob.Length+mob.HitboxRadius+1 &&
                MathF.Abs(d.X*MathF.Cos(mob.Yaw)-d.Z*MathF.Sin(mob.Yaw))<=mob.Width/2+1.5f,
            3 => Locator.Horizontal(d)<=mob.Length+mob.HitboxRadius+1 && along>=0.45f*Locator.Horizontal(d),
            2 or 5 => Locator.Horizontal(d)<=mob.Length+mob.HitboxRadius+1,
            _=>false
        };
    }

    private float Score(Vector3 player,Vector3 point,IReadOnlyList<NorthThreat> threats,Vector3? bunny,Vector3? origin)
    {
        var step=point-player;
        step.Y=0;
        if (step.LengthSquared()<0.01f) return float.NegativeInfinity;
        var dir=Vector3.Normalize(step);
        float score=origin is { } o ? Math.Min(175,Locator.Horizontal(point-o))-Math.Min(175,Locator.Horizontal(player-o)) : 0;
        if (lastEscapeDir.LengthSquared()>0.5f)
            score+=18f*Vector3.Dot(dir,lastEscapeDir);
        foreach(var t in threats)
        {
            if (!t.Pursuing || t.Shape is 2 or 5) continue;
            if (InCast(t,player+dir*7)) score-=150;
            if (bunny is { } b && InCast(t,b+dir*6)) score-=180;
        }
        return score;
    }

    private bool EscapePath(Vector3 player,IReadOnlyList<Vector3> path,IReadOnlyList<NorthThreat> threats)
    {
        if (emergencyRetreat)
        {
            if (!avoidance.EmergencyClear(player,path,threats,continuing:false)) return false;
        }
        else if (!avoidance.EvacuationClear(player,path,threats)) return false;
        var to=path.FirstOrDefault(p=>Locator.Horizontal(p-player)>1,path[^1]);
        return Score(player,to,threats,Bunny?.Invoke(),null)>-100;
    }

    private bool EscapeStillSafe(Vector3 player,IReadOnlyList<Vector3> path,IReadOnlyList<NorthThreat> threats)
    {
        if (emergencyRetreat)
        {
            if (!avoidance.EmergencyClear(player,path,threats,continuing:true)) return false;
        }
        else if (!avoidance.EvacuationSafeToContinue(player,path,threats)) return false;
        var to=path.FirstOrDefault(p=>Locator.Horizontal(p-player)>1,path[^1]);
        return Score(player,to,threats,Bunny?.Invoke(),null)>-100;
    }

    public bool KeepEscape(Vector3 player,IReadOnlyList<NorthThreat> threats)
    {
        if (!IsMoving || !Active) return false;
        var path=mesh.Waypoints();
        // Only carry a short, already safe leg into a chase. Long treasure
        // routes are replaced immediately with a dedicated escape destination.
        if (path.Count==0 || Locator.Horizontal(path[^1]-player)>40) return false;
        avoidance.CanWalk=false;
        emergencyRetreat=false;
        if (!Owns(path) || !EscapePath(player,path,RunoutThreats(threats))) return false;
        Quiet.Release();
        EscapeLeg="沿当前短路线拉开距离";
        retreat=true;
        var step=path[^1]-player;
        step.Y=0;
        if (step.LengthSquared()>1f) lastEscapeDir=Vector3.Normalize(step);
        return true;
    }

    public bool TryRetreat(Vector3 player,long now,IReadOnlyList<NorthThreat>? snapshot=null,Vector3? origin=null)
    {
        if (!North || Threats==null || !hunt.Guided || Active || !CanAutoStart) return false;
        var threats=RunoutThreats(snapshot??Threats());
        var bunny=Bunny?.Invoke();
        avoidance.CanWalk=false;
        if (now-lastEscapePlan>5000 || Locator.Horizontal(player-retreatFailedAt)>=4f)
        {
            escapeChoice=0;
            retreatFailed.Clear();
            retreatFailedAt=player;
            if (now-lastEscapePlan>5000) lastEscapeDir=default;
        }
        lastEscapePlan=now;
        var candidates=new List<(Vector3 Point, bool Emergency)>(16);
        emergencyRetreat=false;
        foreach (int radius in new[]{72,48,32,18})
        {
            var options=avoidance.RetreatPoints(player,radius,threats)
                .Select((p,i)=>(p,score:Score(player,p,threats,bunny,origin)-i*0.8f))
                .Where(x=>x.score>-100).OrderByDescending(x=>x.score).Take(3).ToArray();
            foreach (var option in options)
            {
                var p=option.p;
                if (mesh.Project(p) is not { } g || g.Z>=0 || Vector3.DistanceSquared(p,g)>36 ||
                    !EscapePath(player,[g],threats)) continue;
                if (rejectedExits.Any(f=>f.Until>now && Vector3.DistanceSquared(f.Point,g)<16) ||
                    retreatFailed.Any(f=>Vector3.DistanceSquared(f,g)<4) ||
                    candidates.Any(c=>Vector3.DistanceSquared(c.Point,g)<4)) continue;
                candidates.Add((g,false));
            }
        }
        // If completely boxed in by bystander rings, allow emergency breakout that stays
        // outside every monster's body contact circle while decisively moving away from pursuers.
        if (candidates.Count==0)
        {
            foreach (int radius in new[]{48,32,18})
            {
                var options=avoidance.EmergencyRetreatPoints(player,radius,threats)
                    .Select((p,i)=>(p,score:Score(player,p,threats,bunny,origin)-i*0.8f))
                    .Where(x=>x.score>-100).OrderByDescending(x=>x.score).Take(3).ToArray();
                foreach (var option in options)
                {
                    var p=option.p;
                    if (mesh.Project(p) is not { } g || g.Z>=0 || Vector3.DistanceSquared(p,g)>36) continue;
                    if (rejectedExits.Any(f=>f.Until>now && Vector3.DistanceSquared(f.Point,g)<16) ||
                        retreatFailed.Any(f=>Vector3.DistanceSquared(f,g)<4) ||
                        candidates.Any(c=>Vector3.DistanceSquared(c.Point,g)<4)) continue;
                    candidates.Add((g,true));
                }
            }
        }
        if (candidates.Count==0 && retreatFailed.Count>0)
        {
            retreatFailed.Clear();
            return false;
        }
        for (int i=0;i<candidates.Count;i++)
        {
            var (g,isEmergency)=candidates[(i+escapeChoice)%candidates.Count];
            Begin(new(0,g),player,now,true,EscapeLabel);
            retreat=Active;
            emergencyRetreat=Active && isEmergency;
            if (!Active) continue;
            var step=g-player;
            step.Y=0;
            if (step.LengthSquared()>1f) lastEscapeDir=Vector3.Normalize(step);
            escapeChoice++;
            return true;
        }
        return false;
    }
}
