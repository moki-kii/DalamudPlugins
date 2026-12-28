namespace DeepReadDuo.Core;

public sealed partial class ArenaPlan
{
    // Only continue a previously observed local dodge while the exact first leg is still casting.
    private (ulong Source,ulong Pivot,long Until) b2Rail;
    private ArenaDecision Sword()
    {
        var mine= SwordLiveHintEvaluator.ReadWheel(me.Statuses);
        var theirs= SwordLiveHintEvaluator.ReadWheel(partner.Statuses);
        var wheel=mine.Wheel;
        var start=casts.FirstOrDefault(o=>o.Cast is >=47562 and <=47565);
        if (start!=null) { opener=start.Cast; opened=time; }
        if (Hit(46664,46665) || time-opened>3000 && start==null) opener=0;
        var firstCone=casts.FirstOrDefault(o=>o.Cast==46655)?.Remaining ?? 0;
        bool Gaps(Planar p) => casts.All(o=>o.Cast switch
        {
            46669 or 46671 => !o.Cross(p,4.8f),
            46747 or 46667 => o.Ground.DistanceTo(p)>8.7f,
            46680 => o.Along(p)<-1,
            46655 => o.Remaining>firstCone+.6f || o.Along(p)<Math.Abs(o.Side(p))-.8f,
            _=>true
        });
        // Silent Eight snapshots the two circle origins AFTER the boss cast ends.
        // Keep the corner until the helpers appear. Never resume approach in the cast gap.
        if (Has(46671,46679,46680) && (swordCorner.HasValue || Recent(46677,14000)))
        {
            swordCorner=null;
            bool safeHere=Gaps(self) && Safe(self);
            var deadline=casts.Where(o=>o.Cast is 46671 or 46680)
                .Select(o=>float.IsFinite(o.Remaining)?o.Remaining:0).DefaultIfEmpty(0).Min();
            var move=safeHere ? new ArenaDecision("B6","安全缝内输出") :
                Find("B6","离开落圈，躲八向线与半场",Gaps);
            // Leave the corner by the shortest escape first. Close in once the rays clear.
            if (!Has(46671) && Has(46680) && MeleePoint(Gaps,(deadline-.7f)*4.4f) is {} near)
                move=new("B6","沿安全半场靠近首领",near);
            return move with { KeepPosition=true,CastWindow=safeHere && move.Goal==null ? Math.Max(0,deadline-.65f) : 0 };
        }
        if (Has(46677) || swordCorner.HasValue && Recent(46677,6000))
        {
            // Each slot owns two corners on its side. Prefer the opposite diagonal.
            if (swordCorner is not {} locked || !Gaps(locked) || !Safe(locked))
            {
                var primary=At(18*side,-18*side);
                var alternate=At(18*side,18*side);
                swordCorner=Gaps(primary) && Safe(primary) ? primary :
                    Gaps(alternate) && Safe(alternate) ? alternate : null;
            }
            // Observed helper gap ~5s after Silent Eight. Budget only its first 3.5s.
            var remaining=casts.FirstOrDefault(o=>o.Cast==46677)?.Remaining ?? 0;
            float window=swordCorner is {} point && self.DistanceTo(point)<.55f && float.IsFinite(remaining)
                ? Math.Max(0,remaining+3.5f-(time-seen[46677])/1000f) : 0;
            return new ArenaDecision("B6",swordCorner.HasValue ? "固定角落放圈，等八向线出现" : "角落暂不可用，暂停输出",swordCorner)
                { HoldOffense=!swordCorner.HasValue, KeepPosition=true, CastWindow=window };
        }
        swordCorner=null;
        if (PairLine(163))
            return Find("B7","反向拉断锁链",p=>Gaps(p) && p.DistanceTo(other)>self.DistanceTo(other)+1,
                self.DistanceTo(other)<.5f ? At(16*side,0) : Mix(other,self,1+25/self.DistanceTo(other)));
        var transfers=lines.Edges.Where(e=>e.Id is >=357 and <=360)
            .Select(e=>e.Source==DuoRole.Boss ? e with {Source=e.Target,Target=e.Source,Progress=0} : e with {Progress=0})
            .Distinct().ToArray();
        if (transfers.Length>0)
        {
            var code=seen.ContainsKey(46681u) ? "B7" : "B1";
            if (transfers.Length!=1 || !lines.Complete || !mine.Readable || !theirs.Readable || mine.Conflict || theirs.Conflict ||
                transfers[0].Target!=DuoRole.Boss || transfers[0].Source is not (DuoRole.Local or DuoRole.Partner))
                return new(code,"方向盘或传线冲突");
            bool local=transfers[0].Source==DuoRole.Local;
            var h=local ? wheel : theirs.Wheel;
            var r=local ? theirs.Wheel : wheel;
            var dir=SwordPolicy.LineDirection(transfers[0].Id)!.Value;
            if (!h.CanTake(dir) && !r.CanTake(dir)) return new(code,"两人都红，撤销交接");
            return Transfer(code,local,!h.CanTake(dir) ||
                code=="B1" && r.CanTake(dir) && h.WouldSealFirstAxis(dir) && !r.WouldHaveFullAxisAfter(dir),Gaps);
        }
        var will=SwordWillPolicy.Resolve(s.SwordWill,localId,partnerId);
        bool continuing=false;
        if (will.Relation is SwordWillRelation.Attributed or SwordWillRelation.FirstLegOnly)
        {
            var links=s.SwordWill!.Actors;
            bool PointsTo(ulong from,ulong to)=>links.Any(a=>a.GameObjectId==from && a.IsAlive &&
                a.Tethers.Values.Any(e=>e.Id==371 && e.TargetGameObjectId==to));
            if (will.LocalFirstLegObserved)
            {
                var pivot=links.First(a=>a.BaseId==0x4B1E && PointsTo(a.GameObjectId,localId));
                var source=links.First(a=>a.BaseId==0x4B19 && PointsTo(a.GameObjectId,pivot.GameObjectId));
                b2Rail=(source.GameObjectId,pivot.GameObjectId,time+7000);
            }
            else if (!will.LocalTargeted && b2Rail.Source!=0 && time<b2Rail.Until &&
                PointsTo(b2Rail.Source,b2Rail.Pivot) && !PointsTo(b2Rail.Pivot,partnerId) &&
                casts.Any(c=>c.Id==b2Rail.Source && c.Cast==48652 && c.Target==b2Rail.Pivot) &&
                me.Statuses?.Any(st=>st.Id==2518)==false)
                continuing=true;
            else b2Rail=default;
        }
        else b2Rail=default;
        if (will.Relation==SwordWillRelation.Attributed || continuing)
        {
            if (!mine.Readable || mine.Conflict) return new("B2","个人红面不明");
            var paths=new List<(Planar A, Planar B, bool Mine)>();
            foreach (var a in s.SwordWill!.Actors.Where(a=>a.IsAlive))
            foreach (var e in a.Tethers.Values.Where(e=>e.Id==371))
            {
                var src=scene.Actors.FirstOrDefault(o=>o.Id==e.SourceGameObjectId);
                var dst=scene.Actors.FirstOrDefault(o=>o.Id==e.TargetGameObjectId);
                if (src==null || dst==null && e.TargetGameObjectId!=localId && e.TargetGameObjectId!=partnerId)
                    return new("B2","折线坐标不全");
                paths.Add((src.Pos,dst?.Pos ?? (e.TargetGameObjectId==localId ? self : other),e.TargetGameObjectId==localId));
            }
            // A sliding pivot can lose its terminal tether before Bind. Keep checking the
            // perpendicular offset from the actual first lane, not distance to its moving end.
            if (b2Rail.Source!=0 && scene.Actors.FirstOrDefault(a=>a.Id==b2Rail.Source) is {} blade &&
                scene.Actors.FirstOrDefault(a=>a.Id==b2Rail.Pivot) is {} bend)
            {
                var dx=Math.Abs(blade.Pos.X-bend.Pos.X);
                var dz=Math.Abs(blade.Pos.Z-bend.Pos.Z);
                bool horizontal=dx>dz;
                float offset=horizontal ? self.Z-blade.Pos.Z : self.X-blade.Pos.X;
                bool positive=wheel.CanTake(horizontal ? Cardinal.North : Cardinal.West);
                bool negative=wheel.CanTake(horizontal ? Cardinal.South : Cardinal.East);
                // Preserve the original solver for ambiguous rails, free choice and double red.
                if (Math.Max(dx,dz)>1 && Math.Min(dx,dz)<.25f && positive!=negative)
                {
                    int sign=positive ? 1 : -1;
                    var incoming=horizontal ? (positive ? Cardinal.North : Cardinal.South)
                                            : (positive ? Cardinal.West : Cardinal.East);
                    bool ClearLane(Planar p)=>From(p,bend.Pos)==incoming && Gaps(p) &&
                        Segment(other,bend.Pos,p)>2.7f &&
                        paths.All(l=>l.Mine || Segment(p,l.A,l.B)>(l.B==bend.Pos ? 2.45f : 2.7f)) && Safe(p);
                    if (sign*offset>=2.45f && ClearLane(self))
                        return new("B2","已离开首段，保持安全面");
                    // 2 m half-width + 0.45 m clearance + 0.55 m walking tolerance.
                    var goal=horizontal ? new Planar(self.X,blade.Pos.Z+sign*3.05f)
                                        : new Planar(blade.Pos.X+sign*3.05f,self.Z);
                    if (sign*offset<2.45f && ClearLane(goal))
                        return new("B2","垂直避开折线首段",goal);
                }
            }
            if (continuing && will.Relation==SwordWillRelation.FirstLegOnly)
                return Escape("B2","等待折线结算",Gaps);
            // 折线剑转折点 0x4B1E 会在止步(2518)前沿首段轨道滑行，优先站到垂直于滑行轨道的安全象限深处，
            // 避免贴着 45° 对角线追着滑行点跑、在止步瞬间被转折点滑到红面正方向。
            var mineLeg=paths.FirstOrDefault(l=>l.Mine);
            bool DeepB2(Planar p)
            {
                if (!Gaps(p)) return false;
                foreach (var l in paths)
                {
                    if (!l.Mine) { if (Segment(p,l.A,l.B)<=2.7f) return false; continue; }
                    if (p.DistanceTo(l.A)<=3f || !wheel.CanTake(From(p,l.A)) || Segment(other,l.A,p)<=2.7f) return false;
                    var dx=Math.Abs(p.X-l.A.X); var dz=Math.Abs(p.Z-l.A.Z);
                    if (Math.Abs(dx-dz)<3.5f) return false;
                    // 若存在指向 l.A 的首段，优先让末段垂直于首段轨道（轨道横向滑动时站正北/正南，纵向滑动时站正东/正西）
                    var first=paths.FirstOrDefault(x=>!x.Mine && x.B.DistanceTo(l.A)<1f);
                    if (first.A!=default)
                    {
                        bool horizRail=Math.Abs(first.B.X-first.A.X)>Math.Abs(first.B.Z-first.A.Z);
                        if (horizRail && dz<=dx) return false;
                        if (!horizRail && dx<=dz) return false;
                    }
                }
                return true;
            }
            if (DeepB2(self) && Safe(self)) return new("B2","保持垂直安全面吃折线");
            var deepB2=Find("B2","站到垂直安全面防止步翻红",DeepB2,mineLeg.A==default ? self : mineLeg.A);
            if (deepB2.Goal.HasValue) return deepB2;
            return Escape("B2","调整折线末段，避开其他剑道",p=>Gaps(p) && paths.All(l=>l.Mine ?
                p.DistanceTo(l.A)>2 && wheel.CanTake(From(p,l.A)) && Segment(other,l.A,p)>2.7f :
                Segment(p,l.A,l.B)>2.7f));
        }
        var bands=casts.Where(o=>o.Cast is >=46662 and <=46665).ToArray();
        if (bands.Length>0 || start!=null)
        {
            if (bands.Length==0 || bands.Count(o=>o.Cast<=46663)>1 || bands.Count(o=>o.Cast>=46664)>1)
                return new("B3","等待唯一内外圈");
            var band=bands.FirstOrDefault(o=>o.Cast<=46663) ?? bands[0];
            bool outside=band.Cast is 46662 or 46664;
            bool Legal(Planar p)=>Gaps(p) && (outside ? p.DistanceTo(band.Pos)>9 : p.DistanceTo(band.Pos)<7);
            if (band.Cast>=46664) return Escape("B3","第二拍反向躲圈",Legal);
            if (opener==0 || (opener is 47562 or 47564)!=outside) return new("B3","剑数或首拍冲突");
            if (opener is 47564 or 47565)
                return Find("B3","两剑集合",Legal,new(band.Pos.X,band.Pos.Z-(outside?10:4)),true);
            return SwordSpread(band.Pos,outside,Legal);
        }
        if (Has(46673,47762,46683))
        {
            var code=Has(46683) ? "B7" : "B5";
            if (!mine.Readable || mine.Conflict) return new(code,"方向盘不明");
            var walls=casts.Where(o=>o.Cast is 46673 or 47762 or 46683).ToArray();
            int required=code=="B5" && Has(47762) ? 2 : 1;
            bool CheckWallPoint(Planar p,int maxRed,bool forbidSeal)
            {
                if (!Gaps(p)) return false;
                int hitsInWall=0, redHits=0;
                foreach (var w in walls)
                {
                    var z=w.Along(p);
                    var x=Math.Abs(w.Side(p));
                    var width=w.Cast==47762 ? 10 : 5;
                    var limit=w.Cast==46673 ? z : width;
                    var from=From(new(0,0),new(-MathF.Sin(w.Angle),-MathF.Cos(w.Angle)));
                    if (!wheel.CanTake(from))
                    {
                        // 红面剑道保留 0.8m 外侧安全缓冲，禁止贴着两道红剑道 0m 接缝（如 B7 46683 的 Z=-815）站位被擦伤吃易伤。
                        if (z<-.8f || x>limit+.8f) continue;
                        redHits++; if (redHits>maxRed) return false;
                        hitsInWall++;
                        continue;
                    }
                    if (z<0 || x>limit) continue;
                    if (x>limit-.6f) return false;
                    if (forbidSeal && wheel.WouldSealFirstAxis(from)) return false;
                    hitsInWall++;
                }
                return hitsInWall>=required;
            }
            // 第一次四向（B5，未见 46681）沿用双人同向偏好（At(10,-12) + fixedOrder），保证两人红面一致并在后续 47762 叠放黑水；
            // 第二次四向（B7，已见 46681）按槽位互补选南北扇形，避免双双封死南面导致末轮传线“两人都红”。
            bool b7Split = Has(46673) && seen.ContainsKey(46681u);
            var wallAim = b7Split ? At(10*side,-12*side) : At(10,-12);
            bool wallFixed = !b7Split;
            bool OuterQuadrant(Planar p)=> Math.Abs(p.X-center.X)>=11.5f && Math.Abs(p.Z-center.Z)>=11.5f;
            var best=code=="B5" && Has(47762)
                ? Find(code,"按个人未红方向选剑道",p=>CheckWallPoint(p,0,true) && OuterQuadrant(p),wallAim,true)
                : new ArenaDecision(code,"未找到可用落点");
            if (best.Goal.HasValue) return best;
            best=Find(code,"按个人未红方向选剑道",p=>CheckWallPoint(p,0,true),wallAim,wallFixed);
            if (best.Goal.HasValue) return best;
            if (code=="B5" && Has(47762))
            {
                best=Find(code,"按个人未红方向选剑道",p=>CheckWallPoint(p,0,false) && OuterQuadrant(p),wallAim,true);
                if (best.Goal.HasValue) return best;
            }
            best=Find(code,"按个人未红方向选剑道",p=>CheckWallPoint(p,0,false),wallAim,wallFixed);
            if (best.Goal.HasValue) return best;
            if (code=="B5" && Has(47762))
            {
                var survive=Find(code,"整轴已红，降级单红保命避火",p=>CheckWallPoint(p,1,false) && OuterQuadrant(p),wallAim,true);
                if (survive.Goal.HasValue) return survive;
                survive=Find(code,"整轴已红，降级单红保命避火",p=>CheckWallPoint(p,1,false),wallAim,true);
                if (survive.Goal.HasValue) return survive;
            }
            return best;
        }
        if (Has(46676))
        {
            var circles=casts.Where(o=>o.Cast==46676).ToArray();
            var first=circles[0];
            var wave1=circles.Where(o=>o.Remaining<=first.Remaining+.6f).ToArray();
            var later=circles.Where(o=>o.Remaining>first.Remaining+.6f).ToArray();
            var w1Center=new Planar(wave1.Average(o=>o.Ground.X),wave1.Average(o=>o.Ground.Z));
            bool Clear1(Planar p)=>wave1.All(o=>p.DistanceTo(o.Ground)>10.7f);
            if (later.Length>0)
            {
                var second=later[0];
                var wave2=later.Where(o=>o.Remaining<=second.Remaining+.6f).ToArray();
                bool Clear12(Planar p)=>Clear1(p) && wave2.All(o=>p.DistanceTo(o.Ground)>10.7f);
                if (Clear12(self) && Safe(self) && self.DistanceTo(w1Center)<=14f)
                    return new("B6","躲前两批圆，准备首批爆后进洞");
                var best=Find("B6","躲前两批圆并靠向首批边缘",Clear12,w1Center);
                if (best.Goal.HasValue) return best;
            }
            if (Clear1(self) && Safe(self) && self.DistanceTo(w1Center)<=14f)
                return new("B6","躲最早一批圆，爆后换位");
            return Find("B6","靠向首批安全外缘，爆后换位",Clear1,w1Center);
        }
        if (Has(46655,46654,48652)) return Escape("B2","等第一批扇形清空再进",Gaps);
        if (Has(46667,46747,46669,46671,46666,46670,46668))
        {
            if (Has(46669,46671,46670,46668)) return Escape("B4","离开爆点并避开十字",Gaps);
            return Bait("B4",Gaps,8.7f,46747,46667);
        }
        if (Has(46681,46682)) return new("B7","注意边火与末轮传线");
        if (Has(46647,46652)) return new("B1","等唯一方向线再交接");
        if (Has(46672,46674)) return new("B5","等剑墙来向");
        if (Has(46675)) return new("B6","等三批圆落点");
        return ArenaDecision.Idle;
    }

    // Both clients search the same boss-relative pairs. Rotate the split if a puddle
    // covers one side, then allow asymmetric points without giving up the safe ring.
    private ArenaDecision SwordSpread(Planar origin,bool outside,Func<Planar,bool> legal)
    {
        var points=new List<Planar>();
        foreach (float radius in outside ? new[]{10f,12f,14f,16f} : new[]{5f,6.5f,3.5f})
        for (int i=0;i<16;i++)
        {
            float angle=i*MathF.PI/16;
            float dx=radius*MathF.Cos(angle), dz=radius*MathF.Sin(angle);
            var a=new Planar(origin.X+dx,origin.Z+dz);
            var b=new Planar(origin.X-dx,origin.Z-dz);
            bool first=legal(a) && Safe(a), second=legal(b) && Safe(b);
            if(first && second) return new("B3","一剑对侧分开",side>0?a:b);
            if(first) points.Add(a);
            if(second) points.Add(b);
        }
        for(int i=0;i<points.Count;i++)
        for(int j=i+1;j<points.Count;j++)
            if(points[i].DistanceTo(points[j])>=7)
                return new("B3","绕开残圈分散",side>0?points[i]:points[j]);
        if(points.Count>0)
            return new("B3","先避内外圈，尽量远离搭档",points.MaxBy(p=>p.DistanceTo(other)));
        return Find("B3","避开内外圈",legal,origin);
    }

    private ArenaDecision Bait(string code,Func<Planar,bool> ok,float radius,params uint[] ids)
    {
        var fires=casts.Where(c=>ids.Contains(c.Cast)).ToArray();
        var origin=fires.Length==0 ? At(0,-16) : new Planar(fires.Average(c=>c.Ground.X),fires.Average(c=>c.Ground.Z));
        var angle=MathF.Atan2(origin.X-center.X,center.Z-origin.Z);
        var turn=fires.Length==0 ? 0 : 2*MathF.Asin(radius/30);
        var aim=At(16*MathF.Sin(angle+turn),-16*MathF.Cos(angle+turn));
        return Find(code,"沿外侧同步引圈，落圈后顺时针走",p=>ok(p) && p.DistanceTo(center)>11,aim,true);
    }
}
