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
        AvoidLog?.Invoke($"北区{reason} · {t.NameId}/{t.Id:X} {t.Detection} {state} · 进战 {t.InCombat} 目标 {t.TargetId:X} · 玩家 {player} 判定点 {t.Position} · 距离 {Locator.Horizontal(player-t.Position):F1} 码");
    }
    internal void LogZone(string reason,NorthZone z,Vector3 player,long now)
    {
        if (LogDue(reason,z.CasterId,now))
            AvoidLog?.Invoke($"北区{reason} · {z.NameId}/{z.CasterId:X} 技能 {z.ActionId} 目标 {z.TargetId:X} · 玩家 {player} 范围中心 {z.Center}");
    }
    private List<Vector3>? heldPath;
    private bool exitingZone;
    internal bool ExitingZone=>Active && exitingZone;

    internal void ExitZone(Vector3 player,Vector3 point,long now)
    {
        Begin(new(0,point),player,now,true,zoneExit:true);
        if (Active) exitingZone=relocation=preciseDig=true;
    }
}

internal sealed partial class Survey
{
    private bool dodgingZone;
    private long nextDodge;
    private Vector3? lastExit;

    private bool DodgeZone(Vector3 player,long now)
    {
        if (nav.Zones==null) return false;
        var zones=nav.Zones();
        if (!zones.Any(z=>z.Contains(player)))
        {
            if (!dodgingZone) return false;
            if (nav.ExitingZone && zones.Count!=0) return true;
            if (nav.ExitingZone) nav.Stop("");
            dodgingZone=false;
            lastExit=null;
            if (phase is Phase.Travel or Phase.Relocating or Phase.Select or Phase.Reposition or Phase.Settle)
            {
                if (hunt.Locator.Samples.Count==0) Settle(player,now);
                else phase=Phase.Plan;
            }
            return false;
        }
        if (nav.ExitingZone) return true;
        nav.LogZone("圈内闪避",zones.First(z=>z.Contains(player)),player,now);
        if (nav.Active) nav.Stop("");
        dodgingZone=true;
        Status="躲避野怪范围攻击…";
        if (mesh.Busy || now<nextDodge) return true;
        nextDodge=now+200;
        var mobs=(nav.Threats?.Invoke() ?? []).Where(t=>!t.Pursuing).ToArray();
        var avoidance=new NorthAvoidance();
        Vector3? fallback=null;
        // Defer mesh IPC until after inexpensive geometry checks.
        var projections=0;
        for (int distance=4;distance<=15 && projections<24;distance++)
        for (int i=0;i<16 && projections<24;i++)
        {
            var angle=i*MathF.PI/8;
            var point=player+distance*new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));
            if (zones.Any(z=>z.Contains(point)) || NorthZone.Blocked(player,[point],zones) ||
                fallback!=null && !avoidance.IsClear(player,[point],mobs)) continue;
            projections++;
            if (mesh.Project(point) is not { } floor ||
                !float.IsFinite(floor.LengthSquared()) || Vector3.DistanceSquared(point,floor)>4 ||
                floor.Z>=0 || Navigation.Arrived(player,floor) ||
                lastExit is { } last && Vector3.DistanceSquared(last,floor)<2 ||
                NorthZone.Blocked(player,[floor],zones)) continue;
            fallback??=floor;
            if (!avoidance.IsClear(player,[floor],mobs)) continue;
            lastExit=floor;
            nav.ExitZone(player,floor,now);
            return true;
        }
        // If every reachable direction risks aggro, getting out of the telegraph comes first.
        if (fallback is { } exit)
        {
            lastExit=exit;
            nav.ExitZone(player,exit,now);
        }
        return true;
    }
}
