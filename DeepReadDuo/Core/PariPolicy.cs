namespace DeepReadDuo.Core;

public enum CurseStatus { Unknown, None, Alone4615, Alone4616 }
public enum GemCoverage { Unknown, Free, Covered }

public static class PariPolicy
{
    public const string Shared = "帕里：以实际飞行方向、真实线端、状态与命中为准；不按秒数、镜头或固定四角猜。";
    public static readonly string[] FlightCasts = { "45426", "45427" };
    public static readonly uint[] GemCrossIds = { 45499, 47397 };

    // ---------- C1：45426 斩右 → 去左；45427 斩左 → 去右 ----------
    public static Cardinal SafeSideOfFlight(uint castId, Cardinal heading) => castId switch
    {
        45426 => CardinalMath.Left(heading),
        45427 => CardinalMath.Right(heading),
        _ => throw new ArgumentOutOfRangeException(nameof(castId), "仅 45426/45427 是斩侧读条"),
    };

    public static RolePlan ResolveFlightSegment(BossProfile boss, uint castId, Cardinal heading, int segment, bool trueRouteConfirmed, uint? nearbyTetherId = null)
    {
        const string id = "C1-fire-flight";
        if (boss.Key != BossKey.PariOfPlenty) return RolePlan.Blocked(id, "Unknown", "不是帕里模块");
        if (castId is not (45426 or 45427)) return RolePlan.Blocked(id, "Unknown", "缺少本段 45426/45427");
        if (segment is < 1 or > 3) return RolePlan.Blocked(id, "Unknown", "本体单次只有三段；分身和 47025/47026 假路径不能共用段计数");
        if (nearbyTetherId == 355) return RolePlan.Blocked(id, "Route355NotHandoff", "TID 355 是路线辅助对象 0x4A75 之间的线，不是玩家接线；不得据此交接或截线");
        if (!trueRouteConfirmed) return RolePlan.Blocked(id, "RouteUnconfirmed", "连续起终点无法排除假路：只看本体实际移动，不追 355 假路径");
        var safe = SafeSideOfFlight(castId, heading);
        var p1 = CardinalMath.At(boss, CardinalMath.Dx(safe) * 12f + CardinalMath.Dx(safe is Cardinal.East or Cardinal.West ? safe : Cardinal.East) * 3f, CardinalMath.Dz(safe) * 12f + 3f);
        var p2 = new Planar(2 * boss.Center.X - p1.X, 2 * boss.Center.Y - p1.Z);
        return RolePlan.Ready(id, $"Segment{segment}:Fly{CardinalMath.Zh(heading)}:{castId}:Safe{safe}", Shared + " 每段跟真实飞行方向重新算，拐弯不继承上段左右。",
            new(DuoSlot.One, $"第 {segment} 段：飞行向{CardinalMath.Zh(heading)}、{castId} 斩{(castId == 45426 ? "右" : "左")}：去{CardinalMath.Zh(safe)}侧未被扫的一边", "避开初始窄条；三段后 45447 立刻去真实落点脚下躲甜甜圈", p1),
            new(DuoSlot.Two, $"第 {segment} 段：去{CardinalMath.Zh(safe)}侧未被扫的一边，可与一号同侧", "假路径 47025/47026 不覆盖本体连续轨迹；落地后也可站一起躲圈", p2));
    }

    public static RolePlan ResolveDonutDrop(BossProfile boss, bool atRealLandingPoint)
    {
        const string id = "C1-fire-flight-drop";
        if (boss.Key != BossKey.PariOfPlenty) return RolePlan.Blocked(id, "Unknown", "不是帕里模块");
        if (!atRealLandingPoint) return RolePlan.Blocked(id, "LandingUnknown", "45447 后真实落点未确认；跟模型实际位置，不跟假路径或地面预警");
        return RolePlan.Ready(id, "AtRealDrop", Shared + " 45447 真落点内躲甜甜圈，模型内半径约 7.7；两人可同格。",
            new(DuoSlot.One, "立刻去本体真实落点脚下", "等落地爆炸结束再回位；不要站在窄条外圈"), new(DuoSlot.Two, "立刻去同一个真实落点脚下", "可与一号同格，不另分边"));
    }

    // ---------- C2：两轮分身、红宝石十字、TID 9 后反跑 ----------
    public static RolePlan ResolveDoubling(BossProfile boss, Cardinal? safeHalf, bool tetheredPlayers9, bool tetherReleasedAfterChainBreak, int roundInstance)
    {
        const string id = "C2-doubling";
        if (boss.Key != BossKey.PariOfPlenty) return RolePlan.Blocked(id, "Unknown", "不是帕里模块");
        if (roundInstance is < 1 or > 2) return RolePlan.Blocked(id, "Unknown", "Doubling 共两轮，每轮从新分身/宝石/新链重算，不继承上轮");
        if (tetherReleasedAfterChainBreak) return RolePlan.Blocked(id, "ChainBrokenWait", "链已真实解除：立刻停止向墙走，等当前十字与斩击过后再一起回中；下一轮重新观察");
        if (safeHalf == null) return RolePlan.Blocked(id, "HalfUnknown", "45428/45429 斩面与 45499 十字尚未得到安全半边");
        var half = safeHalf.Value;
        if (!tetheredPlayers9)
            return RolePlan.Blocked(id, "WaitFor9", "尚未确认玩家间 TID 9：先在近场中的共同安全处靠拢观察，不提前反跑；未指定固定断链距离/秒数");
        var (one, two) = half switch
        {
            Cardinal.North => (Quadrant.NorthEast, Quadrant.NorthWest),
            Cardinal.South => (Quadrant.SouthEast, Quadrant.SouthWest),
            Cardinal.East => (Quadrant.NorthEast, Quadrant.SouthEast),
            _ => (Quadrant.NorthWest, Quadrant.SouthWest),
        };
        // 第一轮按当前安全半边取缝；第二轮从对侧重新取缝，不复用第一轮的存活状态。
        // 真实缝隙仍须按十字覆盖复核；这里只给方向偏好。
        var eastFirst = half is Cardinal.North or Cardinal.South;
        var side = roundInstance == 1 ? 1f : -1f;
        var p1 = eastFirst
            ? new Planar(boss.Center.X + side * 6f, boss.Center.Y + (half == Cardinal.North ? -9f : 9f))
            : new Planar(boss.Center.X + (half == Cardinal.East ? 9f : -9f), boss.Center.Y + side * -6f);
        var p2 = eastFirst
            ? new Planar(boss.Center.X - side * 6f, boss.Center.Y + (half == Cardinal.North ? -9f : 9f))
            : new Planar(boss.Center.X + (half == Cardinal.East ? 9f : -9f), boss.Center.Y + side * 6f);
        return RolePlan.Ready(id, $"Round{roundInstance}:Half{half}:Tether9", Shared + " 看到两名玩家之间的 TID 9 才向相反方向跑；十字半宽 5、斩面与链均用实际状态；没有固定断链距离或时间。",
            new(DuoSlot.One, (half is Cardinal.North or Cardinal.East) ? $"安全半边偏{CardinalMath.Zh(half)}：一号取偏东/偏北的缝，二号反之，同步反跑" : "安全半边偏西/南：一号取偏东/偏北的缝，与二号相反方向", "路线同时避开十字与分身斩面；不穿墙", p1),
            new(DuoSlot.Two, half is Cardinal.North or Cardinal.East ? $"去另一半：二号取偏西/偏南的缝，与一号保持相反方向" : "去另一半：二号取偏西/偏南的缝，一号取偏东/偏北", "不可直接拉开时仅在确认来得及返回时向两侧拉；真实解除立刻停止向墙", p2));
    }

    public static RolePlan ResolveAfterDoubling45518(BossProfile boss, DuoSlot? targeted)
    {
        const string id = "C2-45518";
        if (boss.Key != BossKey.PariOfPlenty) return RolePlan.Blocked(id, "Unknown", "不是帕里模块");
        if (targeted is not (DuoSlot.One or DuoSlot.Two)) return RolePlan.Blocked(id, "Unknown", "缺少 45518 实际点名目标");
        var t = targeted.Value; var o = t.Other();
        var far = new RoleDirective(t, "45518 点你：你远离搭档，另一人离开你半径 4", "不是分摊；别朝搭档靠");
        var leave = new RoleDirective(o, "45518 点是搭档：你处于其半径 4 内则离开", "无需进入任何分摊圈");
        return t == DuoSlot.One ? RolePlan.Ready(id, "TargetOne", Shared, far, leave) : RolePlan.Ready(id, "TargetTwo", Shared, leave, far);
    }

    // ---------- C3：四刀半场与暗线；命中 45475 与持线分开确认 ----------
    public static RolePlan ResolveLongNightsRound(BossProfile boss, int roundIndex, Cardinal safeHalf,
        DuoSlot firstHolder, int confirmedHits, DuoSlot? actualLineOwner, bool? receiverDownKnown, DuoSlot? actualHitTarget, bool halfLineConsistent = true)
        => PariLongNightsResolver.Resolve(boss, roundIndex, safeHalf, firstHolder, confirmedHits, actualLineOwner,
            receiverDownKnown, actualHitTarget, halfLineConsistent).ToRolePlan(boss, safeHalf);

    private static DuoSlot expectedFor(int hitIndex, DuoSlot first) => hitIndex % 2 == 0 ? first : first.Other();

    // ---------- C4：4615 双孤独分散；4616 单点同格；未知绝不按空状态处理 ----------
    public static RolePlan ResolvePariCurse(BossProfile boss, CurseStatus one, CurseStatus two, Planar? cellA, Planar? cellB, bool commonCellBAgreed = false)
    {
        const string id = "C4-pari-curse";
        if (boss.Key != BossKey.PariOfPlenty) return RolePlan.Blocked(id, "Unknown", "不是帕里模块");
        if (one == CurseStatus.Unknown || two == CurseStatus.Unknown) return RolePlan.Blocked(id, "StatusUnknown", "至少一人诅咒状态未读到：不能把读取失败或单边未见图标当成无诅咒；不集合，保留躲十字");
        if ((one == CurseStatus.Alone4615) != (two == CurseStatus.Alone4615)) return RolePlan.Blocked(id, "AbnormalCombination", "只见到一个 4615 或状态组合异常；不抢先集合，等完整状态");
        if (one == CurseStatus.Alone4616 && two == CurseStatus.Alone4616) return RolePlan.Blocked(id, "AbnormalDouble4616", "两人同时 4616 不在标准表内；不猜，保留躲十字");
        if (cellA == null || cellB == null) return RolePlan.Blocked(id, "GemCellsUnknown", "45496/47397 十字未给出两个合法格；只画已知危险，不选点");
        if (one == CurseStatus.Alone4615 && two == CurseStatus.Alone4615)
        {
            if (cellA.Value.DistanceTo(cellB.Value) <= 15f) return RolePlan.Blocked(id, "CellsTooClose", "甲乙格心距不大于 15，需按宝石实际十字另找可外扩的合法格");
            return RolePlan.Ready(id, "Double4615:Split", Shared + " 双 4615：双孤独，两人分格。甲=靠东、同列靠北；乙=余下。",
                new(DuoSlot.One, $"进甲格 ({cellA.Value.X:0.0},{cellA.Value.Z:0.0}) 站稳，与二号距 >15", "按 45521/45522 实际结算再解除；十字单独等结束", cellA), new(DuoSlot.Two, $"进乙格 ({cellB.Value.X:0.0},{cellB.Value.Z:0.0}) 站稳，与一号距 >15", "若格心不足远，只在各自格内向外调整；不向一号靠", cellB));
        }
        // 单 4616 + 另一人确认无诅咒：两人都进同一点名者 15 范围圈（贴住），点名者可稳在甲格。
        var carrier = one == CurseStatus.Alone4616 ? DuoSlot.One : two == CurseStatus.Alone4616 ? DuoSlot.Two : (DuoSlot?)null;
        if (carrier == null) return RolePlan.Blocked(id, "NoCurse", "两人均确认无诅咒：不产生分摊/分散指令，保留躲十字");
        var target = commonCellBAgreed ? cellB.Value : cellA.Value;
        if (commonCellBAgreed)
        {
            // 只有两端一致的备用格证据才能改乙；这里把该证据作为显式参数。
            if (target.DistanceTo(cellB.Value) > 0.01f) return RolePlan.Blocked(id, "InconsistentFallback", "备用格不一致");
        }
        var c = new RoleDirective(carrier.Value, $"你是唯一 4616：进{(commonCellBAgreed ? "乙" : "甲")}格 ({target.X:0.0},{target.Z:0.0}) 定点贴住，不要远离搭档", "两人必须同时在你的 15 范围内；离开或只剩一人会失败", target);
        var partner = new RoleDirective(carrier.Value.Other(), $"搭档是唯一 4616：即使你没有图标，也必须进同一{(commonCellBAgreed ? "乙" : "甲")}格并贴住搭档", "必须实际进入点名者 15 范围；等 45521/45522 结算且分摊解除才走", target);
        return carrier == DuoSlot.One ? RolePlan.Ready(id, "Single4616One:Stack", Shared, c, partner) : RolePlan.Ready(id, "Single4616Two:Stack", Shared, partner, c);
    }

    // ---------- C5：双分身往返，同一剩余扇区 ----------
    public static RolePlan ResolveTwinFlight(BossProfile boss, int leg, Cardinal? firstSafeHalf, Cardinal? secondSafeHalf, bool identitiesDistinct, bool crossFilterComplete)
    {
        const string id = "C5-twin-flight";
        if (boss.Key != BossKey.PariOfPlenty) return RolePlan.Blocked(id, "Unknown", "不是帕里模块");
        if (!identitiesDistinct) return RolePlan.Blocked(id, "TwinIdentityUnknown", "两只分身（边上/角上）归属无法区分：暂停给点，不能共用危险半场");
        if (!crossFilterComplete) return RolePlan.Blocked(id, "CrossUnknown", "45043 中央十字未完整扣除，剩余扇区未知");
        if (leg is < 1 or > 3) return RolePlan.Blocked(id, "Unknown", "仅去程、返程、回中三阶段");
        if (leg == 3) return RolePlan.Ready(id, "ReturnCenter", Shared + " 两趟飞行结束后一起回中；没有新 TID 9 锁链就不分边。", new(DuoSlot.One, "回到共同安全近场中位置", "继续避残余宝石/范围"), new(DuoSlot.Two, "与一号同回一块安全区", "不要按旧锁链继续分边"));
        var half = leg == 1 ? firstSafeHalf : secondSafeHalf;
        if (half == null) return RolePlan.Blocked(id, leg == 1 ? "FirstHalfUnknown" : "SecondHalfUnknown", "未按真实飞行段/46946/46947 算出本次两分身危险半场");
        var h = half.Value;
        var p = CardinalMath.At(boss, h == Cardinal.East ? 8 : h == Cardinal.West ? -8 : 0, h == Cardinal.North ? -10 : h == Cardinal.South ? 10 : -3);
        return RolePlan.Ready(id, leg == 1 ? $"Outbound:{h}" : $"Return:{h}", Shared + " 两只分身分别按真实飞行段，减去中央宝石十字；两人同进同一剩余扇区；返程按返程方向重新算。",
            new(DuoSlot.One, $"{(leg == 1 ? "去程" : "返程")}安全半场偏{CardinalMath.Zh(h)}：进该剩余扇区，与二号同块", "不因旧习惯分边；无新锁链不分", p),
            new(DuoSlot.Two, $"同进{CardinalMath.Zh(h)}的同一剩余扇区", "避开中央 45043 十字，不单独分另一侧；返程不继承去程方向", p));
    }

    // ---------- C6：随时响应 Icon 318 集合；第四轮前不把预留集合区耗尽 ----------
    public static RolePlan ResolveFireWell(BossProfile boss, int ringsPlaced, bool icon318Seen, DuoSlot? iconTarget, bool spell45528Resolved, bool bothInsideRadius6Known = false, bool markedTargetAlive = true)
    {
        const string id = "C6-fire-well";
        if (boss.Key != BossKey.PariOfPlenty) return RolePlan.Blocked(id, "Unknown", "不是帕里模块");
        if (ringsPlaced is < 0 or > 4) return RolePlan.Blocked(id, "Unknown", "双圈以实际落圈批次计 0–4，一组两目标只算一轮");
        if (spell45528Resolved) return RolePlan.Blocked(id, "Complete", "45528 已结算：解除集合，继续避残火与 45487 火球；等下一轮/阶段实际事件");
        if (!markedTargetAlive) return RolePlan.Blocked(id, "TargetGone", "点名目标已死/离场；不能把尸体位置当集合点");
        if (icon318Seen)
        {
            if (iconTarget is not (DuoSlot.One or DuoSlot.Two)) return RolePlan.Blocked(id, "IconUnknown", "318 已见但目标未知；不能猜谁定点");
            var t = iconTarget.Value; var o = t.Other();
            var hold = new RoleDirective(t, $"Icon 318 点你：立即在预留集合点稳住，二号进你半径 6 同圈；不要等第四轮", "45528 预测约 3 秒，实际以读条/命中原生为准；还要引圈时仅在实际锁定后一起离开危险区，结算瞬间必须同圈");
            var join = new RoleDirective(o, $"进点名者 {t} 的半径 6 圈并贴住，实际两人同圈", "只在确认锁定后随引导人离开；45528 真正结算前不要提前散开");
            return t == DuoSlot.One ? RolePlan.Ready(id, "Icon318:StackImmediate", Shared + " 318 一出现即安排集合，不等第四轮；四组双圈计数独立。", hold, join) : RolePlan.Ready(id, "Icon318:StackImmediate", Shared + " 318 一出现即安排集合，不等第四轮；四组双圈计数独立。", join, hold);
        }
        return RolePlan.Ready(id, ringsPlaced >= 4 ? "RingsPlaced:StillAwait318OrDisband" : $"Rings{ringsPlaced}:ReserveCommonCleanZone",
            Shared + " 一号从共同安全外侧顺时针引圈，二号同步预选同一落点，锁定后一起移去下一空地；始终提前留两人都可进的一块干净区，不提前耗尽。",
            new(DuoSlot.One, "按实际落圈批次引导：圈锁定后和二号一起移去下一块空地，保留 318 集合点", "45528 未读到时继续避火球/残火；全屏 45516 仅提示治疗减伤"),
            new(DuoSlot.Two, "与一号预选同一落点，看到锁定一起离开，不持续追人坐标", "Icon 318 一出现立刻转同圈，不等第四组；仅 45528 实际结算后散开"));
    }
}
