using System.Numerics;

namespace PyrosBunny.Core;

// The client exposes a default position, not a reliable "leashing" flag.
// Require recent combat and progress toward home, never infer it from an empty target alone.
internal sealed class NorthTraffic
{
    private sealed class Track(uint name, Vector3 position, long now)
    {
        internal readonly uint Name=name;
        internal Vector3 Last=position;
        internal Vector3? Calm;
        internal long Seen=now, Sample=now, Combat=-30000, Closing=-30000;
        internal float Speed;
        internal long LastSelf=-30000;
        internal bool Ignored;
    }
    private readonly Dictionary<ulong,Track> tracks=[];
    private long sweep;
    public NorthThreat? Observe(NorthThreat mob, Vector3 origin, long now)
    {
        if (now>=sweep)
        {
            foreach (var id in tracks.Where(p=>now-p.Value.Seen>3000).Select(p=>p.Key).ToArray()) tracks.Remove(id);
            sweep=now+5000;
        }
        var pos=mob.Position;
        if (!tracks.TryGetValue(mob.Id,out var t) || t.Name!=mob.NameId || now-t.Seen>2000)
            tracks[mob.Id]=t=new(mob.NameId,pos,now);
        t.Seen=now;
        if (mob.InCombat || mob.Pursuing)
        {
            t.Combat=t.Sample=now;
            t.Last=pos;
            t.Closing=-30000;
            // No object-table lookup: a distant player, pet or unresolved target
            // must not turn a claimed mob back into a proximity obstacle.
            if (mob.Pursuing) t.LastSelf=now;
            else if (mob.TargetId is not (0 or 0xE0000000)) t.LastSelf=-30000;
            t.Ignored=!mob.Pursuing && now-t.LastSelf>600;
            return t.Ignored ? null : mob with { Pursuing=true };
        }
        t.LastSelf=-30000;
        if (now-t.Combat>20000)
        {
            t.Calm=t.Last=pos;
            t.Sample=now;
            return mob;
        }
        var home=origin!=default && float.IsFinite(origin.LengthSquared()) &&
            Math.Abs(origin.Y-pos.Y)<60 && Locator.Horizontal(origin-pos)<250 ? origin : t.Calm;
        // Brief combat-flag flicker must not force a detour. Never suppress
        // an imminent hearing reset near a known home.
        var settling=t.Ignored && now-t.Combat<300;
        if (home is not { } h) return settling ? null : mob;
        float left=Locator.Horizontal(h-pos);
        if (left<=1.5f)
        {
            if (mob.Hearing && now-t.Closing<=400)
                return mob with { Position=h, Returning=true };
            t.Combat=-30000;
            t.Calm=pos;
            return mob;
        }
        if (now-t.Sample>=100)
        {
            var gain=Locator.Horizontal(h-t.Last)-left;
            t.Speed=gain*1000/(now-t.Sample);
            if (t.Speed>=2) t.Closing=now;
            else if (gain < -0.2f) t.Closing=-30000;
            t.Last=pos;
            t.Sample=now;
        }
        if (now-t.Closing>400)
            return settling && (!mob.Hearing || left>28f) ? null : mob;
        if (mob.Detection==Sense.Sight) return null;
        if (!mob.Hearing) return mob;
        // QuietWalk adds its normal mounted approach margin around the arrival point.
        return left<=Math.Clamp(t.Speed*1.5f,12f,28f) ? mob with { Position=h, Returning=true } : null;
    }
}

internal readonly record struct NorthZone(Vector3 Center, int Shape, float Radius, float Width, float Yaw,
    uint NameId=0, uint ActionId=0, ulong CasterId=0, ulong TargetId=0)
{
    public bool Contains(Vector3 p)
    {
        var d=p-Center;
        if (Math.Abs(d.Y)>8) return false;
        var forward=d.X*MathF.Sin(Yaw)+d.Z*MathF.Cos(Yaw);
        return Shape switch
        {
            4 or 12 => forward>=-1.5f && forward<=Radius+1.5f &&
                Math.Abs(d.X*MathF.Cos(Yaw)-d.Z*MathF.Sin(Yaw))<=Width/2+1.5f,
            3 => Locator.Horizontal(d)<=Radius+1.5f && forward+1.5f>=0.45f*Locator.Horizontal(d),
            _ => Locator.Horizontal(d)<=Radius+1.5f
        };
    }

    // Check the next second or so, including the interior of long mesh segments.
    public static bool Blocked(Vector3 from,IReadOnlyList<Vector3> path,IReadOnlyList<NorthZone> zones)
        => BlockingZone(from,path,zones)!=null;

    public static NorthZone? BlockingZone(Vector3 from,IReadOnlyList<Vector3> path,IReadOnlyList<NorthZone> zones)
    {
        foreach (var zone in zones)
        {
            var a=from;
            var remaining=16f;
            var inside=zone.Contains(a);
            foreach (var b in path)
            {
                var len=Vector3.Distance(a,b);
                if (len<0.001f) continue;
                var reach=Math.Min(len,remaining);
                var count=(int)Math.Ceiling(reach*2);
                for (int i=1;i<=count;i++)
                {
                    var p=Vector3.Lerp(a,b,reach*i/(count*len));
                    if (!zone.Contains(p)) inside=false;
                    else if (!inside) return zone;
                }
                remaining-=reach;
                if (remaining<=0) break;
                a=b;
            }
            if (inside) return zone;
        }
        return null;
    }
}

internal sealed partial class Navigation
{
    internal Func<IReadOnlyList<NorthZone>>? Zones { get; set; }
    internal Action<string>? AvoidLog {get;set;}
    private readonly Dictionary<(string,ulong),long> lastAvoid=[];
    private bool LogDue(string reason,ulong id,long now)
    {
        if (AvoidLog==null) return false;
        if (lastAvoid.TryGetValue((reason,id),out var last) && now-last<3000) return false;
        if (lastAvoid.Count>=128) lastAvoid.Clear();
        lastAvoid[(reason,id)]=now;
        return true;
    }
    internal void LogAvoid(string reason,NorthThreat t,Vector3 player,long now)
    {
        if (!LogDue(reason,t.Id,now)) return;
        var state=t.Pursuing ? "追我" : t.Returning ? "回位预警" : "普通感知";
        AvoidLog?.Invoke($"北区{reason} · {t.NameId}/{t.Id:X} {t.Detection} {state} · 进战 {t.InCombat} 目标 {t.TargetId:X} · 玩家 {player} 判定点 {t.Position} · 距离 {Locator.Horizontal(player-t.Position):F1} 码 · 朝向 {t.Yaw:F3} rad");
    }
    internal void LogZone(string reason,NorthZone z,Vector3 player,long now)
    {
        if (LogDue(reason,z.CasterId,now))
            AvoidLog?.Invoke($"北区{reason} · {z.NameId}/{z.CasterId:X} 技能 {z.ActionId} 目标 {z.TargetId:X} · 玩家 {player} 范围中心 {z.Center}");
    }
    private List<Vector3>? heldPath;
    private bool exitingZone,precaution;
    internal bool ExitingZone=>Active && exitingZone;

    // Survive Stop/Begin between the precautionary step and the following leg.
    private readonly Dictionary<ulong,(Vector3 At,long Until)> turnMemory=new();
    internal void RememberTurn(NorthThreat mob,long now) =>
        turnMemory[mob.Id]=(mob.Position,now+15000);
    internal void ClearTurns()=>turnMemory.Clear();

    internal IReadOnlyList<NorthThreat> ApplyTurns(Vector3 player,IReadOnlyList<NorthThreat> mobs,long now)
    {
        if (turnMemory.Count==0) return mobs;
        foreach (var (id,entry) in turnMemory.ToArray())
        {
            var live=mobs.FirstOrDefault(t=>t.Id==id);
            if (entry.Until<=now || live.Id!=0 && (live.Pursuing || live.InCombat || live.Returning ||
                live.Detection!=Sense.Sight || Locator.Horizontal(live.Position-entry.At)>=5 &&
                Locator.Horizontal(live.Position-player)>live.HitboxRadius+10))
                turnMemory.Remove(id);
        }
        if (turnMemory.Count==0) return mobs;
        return mobs.Select(t=>turnMemory.ContainsKey(t.Id) ? t with {TurnBuffer=true} : t).ToArray();
    }

    internal bool HeldForZone=>heldPath!=null;
    internal NorthZone? HeldZone(Vector3 player,IReadOnlyList<NorthZone> zones) =>
        retreat && heldPath!=null ? NorthZone.BlockingZone(player,heldPath,zones) : null;

    internal Vector3 TravelDirection(Vector3 player)
    {
        if (Active)
        {
            var path=heldPath ?? mesh.Waypoints();
            foreach (var v in path)
                if (Locator.Horizontal(v-player)>2) return Heading(v-player);
            if (Target is { } goal) return Heading(goal.World-player);
        }
        return default;
    }

    internal void ExitZone(Vector3 player,Vector3 point,long now,bool cautious=false)
    {
        Begin(new(0,point),player,now,true,zoneExit:true);
        if (Active) { exitingZone=relocation=preciseDig=true; precaution=cautious; }
    }
}

internal sealed partial class Survey
{
    private bool dodgingZone;
    private long nextDodge;
    private Vector3? lastExit;

    private Vector3 dodgeHeading;
    private long turnAfter;
    private bool turnStep;
    private NorthThreat turningMob;
    private Vector3 turnStart;

    private bool AvoidTurn(Vector3 player,long now,IReadOnlyList<NorthZone> zones)
    {
        if (now<turnAfter || nav.Threats==null || fightingGuard!=0 ||
            !(nav.WaitingOnThreat || nav.HeldForZone && !nav.Escaping || !nav.Active && (phase==Phase.Guard || !final && phase==Phase.Settle)) || mesh.Busy) return false;
        var mobs=nav.ApplyTurns(player,nav.Threats(),now);
        if (mobs.Any(t=>t.Pursuing)) return false;
        var avoid=new NorthAvoidance();
        var close=mobs.Where(t=>t.Detection==Sense.Sight && !t.Returning && !t.InCombat &&
            Math.Abs(player.Y-t.Position.Y)<6 && Locator.Horizontal(player-t.Position)<t.HitboxRadius+5)
            .OrderBy(t=>Locator.Horizontal(player-t.Position)).FirstOrDefault();
        if (close.Id==0) return false;
        turnAfter=now+1200;
        var away=player-close.Position;
        var angle=MathF.Atan2(away.Z,away.X);
        foreach (var i in new[]{0,1,-1,2,-2,3,-3})
        {
            var a=angle+i*MathF.PI/8;
            var raw=player+6*new Vector3(MathF.Cos(a),0,MathF.Sin(a));
            if (mesh.Project(raw) is not { } floor || !float.IsFinite(floor.LengthSquared()) ||
                Vector3.DistanceSquared(floor,raw)>4 || floor.Z>=0 ||
                Locator.Horizontal(floor-close.Position)<Locator.Horizontal(away)+3 ||
                NorthZone.Blocked(player,[floor],zones) || !avoid.IsClear(player,[floor],mobs)) continue;
            nav.LogAvoid("等待时远离视觉怪",close,player,now);
            if (nav.Active) nav.Stop("");
            nav.ExitZone(player,floor,now,true);
            turningMob=close;
            turnStart=player;
            turnStep=dodgingZone=true;
            Status="等待时远离近身视觉怪。";
            return true;
        }
        return false;
    }

    private bool DodgeZone(Vector3 player,long now,bool combat)
    {
        if (turnStep && !nav.ExitingZone && Locator.Horizontal(player-turnStart)>=2 &&
            Locator.Horizontal(player-turningMob.Position)>Locator.Horizontal(turnStart-turningMob.Position))
            nav.RememberTurn(turningMob,now);
        var zones=nav.Zones?.Invoke() ?? [];
        var bunny=zones.Count>0 ? nav.Bunny?.Invoke() : null;
        var inside=zones.Any(z=>z.Contains(player));
        var lagging=bunny is { } b && zones.Any(z=>z.Contains(b));
        var ahead=nav.HeldZone(player,zones);
        if (!inside && !lagging && ahead==null)
        {
            if (!dodgingZone) return !combat && AvoidTurn(player,now,zones);
            if (nav.ExitingZone && (turnStep || zones.Count!=0 || phase==Phase.Retreat)) return true;
            if (nav.ExitingZone) nav.Stop("");
            dodgingZone=turnStep=false;
            lastExit=null;
            dodgeHeading=default;
            if (phase is Phase.Travel or Phase.Relocating or Phase.Select or Phase.Reposition or Phase.Settle)
            {
                if (hunt.Locator.Samples.Count==0) Settle(player,now);
                else phase=Phase.Plan;
            }
            return false;
        }
        if (nav.ExitingZone && !turnStep) return true;
        var escaping=phase==Phase.Retreat || nav.Escaping || combat;
        var heading=nav.TravelDirection(player);
        // Keep an already safe moving leg. Navigation checks the live polyline every tick.
        if (nav.IsMoving && !turnStep && (escaping || lagging) && heading!=default &&
            !NorthZone.Blocked(player,mesh.Waypoints(),zones) &&
            (!lagging || inside || Vector3.Dot(heading,player-bunny!.Value)>0))
        {
            Status="保持移动，带兔子离开范围攻击。";
            return true;
        }
        if (heading==default || turnStep) heading=dodgeHeading;
        if (!inside && lagging && (heading==default || Vector3.Dot(heading,player-bunny!.Value)<=0))
            heading=player-bunny!.Value;
        heading.Y=0;
        if (heading.LengthSquared()<0.01f) heading=Vector3.UnitX;
        heading=Vector3.Normalize(heading);
        var danger=ahead ?? zones.First(z=>z.Contains(player) || bunny is { } pos && z.Contains(pos));
        nav.LogZone(lagging ? "带兔离圈" : "圈内闪避",danger,player,now);
        if (nav.Active)
        {
            nav.PauseRunout(player);
            nav.Stop("");
        }
        dodgingZone=true;
        turnStep=false;
        dodgeHeading=heading;
        Status=lagging ? "带幸福兔离开范围攻击…" : "躲避野怪范围攻击…";
        if (mesh.Busy || now<nextDodge) return true;
        nextDodge=now+200;
        var mobs=(nav.Threats?.Invoke() ?? []).Where(t=>!t.Pursuing).ToArray();
        var avoidance=new NorthAvoidance();
        Vector3? fallback=null;
        var projections=0;
        var found=false;
        var baseAngle=MathF.Atan2(heading.Z,heading.X);
        // Try the forward half first during escape, then side and rear if necessary.
        var preferForward=escaping || lagging;
        for (int pass=0;pass<2 && !found && projections<24;pass++)
        for (int distance=pass==0 && preferForward ? 7 : 4;distance<=15 && !found && projections<24;distance++)
        for (int i=0;i<16 && projections<24;i++)
        {
            var offset=(i+1)/2*(i%2==0 ? -1 : 1);
            if ((pass==0)!=(preferForward && Math.Abs(offset)<=3)) continue;
            var angle=baseAngle+offset*MathF.PI/8;
            var point=player+distance*new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));
            if (zones.Any(z=>z.Contains(point)) || NorthZone.Blocked(player,[point],zones) ||
                fallback!=null && !avoidance.IsClear(player,[point],mobs)) continue;
            projections++;
            if (mesh.Project(point) is not { } floor ||
                !float.IsFinite(floor.LengthSquared()) || Vector3.DistanceSquared(point,floor)>4 ||
                floor.Z>=0 || Navigation.Arrived(player,floor) ||
                lastExit is { } last && Vector3.DistanceSquared(last,floor)<2 ||
                zones.Any(z=>z.Contains(floor)) || NorthZone.Blocked(player,[floor],zones)) continue;
            fallback??=floor;
            if (!avoidance.IsClear(player,[floor],mobs)) continue;
            fallback=floor;
            found=true;
            break;
        }
        if (fallback is { } exit)
        {
            lastExit=exit;
            dodgeHeading=exit-player;
            nav.ExitZone(player,exit,now);
        }
        return true;
    }
}
