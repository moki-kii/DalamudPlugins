namespace DeepReadDuo.Core;

[Flags]
public enum DirectionMask { None = 0, East = 1, West = 2, South = 4, North = 8 }

/// <summary>剑士个人方向盘。Unknown 与“完整读取且无红区”严格区分。</summary>
public readonly record struct SwordWheel(bool Known, DirectionMask Red)
{
    public static SwordWheel Unknown => new(false, DirectionMask.None);
    public bool CanTake(Cardinal dir) => Known && !Red.HasFlag(CardinalMath.Flag(dir));
    public bool IsRed(Cardinal dir) => Known && Red.HasFlag(CardinalMath.Flag(dir));
    public SwordWheel Hit(Cardinal dir) => Known ? this with { Red = Red | CardinalMath.Flag(dir) } : this;

    /// <summary>某一整条轴的两面都已红。仅描述本帧方向盘，不推断后续出线或结算。</summary>
    public bool HasFullAxis => Known &&
        (((Red & (DirectionMask.East | DirectionMask.West)) == (DirectionMask.East | DirectionMask.West)) ||
         ((Red & (DirectionMask.North | DirectionMask.South)) == (DirectionMask.North | DirectionMask.South)));

    /// <summary>当前还没有整轴全红，而承受 dir 这一刀后会首次封死一条整轴。只用于已确认可承受的方向。</summary>
    public bool WouldSealFirstAxis(Cardinal dir) => Known && CanTake(dir) && !HasFullAxis && Hit(dir).HasFullAxis;

    /// <summary>若由本人承受 dir，本次结算后的方向盘是否会出现至少一条整轴全红。</summary>
    public bool WouldHaveFullAxisAfter(Cardinal dir) => Known && Hit(dir).HasFullAxis;

    /// <summary>只接受 4773–4787；其余值不猜。mask = sid - 4772，E/W/S/N = 1/2/4/8。</summary>
    public static SwordWheel DecodeSid(uint sid)
    {
        if (sid is < 4773 or > 4787) return Unknown;
        var mask = (DirectionMask)(sid - 4772);
        if ((mask & ~(DirectionMask.East | DirectionMask.West | DirectionMask.South | DirectionMask.North)) != 0) return Unknown;
        return new(true, mask);
    }
}

public static class SwordPolicy
{
    public const string Shared = "剑士：方向盘绑定世界方向，个人红区不共享、不按所选象限猜来向。";
    public static Cardinal? LineDirection(uint tid) => tid switch
    {
        357 => Cardinal.North, 358 => Cardinal.East, 359 => Cardinal.West, 360 => Cardinal.South, _ => null,
    };

    // ---------- B1：357–360 可接；371 是追人折线的引导，不能接 ----------
    public static RolePlan ResolveB1(BossProfile boss, DuoSlot? holder, uint? tetherId, SwordWheel one, SwordWheel two, bool lineAmbiguous = false)
    {
        const string id = "B1-portent-transfer";
        if (boss.Key != BossKey.LoneSwordmaster) return RolePlan.Blocked(id, "Unknown", "不是剑士模块");
        if (tetherId == 371) return RolePlan.Blocked(id, "Guided371", "371 是剑源→转折点→玩家的引导折线，只由被追者处理，不能按交接线截取");
        var dir = tetherId is { } t ? LineDirection(t) : null;
        if (dir == null || holder is not (DuoSlot.One or DuoSlot.Two)) return RolePlan.Blocked(id, "Unknown", "缺少明确的玩家持有 357–360 线；其他线不触发");
        if (lineAmbiguous) return RolePlan.Blocked(id, "AmbiguousLine", "出现不明第二条线/端点冲突，取消交接");
        if (!one.Known || !two.Known) return RolePlan.Blocked(id, "WheelUnknown", "至少一人的方向盘未知；不能判断资格，不猜无红区");
        var h = holder.Value; var o = h.Other();
        var hw = h == DuoSlot.One ? one : two; var ow = o == DuoSlot.One ? one : two;
        var holderCan = hw.CanTake(dir.Value); var otherCan = ow.CanTake(dir.Value);
        // 提前转交必须同时满足：持线人当前可承受，但吃下会首次封死整条轴；接手人当前可承受，
        // 且吃下后仍不会出现任何整轴全红。只有此时“交给另一人可避免封轴”才可由本帧方向盘确定。
        if (holderCan && otherCan && hw.WouldSealFirstAxis(dir.Value) && !ow.WouldHaveFullAxisAfter(dir.Value))
        {
            var opposite = CardinalMath.Zh(CardinalMath.Opposite(dir.Value)); var axis = dir.Value is Cardinal.North or Cardinal.South ? "南北轴" : "东西轴";
            var giveEarly = new RoleDirective(h, $"提前转交：当前{CardinalMath.Zh(dir.Value)}面未红，但已有{opposite}面红；吃下后将封死{axis}，主动向外让出首领到自己的线，等线转移",
                "这是为避免本人首次整轴全红而提前转交；端点真正转到搭档前不自行吃下，转移后不要走回线上");
            var takeEarly = new RoleDirective(o, $"当前{CardinalMath.Zh(dir.Value)}面未红，吃下后不会形成整轴全红；在 BossMod 原生路线可行时进入首领与持线人之间截线，端点变成自己后站稳",
                "按当帧方向盘判断可避免持线人封轴；确认端点/实际受击后再刷新，不把建议当作交接成功");
            return h == DuoSlot.One
                ? RolePlan.Ready(id, "PreventSealGiveOneTakeTwo", Shared, giveEarly, takeEarly)
                : RolePlan.Ready(id, "PreventSealGiveTwoTakeOne", Shared, takeEarly, giveEarly);
        }
        if (holderCan)
        {
            var hold = new RoleDirective(h, $"保持 {tetherId} 的{CardinalMath.Zh(dir.Value)}面线，留出不穿搭档的线段", "本方向未红；不要主动把线塞给搭档；46653 实际受击后刷新");
            var stayOut = new RoleDirective(o, "站在线外，不抢", "当前持有人可吃；两人都能吃时默认保留持线人");
            return h == DuoSlot.One ? RolePlan.Ready(id, "Keep", Shared, hold, stayOut) : RolePlan.Ready(id, "Keep", Shared, stayOut, hold);
        }
        if (otherCan)
        {
            var give = new RoleDirective(h, $"本方向{CardinalMath.Zh(dir.Value)}已红：向外让出首领到自己的线，等线转移", "端点真正转到搭档前不自行吃下；转移后不要走回线上");
            var take = new RoleDirective(o, $"本方向{CardinalMath.Zh(dir.Value)}未红：进入首领与持线人之间截线，端点变成自己后站稳", "确认端点/受击/束缚后再刷新红区；不要只看到线动画就认为交接成功");
            return h == DuoSlot.One ? RolePlan.Ready(id, "GiveOneTakeTwo", Shared, give, take) : RolePlan.Ready(id, "GiveTwoTakeOne", Shared, take, give);
        }
        return RolePlan.Blocked(id, "NoEligibleReceiver", "两人该方向都红；不能盲接，保留原生危险区与提示");
    }

    public static RolePlan ResolveB1AfterHit(BossProfile boss, DuoSlot? holder, uint? tetherId, SwordWheel one, SwordWheel two, DuoSlot hitSlot, Cardinal hitFrom)
    {
        var a = hitSlot == DuoSlot.One ? one.Hit(hitFrom) : one; var b = hitSlot == DuoSlot.Two ? two.Hit(hitFrom) : two;
        return ResolveB1(boss, holder, tetherId, a, b);
    }

    public static RolePlan ResolveGuidedSword(BossProfile boss, DuoSlot? stalked, Cardinal sourceSide, SwordWheel wheel,
        bool nearSource, bool lastLegLineVisible = true)
    {
        const string id = "B2-unyielding-will";
        if (boss.Key != BossKey.LoneSwordmaster || stalked is not (DuoSlot.One or DuoSlot.Two))
            return RolePlan.Blocked(id, "Unknown", "无明确的 371 被追玩家");
        var s = stalked.Value; var other = s.Other();
        if (!wheel.Known) return RolePlan.Blocked(id, "Unknown", "被追者方向盘未知，不能按来向判断");
        if (!lastLegLineVisible) return RolePlan.Blocked(id, "SecondLegHidden", "仅见一段线：不能据此判定交接或已完成，等端点/实际命中");
        var sourceRed = wheel.IsRed(sourceSide);
        var safeSides = new[] { Cardinal.North, Cardinal.East, Cardinal.South, Cardinal.West }.Where(d => wheel.CanTake(d)).ToList();
        if (safeSides.Count == 0) return RolePlan.Blocked(id, "AllRed", "被追者没有可承受面");
        string action;
        if (!sourceRed)
            action = nearSource ? "优先靠近剑源，沿直线最后一段由未红的来源侧承受" : "返回来源侧直线外缘，不要横切出不可承受的直角";
        else
        {
            var perpendicular = sourceSide is Cardinal.North or Cardinal.South ? (wheel.CanTake(Cardinal.West) ? "西侧" : wheel.CanTake(Cardinal.East) ? "东侧" : null)
                : (wheel.CanTake(Cardinal.South) ? "南侧" : wheel.CanTake(Cardinal.North) ? "北侧" : null);
            if (perpendicular == null) return RolePlan.Blocked(id, "NoRightAngle", "来源侧已红且无可用直角承受面");
            action = $"来源侧{CardinalMath.Zh(sourceSide)}已红：横移到来剑轨迹的{perpendicular}做直角，让最后一段从未红方向进入";
        }
        var own = new RoleDirective(s, action, "先检查自己的受击面，再看折线是否扫到搭档；第二段隐藏不等于结束");
        var avoid = new RoleDirective(other, "避开两段直线及转折点，不截走 371", "你只负责离开被追者和转折点轨迹；各有剑时各解自己的");
        return s == DuoSlot.One
            ? RolePlan.Ready(id, sourceRed ? "BendToSafeSide" : "LeanIntoSource", Shared, own, avoid)
            : RolePlan.Ready(id, sourceRed ? "BendToSafeSide" : "LeanIntoSource", Shared, avoid, own);
    }

    // ---------- B3：近/远决定先后，剑数决定圈内人数 ----------
    public static RolePlan ResolveNearFar(BossProfile boss, uint castId, DuoSlot? target, bool firstCircleResolved)
    {
        const string id = "B3-near-far";
        if (boss.Key != BossKey.LoneSwordmaster) return RolePlan.Blocked(id, "Unknown", "不是剑士模块");
        var beat = firstCircleResolved ? SwordNearFarBeat.Second : SwordNearFarBeat.First;
        if (!SwordNearFarRule.TryCreate(castId, target, beat, out var rule, out var error) || rule == null)
            return RolePlan.Blocked(id, "Unknown", error);
        // 纯结构化约束统一生成两拍，不再按“谁独吃内圈”写死文案。
        var relation = rule.Relation == SwordPairRelation.Stacked
            ? "两剑：两人同处助手半径 8 的同一侧并在点名者 5 范围内同吃；两人间距 ≤5"
            : "一剑：仅真实被点者承受点名圈；另一人不得进入被点者半径 5，两人保持 >5";
        var band = rule.RequiredBand == SwordAssistantBand.Inner ? "助手半径 8 以内" : "助手半径 8 以外";
        var recv = rule.MarkedSlot ?? DuoSlot.One;
        string Text(DuoSlot slot)
        {
            var tag = rule.TwoSwords ? "两剑·共同" : slot == recv ? "一剑·被点者独吃" : "一剑·未被点者只分散";
            var phase = beat == SwordNearFarBeat.First ? "首拍" : "首拍结算后的同一轮第二拍";
            return $"{castId} {(rule.Near ? "近" : "远")}/{tag}：{phase}去{band}，{relation}";
        }
        var one = new RoleDirective(DuoSlot.One, Text(DuoSlot.One), rule.TwoSwords ? "第二拍反向时两人仍同点，不因两剑分开" : "第二拍反向时仍保持 >5，不被点者不进入点名圈");
        var two = new RoleDirective(DuoSlot.Two, Text(DuoSlot.Two), rule.TwoSwords ? "首拍标志只能由真实结算推进；第二拍仍属同一轮，不等下一次 475xx" : "首拍标志只能由真实结算推进；第二拍仍属同一轮");
        return RolePlan.Ready(id, rule.Stage,
            $"B3 {rule.Stage}：内/外均相对施法助手半径 8；近先外后内、远先内后外；一剑两人 >5，两剑两人 ≤5；助手实际坐标与真实结算待采集。",
            one, two);
    }

    private static string ZhSide(DuoSlot s) => s == DuoSlot.One ? "东" : "西";

    // ---------- B4–B6：轮次、共同落点与个人来向 ----------
    public static RolePlan ResolveEchoingHeat(BossProfile boss, int round, bool oneLocked, bool twoLocked, bool leftPoint = false)
    {
        const string id = "B4-echoing-heat";
        if (boss.Key != BossKey.LoneSwordmaster) return RolePlan.Blocked(id, "Unknown", "不是剑士模块");
        if (round is < 1 or > 3) return RolePlan.Blocked(id, "Unknown", "Echoing Heat 独立计数仅 1–3；八向线与地火后必须重置");
        var bothLocked = oneLocked && twoLocked;
        var stage = leftPoint ? "LeaveTogether" : bothLocked ? "LockedTogether" : oneLocked ? "OneLockedWait" : "Preposition";
        var action = leftPoint ? "各自圈已锁定且圈已出现：一起离开爆点，向下一安全落点移动" : bothLocked ? "两人圈锁定：一起离开到下一预留点" : "一号按顺时针预选场边共同安全落点，二号直接去同一落点；没看到双方锁定不追人";
        return RolePlan.Ready(id, $"Round{round}:{stage}", Shared + " 贴近同一安全边缘重叠放圈，给场中留通路；三轮计数不与四轮剑墙混用。",
            new(DuoSlot.One, action, "第三轮同时避开 46668/46669 延迟十字；46646 单体重击不喊搭档分摊"), new(DuoSlot.Two, action, "预读一号所选落点而非持续追坐标；自己的 46747/46667 半径 8 锁定才离开"));
    }

    public static RolePlan ResolveEightWayDodge(BossProfile boss, DirectionMask safeRays)
    {
        const string id = "B4-eight-way";
        if (boss.Key != BossKey.LoneSwordmaster) return RolePlan.Blocked(id, "Unknown", "不是剑士模块");
        if (safeRays == DirectionMask.None) return RolePlan.Blocked(id, "NoSafeRay", "四轮地火/八向十字并集没有共同安全方向，保留原生躲避");
        var dirs = new[] { Cardinal.North, Cardinal.East, Cardinal.South, Cardinal.West }.Where(d => safeRays.HasFlag(CardinalMath.Flag(d))).ToList();
        return RolePlan.Ready(id, string.Join(',', dirs), Shared + " 按所有实际延迟十字的并集选缝，不沿对角线冲回场中。",
            new(DuoSlot.One, $"先离开爆点，再走安全方向 {string.Join('/', dirs.Select(CardinalMath.Zh))} 的缝隙", "放角后避开两处爆点产生的地火射线；接 B3 时重新读剑数"),
            new(DuoSlot.Two, $"与一号一起离开爆点，走同一并集安全方向的缝", "缝隙位置以实际范围并集为准，不直接穿爆点"));
    }

    /// <summary>每个交叠区检查两支剑来向；只按本人盘选合法区。传入每区对每个人的两台来剑方向。</summary>
    public static RolePlan ResolveCardinalHorizons(BossProfile boss, int wallRound, IReadOnlyDictionary<DuoSlot, SwordWheel> wheels,
        IReadOnlyList<(string Name, Cardinal FromOne, Cardinal ToTwo)>? zones, bool fireAtEdge = false)
    {
        const string id = "B5-cardinal-horizons";
        if (boss.Key != BossKey.LoneSwordmaster) return RolePlan.Blocked(id, "Unknown", "不是剑士模块");
        if (wallRound is < 1 or > 4) return RolePlan.Blocked(id, "Unknown", "四轮剑墙独立计数 1–4");
        if (zones == null || zones.Count == 0 || !wheels.TryGetValue(DuoSlot.One, out var w1) || !wheels.TryGetValue(DuoSlot.Two, out var w2) || !w1.Known || !w2.Known)
            return RolePlan.Blocked(id, "Unknown", "交叠区或任一方向盘未知");
        // 约定 FromOne = 交叠区里一支剑命中一号的来向，ToTwo = 另一支射向二号；两支都需对相应本人未红。
        var good = zones.Where(z => w1.CanTake(z.FromOne) && w2.CanTake(z.ToTwo)).ToList();
        if (good.Count == 0) return RolePlan.Blocked(id, "NoCommonZone", "没有两人各自都能吃的交叠区；不为了同站而让某人吃红");
        var choice = good[0];
        return RolePlan.Ready(id, $"Round{wallRound}:{choice.Name}", Shared + " 每轮剑墙结束经干净通道切下一处；各自在合法区外缘引火，有共同合法点才重叠。",
            new(DuoSlot.One, $"进 {choice.Name}：来源 {CardinalMath.Zh(choice.FromOne)} 对一号未红；在外缘引火", "盘不同就分开；不要用固定东西分工"),
            new(DuoSlot.Two, $"进 {choice.Name}：来源 {CardinalMath.Zh(choice.ToTwo)} 对二号未红；外缘与一号共同合法才重叠", "共同合法点不存在时由本机原生寻路另选自己的合法区"));
    }

    public static RolePlan ResolveB6Corners(BossProfile boss, bool neSafe, bool swSafe, bool nwSafe, bool seSafe)
    {
        const string id = "B6-silent-eight";
        if (boss.Key != BossKey.LoneSwordmaster) return RolePlan.Blocked(id, "Unknown", "不是剑士模块");
        (string One, string Two, string Label)? pair = neSafe && swSafe ? ("东北", "西南", "Preferred") : nwSafe && seSafe ? ("西北", "东南", "Alternate") : neSafe && seSafe ? ("东北", "东南", "EastColumn") : nwSafe && swSafe ? ("西北", "西南", "WestColumn") : null;
        if (pair == null) return RolePlan.Blocked(id, "NoSafePair", "没有两个不同合法角；角点约场心±18，实际以范围为准");
        return RolePlan.Ready(id, pair.Value.Label, Shared + " 先找第三批位置，第一批爆后移入第一批空地；角放圈后先避两处 46671 射线，再回中。",
            new(DuoSlot.One, $"优先东北、二号西南；按可用角落去 {pair.Value.One}，放圈后离爆点", "相距大于 8；不沿对角线直接穿爆点回场中"),
            new(DuoSlot.Two, $"优先西南、一号东北；按可用角落去 {pair.Value.Two}，放圈后离爆点", "同时避开 46679/46680 半场并找背面线缝；接 B3 时重读剑数"));
    }

    public static RolePlan ResolveB7Chain(BossProfile boss, SwordWheel one, SwordWheel two, uint? tetherBeforeClear, uint? newTether, DuoSlot? holder, bool fireEdgeCleared)
    {
        const string id = "B7-chain-relay";
        if (boss.Key != BossKey.LoneSwordmaster) return RolePlan.Blocked(id, "Unknown", "不是剑士模块");
        if (!one.Known || !two.Known) return RolePlan.Blocked(id, "Unknown", "后段方向盘未知");
        if (!fireEdgeCleared) return RolePlan.Blocked(id, "EdgeFire", "边缘火区 0x1EBF72 尚未确认 0x00040008 清除；不默认四角可用");
        if (newTether == 163 || tetherBeforeClear == 163) return RolePlan.Blocked(id, "ChainActive", "玩家间 163 锁链仍在：等真实解除，不能按秒数/估计距离断链，解除后按最新方向盘重算");
        // 迟到的新 46652 再走 357–360，绝不沿用锁链期间的旧资格。
        return ResolveB1(boss, holder, newTether, one, two);
    }
}
