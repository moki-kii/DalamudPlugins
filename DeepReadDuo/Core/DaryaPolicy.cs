using System.Numerics;

namespace DeepReadDuo.Core;

public enum SeaMaidBeat { RecedingSolid45828, RecedingDonut45829, RecedingWait45833, EncroachingInner45831, EncroachingOuter45832, EncroachingWait45830 }
public enum SunkenCorner { NorthWest, NorthEast, SouthWest, SouthEast }
public enum Quadrant { NorthEast, NorthWest, SouthEast, SouthWest }

public static class DaryaPolicy
{
    // ---------- A1：只提示拍序，不按帧计时 ----------
    public static RolePlan ResolveSeaMaidBeat(SeaMaidBeat? beat)
    {
        const string id = "A1-sea-maid-beat";
        if (beat == null) return RolePlan.Blocked(id, "Unknown", "未观测到已确认的读条/拍");
        var text = beat.Value switch
        {
            SeaMaidBeat.RecedingSolid45828 => "先离开圆心躲实心圆；不要站内圈",
            SeaMaidBeat.RecedingDonut45829 => "进入内圈；等 45833 结束前不追外圈",
            SeaMaidBeat.RecedingWait45833 => "等待 Receding 最后一拍，不提前移动",
            SeaMaidBeat.EncroachingInner45831 => "先进入甜甜圈内侧，不等第二次地板预警",
            SeaMaidBeat.EncroachingOuter45832 => "立即出到圈外；第二击约 3 秒后",
            _ => "等 Encroaching 最后一拍，不提前回内圈",
        };
        return RolePlan.Ready(id, beat.Value.ToString(),
            "A1：同一拍两人可同格；每拍单独看读条/实际范围，同组多个命中不是多拍。",
            new(DuoSlot.One, "同拍：" + text, text), new(DuoSlot.Two, "同拍：" + text, text));
    }

    public static RolePlan ResolveSunkenTreasure(BossProfile boss, Cardinal? lateBomb, IReadOnlyDictionary<SunkenCorner, bool>? legal)
    {
        const string id = "A2-sunken-treasure";
        if (boss.Key != BossKey.Darya) return RolePlan.Blocked(id, "Unknown", "不是海女模块");
        if (lateBomb == null || legal == null || legal.Count != 4 || legal.Values.Any(v => v == false))
            return RolePlan.Blocked(id, "Unknown", "没有完整读到四角与第一批实际安全环心，不能挑格");
        var (one, two) = lateBomb.Value switch
        {
            Cardinal.North => (SunkenCorner.NorthEast, SunkenCorner.NorthWest),
            Cardinal.South => (SunkenCorner.SouthEast, SunkenCorner.SouthWest),
            Cardinal.East => (SunkenCorner.NorthEast, SunkenCorner.SouthEast),
            _ => (SunkenCorner.NorthWest, SunkenCorner.SouthWest),
        };
        if (!legal[one] || !legal[two] || one == two)
            return RolePlan.Blocked(id, "Unknown", "晚炸球相邻的两个安全环心未同时通过复核");
        var p1 = CornerPoint(boss, one, 10f);
        var p2 = CornerPoint(boss, two, 10f);
        if (p1.DistanceTo(p2) <= 15f) return RolePlan.Blocked(id, "Unknown", "环心间距不能保持 >15");
        return RolePlan.Ready(id, "AtRingCenters",
            $"A2：晚炸球在{CardinalMath.Zh(lateBomb.Value)}：一号 {one}，二号 {two}；45815 后按 45816 实际点名再核对。",
            new(DuoSlot.One, $"进入 {one} 环心", "晚炸球范围外；与二号中心距 >15；等 45816 实际点名", p1),
            new(DuoSlot.Two, $"进入 {two} 环心", "晚炸球范围外；与一号中心距 >15；等 45816 实际点名", p2));
    }

    /// <summary>第一批已炸而晚炸球尚未确认消失时，沿各自方向平行撤出；不穿过对方或圆心。</summary>
    public static RolePlan ResolveSunkenRetreat(BossProfile boss, Cardinal? lateBomb, bool firstBatchResolved, bool lateBombResolved, bool spreadResolved)
    {
        const string id = "A2-sunken-retreat";
        if (boss.Key != BossKey.Darya || lateBomb == null || !firstBatchResolved)
            return RolePlan.Blocked(id, "Unknown", "第一批实际范围/晚炸球方向未确认");
        if (lateBombResolved) return RolePlan.Blocked(id, "Complete", spreadResolved ? "晚炸球与点名均已结算，清场" : "晚炸球已清；仍按实际点名保持分散");
        var (one, two) = lateBomb.Value switch
        {
            Cardinal.North => (SunkenCorner.NorthEast, SunkenCorner.NorthWest),
            Cardinal.South => (SunkenCorner.SouthEast, SunkenCorner.SouthWest),
            Cardinal.East => (SunkenCorner.NorthEast, SunkenCorner.SouthEast),
            _ => (SunkenCorner.NorthWest, SunkenCorner.SouthWest),
        };
        var base1 = CornerPoint(boss, one, 10f); var base2 = CornerPoint(boss, two, 10f);
        var out1 = base1.Vector + Vector2.Normalize(base1.Vector - boss.Center) * 7f; var out2 = base2.Vector + Vector2.Normalize(base2.Vector - boss.Center) * 7f;
        var p1 = Planar.From(out1); var p2 = Planar.From(out2);
        if (p1.DistanceTo(p2) <= 15f || !p1.Inside(boss, 0.5f) || !p2.Inside(boss, 0.5f))
            return RolePlan.Blocked(id, "AfterFirstBatch", "晚炸球仍可能覆盖撤离点，撤回偏好等原生躲避");
        return RolePlan.Ready(id, spreadResolved ? "LateBombPending" : "LateBombAndSpreadPending",
            "A2：第一批 45813/45814 后立即离开晚炸球范围；45816 未结算则平行撤出，不汇合到圆心。",
            new(DuoSlot.One, "沿本侧平行撤出晚炸球范围", "保持偏东；不朝二号横穿；确认晚炸球已爆才清场", p1),
            new(DuoSlot.Two, "沿本侧平行撤出晚炸球范围", "保持偏西；不朝一号横穿；确认晚炸球已爆才清场", p2));
    }

    public static Planar CornerPoint(BossProfile boss, SunkenCorner c, float offset) => c switch
    {
        SunkenCorner.NorthWest => CardinalMath.At(boss, -offset, -offset),
        SunkenCorner.NorthEast => CardinalMath.At(boss, offset, -offset),
        SunkenCorner.SouthWest => CardinalMath.At(boss, -offset, offset),
        _ => CardinalMath.At(boss, offset, offset),
    };

    // ---------- A3：只把点名者当引导人 ----------
    public static RolePlan ResolveHydrocannon(DuoSlot? targeted, bool? lock471Known, bool? castKnown)
    {
        const string id = "A3-hydrocannon";
        if (lock471Known != true || castKnown != true || targeted is not (DuoSlot.One or DuoSlot.Two))
            return RolePlan.Blocked(id, "Unknown", "Icon 471、45801/45836 或被点玩家未确认");
        var t = targeted.Value; var o = t.Other();
        var lead = new RoleDirective(t, "被点名：由首领出发朝空侧引导，锁定前不转向队友", "长 70 半宽 3；朝远离另一人的侧方引线");
        var away = new RoleDirective(o, "离开整条直线", "离开从首领出发经过引导人的整条长 70 半宽 3 直线，不只是躲开引导人");
        return t == DuoSlot.One
            ? RolePlan.Ready(id, "Locked", "A3：一号被点则一号引导、二号离线；互换同理。仇恨只辅助，不能固定一号吃。", lead, away)
            : RolePlan.Ready(id, "Locked", "A3：二号被点则二号引导、一号离线；互换同理。仇恨只辅助，不能固定二号吃。", away, lead);
    }

    // ---------- A4/A6：共用线规则 ----------
    public static RolePlan ResolveCommonTether(BossProfile boss, uint? tetherId, bool endpointsAreTheTwoPlayers, bool readOk = true)
    {
        const string id = "Darya-common-tether";
        if (boss.Key != BossKey.Darya) return RolePlan.Blocked(id, "Unknown", "不是海女模块");
        if (!readOk || tetherId == null) return RolePlan.Blocked(id, "Unknown", "连线读取失败/未知；不能当成安全或已解除");
        if (tetherId == 376 && endpointsAreTheTwoPlayers)
            return RolePlan.Ready(id, "Stretch", SharedRules.Tether376,
                new(DuoSlot.One, "376：沿互补路线继续拉开", "偏东/北的可用干格通道；不穿水或朝对方走"), new(DuoSlot.Two, "376：沿互补路线继续拉开", "偏西/南的另一条干格通道；同步拉开"));
        if (tetherId == 377 && endpointsAreTheTwoPlayers)
            return RolePlan.Ready(id, "Hold", SharedRules.Tether377,
                new(DuoSlot.One, "377：保持，不主动靠近", "到机制真实解除前维持合格距离"), new(DuoSlot.Two, "377：保持，不主动靠近", "到机制真实解除前维持合格距离"));
        if (tetherId == 376 || tetherId == 377)
            return RolePlan.Blocked(id, "Unknown", "线端确认不是当前两名玩家（可能是场景对象）");
        return RolePlan.Blocked(id, "Unknown", $"编号 {tetherId} 不是海女玩家 376/377 线；旧 129/130/3 不触发");
    }

    // ---------- A4：水格+击退数值模型（离线建议，不是服务器判定） ----------
    public sealed record TidalWaveInput(
        GridCell StartOne, GridCell StartTwo, Cardinal PushDirection, bool[,] Wet,
        bool OneImmune, bool TwoImmune, float Displacement = 25f);

    public readonly record struct GridCell(int Col, int Row)
    {
        public Planar Center => new(-16f + Col * 8f, -16f + Row * 8f); // Row 北=0；世界 Z 北为负
    }

    public sealed record TidalWaveResult(PlanState State, GridCell? StartOne, GridCell? StartTwo, Planar? EndOne, Planar? EndTwo, string Reason);

    /// <summary>连续模型：候选格中心±20 边界，直线采样；湿格按半径4格的保守覆盖。仅用于观测后规划提示。</summary>
    public static TidalWaveResult PlanTidalWave(BossProfile boss, TidalWaveInput? input)
    {
        if (boss.Key != BossKey.Darya || input == null) return new(PlanState.Blocked, null, null, null, null, "未读取水格/波向");
        if (input.Wet.GetLength(0) != 5 || input.Wet.GetLength(1) != 5) return new(PlanState.Blocked, null, null, null, null, "水格图必须为 5×5");
        if (input.Displacement is not (24f or 25f)) return new(PlanState.Blocked, null, null, null, null, "仅支持源码 24/25 两档预测；其他值需先校准");
        var d = input.PushDirection; var v = CardinalMath.Unit(d).Vector * input.Displacement;
        (GridCell Cell, Planar End)? _candidateOne = null, _candidateTwo = null;
        GridCell? Pick(bool one)
        {
            foreach (var c in one ? LaneCellsOne(d) : LaneCellsTwo(d))
            {
                if (input.Wet[c.Col, c.Row]) continue;
                var start = c.Center; var immune = one ? input.OneImmune : input.TwoImmune;
                var end = immune ? start : new Planar(start.X + v.X, start.Z + v.Y);
                if (!end.Inside(boss)) continue;
                if (!immune && (PathHitsWet(input.Wet, start, end) || IsWet(input.Wet, end))) continue;
                // 预测落点即便格心落在湿格，若免疫则原地不穿水仍可成立。
                if (one) _candidateOne = (c, end); else _candidateTwo = (c, end);
                return c;
            }
            return null;
        }
        var c1 = Pick(true); var c2 = Pick(false);
        if (c1 == null || c2 == null || _candidateOne == null || _candidateTwo == null)
            return new(PlanState.Blocked, c1, c2, _candidateOne?.End, _candidateTwo?.End, "指定分边内无满足不越界/不穿水的起点；撤回修正保留原生躲避");
        var e1 = _candidateOne.Value.End; var e2 = _candidateTwo.Value.End;
        if (e1.DistanceTo(e2) < 25f)
            return new(PlanState.Blocked, c1, c2, e1, e2, "预测落点线距不足 25；不靠回对方或换道，交给原生避险");
        return new(PlanState.Ready, c1, c2, e1, e2,
            $"推往{CardinalMath.Zh(d)} {input.Displacement:0} 码；一号{(input.OneImmune ? "已确认免疫（原地）" : "被推")}，二号{(input.TwoImmune ? "已确认免疫（原地）" : "被推")}；落点直线距 {e1.DistanceTo(e2):0.0}（模型，非结算保证）");
    }

    private static IEnumerable<GridCell> LaneCells(Cardinal push)
    {
        // 一号偏东/北；二号偏西/南。从靠近来浪的一侧开始寻找干格。
        if (push == Cardinal.North) return Enumerable.Range(0, 5).Reverse().Select(r => new GridCell(4, r));
        if (push == Cardinal.South) return Enumerable.Range(0, 5).Select(r => new GridCell(4, r));
        if (push == Cardinal.East) return Enumerable.Range(0, 5).Select(c => new GridCell(c, 0));
        return Enumerable.Range(0, 5).Reverse().Select(c => new GridCell(c, 0));
    }

    private static IEnumerable<GridCell> LaneCellsOne(Cardinal push) => LaneCells(push);
    private static IEnumerable<GridCell> LaneCellsTwo(Cardinal push)
    {
        if (push == Cardinal.North) return Enumerable.Range(0, 5).Reverse().Select(r => new GridCell(0, r));
        if (push == Cardinal.South) return Enumerable.Range(0, 5).Select(r => new GridCell(0, r));
        if (push == Cardinal.East) return Enumerable.Range(0, 5).Select(c => new GridCell(c, 4));
        return Enumerable.Range(0, 5).Reverse().Select(c => new GridCell(c, 4));
    }
    private static bool IsWet(bool[,] wet, Planar p)
    {
        var c = (int)MathF.Round((p.X + 16f) / 8f); var r = (int)MathF.Round((p.Z + 16f) / 8f);
        if (c is < 0 or > 4 || r is < 0 or > 4) return false;
        // 8×8 湿格；落点四舍五入到所属格，再检查该格是否危险。
        return wet[c, r];
    }
    private static bool PathHitsWet(bool[,] wet, Planar a, Planar b)
    {
        var len = a.DistanceTo(b); var steps = Math.Max(1, (int)MathF.Ceiling(len / 0.25f));
        for (var i = 0; i <= steps; i++) { var t = i / (float)steps; if (IsWet(wet, new(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t))) return true; }
        return false;
    }

    public static RolePlan TidalWaveHints(BossProfile boss, TidalWaveInput? input)
    {
        const string id = "A4-tidal-wave";
        var r = PlanTidalWave(boss, input);
        if (r.State != PlanState.Ready || r.StartOne == null || r.StartTwo == null || r.EndOne == null || r.EndTwo == null)
            return RolePlan.Blocked(id, "Unknown", r.Reason);
        return RolePlan.Ready(id, $"OneStarts={r.StartOne},TwoStarts={r.StartTwo}", r.Reason,
            new(DuoSlot.One, $"第一波：从干格 {r.StartOne} 起，{(input!.OneImmune ? "确认免疫原地" : "随浪被推到预测终点")}", $"预测终点 ({r.EndOne.Value.X:0.0},{r.EndOne.Value.Z:0.0})；等第一波实际结算与第二波方向再算，不强制换边", r.EndOne),
            new(DuoSlot.Two, $"第一波：从干格 {r.StartTwo} 起，{(input.TwoImmune ? "确认免疫原地" : "随浪被推到预测终点")}", $"预测终点 ({r.EndTwo!.Value.X:0.0},{r.EndTwo.Value.Z:0.0})；同步复核线色，377 不靠回去", r.EndTwo));
    }

    // ---------- A5：隐形泡泡，只读完整的两份大圈 ----------
    public static RolePlan ResolveSwimmingInTheAir(BossProfile boss, bool bubblesCaptured, IReadOnlyCollection<SunkenCorner>? safeCorners,
        bool spreadOneKnown, bool spreadTwoKnown, bool unexpected47089)
    {
        const string id = "A5-swimming-in-the-air";
        if (boss.Key != BossKey.Darya) return RolePlan.Blocked(id, "Unknown", "不是海女模块");
        if (unexpected47089) return RolePlan.Blocked(id, "Withdrawn", "意外出现 47089 分摊读条：撤销双人预判，记录人数/目标/同帧事件并保留原生躲避");
        if (!bubblesCaptured || safeCorners == null) return RolePlan.Blocked(id, "Unknown", "0x1EBF1B 隐形泡泡未完整采集；模型隐藏不等于没有");
        if (!spreadOneKnown || !spreadTwoKnown) return RolePlan.Blocked(id, "Unknown", "只读到一份 45811 或另一份读取失败：未知不是没有点名，禁止向队友靠近");
        if (safeCorners.Count != 2) return RolePlan.Blocked(id, "Unknown", $"安全角数量={safeCorners.Count}，只有恰剩两个合法角才按双分散分工");
        var ordered = safeCorners.OrderByDescending(c => CornerPoint(boss, c, 18f).X).ThenBy(c => CornerPoint(boss, c, 18f).Z).ToList();
        var one = ordered[0]; var two = ordered[1]; var p1 = CornerPoint(boss, one, 18f); var p2 = CornerPoint(boss, two, 18f);
        if (one == two || p1.DistanceTo(p2) <= 15f || !p1.Inside(boss) || !p2.Inside(boss)) return RolePlan.Blocked(id, "Unknown", "两角不互补或距离不足 >15；不追队友");
        return RolePlan.Ready(id, "TwoSpreadsConfirmed",
            SharedRules.WorldAxis + " A5：两份 45811 半径 15 都是大圈；只剩两个安全角，一号偏东（同列取北），二号另一角。",
            new(DuoSlot.One, $"去 {one} 角，独站", "环境泡与两份点名都结算前不离开、不向二号靠近；保持 >15", p1),
            new(DuoSlot.Two, $"去 {two} 角，独站", "不与一号同角或靠近；两份点名与隐藏泡泡结算后再动", p2));
    }

    // ---------- A6：相对扇形与互补安全区 ----------
    public static (Quadrant One, Quadrant Two) RemainingSectorsForEastWestPriority(Quadrant blocked, Quadrant oppositeBlocked)
    {
        var all = new[] { Quadrant.NorthEast, Quadrant.NorthWest, Quadrant.SouthEast, Quadrant.SouthWest };
        var free = all.Where(q => q != blocked && q != oppositeBlocked).OrderByDescending(q => q is Quadrant.NorthEast or Quadrant.SouthEast).ThenBy(q => q is Quadrant.NorthEast or Quadrant.NorthWest).ToList();
        return (free[0], free[1]);
    }

    public static RolePlan ResolveSecondCurrent(BossProfile boss, bool wallsAndSectorsKnown, Quadrant? blocked, Quadrant? blockedOpposite,
        uint? tetherId, bool endpointsAreTheTwoPlayers)
    {
        const string id = "A6-second-current";
        if (boss.Key != BossKey.Darya || !wallsAndSectorsKnown || blocked == null || blockedOpposite == null)
            return RolePlan.Blocked(id, "Unknown", "两张水墙或相对扇形未完整读到");
        if (!AreOpposite(blocked.Value, blockedOpposite.Value)) return RolePlan.Blocked(id, "Unknown", "扇形不是相对两个 90° 扇区，无法确定对角安全区");
        var line = ResolveCommonTether(boss, tetherId, endpointsAreTheTwoPlayers);
        if (!line.IsReady) return RolePlan.Blocked(id, "Unknown", "A6 水线：" + line.BlockReason);
        var (one, two) = RemainingSectorsForEastWestPriority(blocked.Value, blockedOpposite.Value);
        var p1 = QuadrantPoint(boss, one); var p2 = QuadrantPoint(boss, two);
        if (p1.DistanceTo(p2) < 25f) return RolePlan.Blocked(id, "Unknown", "两剩余扇区落点线距不足");
        return RolePlan.Ready(id, line.Stage, line.SharedRule + " A6：相对扇区外，一号取偏东的安全对角，二号偏西；只沿各自干格，不跟对方挤同格。",
            new(DuoSlot.One, $"去偏东安全区 {one}，水墙经过后只进刚炸过的干格", "不横穿两张水墙间的危险带；377 仍不靠回去", p1),
            new(DuoSlot.Two, $"去偏西安全区 {two}，沿另一条通道同步", "不跟一号挤同格或同通道；按真实波次修正", p2), false);
    }

    private static bool AreOpposite(Quadrant a, Quadrant b) =>
        a == Quadrant.NorthEast && b == Quadrant.SouthWest || a == Quadrant.SouthWest && b == Quadrant.NorthEast ||
        a == Quadrant.NorthWest && b == Quadrant.SouthEast || a == Quadrant.SouthEast && b == Quadrant.NorthWest;
    public static Planar QuadrantPoint(BossProfile boss, Quadrant q) => CardinalMath.At(boss, q is Quadrant.NorthEast or Quadrant.SouthEast ? 12f : -12f, q is Quadrant.SouthEast or Quadrant.SouthWest ? 12f : -12f);

    // ---------- A7：强制行进，按本人 SID 反推面向 ----------
    public enum ForcedMarchState { Unknown, Forward2161, Backward2162, Left2163, Right2164 }
    public sealed record ForcedMarchInput(DuoSlot Slot, ForcedMarchState State, Planar Self, float PredictedDistance = 18f, bool FallbackNorthAllowed = true, bool FallbackSouthAllowed = true, bool PrimaryBlocked = false);

    public static Cardinal RequiredFacing(Cardinal desired, ForcedMarchState state) => state switch
    {
        ForcedMarchState.Forward2161 => desired,
        ForcedMarchState.Backward2162 => CardinalMath.Opposite(desired),
        ForcedMarchState.Left2163 => CardinalMath.Right(desired), // 面朝南左转才向东
        ForcedMarchState.Right2164 => CardinalMath.Left(desired),
        _ => throw new ArgumentOutOfRangeException(nameof(state)),
    };

    public static RolePlan ResolveForcedMarch(BossProfile boss, ForcedMarchInput? input)
    {
        const string id = "A7-alluring-order";
        if (boss.Key != BossKey.Darya || input == null || input.Slot is not (DuoSlot.One or DuoSlot.Two))
            return RolePlan.Blocked(id, "Unknown", "未确认编号、本人强制行进 SID 或起点");
        if (input.State == ForcedMarchState.Unknown) return RolePlan.Blocked(id, "Unknown", "本人 SID 2161–2164 未读到；不能猜面朝，暂停输出等原生处理");
        if (input.PredictedDistance is <= 0 or > 30) return RolePlan.Blocked(id, "Unknown", "行进距离不在模型范围");
        if (!input.Self.Inside(boss)) return RolePlan.Blocked(id, "Unknown", "本人起点不在场界内");
        var preferred = input.Slot == DuoSlot.One ? Cardinal.East : Cardinal.West;
        var candidates = new List<(Cardinal Dir, bool Allowed)> { (preferred, !input.PrimaryBlocked) };
        if (preferred != Cardinal.North) candidates.Add((Cardinal.North, input.FallbackNorthAllowed));
        if (preferred != Cardinal.South) candidates.Add((Cardinal.South, input.FallbackSouthAllowed));
        foreach (var (dir, allowed) in candidates)
        {
            if (!allowed) continue;
            var end = input.Self.Moved(dir, input.PredictedDistance);
            if (!end.Inside(boss)) continue;
            var face = RequiredFacing(dir, input.State);
            var own = new RoleDirective(input.Slot, $"预览：强制行进{CardinalMath.Zh(dir)}：{input.State} 必须面朝{CardinalMath.Zh(face)}；预测终点 ({end.X:0.0},{end.Z:0.0})",
                "锁定面向期间暂停自动转身输出；等本人 Hydrobullet 结算；速度/距离未实机校准。预测终点不是出发前要走到的 PreferredPoint，本预览不提交移动。");
            var other = new RoleDirective(input.Slot.Other(), "由另一台电脑按本人实际 SID 独立计算", "不要替对方转身或走向对方终点");
            return input.Slot == DuoSlot.One
                ? RolePlan.Ready(id, $"SID{(int)input.State}/{input.State}",
                $"A7：一号优先向东终点，二号优先向西；东西不可行按统一次序北→南。当前为源码约 {input.PredictedDistance:0} 码预测，待 SID1257 与落点校准。",
                own, other, true)
                : RolePlan.Ready(id, $"SID{(int)input.State}/{input.State}",
                $"A7：一号优先向东终点，二号优先向西；东西不可行按统一次序北→南。当前为源码约 {input.PredictedDistance:0} 码预测，待 SID1257 与落点校准。",
                other, own, true);
        }
        return RolePlan.Blocked(id, "NoSafeEndpoint", "向东/西及北/南后备终点均不可用；保留原生处理，不临时抢对方区域");
    }

    public static RolePlan ResolveForcedMarchPair(BossProfile boss, ForcedMarchInput? one, ForcedMarchInput? two)
    {
        const string id = "A7-alluring-order";
        if (one == null || two == null || one.Slot != DuoSlot.One || two.Slot != DuoSlot.Two)
            return RolePlan.Blocked(id, "Unknown", "两端固定编号输入缺失");
        var pair = DaryaForcedMarchPairPlanner.Plan(boss, one, two);
        if (!pair.Valid || pair.One is not { } c1 || pair.Two is not { } c2)
            return RolePlan.Blocked(id, "Unknown", pair.Reason);
        var d1 = new RoleDirective(DuoSlot.One, $"A7 预览仅预测：一号从({c1.Start.X:0.0},{c1.Start.Z:0.0})沿{CardinalMath.Zh(c1.Direction)}被推行进，需面朝{CardinalMath.Zh(c1.RequiredFacing)}；预测终点({c1.PredictedEnd.X:0.0},{c1.PredictedEnd.Z:0.0})不是出发前目标",
            "由成对枚举同时验证两端预测落点在场内且间距 >15；先确认面向状态，等真实位移与结算，未实机校准前仅预览，不派发移动。");
        var d2 = new RoleDirective(DuoSlot.Two, $"A7 预览仅预测：二号从({c2.Start.X:0.0},{c2.Start.Z:0.0})沿{CardinalMath.Zh(c2.Direction)}被推行进，需面朝{CardinalMath.Zh(c2.RequiredFacing)}；预测终点({c2.PredictedEnd.X:0.0},{c2.PredictedEnd.Z:0.0})不是出发前目标",
            "由成对枚举同时验证两端预测落点在场内且间距 >15；先确认面向状态，等真实位移与结算，未实机校准前仅预览，不派发移动。");
        return RolePlan.Ready(id, $"{c1.Direction}/{c1.RequiredFacing}|{c2.Direction}/{c2.RequiredFacing}", pair.Reason, d1, d2, true);
    }
}
