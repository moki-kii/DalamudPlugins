namespace DeepReadDuo.Core;

public sealed partial class ArenaPlan
{
    private ArenaDecision Sea(DisplacementGuard guard)
    {
        if (Recent(45809,23000) || Has(45811))
            foreach (var o in scene.Actors.Where(o=>o.Oid==0x1EBF1B)) bubbles[o.Id]=o.Pos;
        foreach (var e in scene.Events)
        {
            if (e.Kind==413 && e.Id==0x00100020 && Recent(45812,20000) &&
                scene.Actors.Any(x=>x.Id==e.Source && x.Oid==0x1EBF1C)) cracks.TryAdd(e.Source,e.Pos);
            if (e.Kind==184 && e.Source==actor && e.Id is >=2741 and <=2744 && song.Count<12)
            { song.Enqueue(0x4A95u + e.Id-2741); lastSong=time; }
        }
        if (time-lastSong>24000) song.Clear();
        if (Hit(45811) || Has(45821)) { seen.Remove(45809); bubbles.Clear(); }
        if (song.TryPeek(out var group) && Hit(45805u+group-0x4A95)) song.Dequeue();
        var tideCast = casts.FirstOrDefault(o=>o.Cast is 45829 or 45832);
        if (tideCast!=null)
        {
            tide=tideCast.Ground; tideFirst=tideCast.Cast;
            tideEnd=time+(long)(tideCast.Remaining*1000)+3200;
        }
        if (Hit(45830,45833) || time>tideEnd) tide=null;
        var badLine = PairLine((ushort)Encounters.Sea.TetherID.TetherBad);
        var goodLine = PairLine((ushort)Encounters.Sea.TetherID.TetherGood);
        if (badLine) { if (shackleAt==0) shackleAt=time; } else shackleAt=0;
        var line = badLine || goodLine;
        var wave = Has(45823,45824,45825,45826,45827) || line && Recent(45823,24000);
        if (wave || line)
        {
            var code = wave ? "A6" : "A4";
            if (!line || badLine && goodLine)
                return Escape(code,"等待唯一水线，先避水墙",_=>true);
            bool Good(Planar p)
            {
                foreach (var o in casts)
                {
                    // 45827 大扇形提前躲避，避免等旧水墙结束时被新水墙封死去路。
                    if (o.Cast==45827 && o.Along(p)>=Math.Abs(o.Side(p))-.6f) return false;
                    if (immediate?.Invoke(o)==false) continue;
                    if (o.Cast is 45824 or 45825 && Math.Abs(o.Along(p))<4.6f && Math.Abs(o.Side(p))<20.5f) return false;
                    if (o.Cast==45818 && Math.Abs(o.Along(p))<4.5f && Math.Abs(o.Side(p))<4.5f) return false;
                }
                return true;
            }
            if (badLine)
            {
                if (guard.Knockback!=true) return new(code,"等待本机防击退");
                const float targetGap = 28.5f;
                if (time - shackleAt <= 3800)
                {
                    if (self.DistanceTo(other)>=targetGap && Good(self) && Safe(self))
                        return new(code,"线距已足，等待长线判定");
                    var stretch=Find(code,"沿安全侧拉开并靠近首领",p=>Good(p) && p.DistanceTo(other)>=targetGap,enemy);
                    if (stretch.Goal.HasValue) return stretch;
                    if (self.DistanceTo(other)<25.5f && WaterLink.LocalStep(s,guard) is {} p && Good(p) && Safe(p))
                        return new(code,"短线拉开",p);
                    return Find(code,"沿安全侧拉开",p=>Good(p) && p.DistanceTo(other)>self.DistanceTo(other)+1,enemy);
                }
                if (WaterLink.LocalStep(s,guard) is {} step && Good(step) && Safe(step)) return new(code,"短线拉开",step);
                return Find(code,"继续拉开直至变长线",p=>Good(p) && p.DistanceTo(other)>self.DistanceTo(other)+1,
                    At(16*side,-10*side));
            }
            if (Good(self) && (!self.Inside(boss,1.25f) || Safe(self))) return new(code,"长线保持，避开水墙");
            return Find(code,"长线换干格",p=>Good(p) && p.DistanceTo(other)>=Math.Min(27.5f,self.DistanceTo(other)),
                enemy);
        }
        if (Has(45801,45836))
        {
            var ray = casts.FirstOrDefault(x=>x.Cast==45836);
            var target = ray?.Target ?? 0;
            if (target!=localId && target!=partnerId) target = time-markerAt<6500 ? marked : 0;
            if (target==localId)
            {
                bool Empty(Planar p) => p.DistanceTo(enemy)>4 && Segment(other,enemy,Mix(enemy,p,70/Math.Max(1,p.DistanceTo(enemy))))>4;
                return Escape("A3","直线朝空侧引",Empty);
            }
            if (target==partnerId) return Escape("A3","避开搭档直线",p=>Segment(p,enemy,
                Mix(enemy,other,70/Math.Max(1,enemy.DistanceTo(other))))>4);
            if (ray!=null) return Escape("A3","离开已锁定直线",p=>ray.Along(p)<0 || Math.Abs(ray.Side(p))>4);
            return new("A3","等待直线点名");
        }
        if (Has(45811,45810,47089) || Recent(45809,23000) && !Has(45821))
        {
            if (Has(47089) || s.DaryaCasts is not {State:LiveCastScanState.Ok, Spread45811Count:2, Unexpected47089Count:0})
                return new("A5","等待双分散，异常分摊不动");
            if (bubbles.Count==0) return new("A5","缺少泡泡位置");
            var corners=Enum.GetValues<SunkenCorner>().Where(c=>bubbles.Values.All(p=>
                DaryaPolicy.CornerPoint(boss,c,18).DistanceTo(p)>12.6f)).ToArray();
            var plan=DaryaPolicy.ResolveSwimmingInTheAir(boss,true,corners,true,true,false);
            if (plan.For(slot)?.PreferredPoint is not {} point) return new("A5","未确认两个空角");
            return Point("A5","各占一个无泡角",point);
        }
        if (Has(45834,45835) || Recent(47090,22000) && (Has(45815,45816) ||
            s.Players.Any(p=>p.Statuses?.Any(st=>st.Id is >=2161 and <=2164 or 1257)==true)))
        {
            if (guard.March!=true) return new("A7","防行军未确认，保留原面向提示");
            bool Dry(Planar p)=>!casts.Any(c=>c.Cast==45835 && immediate?.Invoke(c)!=false && c.Ground.DistanceTo(p)<5.8f);
            if (Has(45815,45816)) return Split("A7","分开吃大圈",16,Dry);
            return Find("A7","分半场引圈，离开脚下圈",p=>Dry(p) && (p.X-center.X)*side>6,At(10*side,0));
        }
        if (Recent(45812,22000) && !Recent(47090,22000))
        {
            var rings=scene.Actors.Where(o=>o.Oid==0x1EBF1D).ToArray();
            var orbs=scene.Actors.Where(o=>o.Oid==0x1EBF1C).ToArray();
            if (Hit(45813,45814)) phase++;
            if (Has(45812)) phase=0;
            if (cracks.Count>0 && phase>0)
            {
                var late=orbs.FirstOrDefault(o=>o.Id!=cracks.First().Key);
                if (late!=null) return Escape("A2","首爆后离开晚炸球",p=>p.DistanceTo(late.Pos)>19 &&
                    (!Has(45816) || other.DistanceTo(p)>16));
            }
            if (cracks.Count>0 && phase==0 && rings.Length==4)
            {
                var early=cracks.First().Value;
                var valid=rings.Where(o=>early.DistanceTo(o.Pos)>18.5f).OrderByDescending(o=>MathF.Round(o.Pos.X))
                    .ThenBy(o=>o.Pos.Z).ToArray();
                if (valid.Length==2 && valid[0].Pos.DistanceTo(valid[1].Pos)>15)
                    return Point("A2","分占晚炸球两侧环心",valid[side>0?0:1].Pos);
            }
            if (Has(45812,45815,45816) || rings.Length>0) return new("A2","等待开裂顺序或环心");
        }
        if (Has(45815,45816)) return Split("A2","大圈分开",16,_=>true);
        if (Has(45771,45773,45805,45806,45807,45808,45828,45831) || song.Count>0 || tide!=null)
        {
            var lanes=scene.Actors.Where(o=>song.TryPeek(out var g) ? o.Oid==g : o.Cast is >=45805 and <=45808).ToArray();
            bool Legal(Planar p)
            {
                if (lanes.Any(l=>l.Along(p)>=-1 && Math.Abs(l.Side(p))<4.8f)) return false;
                if (tide==null) return true;
                var outside=(tideFirst==45829)==(tideCast!=null);
                return outside ? p.DistanceTo(tide.Value)>11 : p.DistanceTo(tide.Value)<9;
            }
            if (lanes.Length==0 && tide==null) return new("A1","等待乐谱条形或内外圈");
            return Escape("A1","避开乐谱与当前内外圈",Legal);
        }
        if (Has(45817,45818,45819)) return Escape("A4","避开水格",p=>casts.All(o=>o.Cast!=45818 ||
            Math.Abs(o.Along(p))>=4.5f || Math.Abs(o.Side(p))>=4.5f));
        return ArenaDecision.Idle;
    }
}
