namespace DeepReadDuo.Core;

public sealed partial class ArenaPlan
{
    private readonly List<int> halves = new();
    private uint previousArrow;
    private int slash;
    private long slashAt;
    private readonly List<(SceneActor Caster, Planar End)> clones = new();
    private long clonesAt,carpetUntil;
    private bool departed;

    private ArenaDecision TimeFlight(ArenaDecision move,float remaining,Func<Planar,bool> legal)
    {
        move=move with { KeepPosition=true,CastWindow=0 };
        if (!float.IsFinite(remaining) || remaining<=0) return move;
        if (reach>1 && !departed)
        {
            if (self.DistanceTo(enemy)<=reach && legal(self) && Safe(self))
                return new ArenaDecision(move.Code,"飞毯安全侧近战输出")
                    { KeepPosition=true,CastWindow=Math.Max(0,remaining-.8f) };
            if (MeleePoint(legal,(remaining-1.2f)*4.4f) is {} near)
                return new ArenaDecision(move.Code,"贴近飞毯安全侧输出",near)
                    { KeepPosition=true,CastWindow=0 };
        }
        if (!Safe(self)) return move;
        if (move.Goal is not {} goal || self.DistanceTo(goal)<.55f)
            return move with { CastWindow=Math.Max(0,remaining-.8f) };
        if (departed) return move;
        // Normal walking speed only. Allow for turning, route corrections and a late frame.
        float reserve=1.6f+self.DistanceTo(goal)*1.25f/5.5f;
        if (remaining<=reserve)
        {
            departed=true;
            return move;
        }
        return new(move.Code,"飞毯读条中，留在原位输出")
            { KeepPosition=true,AllowFlightDetour=true,CastWindow=Math.Max(0,remaining-reserve-.65f) };
    }
    // Only the starting cast gives us time to attack. Later helpers resolve ~2s apart.
    private ArenaDecision PlanRide(Planar stage,float seconds,Func<Planar,bool> firstSide)
    {
        var go=new ArenaDecision("C1","提前进入飞毯连续安全区",stage) { KeepPosition=true,CastWindow=0 };
        if (departed || !float.IsFinite(seconds) || seconds<=0) return go;
        float Budget(Planar via)=>seconds-1.6f-(self.DistanceTo(via)+via.DistanceTo(stage))/4.4f;
        if (Budget(self)<=0 || !Safe(self))
        {
            departed=true;
            return go;
        }
        if (reach>1 && self.DistanceTo(enemy)>reach &&
            MeleePoint(p=>firstSide(p) && Budget(p)>1.0f) is {} near)
            return go with { Goal=near,Text="预留连续飞毯走位时间，先贴近输出" };
        if (!firstSide(self))
        {
            departed=true;
            return go;
        }
        return go with { Goal=null,Text="飞毯安全侧输出，预留转场时间",CastWindow=Math.Max(0,Budget(self)-.65f) };
    }

    private Planar? curseGoal;
    private SceneActor? fableCut;
    private long fableCutAt;
    private static bool Ride(uint id) => id is 45425 or >=45430 and <=45433 or >=46948 and <=46951 or 47020 or 47021;
    // 45428 RightFableflight cleaves caster's right (Side < 0); 45429 LeftFableflight cleaves caster's left (Side > 0).
    private static bool FableCutClear(SceneActor cut, Planar p) =>
        cut.Cast == 45428 ? cut.Side(p) > 2.2f : cut.Side(p) < -2.2f;

    private ArenaDecision Flame()
    {
        var gems=casts.Where(o=>o.Cast is 45499 or 47397 or 45043).ToArray();
        bool Clear(Planar p) => gems.All(o=>!o.Cross(p,5.7f));
        var lanes=scene.Actors.Where(o=>o.Oid==0x4A75 && o.Target!=0)
            .Select(o=>(Start:o.Pos,End:scene.Actors.FirstOrDefault(x=>x.Id==o.Target && x.Oid==0x4A75)))
            .Where(o=>o.End!=null && o.Start.DistanceTo(o.End.Pos)>1).ToList();
        var dark=DarkLinePolicy.Resolve(lines);
        var start=casts.FirstOrDefault(o=>o.Cast is 45461 or 45462);
        foreach(var e in scene.Events)
        {
            if (e.Kind==34 && e.Source==actor && start!=null && e.Id is 624 or 625 or 644 or 645 && halves.Count<4)
            {
                var right=e.Id is 624 or 644;
                // 以世界 Z 轴表示安全半场，半场事件与暗线命中分别推进。
                halves.Add(halves.Count==0 ? ((start.Cast==45462)==right ? 1 : -1) :
                    halves[^1]*((previousArrow is 624 or 644)==right ? -1 : 1));
                previousArrow=e.Id;
            }
            if (e.Kind==0 && e.Id is >=45463 and <=45466 && time-slashAt>300) { slash++; slashAt=time; }
        }
        if (start!=null || dark.State==DarkLineState.Unique || Recent(45461,9500) || Recent(45462,9500))
        {
            if (slash>=4 && dark.State!=DarkLineState.Unique) return ArenaDecision.Idle;
            // 45461/45462 四连刀前窄黄条沿东西中线（Z = enemy.Z，即 |start.Along(p)| < 2.8f）展开。
            bool YellowClear(Planar p)=> start==null || Math.Abs(start.Along(p))>=2.8f;
            if (slash>=halves.Count || slash>=4 || Math.Abs(slash-hits)>1)
            {
                if (start!=null && !YellowClear(self))
                    return Escape("C3","避开四连刀前黄条",YellowClear);
                return new("C3","等待半场箭头与命中同步");
            }
            float minDepth = start!=null ? 3.0f : 1.8f;
            bool Half(Planar p)=> (p.Z-enemy.Z)*halves[slash]>minDepth && YellowClear(p);
            if (dark.State==DarkLineState.None) return Escape("C3","进当前安全半场",Half);
            if (dark.State!=DarkLineState.Unique || me.Statuses==null || partner.Statuses==null)
                return new("C3","暗线或暗抗未知");
            var mine=dark.Holder==DuoRole.Local;
            bool bothDark=Status(me,3619) && Status(partner,3619);
            // 刚吃刀后双方会短暂同时带 3619（约 2.4 秒）：持线人立刻退进新安全半场深处，接手人提前过半场贴线旁待命，
            // 等本机 3619 消退（或仅余 <0.25s）瞬间一步截线，不再原地干等 2.4 秒。
            if (bothDark)
            {
                if (mine)
                {
                    var deep=Transfer("C3",true,true,p=>Half(p) && (p.Z-enemy.Z)*halves[slash]>4.5f);
                    if (deep.Goal.HasValue) return deep;
                    return Transfer("C3",true,true,Half);
                }
                float myRem=me.Statuses.FirstOrDefault(x=>x.Id==3619)?.RemainingSeconds ?? 99f;
                if (myRem<0.25f)
                {
                    var early=Transfer("C3",false,true,Half);
                    if (early.Goal.HasValue) return early;
                }
                var preAim=Mix(enemy,other,.48f);
                var pre=Find("C3","提前过半场贴线旁待接",p=>Half(p) && Segment(p,enemy,other)>2.2f,preAim);
                if (pre.Goal.HasValue) return pre;
                return Escape("C3","提前进入安全半场待接",Half);
            }
            var needSwap=Status(mine ? me : partner,3619);
            // 需交线时让持线人退进安全半场深处，确保 Boss->持线人连线中段完全落在安全半场内便于精准截线。
            if (mine && needSwap)
            {
                var deep=Transfer("C3",true,true,p=>Half(p) && (p.Z-enemy.Z)*halves[slash]>4.5f);
                if (deep.Goal.HasValue) return deep;
            }
            var move=Transfer("C3",mine,needSwap,Half);
            if (move.Goal==null && move.Text=="未找到可用落点")
                return Escape("C3","先回安全半场再截线",Half);
            return move;
        }
        if (Has(45447))
        {
            flight.Clear(); flightCast=0; flightPending=false;
            return Escape("C1","进真实落点内圈",p=>p.DistanceTo(enemy)<6.8f);
        }
        if (flightCast!=0 && time-flightAt<18500)
        {
            while (flight.Count is >0 and <4)
            {
                var links=lanes.Where(l=>l.Start.DistanceTo(flight[^1])<.8f).ToArray();
                if (links.Length!=1 || flight.Any(p=>p.DistanceTo(links[0].End!.Pos)<.5f)) break;
                flight.Add(links[0].End!.Pos);
            }
            if (flight.Count>1 && (scene.Events.Any(e=>e.Kind==0 && Ride(e.Id) && e.Source==actor) ||
                enemy.DistanceTo(flight[1])<1)) flightPending=true;
            if (flightPending && flight.Count>1 && !casts.Any(o=>o.Cast is 45432 or 45433 && o.Pos.DistanceTo(flight[0])<3f))
            { flight.RemoveAt(0); flightPending=false; }
            if (flight.Count<2) return new("C1","等待真实路线下一段");
            var a=flight[0]; var b=flight[1];
            bool left=flightCast is 45427 or 47026;
            // Re-evaluate as real lane links arrive. Prefer the longest safe prefix,
            // keeping the active half-plane until its helper actually disappears.
            var opening=!Has(45432,45433) ? casts.FirstOrDefault(o=>o.Cast==flightCast) : null;
            bool Side(Planar p)=>FlightClear(a,b,p,left) && Clear(p);
            for(int count=flight.Count-1;count>=2;count--)
            {
                bool Common(Planar p)
                {
                    if (!Clear(p)) return false;
                    for(int i=0;i<count;i++)
                        if (!FlightClear(flight[i],flight[i+1],p,left,3.6f)) return false;
                    return true;
                }
                if (Common(self) && Safe(self))
                    return new ArenaDecision("C1","保持飞毯连续安全区")
                        { KeepPosition=true,CastWindow=opening is {Remaining:>0} ? Math.Max(0,opening.Remaining-.8f) : 0 };
                var joint=Find("C1","连续飞毯预站",Common);
                if (joint.Goal is {} stage)
                    return PlanRide(stage,opening?.Remaining ?? 0,Side);
            }
            var move=flight.Count==2
                ? Find("C1","沿真路线避半场并靠向落点",p=>FlightClear(a,b,p,left),b)
                : Escape("C1","沿真路线避半场",p=>FlightClear(a,b,p,left));
            if (opening!=null) return TimeFlight(move,opening.Remaining,Side);
            return move with { KeepPosition=true,CastWindow=0 };
        }
        var doubles=casts.Where(o=>o.Cast is 46946 or 46947).ToArray();
        if (doubles.Length>0)
        {
            clonesAt=time;
            foreach (var c in doubles)
            {
                var link=lanes.Where(l=>l.Start.DistanceTo(c.Pos)<1).ToArray();
                if (link.Length==1 && !clones.Any(x=>x.Caster.Id==c.Id)) clones.Add((c,link[0].End!.Pos));
            }
        }
        // The 3.7s return casts outlive the old 4.5s timer measured from clone cast end.
        // Keep the return side until BOTH helpers finish, including brief actor read gaps.
        var returning=casts.Where(o=>o.Cast is 47020 or 47021).ToArray();
        foreach (var o in returning)
            carpetUntil=Math.Max(carpetUntil,time+350+(long)(1000*Math.Clamp(float.IsFinite(o.Remaining)?o.Remaining:0,0,4)));
        if (Has(47024,45043,46946,46947,46950,46951) || returning.Length>0 ||
            time<carpetUntil || clones.Count==2 && time-clonesAt<4500)
        {
            if (clones.Count!=2)
            {
                if (casts.FirstOrDefault(o=>o.Cast==47024) is {} setup && !Has(45043,46946,46947) &&
                    float.IsFinite(setup.Remaining) && MeleePoint(Clear,(setup.Remaining-.5f)*4.4f) is {} near)
                    return new ArenaDecision("C5","分身出现前靠近首领",near) { KeepPosition=true,CastWindow=0 };
                return new("C5","等待两条分身路线");
            }
            if (Has(45043) && time<carpetUntil)
            {
                Planar? hold=lastCode=="C5" && lastGoal is {} prior && Clear(prior) && Safe(prior) ? prior : null;
                return new ArenaDecision("C5","十字结算后换侧",hold) { KeepPosition=true,CastWindow=0 };
            }
            bool Legal(Planar p)
            {
                if (!Clear(p)) return false;
                foreach(var (c,end) in clones)
                {
                    var now=scene.Actors.FirstOrDefault(o=>o.Id==c.Id);
                    var back=time<carpetUntil || now!=null && now.Pos.DistanceTo(end)<now.Pos.DistanceTo(c.Pos);
                    if (!back && now==null) return false;
                    if (!FlightClear(back?end:c.Pos,back?c.Pos:end,p,c.Cast==46947)) return false;
                }
                return true;
            }
            var move=Find("C5","同扇区避双分身与十字",Legal,center,true);
            if (doubles.Length==2 && !Has(46950,46951,47020,47021) && time>=carpetUntil)
            {
                float remaining=casts.Where(o=>o.Cast is 46946 or 46947 or 45043).Min(o=>o.Remaining);
                return TimeFlight(move,remaining,Legal);
            }
            return move with { KeepPosition=true,CastWindow=0 };
        }
        bool solo=Status(me,(uint)Encounters.Pari.SID.CurseOfSolitude) && Status(partner,(uint)Encounters.Pari.SID.CurseOfSolitude);
        bool stack=Status(me,(uint)Encounters.Pari.SID.CurseOfCompanionship) ^ Status(partner,(uint)Encounters.Pari.SID.CurseOfCompanionship);
        if (Has(45520,45496,47397) || solo || stack)
        {
            if (me.Statuses==null || partner.Statuses==null || solo==stack ||
                stack && (Status(me,(uint)Encounters.Pari.SID.CurseOfSolitude)||Status(partner,(uint)Encounters.Pari.SID.CurseOfSolitude))) return new("C4","等待诅咒分配");
            if (gems.Length>0)
            {
                var cells=new List<Planar>();
                foreach (var x in new[]{15f,5f,-5f,-15f})
                foreach (var z in new[]{-15f,-5f,5f,15f})
                    if (Clear(At(x,z))) cells.Add(At(x,z));
                if (cells.Count!=2 || solo && cells[0].DistanceTo(cells[1])<=15)
                { curseGoal=null; return new("C4","未确认互补的宝石空格"); }
                curseGoal=cells[stack || side>0 ? 0 : 1];
            }
            if (curseGoal is {} point) return Point("C4",stack?"陪伴同格":"孤独分格",point);
            return new("C4","等宝石十字出现");
        }
        curseGoal=null;
        if (Has(45518)) return Split("C2","单点离开搭档",5,Clear);
        var cuts=casts.Where(o=>o.Cast is 45428 or 45429).ToArray();
        if (cuts.Length>0) { fableCut=cuts[0]; fableCutAt=time; }
        else if (fableCut!=null && (time-fableCutAt>4500 || !Has(45432,45433) && time-fableCutAt>1200))
            fableCut=null;
        var activeCuts=cuts.Length>0 ? cuts : (fableCut!=null && Has(45432,45433) ? [fableCut] : Array.Empty<SceneActor>());
        if (PairLine((ushort)Encounters.Pari.TetherID.CharmedChain) || Has(45199,45203,45428,45429,45499) ||
            Recent(45203,7000) || activeCuts.Length>0)
        {
            bool Legal(Planar p)=> Clear(p) && activeCuts.All(o=>FableCutClear(o,p));
            if (PairLine((ushort)Encounters.Pari.TetherID.CharmedChain))
            {
                if (activeCuts.Length==0)
                    return Split("C2","反向拉断锁链",28,Clear);
                // Safe half extends along caster's forward axis (sin, cos); safe normal points into the uncut half.
                var cut=activeCuts[0];
                float sin=MathF.Sin(cut.Angle), cos=MathF.Cos(cut.Angle);
                float nSign=cut.Cast==45428 ? 1f : -1f;
                float nx=cos*nSign, nz=-sin*nSign;
                var aim=At(nx*10f + sin*17f*side, nz*10f + cos*17f*side);
                bool SameEnd(Planar p)=> ((p.X-center.X)*sin + (p.Z-center.Z)*cos)*side > 2f;
                var pull=Find("C2","同一安全半场反向拉链",p=>Legal(p) && SameEnd(p),aim);
                if (pull.Goal.HasValue) return pull;
                return Find("C2","安全半场内尽力拉链",Legal,aim);
            }
            if (Has(45199,45203) || Recent(45203,7000))
                return activeCuts.Length!=0 || gems.Length!=0
                    ? Find("C2","安全半场靠中准备拉链",Legal,center,true)
                    : Point("C2","靠中准备拉链",center);
            if (activeCuts.Length!=0 || gems.Length!=0) return Escape("C2","停拉并避开十字与半场斩",Legal);
            return Point("C2","靠中准备拉链",center);
        }
        if (Has(45490) || Hit(45528)) { seen.Remove(45483); return ArenaDecision.Idle; }
        if (Has(45481,45483,45484,45485,45487,45526) || Recent(45483,35000))
        {
            bool Dry(Planar p)=>casts.All(o=>immediate?.Invoke(o)==false || o.Cast switch
            {
                45487 => p.DistanceTo(o.Pos)>8.7f,
                45526 => p.DistanceTo(o.Pos)>10.7f,
                _=>true
            });
            if (marked!=0 && time-markerAt<3200 && markerAt>=seen.GetValueOrDefault(45483u,long.MaxValue))
                return Find("C6","同点分摊，避残火",Dry,center,true);
            if (Has(45526,45487)) return Bait("C6",Dry,10.7f,45526);
            return new("C6","等待落火或分摊标记");
        }
        return ArenaDecision.Idle;
    }
    private static bool FlightClear(Planar a,Planar b,Planar p,bool left,float margin=2.8f)
    {
        var cross=(b.Z-a.Z)*(p.X-a.X)-(b.X-a.X)*(p.Z-a.Z);
        return (left ? -cross : cross)>margin*a.DistanceTo(b);
    }
}
