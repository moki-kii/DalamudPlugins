using System.Numerics;

namespace PyrosBunny.Core;

internal interface IGuardBattle
{
    bool Eligible(ulong id);
    float Reach {get;}
    void Fight(ulong id);
    void Release();
}

internal sealed partial class Survey
{
    internal IGuardBattle? GuardBattle {get;set;}
    internal Func<bool>? ClearGuard {get;set;}
    private long guardSince=-1, nextGuard, clearUntil, nextHit;
    private ulong fightingGuard;
    private readonly List<Vector3> triedDig=[];
    private bool alternate;
    private Vector3 digSpot;
    private readonly NorthAvoidance cover=new();

    private void ReleaseGuard()
    {
        if (fightingGuard!=0)
        {
            if (nav.Active) nav.Stop("");
            GuardBattle?.Release();
        }
        fightingGuard=0;
    }

    private void ResetGuard()
    {
        ReleaseGuard();
        guardSince=-1;
        nextGuard=clearUntil=nextHit=0;
        alternate=false;
        triedDig.Clear();
    }

    private void DigFailure(string message,long now)
    {
        if (hunt.North && loot!=null) SkipChest("本轮未能完成挖掘，放弃本箱",now);
        else End(message);
    }

    private void SkipChest(string reason,long now)
    {
        ReleaseGuard();
        phase=Phase.Off;
        lastUse=movingRequest=-1;
        loot!.SkipNorth(reason,now);
    }

    private bool Covers(Vector3 p,NorthThreat t)
    {
        var delta=p-t.Position;
        if (Math.Abs(delta.Y)>8) return false;
        var distance=Locator.Horizontal(delta);
        if (distance<=t.Contact) return true;
        if (distance>cover.DangerRadius(t)+0.6f) return false;
        return t.Detection!=Sense.Sight || !float.IsFinite(t.Yaw) ||
            NorthSenses.InCone(p,p,t)!=null;
    }

    private bool FindDigSpot(Vector3 player,Vector3 chest,IReadOnlyList<NorthThreat> mobs,long now)
    {
        if (triedDig.Count>=4 || !nav.CanAutoStart) return false;
        float angle=MathF.Atan2(player.Z-chest.Z,player.X-chest.X);
        for (int i=0;i<16;i++)
        {
            var a=angle+i*MathF.PI/8;
            var raw=chest+new Vector3(MathF.Cos(a),0,MathF.Sin(a))*2.9f;
            if (mobs.Any(t=>Covers(raw,t)) || triedDig.Any(p=>Locator.Horizontal(raw-p)<1)) continue;
            if (mesh.Project(raw) is not { } g || !float.IsFinite(g.LengthSquared()) ||
                Vector3.Distance(g,chest)>3.1f || Math.Abs(g.Y-chest.Y)>1 ||
                mobs.Any(t=>Covers(g,t)) || triedDig.Any(p=>Locator.Horizontal(g-p)<1)) continue;
            triedDig.Add(g);
            digSpot=g;
            alternate=true;
            if (Locator.Horizontal(g-player)<=0.5f && Math.Abs(g.Y-player.Y)<=1) Settle(player,now);
            else nav.DigFrom(player,g,now);
            Status="正在尝试从守箱怪视野外使用胡萝卜。";
            return true;
        }
        return false;
    }

    private bool WatchGuard(Vector3 player,long now,bool combat)
    {
        if (loot==null || !final || hunt.Locator.Candidates.Count!=1 ||
            phase is not (Phase.Guard or Phase.Travel or Phase.Settle)) return false;
        var chest=hunt.Locator.Candidates[0].World;
        if (phase!=Phase.Guard && (combat || Vector3.Distance(player,chest)>45 && nav.Active && !nav.WaitingOnThreat))
            return false;
        if (now<nextGuard && phase==Phase.Guard) return true;
        nextGuard=now+250;
        var mobs=nav.Threats?.Invoke() ?? [];
        cover.CanWalk=nav.Quiet.Mode?.Walking!=null;
        var blockers=mobs.Where(t=>Covers(chest,t)).ToArray();
        if (fightingGuard!=0)
        {
            if (now>=clearUntil || ClearGuard?.Invoke()!=true)
            { SkipChest("清怪超时或选项已关闭，放弃本箱",now); return true; }
            var live=mobs.FirstOrDefault(t=>t.Id==fightingGuard);
            if (live.Id!=0 && (combat || live.Pursuing || Covers(chest,live)))
                return FightGuard(player,chest,live,mobs,now);
            ReleaseGuard();
            if (combat) { SkipChest("目标丢失且仍在战斗，放弃本箱",now); return true; }
        }
        var waitUntilReturn = ClearGuard?.Invoke()!=true && nav.Timing?.Due!=null;
        var guardBuffer = waitUntilReturn ? nav.Timing!.ReturnBufferSeconds(player,now,true) ?? 0 : 0;
        if (alternate)
        {
            if (phase==Phase.Settle && !mobs.Any(t=>Covers(player,t))) return false;
            if (nav.Active && !combat && !mobs.Any(t=>Covers(digSpot,t)) &&
                (waitUntilReturn ? guardBuffer>0 : now-guardSince<30000)) return true;
            if (nav.Active) nav.Stop("");
            if (Vector3.Distance(player,chest)<=3.6f && !mobs.Any(t=>Covers(player,t)) && !combat)
            { Settle(player,now); return true; }
            alternate=false;
        }
        if (blockers.Length==0 && !combat)
        {
            if (phase!=Phase.Guard) return false;
            phase=Phase.Plan;
            Status="箱点已安全，重新接近宝箱。";
            return true;
        }
        if (phase!=Phase.Guard)
        {
            if (nav.Active) nav.Stop("");
            phase=Phase.Guard;
            if (guardSince<0) guardSince=now;
        }
        if (waitUntilReturn ? guardBuffer>0 : now-guardSince<30000)
        {
            if (!combat && !mesh.Busy && FindDigSpot(player,chest,mobs,now)) return true;
            Status=waitUntilReturn
                ? $"守箱怪挡路，持续等待转身或离开（距返程截止约 {guardBuffer} 秒）。"
                : $"守箱怪挡路，等待转身或离开（剩余 {30-(now-guardSince)/1000} 秒）。";
            return true;
        }
        if (!combat && clearUntil==0 && ClearGuard?.Invoke()==true && blockers.Length==1)
        {
            clearUntil=now+45000;
            return FightGuard(player,chest,blockers[0],mobs,now);
        }
        SkipChest(waitUntilReturn ? "守箱怪持续挡路且已到返程时间，放弃本箱" : "守箱怪持续挡路，放弃本箱",now);
        return true;
    }

    private bool FightGuard(Vector3 player,Vector3 chest,NorthThreat mob,IReadOnlyList<NorthThreat> mobs,long now)
    {
        if (GuardBattle==null || ride==null || mob.Id==0 || !GuardBattle.Eligible(mob.Id) ||
            Vector3.Distance(chest,mob.Position)>20 || Vector3.Distance(player,chest)>45 ||
            mobs.Any(t=>t.Id!=mob.Id && (t.Pursuing || Vector3.Distance(t.Position,mob.Position)<20+t.HitboxRadius ||
                Vector3.Distance(t.Position,player)<15+t.HitboxRadius)))
        { SkipChest("不满足单怪清理条件，放弃本箱",now); return true; }
        fightingGuard=mob.Id;
        Status="正在清理单只北兔守箱怪。";
        if (ride.Occupied || now<nextHit) return true;
        if (ride.Mounted)
        {
            ride.Dismount();
            nextHit=now+1500;
            return true;
        }
        if (Vector3.Distance(player,mob.Position)>GuardBattle.Reach+mob.HitboxRadius)
        {
            if (nav.CanAutoStart) nav.ApproachGuard(player,mob,now);
            nextHit=now+750;
            return true;
        }
        if (nav.Active) nav.Stop("");
        GuardBattle.Fight(mob.Id);
        nextHit=now+250;
        return true;
    }
}
