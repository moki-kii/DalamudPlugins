using DeepReadDuo.Core;

internal static class B3NearFarCastTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== B3 剑士辅助范围读条：46662/46663 活跃施法者投影、首圈确认与保守阻断 ==");
        const uint innerId = SwordNearFarCastProjector.InnerFirst;
        const uint outerId = SwordNearFarCastProjector.OuterFirst;
        const string oldCode = SwordNearFarLiveHintEvaluator.Code;
        const string newCode = SwordNearFarRangeHintEvaluator.Code;
        var okInner = SwordNearFarCastObservation.Ok(1, 0);
        var okOuter = SwordNearFarCastObservation.Ok(0, 1);
        var okZero = SwordNearFarCastObservation.Ok(0, 0);
        var okBoth = SwordNearFarCastObservation.Ok(1, 1);
        static IEnumerable<LiveCastSample> Explodes()
        {
            yield return new LiveCastSample(501, SwordNearFarCastProjector.InnerFirst, true);
            throw new InvalidOperationException("sensitive-message-must-not-leak");
        }

        // 一、真实活跃读条投影：只数成功读到且正在施放的 46662/46663，以施法者去重，异常整帧作废。
        var unavailable = SwordNearFarCastProjector.Classify(null);
        check(unavailable.State == LiveCastScanState.Unavailable && unavailable.InnerFirstCount == null && unavailable.OuterFirstCount == null,
            "辅助读条 null 样本：Unavailable 且计数为空，不当作读到零个");
        var empty = SwordNearFarCastProjector.Classify(Array.Empty<LiveCastSample>());
        check(empty is { State: LiveCastScanState.Ok, InnerFirstCount: 0, OuterFirstCount: 0 },
            "辅助读条空样本：成功读到零个内圈与零个外圈");
        var ignored = SwordNearFarCastProjector.Classify(new[]
        {
            new LiveCastSample(501, 47562, true), new LiveCastSample(502, SwordNearFarCastProjector.InnerFirst, false),
            new LiveCastSample(0, SwordNearFarCastProjector.InnerFirst, false), new LiveCastSample(503, 46664, true),
            new LiveCastSample(504, 46665, true), new LiveCastSample(0, 46664, true), new LiveCastSample(0, 46665, true),
        });
        check(ignored == okZero, "辅助读条投影忽略首领起手、未施放样本、零身份的非活跃样本及 46664/46665，绝不按枚举列表猜第二阶段");
        var both = SwordNearFarCastProjector.Classify(new[] { new LiveCastSample(501, innerId, true), new LiveCastSample(502, outerId, true) });
        check(both == okBoth, "内圈 46662 与外圈 46663 分施法者各计一次，交由评估器阻断");
        var dedup = SwordNearFarCastProjector.Classify(new[]
        {
            new LiveCastSample(501, innerId, true), new LiveCastSample(501, innerId, true),
            new LiveCastSample(501, outerId, true), new LiveCastSample(501, outerId, true),
        });
        check(dedup == okBoth, "同一施法者同一相关读条的重复样本只计一次，不因读取条数重复而制造多来源");
        var many = SwordNearFarCastProjector.Classify(new[]
        {
            new LiveCastSample(501, innerId, true), new LiveCastSample(502, innerId, true),
            new LiveCastSample(503, outerId, true), new LiveCastSample(504, outerId, true), new LiveCastSample(505, outerId, true),
        });
        check(many is { State: LiveCastScanState.Ok, InnerFirstCount: 2, OuterFirstCount: 3 },
            "不同施法者分别计数：两内圈来源与三外圈来源均保留为多来源证据");
        var zeroId = SwordNearFarCastProjector.Classify(new[] { new LiveCastSample(501, innerId, true), new LiveCastSample(0, innerId, true) });
        check(zeroId.State == LiveCastScanState.Failed && zeroId.InnerFirstCount == null && zeroId.OuterFirstCount == null,
            "任一相关读条施法者身份为零：整帧 Failed，不返回部分计数、不冒认有效来源");
        var threw = SwordNearFarCastProjector.Classify(Explodes());
        check(threw.State == LiveCastScanState.Failed && threw.Note.Contains("InvalidOperationException") && !threw.Note.Contains("sensitive-message"),
            "枚举中途异常：整帧 Failed，只留异常类型名，不保存原始异常消息");
        check(empty != unavailable && empty != zeroId && empty != threw, "成功零个与未采集、失败严格不同态");

        // 二、B3 评估夹具：可叠加真实辅助读条投影；不依赖线、状态列表或坐标。
        var sword = BossCatalog.Swordmaster;
        const ulong L = 5101, P = 5202;
        ObservationSnapshot Snap(DuoSlot? slot, uint bossCast = SwordNearFarLiveHintEvaluator.NearOneSword,
            SwordNearFarCastObservation? scan = null, bool targetCasting = true, DuoSlot? partnerSlot = null,
            BossProfile? profile = null, bool matched = true, bool partyValid = true, bool ready = true,
            bool localAlive = true, bool localVisible = true, bool partnerAlive = true, bool partnerVisible = true,
            bool localPresent = true, bool partnerPresent = true, ulong localContent = 10, ulong partnerContent = 20,
            ulong? partnerId = 20, bool includeTarget = true, uint? targetBase = null, bool targetAlive = true, bool clearPartnerSlot = false,
            List<ObservedStatus>? localStatuses = null, List<ObservedStatus>? partnerStatuses = null)
        {
            var b = profile ?? sword;
            var local = new ObservedPlayer(localContent, L, 11, true, localAlive, localVisible, new(1, 0),
                localAlive ? 100U : 0U, 100, 0, false, localStatuses ?? new List<ObservedStatus>(), null);
            var partner = new ObservedPlayer(partnerContent, P, 22, false, partnerAlive, partnerVisible, new(2, 0),
                partnerAlive ? 100U : 0U, 100, 0, false, partnerStatuses ?? new List<ObservedStatus>(), null);
            var players = new List<ObservedPlayer>();
            if (localPresent) players.Add(local);
            if (partnerPresent) players.Add(partner);
            var pSlot = clearPartnerSlot ? null : partnerSlot ?? (slot is DuoSlot s ? s.Other() : null);
            var party = new PartyResolution(partyValid, ready, slot, pSlot,
                partnerId is null ? null : new PartyMember(partnerId.Value, P, false, true, true), "synthetic");
            var target = new ObservedTarget(9001, 33, targetBase ?? b.Oid, b.Oid, targetAlive, true,
                new(0, 0), bossCast, targetCasting, 100000, 100000, null, 0);
            return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", includeTarget ? target : null, "",
                new BossMatch(matched, b, matched ? "synthetic" : "unmatched"), party, players, "", null, null, scan);
        }
        LiveHint Old(ObservationSnapshot s) => SwordNearFarLiveHintEvaluator.Evaluate(s);
        LiveHint Range(ObservationSnapshot s) => SwordNearFarRangeHintEvaluator.Evaluate(s);

        // 三、映射与发布门禁：只有剑士活动匹配、真实双人固定槽位且本帧范围扫描成功唯一时显示。
        check(SwordNearFarCastPolicy.ExpectedFirstAid(47562) == innerId && SwordNearFarCastPolicy.ExpectedFirstAid(47564) == innerId &&
              SwordNearFarCastPolicy.ExpectedFirstAid(47563) == outerId && SwordNearFarCastPolicy.ExpectedFirstAid(47565) == outerId &&
              SwordNearFarCastPolicy.ExpectedFirstAid(46662) == 0,
            "BossMod 映射：近行 47562/47564 应见 In1=46662，远行 47563/47565 应见 Out1=46663，其他起手无预期");
        check(Range(Snap(DuoSlot.One)).Kind == LiveHintKind.None && Range(Snap(DuoSlot.One, profile: BossCatalog.Pari, scan: okInner)).Kind == LiveHintKind.None &&
              Range(Snap(DuoSlot.One, matched: false, scan: okInner)).Kind == LiveHintKind.None,
            "辅助范围提示仅限已匹配剑士模块；未采集/其他首领/未匹配完全禁用");
        check(Range(Snap(DuoSlot.One, scan: okInner, partyValid: false)).Kind == LiveHintKind.None &&
              Range(Snap(DuoSlot.One, scan: okInner, ready: false)).Kind == LiveHintKind.None &&
              Range(Snap(null, scan: okInner)).Kind == LiveHintKind.None &&
              Range(Snap(DuoSlot.One, scan: okInner, clearPartnerSlot: true)).Kind == LiveHintKind.None &&
              Range(Snap(DuoSlot.One, scan: okInner, partnerSlot: DuoSlot.One)).Kind == LiveHintKind.None,
            "辅助范围提示需要有效双人队、就绪与不同固定槽位；未满足不启用也不推断");
        var unavailScan = SwordNearFarCastObservation.Unavailable("synthetic unavailable");
        var failScan = SwordNearFarCastObservation.Failed("synthetic failure");
        check(Range(Snap(DuoSlot.One, scan: unavailScan)).Kind == LiveHintKind.None && Range(Snap(DuoSlot.One, scan: failScan)).Kind == LiveHintKind.None &&
              Range(Snap(DuoSlot.One, scan: okZero)).Kind == LiveHintKind.None,
            "辅助扫描未采集、失败或成功零个：不生成范围提示，也不把零个当作已结算");
        check(Old(Snap(DuoSlot.One, scan: unavailScan)) is { Kind: LiveHintKind.Action, Code: oldCode } &&
              Old(Snap(DuoSlot.One, scan: failScan)) is { Kind: LiveHintKind.Action, Code: oldCode } &&
              Old(Snap(DuoSlot.One, scan: okZero)) is { Kind: LiveHintKind.Action, Code: oldCode },
            "可选辅助扫描未确认时不阻断仅依赖真实首领起手的原提示，降级而非臆测");

        // 四、46662：唯一内圈先炸。仅解释真实活跃读条对应的 BossMod 几何顺序，不宣布命中或第二段已到。
        var innerOne = Range(Snap(DuoSlot.One, 47562, okInner));
        var innerTwo = Range(Snap(DuoSlot.Two, 47564, okInner));
        check(innerOne.Kind == LiveHintKind.Action && innerOne.Code == newCode && innerOne.Headline.Contains("46662 内圈首炸") &&
              innerOne.Headline.Contains("首炸结算前在外侧") && innerOne.Headline.Contains("结算后再进内圈"),
            "读到唯一 46662：提示内圈首炸，先在外侧，实际结算后再进内圈");
        check(innerOne.Detail.Contains("46662（In1") && innerOne.Detail.Contains("按施法者身份去重后为 1 个") &&
              innerOne.Detail.Contains("第一个危险区是半径 8 的内圈圆形") && innerOne.Detail.Contains("约 2 秒后的第二段反向为外圈环形") &&
              innerOne.Detail.Contains("首炸实际命中前先留在外侧") && innerOne.Detail.Contains("首炸确实结算后立即进入内圈"),
            "46662 详情给出 In1、去重计数 1、半径 8 内圈首炸、2 秒反向环形与结算前后行为");
        check(innerTwo.Kind == LiveHintKind.Action && innerTwo.Headline == innerOne.Headline && innerTwo.Detail == innerOne.Detail,
            "46662 的范围几何与槽位/首领起手命名无关：仅成功读到唯一同一个辅助投射时同样解释，不伪造橙标归属");
        check(innerOne.Detail.Contains("没有读取命中事件、受击、剩余秒数或第二段读条") && innerOne.Detail.Contains("不能确认首炸已经发生") &&
              innerOne.Detail.Contains("实际切换与落点以原生危险区绘图和真实结算为准"),
            "46662 不声称读取命中、计时或第二段；明确不能确认首炸已发生");
        check(innerOne.MarkedSlot == null && innerOne.MeasuredDistance == null && innerTwo.MarkedSlot == null && innerTwo.MeasuredDistance == null &&
              !innerOne.Detail.Contains("你被点"),
            "辅助范围提示不捏造橙标归属、实测距离或玩家角色");

        // 五、46663：唯一外圈先炸，内圈起步，实际结算后出圈。
        var outerOne = Range(Snap(DuoSlot.One, 47563, okOuter));
        var outerTwo = Range(Snap(DuoSlot.Two, 47565, okOuter));
        check(outerOne.Kind == LiveHintKind.Action && outerOne.Code == newCode && outerOne.Headline.Contains("46663 外圈首炸") &&
              outerOne.Headline.Contains("首炸结算前在内圈") && outerOne.Headline.Contains("结算后再出内圈"),
            "读到唯一 46663：提示外圈首炸，先在内圈，实际结算后再出内圈");
        check(outerOne.Detail.Contains("46663（Out1") && outerOne.Detail.Contains("按施法者身份去重后为 1 个") &&
              outerOne.Detail.Contains("半径 8 至 60 的外圈环形") && outerOne.Detail.Contains("半径 8 的内圈当前可站") &&
              outerOne.Detail.Contains("约 2 秒后的第二段反向为半径 8 的内圈圆形") && outerOne.Detail.Contains("首炸实际命中前先留在内圈") &&
              outerOne.Detail.Contains("首炸确实结算后立即离内圈到外侧安全处"),
            "46663 详情给出 Out1、去重计数 1、8–60 环形先炸、内圈暂可站、2 秒反向圆形与结算前后行为");
        check(outerTwo.Kind == LiveHintKind.Action && outerTwo.Headline == outerOne.Headline && outerTwo.Detail == outerOne.Detail &&
              outerOne.Detail != innerOne.Detail && !outerOne.Headline.Contains("46662"),
            "46663 与 46662 的几何相反且每帧从当前投影重算，不混用上一类型");
        check(outerOne.Detail.Contains("没有读取命中事件") && outerOne.Detail.Contains("若同帧有首领 B3 起手提示") &&
              outerOne.Detail.Contains("各自头顶橙标") && outerOne.Detail.Contains("不改变独吃、分摊或集合规则") &&
              outerOne.Detail.Contains("保留") == false && outerOne.MarkedSlot == null && outerOne.MeasuredDistance == null,
            "46663 保留点名圈/橙标/固定分工边界，不宣布计时或归属");
        check(Range(Snap(DuoSlot.One, 47563, okOuter)).Detail.Contains("BossMod 按首个激活时刻加 2 秒排定第二段") &&
              Range(Snap(DuoSlot.One, 47563, okOuter)).Detail.Contains("不指定世界坐标，不移动、不转向、不写 BossMod、不派发动作"),
            "范围提示明确第二段是 BossMod 排定而非插件读到，且无坐标、移动、写BossMod或派发");

        // 六、不依赖首领目标仍在读条：辅助读条本身仍活跃时继续解释；首领被确认死亡则不续命。
        check(Range(Snap(DuoSlot.One, targetCasting: false, scan: okInner)).Kind == LiveHintKind.Action &&
              Range(Snap(DuoSlot.One, targetCasting: false, scan: okOuter)).Detail.Contains("46663") &&
              Old(Snap(DuoSlot.One, targetCasting: false, scan: okInner)).Kind == LiveHintKind.None,
            "首领起手读条结束但本帧仍真实读到活跃辅助范围读条：仅范围提示继续，旧起手标题不沿用");
        check(Range(Snap(DuoSlot.One, bossCast: 46666, targetCasting: true, scan: okInner)).Kind == LiveHintKind.Action &&
              Old(Snap(DuoSlot.One, bossCast: 46666, targetCasting: true, scan: okInner)).Kind == LiveHintKind.None,
            "首领当前读条不是 B3 时不借其号猜近远，但仍可独立解释已读到的 46662");
        check(Range(Snap(DuoSlot.One, includeTarget: false, scan: okInner)).Kind == LiveHintKind.Action &&
              Range(Snap(DuoSlot.One, targetBase: 0x1234, scan: okOuter)).Headline.Contains("46663"),
            "当前目标短暂不可读/换成其他对象时不需要其字段来解读唯一辅助范围读条，仍仅给几何顺序");
        check(Range(Snap(DuoSlot.One, scan: okInner, targetAlive: false)).Kind == LiveHintKind.None &&
              Range(Snap(DuoSlot.One, scan: okOuter, targetAlive: false)).Kind == LiveHintKind.None &&
              Old(Snap(DuoSlot.One, scan: okInner, targetAlive: false)).Kind == LiveHintKind.None,
            "已识别剑士首领死亡：即使目标对象仍残留活跃读条或辅助计数也撤销两条 B3 提示，不沿用");

        // 七、成功扫描到异常/多来源，或与首领起手映射不一致：两条 B3 提示都阻断，不能各说各话。
        var mismatches = new (uint Boss, SwordNearFarCastObservation Scan)[]
        {
            (47562, okOuter), (47564, okOuter), (47563, okInner), (47565, okInner),
        };
        check(mismatches.All(x => SwordNearFarCastPolicy.Conflict(x.Boss, x.Scan) != null && Old(Snap(DuoSlot.One, x.Boss, x.Scan)) is { Kind: LiveHintKind.Blocked, Code: oldCode } &&
                                  Range(Snap(DuoSlot.One, x.Boss, x.Scan)) is { Kind: LiveHintKind.Blocked, Code: newCode }) &&
              mismatches.All(x => Old(Snap(DuoSlot.One, x.Boss, x.Scan)).Detail.Contains("活跃读条核对为") && Old(Snap(DuoSlot.One, x.Boss, x.Scan)).Headline.Contains("不一致")),
            "四种近/远起手与外/内辅助读条错配：旧起手提示与新范围提示都 Blocked，明确不一致，不各给相反站位");
        check(SwordNearFarCastPolicy.Conflict(47562, okInner) == null && SwordNearFarCastPolicy.Conflict(47564, okInner) == null &&
              SwordNearFarCastPolicy.Conflict(47563, okOuter) == null && SwordNearFarCastPolicy.Conflict(47565, okOuter) == null &&
              Old(Snap(DuoSlot.One, 47562, okInner)) is { Kind: LiveHintKind.Action, Code: oldCode } &&
              Old(Snap(DuoSlot.One, 47563, okOuter)) is { Kind: LiveHintKind.Action, Code: oldCode },
            "四种一致的近→内圈、远→外圈辅助读数不阻断旧起手提示，并与新几何提示并存");
        var ambiguous = new[]
        {
            SwordNearFarCastObservation.Ok(1, 1), SwordNearFarCastObservation.Ok(2, 0), SwordNearFarCastObservation.Ok(0, 2),
            SwordNearFarCastObservation.Ok(2, 1), SwordNearFarCastObservation.Ok(-1, 0), SwordNearFarCastObservation.Ok(1, -1),
            SwordNearFarCastObservation.Ok(1, 0) with { OuterFirstCount = null }, SwordNearFarCastObservation.Ok(0, 1) with { InnerFirstCount = null },
        };
        check(ambiguous.All(x => SwordNearFarCastPolicy.Conflict(47562, x) != null && Old(Snap(DuoSlot.One, 47562, x)).Kind == LiveHintKind.Blocked &&
                                 Range(Snap(DuoSlot.One, 47562, x)).Kind == LiveHintKind.Blocked),
            "成功态但内外并存、多施法者或计数缺失/为负：策略、旧起手提示、新范围提示全部拒答");
        check(Range(Snap(DuoSlot.One, 47562, okBoth)).Headline.Contains("内外圈辅助读条同帧并存") && Range(Snap(DuoSlot.One, 47562, okBoth)).Detail.Contains("1 个 46662") &&
              Range(Snap(DuoSlot.One, 47562, okBoth)).Detail.Contains("1 个 46663") && Range(Snap(DuoSlot.One, 47562, okBoth)).Detail.Contains("保留 BossMod 原生") &&
              Range(Snap(DuoSlot.One, 47562, SwordNearFarCastObservation.Ok(2, 0))).Headline.Contains("多个施法者") &&
              Old(Snap(DuoSlot.One, 47562, SwordNearFarCastObservation.Ok(2, 0))).Detail.Contains("同时读到内圈辅助读条 46662（2 个不同施法者）") == false,
            "内外并存、多外圈/内圈分别给出可诊断计数；阻断时交还原生绘图，不拿某一来源硬算");
        check(Old(Snap(DuoSlot.One, 47562, SwordNearFarCastObservation.Ok(2, 0))).Detail.Contains("2 个不同施法者的内圈辅助读条 46662") &&
              Old(Snap(DuoSlot.One, 47562, okBoth)).Detail.Contains("同时读到内圈辅助读条 46662（1 个不同施法者）与外圈辅助读条 46663（1 个不同施法者）") &&
              Range(Snap(DuoSlot.One, 47562, SwordNearFarCastObservation.Ok(1, 0) with { OuterFirstCount = null })).Headline.Contains("计数异常"),
            "多来源与计数异常的具体原因可区分：多施法者、内外并存、缺失/负计数不混成同一种读数");
        check(SwordNearFarCastPolicy.Conflict(46666, okBoth) != null && SwordNearFarCastPolicy.Conflict(46666, okInner) == null &&
              Old(Snap(DuoSlot.One, 46666, okBoth)).Kind == LiveHintKind.None && Range(Snap(DuoSlot.One, 46666, okBoth)).Kind == LiveHintKind.Blocked &&
              Range(Snap(DuoSlot.One, 46666, okInner)).Kind == LiveHintKind.Action,
            "非 B3 起手不作用于旧起手提示；范围提示仍独立阻断异常多来源、解释唯一辅助读数");

        // 八、无论读数多明确，真实双人快照不完整一律阻断新范围提示；不改写旧起手阻断语义。
        var blocked = new (string Name, ObservationSnapshot Snapshot)[]
        {
            ("缺搭档对象", Snap(DuoSlot.One, scan: okInner, partnerPresent: false)),
            ("缺本机对象", Snap(DuoSlot.One, scan: okInner, localPresent: false)),
            ("本机倒地", Snap(DuoSlot.One, scan: okInner, localAlive: false)),
            ("搭档倒地", Snap(DuoSlot.One, scan: okInner, partnerAlive: false)),
            ("本机不可见", Snap(DuoSlot.One, scan: okInner, localVisible: false)),
            ("搭档不可见", Snap(DuoSlot.One, scan: okInner, partnerVisible: false)),
            ("本机搭档 ContentId 重复", Snap(DuoSlot.One, scan: okInner, localContent: 10, partnerContent: 10)),
            ("搭档 ContentId 与解析不符", Snap(DuoSlot.One, scan: okInner, partnerContent: 21)),
            ("队伍搭档身份为零", Snap(DuoSlot.One, scan: okInner, partnerContent: 0, partnerId: 0)),
            ("队伍缺搭档成员", Snap(DuoSlot.One, scan: okInner, partnerId: null)),
        };
        check(blocked.All(x => Range(x.Snapshot) is { Kind: LiveHintKind.Blocked, Code: newCode, Headline: var h } && h.Contains("双人快照不完整")),
            "十种双人快照缺失/异常下，即使唯一 46662 读数明确也全部 Blocked，不产生范围站位");
        check(blocked.All(x => Range(x.Snapshot).Detail.Contains("保留 BossMod 原生点名圈、危险区与安全区绘图") && Range(x.Snapshot).MarkedSlot == null),
            "范围提示阻断时交还原生绘图，不归属橙标或猜测搭档");

        // 九、并入统一列表：与旧起手提示及 B1 可同时存在，不覆盖；错配时只剩原生与阻断说明。
        var wheelOnly = new List<ObservedStatus> { new(4773, 0, 8f) };
        var withInner = Snap(DuoSlot.One, 47562, okInner, localStatuses: wheelOnly);
        check(withInner.SwordWill == null && withInner.DaryaCasts == null && withInner.Players.All(p => p.TetherScan == null) &&
              Range(withInner).Kind == LiveHintKind.Action,
            "范围提示仅消费已成功投影的 46662/46663 与队伍/目标当前帧，不依赖海女读条、剑源线、传线或方向盘状态");
        var all = LiveHintEvaluator.EvaluateAll(withInner);
        check(all.Count(h => h.Code == oldCode) == 1 && all.Any(h => h.Code == oldCode && h.Kind == LiveHintKind.Blocked) &&
              all.Count(h => h.Code == newCode) == 1 && all.Any(h => h.Code == newCode && h.Kind == LiveHintKind.Blocked) &&
              all.Count(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode) == 1,
            "统一列表：真实 47562 + 一致 46662 时旧起手与新范围几何各保留一条停用 Blocked，不再给出旧站位；B1 状态提示保持 Action");
        var mismatchAll = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, 47562, okOuter, localStatuses: wheelOnly));
        check(mismatchAll.Count(h => h.Code is oldCode or newCode) == 2 && mismatchAll.Where(h => h.Code is oldCode or newCode).All(h => h.Kind == LiveHintKind.Blocked) &&
              mismatchAll.Any(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode && h.Kind == LiveHintKind.Action),
            "统一列表错配：两条 B3 提示均 Blocked、不让旧提示继续单独给相反指导；独立 B1 真实状态提示不受影响");
        var switching = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, targetCasting: false, scan: okOuter));
        check(switching.All(h => h.Code != oldCode) && switching.Count(h => h.Code == newCode && h.Kind == LiveHintKind.Blocked) == 1 &&
              switching.Single(h => h.Code == newCode).Headline.Contains("已停用"),
            "切换读条投影后旧起手提示撤销；新投影仅保留停用 Blocked，不输出旧范围行动，不共享上一帧结论");
        var ended = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, scan: okZero));
        check(ended.All(h => h.Code != newCode) && ended.Any(h => h.Code == oldCode && h.Kind == LiveHintKind.Blocked),
            "辅助读条结束：新范围提示撤销，不替它续命；旧起手仅由仍活跃的首领读条决定且仍降级 Blocked");
    }
}
