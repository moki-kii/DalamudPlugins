using DeepReadDuo.Core;

internal static class B3NearFarTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== B3 剑士近/远起手：真实读条、固定槽位、橙标归属边界与双人协同 ==");
        const ulong L = 4101, P = 4202;
        var sword = BossCatalog.Swordmaster;
        var pari = BossCatalog.Pari;
        const string code = SwordNearFarLiveHintEvaluator.Code;
        const uint nearOne = SwordNearFarLiveHintEvaluator.NearOneSword;
        const uint farOne = SwordNearFarLiveHintEvaluator.FarOneSword;
        const uint nearTwo = SwordNearFarLiveHintEvaluator.NearTwoSwords;
        const uint farTwo = SwordNearFarLiveHintEvaluator.FarTwoSwords;

        ObservationSnapshot Snap(DuoSlot? slot, uint castId = nearOne, bool casting = true, BossProfile? profile = null,
            bool matched = true, bool partyValid = true, bool ready = true, DuoSlot? partnerSlot = null,
            List<ObservedStatus>? localStatuses = null, List<ObservedStatus>? partnerStatuses = null,
            bool localAlive = true, bool localVisible = true, bool partnerAlive = true, bool partnerVisible = true,
            bool localPresent = true, bool partnerPresent = true, ulong localContent = 10, ulong partnerContent = 20,
            ulong? partnerId = 20, ulong castTarget = 0, bool includeTarget = true, uint? targetBase = null,
            bool targetAlive = true, bool targetTargetable = true, bool targetCasting = true)
        {
            var b = profile ?? sword;
            var local = new ObservedPlayer(localContent, L, 11, true, localAlive, localVisible, new(1, 0),
                localAlive ? 100U : 0U, 100, 0, false, localStatuses ?? new List<ObservedStatus>(), null);
            var partner = new ObservedPlayer(partnerContent, P, 22, false, partnerAlive, partnerVisible, new(2, 0),
                partnerAlive ? 100U : 0U, 100, 0, false, partnerStatuses ?? new List<ObservedStatus>(), null);
            var players = new List<ObservedPlayer>();
            if (localPresent) players.Add(local);
            if (partnerPresent) players.Add(partner);
            var pSlot = partnerSlot ?? (slot is DuoSlot s ? s.Other() : null);
            var party = new PartyResolution(partyValid, ready, slot, pSlot,
                partnerId is null ? null : new PartyMember(partnerId.Value, P, false, true, true), "synthetic");
            var target = new ObservedTarget(9001, 33, targetBase ?? b.Oid, b.Oid, targetAlive, targetTargetable,
                new(0, 0), castId, casting, 100000, 100000, null, castTarget);
            return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", includeTarget ? target : null, "",
                new BossMatch(matched, b, matched ? "synthetic" : "unmatched"), party, players, "", null, null);
        }
        LiveHint Eval(ObservationSnapshot? snapshot) => SwordNearFarLiveHintEvaluator.Evaluate(snapshot);

        // 一、只有完整且当前真实的 B3 读条才启用。
        check(Eval(null) is { Kind: LiveHintKind.None, Code: code }, "B3 空快照：无提示，不推断");
        check(Eval(Snap(DuoSlot.One, profile: pari)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, matched: false)).Kind == LiveHintKind.None,
            "B3 帕里或未识别剑士模块：完全禁用");
        check(Eval(Snap(DuoSlot.One, partyValid: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, ready: false)).Kind == LiveHintKind.None &&
              Eval(Snap(null)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, partnerSlot: null) with { Party = new PartyResolution(true, true, DuoSlot.One, null, new PartyMember(20, P, false, true, true), "x") }).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, partnerSlot: DuoSlot.One)).Kind == LiveHintKind.None,
            "B3 队伍无效、未就绪、缺槽位或槽位冲突：不启用也不把它当作当前读条");
        check(Eval(Snap(DuoSlot.One, includeTarget: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, targetBase: 0x1234)).Kind == LiveHintKind.None,
            "B3 未读到目标或当前目标基础 ID 不是已识别剑士：不凭读条号猜");
        check(Eval(Snap(DuoSlot.One, targetAlive: false)).Kind == LiveHintKind.None,
            "B3 首领死亡：即使 CastId/IsCasting 残留也撤销提示，不沿用");
        check(Eval(Snap(DuoSlot.One, casting: false)).Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, casting: false, castId: 0)).Kind == LiveHintKind.None,
            "B3 首领未处于活跃读条或 CastId 已清零：撤销提示");
        var nonB3 = new uint[] { 0, 47561, 47566, 46658, 46659, 46660, 46661, 46662, 46663, 46664, 46665, 46653, 371 };
        check(nonB3.All(id => Eval(Snap(DuoSlot.One, castId: id)).Kind == LiveHintKind.None),
            "B3 只识别起手 47562–47565；非 B3、助手结算 46658–46665 与其他编号全部忽略，不当作读条换相或结算");
        check(Eval(Snap(DuoSlot.One, targetTargetable: false)) is { Kind: LiveHintKind.Action } &&
              Eval(Snap(DuoSlot.One, castTarget: L)) is { Kind: LiveHintKind.Action } &&
              Eval(Snap(DuoSlot.One, castTarget: P)) is { Kind: LiveHintKind.Action },
            "B3 只消费真实 IsCasting/CastId；读条是否可选目标的短暂变化、施法目标字段与本机/搭档的巧合不改变起手提示");

        // 二、47562 近、一剑：外侧分站，橙标独吃，未点者不进点名者的 5 范围圈。
        var nearOneL = Eval(Snap(DuoSlot.One, nearOne));
        var nearOneP = Eval(Snap(DuoSlot.Two, nearOne));
        check(nearOneL.Kind == LiveHintKind.Action && nearOneP.Kind == LiveHintKind.Action && nearOneL.Code == code && nearOneP.Code == code,
            "B3 47562 两名玩家都得到真实读条行动提示");
        check(nearOneL.Headline.Contains("47562 近/一剑") && nearOneL.Headline.Contains("一号位外侧偏东独站") && nearOneL.Headline.Contains("橙标者独吃"),
            "B3 47562：一号位视角标题给出外侧偏东与橙标者独吃");
        check(nearOneP.Headline.Contains("47562 近/一剑") && nearOneP.Headline.Contains("二号位外侧偏西独站") && nearOneP.Headline.Contains("橙标者独吃"),
            "B3 47562：二号位视角标题给出外侧偏西与橙标者独吃");
        check(nearOneL.Detail.Contains("近、一剑") && nearOneL.Detail.Contains("一号位外侧偏东，二号位外侧偏西") &&
              nearOneL.Detail.Contains("被点者在外侧独吃首击") && nearOneL.Detail.Contains("严禁进入被点者身边 5 范围的点名圈"),
            "B3 47562：明确近/一剑、固定外侧槽位、被点者独吃与未点者严禁进入 5 范围点名圈");
        check(nearOneP.Detail.Contains("两人保持大于 5") && nearOneL.Detail.Contains("实际范围安全弧") && nearOneP.Detail.Contains("只剩一侧可用时"),
            "B3 47562：要求相距大于 5；原生安全弧失效时改按可用弧两端/弧中，不硬走东西");
        check(nearOneL.Detail.Contains("分别进东、西侧内圈") && nearOneP.Detail.Contains("分别进东、西侧内圈"),
            "B3 47562：首击后的反向说明为两人分别进东西内圈，不当作现在就要进");
        check(nearOneL.Detail.Contains("不读取、不推断橙标归属") && nearOneP.Detail.Contains("不能把本提示理解为插件已确认你本人被点"),
            "B3 47562：明确不读取/不推断橙标；两剑与一剑规则不混用");
        check(nearOneL.MarkedSlot == null && nearOneP.MarkedSlot == null && !nearOneL.Headline.Contains("你被点") && !nearOneP.Headline.Contains("你被点"),
            "B3 47562：不输出虚假的 MarkedSlot，也不把任一玩家直接认定为被点者");

        // 三、47563 远、一剑：内圈分侧并保持>5，未点者必须在被点者点名圈之外。
        var farOneL = Eval(Snap(DuoSlot.One, farOne));
        var farOneP = Eval(Snap(DuoSlot.Two, farOne));
        check(farOneL.Kind == LiveHintKind.Action && farOneP.Kind == LiveHintKind.Action && farOneL.Code == code && farOneP.Code == code,
            "B3 47563 两名玩家都得到真实读条行动提示");
        check(farOneL.Headline.Contains("47563 远/一剑") && farOneL.Headline.Contains("一号位内圈偏东") && farOneL.Headline.Contains("距被点者大于 5"),
            "B3 47563：一号位标题给出内圈偏东、距被点者大于 5");
        check(farOneP.Headline.Contains("47563 远/一剑") && farOneP.Headline.Contains("二号位内圈偏西") && farOneP.Headline.Contains("距被点者大于 5"),
            "B3 47563：二号位标题给出内圈偏西、距被点者大于 5");
        check(farOneL.Detail.Contains("远、一剑") && farOneL.Detail.Contains("施法助手半径 8 的内圈") &&
              farOneL.Detail.Contains("一号位内圈偏东，二号位内圈偏西") && farOneL.Detail.Contains("被点者独吃首击"),
            "B3 47563：明确远/一剑、按施法助手半径 8 的内圈与固定东西偏侧");
        check(farOneP.Detail.Contains("必须在被点者身边 5 范围的点名圈之外") && farOneL.Detail.Contains("与对方保持大于 5") &&
              farOneP.Detail.Contains("不能因为两人都在内圈就贴近分摊"),
            "B3 47563：两人都在内圈也必须距被点者大于 5；未点者留在点名者 5 范围之外，不错误分摊");
        check(farOneL.Detail.Contains("反向向外离开内圈") && farOneP.Detail.Contains("首击实际结算后") &&
              farOneL.Detail.Contains("现在只是起手读条提示，不推断首击已发生"),
            "B3 47563：首击后的向外仅作原生条件下的说明，不把当前起手读条当作已受击");
        check(farOneL.Detail.Contains("不读取、不推断橙标归属") && farOneP.Detail.Contains("头顶橙标") &&
              farOneL.MarkedSlot == null && farOneP.MarkedSlot == null && farOneL.MeasuredDistance == null && farOneP.MeasuredDistance == null,
            "B3 47563：不产生橙标归属、实测距离或执行授权字段");

        // 四、47564 近、两剑：必须同点贴住，不能套用一剑分散。
        var nearTwoL = Eval(Snap(DuoSlot.One, nearTwo));
        var nearTwoP = Eval(Snap(DuoSlot.Two, nearTwo));
        check(nearTwoL.Kind == LiveHintKind.Action && nearTwoP.Kind == LiveHintKind.Action && nearTwoL.Code == code && nearTwoP.Code == code,
            "B3 47564 两名玩家都得到两剑行动提示");
        check(nearTwoL.Headline == nearTwoP.Headline && nearTwoL.Headline.Contains("47564 近/两剑") &&
              nearTwoL.Headline.Contains("同一外侧安全点") && nearTwoL.Headline.Contains("间距小于 5"),
            "B3 47564：两人标题一致，明确近/两剑、同一外侧安全点、间距小于 5");
        check(nearTwoL.Detail.Contains("一剑的独吃规则不适用于本次") && nearTwoL.Detail.Contains("无论橙标在谁头上") &&
              nearTwoP.Detail.Contains("两人都必须") && nearTwoP.Detail.Contains("外侧选同一个安全点集合并保持小于 5"),
            "B3 47564：明确一剑独吃不适用，无论橙标在谁头上两人都必须同点贴住");
        check(nearTwoL.Detail.Contains("被点者先稳住位置") && nearTwoL.Detail.Contains("未被点者必须进入被点者身边 5 范围的点名圈") &&
              nearTwoP.Detail.Contains("跟同一条安全路线") && nearTwoP.Detail.Contains("不能分站东西两侧"),
            "B3 47564：被点者稳住、未点者进入 5 范围，两人跟同一条路线，不能分站东西");
        check(nearTwoL.Detail.Contains("少人进点名圈或未贴住会有强击退") && nearTwoL.Detail.Contains("不读取、不推断橙标归属") &&
              nearTwoL.Detail.Contains("首击实际结算后一起") && nearTwoP.Detail.Contains("进入内圈"),
            "B3 47564：给出少人/未贴住风险、橙标边界与首击后一起进内圈的原生条件说明");
        check(nearTwoL.MarkedSlot == null && nearTwoP.MarkedSlot == null && nearTwoL.MeasuredDistance == null,
            "B3 47564：两剑也不捏造点名归属或实测距离");

        // 五、47565 远、两剑：内圈同点贴住，首击后同侧向外。
        var farTwoL = Eval(Snap(DuoSlot.One, farTwo));
        var farTwoP = Eval(Snap(DuoSlot.Two, farTwo));
        check(farTwoL.Kind == LiveHintKind.Action && farTwoP.Kind == LiveHintKind.Action && farTwoL.Code == code && farTwoP.Code == code,
            "B3 47565 两名玩家都得到两剑行动提示");
        check(farTwoL.Headline == farTwoP.Headline && farTwoL.Headline.Contains("47565 远/两剑") &&
              farTwoL.Headline.Contains("内圈集合贴住") && farTwoL.Headline.Contains("间距小于 5"),
            "B3 47565：两人标题一致，明确远/两剑、内圈集合贴住、间距小于 5");
        check(farTwoL.Detail.Contains("一剑的独吃规则不适用于本次") && farTwoL.Detail.Contains("无论橙标在谁头上") &&
              farTwoP.Detail.Contains("施法助手半径 8 的内圈同一安全点") && farTwoP.Detail.Contains("保持小于 5"),
            "B3 47565：无论橙标归属都必须内圈同一安全点并保持小于 5");
        check(farTwoL.Detail.Contains("被点者先稳住位置") && farTwoL.Detail.Contains("未被点者必须进入被点者身边 5 范围的点名圈") &&
              farTwoL.Detail.Contains("不能分站东西两端") && farTwoP.Detail.Contains("不要误用一剑的分散站位"),
            "B3 47565：被点者稳住、未点者进 5 范围；不得按一剑东西分散");
        check(farTwoL.Detail.Contains("从同侧向外离开内圈") && farTwoP.Detail.Contains("首击实际结算后") &&
              farTwoL.Detail.Contains("少人进点名圈或未贴住会有强击退") && farTwoP.Detail.Contains("不读取、不推断橙标归属"),
            "B3 47565：首击后同侧向外，保留强击退风险与橙标不可推断边界");
        check(farTwoL.MarkedSlot == null && farTwoP.MarkedSlot == null && farTwoL.MeasuredDistance == null,
            "B3 47565：不捏造点名归属或实测距离");

        // 六、不同槽位/不同读条确实产生不同提示，不共享上一轮或另一读条的结论。
        check(nearOneL.Detail != farOneL.Detail && nearOneL.Detail != nearTwoL.Detail && nearTwoL.Detail != farTwoL.Detail &&
              farOneL.Headline != nearOneP.Headline && nearTwoL.Headline != nearOneL.Headline,
            "B3 四种读条与一/二号位视角各自解读：近远、剑数、固定槽位不串线");
        var switched = Eval(Snap(DuoSlot.One, farTwo));
        var ended = Eval(Snap(DuoSlot.One, farTwo, casting: false));
        check(switched.Headline.Contains("47565") && ended.Kind == LiveHintKind.None &&
              Eval(Snap(DuoSlot.One, farOne)).Headline.Contains("47563"),
            "B3 每帧从当前真实读条重算：读条切换即换规则，读条结束后不为旧读条续命");

        // 七、即使识别到读条，双人真实快照不完整也阻断，不凭一个对象猜两人。
        var blocked = new (string Name, ObservationSnapshot Snapshot)[]
        {
            ("缺搭档对象", Snap(DuoSlot.One, partnerPresent: false)),
            ("缺本机对象", Snap(DuoSlot.One, localPresent: false)),
            ("本机倒地", Snap(DuoSlot.One, localAlive: false)),
            ("搭档倒地", Snap(DuoSlot.One, partnerAlive: false)),
            ("本机不可见", Snap(DuoSlot.One, localVisible: false)),
            ("搭档不可见", Snap(DuoSlot.One, partnerVisible: false)),
            ("本机搭档 ContentId 重复", Snap(DuoSlot.One, localContent: 10, partnerContent: 10)),
            ("快照搭档 ContentId 与队伍解析不符", Snap(DuoSlot.One, partnerContent: 21)),
            ("队伍搭档身份为零", Snap(DuoSlot.One, partnerContent: 0, partnerId: 0)),
            ("队伍缺搭档成员", Snap(DuoSlot.One, partnerId: null)),
        };
        check(blocked.All(x => Eval(x.Snapshot) is { Kind: LiveHintKind.Blocked, Code: code, Headline: var h } && h.Contains("双人快照不完整")),
            "B3 缺搭档/缺本机/倒地/不可见/身份异常十种真实读条快照全部 Blocked，不产生站位建议");
        check(blocked.All(x => Eval(x.Snapshot).Detail.Contains("保留 BossMod 原生点名圈、受击与安全区绘图") && Eval(x.Snapshot).MarkedSlot == null),
            "B3 阻断时明确交还 BossMod 原生绘图与安全区，不归属橙标");
        var deadPartnerTwo = Eval(Snap(DuoSlot.Two, nearTwo, partnerAlive: false));
        check(deadPartnerTwo.Headline.Contains("双人快照不完整") && deadPartnerTwo.Detail.Contains("角色存活/可见前景不完整"),
            "B3 两剑也不允许单人执行：搭档倒地/不可见即阻断，而非改成一人进圈");

        // 八、不读取状态/线/朝向来决定读条；接入统一列表后可与其他真实提示共存。
        var noStatuses = Snap(DuoSlot.Two, nearOne, localStatuses: null, partnerStatuses: null);
        check(Eval(noStatuses) is { Kind: LiveHintKind.Action } &&
              noStatuses.Players.All(p => p.TetherScan == null) && noStatuses.SwordWill == null,
            "B3 仅凭真实起手读条：不依赖双方状态列表、TetherScan、SwordWill 或图标读数也可成立");
        var combinedB1 = Snap(DuoSlot.One, nearOne, localStatuses: new List<ObservedStatus> { new(4773, 0, 8f) });
        var combined = LiveHintEvaluator.EvaluateAll(combinedB1);
        check(combined.Count(h => h.Code == code) == 1 && combined.Any(h => h.Code == code && h.Kind == LiveHintKind.Blocked) &&
              combined.Any(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode && h.Kind == LiveHintKind.Action),
            "B3 旧起手提示在统一列表降级为唯一一条 Blocked，可与 B1 真实方向盘提示同时存在，互不覆盖");
        var combinedNoCast = LiveHintEvaluator.EvaluateAll(combinedB1 with { Target = combinedB1.Target! with { IsCasting = false } });
        check(combinedNoCast.All(h => h.Code != code) && combinedNoCast.Any(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode && h.Kind == LiveHintKind.Action),
            "B3 读条结束后从统一列表撤销，不残留旧起手提示，也不影响 B1");
        var otherBossCast = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.Two, profile: pari, castId: nearTwo));
        check(otherBossCast.All(h => h.Code != code),
            "B3 在非剑士模块不会因同名读条号或其他首领提示而被启用");
    }
}
