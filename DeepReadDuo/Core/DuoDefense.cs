namespace DeepReadDuo.Core;

public enum DefenseTarget { Self, Partner, Boss }
public enum Incoming { None, Group, Self, Partner, SelfLow, PartnerLow, DutyOnly }
public readonly record struct DefenseAction(uint Id, DefenseTarget Target, string Label);

public static class DuoDefense
{
    public static Incoming Detect(ObservedTarget boss, ObservedPlayer me, ObservedPlayer ally, ArenaFrame? frame, bool dutyRampart=false, bool delayShared=false)
    {
        var hit=Forecast(boss,me,ally,frame,delayShared ? 2.1f : 3.5f);
        if (hit!=Incoming.None) return hit;
        if (DuoBattle.Hp(me)<=.55) return Incoming.SelfLow;
        if (DuoBattle.Hp(ally)<=.55) return Incoming.PartnerLow;
        if (dutyRampart && DuoBattle.Hp(me)<=.78) return Incoming.DutyOnly;
        return Incoming.None;
    }

    public static Incoming Forecast(ObservedTarget boss,ObservedPlayer me,ObservedPlayer ally,ArenaFrame? frame,float window)
    {
        Incoming Targeted(ulong? id) => id==me.GameObjectId ? Incoming.Self :
            id==ally.GameObjectId ? Incoming.Partner : Incoming.Group;
        // The cannon and spread are cast by helpers. The boss targets itself during 45801.
        if (frame!=null)
        {
            foreach (var o in frame.Actors)
            {
                if (!(o.Remaining>=0 && o.Remaining<=window)) continue;
                if (o.Cast==45836) return Targeted(o.Target);
                if (o.Cast is 45816 or 45811 or 47089) return Incoming.Group;
            }
        }
        if (boss.IsCasting)
        {
            var remaining=boss.CastTotalSeconds-boss.CastElapsedSeconds;
            if (boss.CastActionId is 45461 or 45462 && remaining>=10 && remaining<=10+window)
                return Incoming.Group;
            if (remaining>=0 && remaining<=window)
            {
                if (boss.CastActionId is 45518 or 46646) return Targeted(boss.CastTargetGameObjectId);
                if (boss.CastActionId is 45516 or 45520 or 45481 or 45490 or
                    48136 or 46681 or 47562 or 47563 or 47564 or 47565 or 46677 or
                    45837 or 47090 or 45815 or 45801) return Incoming.Group;
            }
        }
        if (Powder(me,window) || Powder(ally,window)) return Incoming.Group;
        return Incoming.None;
    }

    private static bool Powder(ObservedPlayer p,float window) =>
        p.Statuses?.Any(x=>x.Id is 4615 or 4616 && x.RemainingSeconds>0 && x.RemainingSeconds<=window)==true;

    public static bool HasRangedCover(ObservedPlayer p) =>
        p.Statuses?.Any(x=>x.Id is 1826 or 1934 or 1951 && x.RemainingSeconds>4)==true;

    public static uint Debuff(uint id) => id switch
    {
        7535=>1193, 7549=>1195, 7560=>1203, 2887=>860, _=>0
    };

    // Ordered candidates. The driver checks resources, recast, range and target before each use.
    public static IEnumerable<DefenseAction> Options(Incoming hit, ObservedPlayer me, ObservedPlayer ally,
        bool dutyRampart, bool inReprisalRange, bool critical=false)
    {
        if (hit==Incoming.None) yield break;
        var job=me.Job;
        bool group=hit==Incoming.Group;
        bool help=hit is Incoming.Partner or Incoming.PartnerLow;
        bool close=me.Position.DistanceTo(ally.Position)<=29.5f;
        bool tank=job is 19 or 21 or 32 or 37;
        bool emergency=hit is Incoming.SelfLow or Incoming.PartnerLow;
        const DefenseTarget self=DefenseTarget.Self, partner=DefenseTarget.Partner, boss=DefenseTarget.Boss;
        if (hit==Incoming.DutyOnly)
        {
            if (dutyRampart) yield return new(DuoBattle.Rampart,self,"深读铁壁");
            yield break;
        }
        if (critical && !help && dutyRampart && !group)
        {
            yield return new(DuoBattle.Rampart,self,"重击铁壁");
            dutyRampart=false;
        }
        if (close && (help || group && DuoBattle.Hp(ally)<.75 && DuoBattle.Hp(me)>.75))
        {
            uint support=job switch {19=>7382,21=>16464,32=>7393,37=>25758,24=>25861,33=>25873,40=>24305,_=>0};
            if (support!=0) yield return new(support,partner,"保护搭档");
            if (job==32) yield return new(25754,partner,"献奉");
        }
        if (group && close)
        {
            uint party=job switch
            {
                19=>3540,21=>7388,32=>16471,37=>16160,
                24=>16536,28=>25868,35=>25857,40=>24298,_=>0
            };
            if (party!=0) yield return new(party,self,"团队减伤");
        }
        if (!emergency || help)
        {
            if (job is 23 or 31 or 38 && (group || critical) && !HasRangedCover(me))
                yield return new(job switch {23=>7405u,31=>16889u,_=>16012u},self,"远敏团队减伤");
            if (job==31) yield return new(2887,boss,"武装解除");
            if (job is 20 or 22 or 30 or 34 or 39 or 41) yield return new(7549,boss,"牵制");
            if (job is 25 or 27 or 35 or 42) yield return new(7560,boss,"昏乱");
            if (tank && inReprisalRange && (group || help)) yield return new(7535,self,"雪仇");
        }
        if (help) yield break;
        if (dutyRampart) yield return new(DuoBattle.Rampart,self,"深读铁壁");
        if (tank && !group)
        {
            yield return new(7531,self,"铁壁");
            yield return new(job switch {19=>36920u,21=>36923u,32=>36927u,_=>36935u},self,"职业大减伤");
        }
        uint personal=job switch
        {
            19=>25746,21=>25751,32=>7393,37=>25758,20=>7394,30=>2241,34=>36962,39=>24404,
            25=>157,27=>25799,42=>34685,24=>25861,33=>25873,40=>24305,_=>0
        };
        if (personal!=0) yield return new(personal,self,"个人减伤");
        if (job==19) yield return new(22,self,"壁垒");
        if (job==32) yield return new(25754,self,"献奉");
        if (tank && group) yield return new(7531,self,"铁壁");
    }
}
