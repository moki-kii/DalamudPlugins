using System.Text.Json;
using DeepReadDuo.Core;

internal static class B2WillTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== B2 剑士不灭之剑：TID 371 有向链投影、最后一段归属与不完整阻断 ==");
        const ulong L = 4101, P = 4202, S1 = 5101, S2 = 5102, V1 = 5201, V2 = 5202;
        const uint Source = SwordWillPolicy.SourceBaseId, Pivot = SwordWillPolicy.PivotBaseId;
        var sword = BossCatalog.Swordmaster; var pari = BossCatalog.Pari;
        TetherSample E(ulong src, ulong dst, ushort id = SwordWillPolicy.TetherId, byte progress = 0) => new(id, progress, src, dst);
        TetherScan Scan(params TetherSample[] x) => TetherScan.Ok(x);
        SwordWillActorObservation A(ulong id, uint b, params TetherSample[] edges) =>
            new(id, b, true, Scan(edges));
        SwordWillActorObservation Dead(ulong id, uint b, params TetherSample[] edges) =>
            new(id, b, false, Scan(edges));
        SwordWillObservation Obs(params SwordWillActorObservation[] actors) => SwordWillObservation.Ok(actors);
        SwordWillProjection Resolve(SwordWillObservation? o) => SwordWillPolicy.Resolve(o, L, P);
        var s1ToV1 = E(S1, V1);
        var s2ToV2 = E(S2, V2);
        var v1ToL = E(V1, L);
        var v1ToP = E(V1, P);
        var v2ToP = E(V2, P);

        var none = Resolve(Obs(A(S1, Source), A(V1, Pivot)));
        check(none.Relation == SwordWillRelation.None && !none.LocalTargeted && !none.PartnerTargeted &&
              none.FirstLegEdges == 0 && none.TerminalEdges == 0,
              "B2 成功读取剑源和转折点但两者都没有 TID 371：无归属，不虚构追人");
        check(Resolve(Obs()).Relation == SwordWillRelation.None && Resolve(null).Relation == SwordWillRelation.Invalid &&
              Resolve(SwordWillObservation.Unavailable("合成")) is { Relation: SwordWillRelation.Invalid, Reason: "剑源/转折点观察不可用" } &&
              Resolve(SwordWillObservation.Failed("合成")) is { Relation: SwordWillRelation.Invalid, Reason: "剑源/转折点线扫描失败" },
              "B2 空对象表为无关系；null/不可用/失败均为 Invalid，不折叠成没有 TID 371");
        check(SwordWillPolicy.Resolve(Obs(A(S1, Source, E(S1, L))), 0, P).Relation == SwordWillRelation.Invalid &&
              SwordWillPolicy.Resolve(Obs(A(S1, Source)), L, L).Relation == SwordWillRelation.Invalid &&
              SwordWillPolicy.Resolve(Obs(A(S1, Source)), L, 0).Relation == SwordWillRelation.Invalid,
              "B2 真实玩家对象身份缺失或两人 ID 相同：纯策略拒绝投影");
        check(Resolve(Obs(A(0, Source))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(A(0x7777, 0x9999))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(A(S1, Source), A(S1, Pivot))).Relation == SwordWillRelation.Invalid,
              "B2 剑源/转折点身份为空、基础 ID 不在两类白名单、重复对象 ID：阻断");

        var firstOnly = Resolve(Obs(A(S1, Source, s1ToV1), A(V1, Pivot)));
        check(firstOnly.Relation == SwordWillRelation.FirstLegOnly && !firstOnly.LocalTargeted && !firstOnly.PartnerTargeted &&
              firstOnly.FirstLegEdges == 1 && firstOnly.TerminalEdges == 0,
              "B2 只读到剑源→转折点第一段：仅 FirstLegOnly，不把第一段解读成追谁");
        var localOnly = Resolve(Obs(A(S1, Source, s1ToV1), A(V1, Pivot, v1ToL)));
        check(localOnly.Relation == SwordWillRelation.Attributed && localOnly.LocalTargeted && !localOnly.PartnerTargeted &&
              localOnly.LocalFirstLegObserved && !localOnly.PartnerFirstLegObserved &&
              localOnly.FirstLegEdges == 1 && localOnly.TerminalEdges == 1,
              "B2 完整链剑源→转折点→本机：归属本机，并标记第一段确已同帧观测");
        var partnerOnly = Resolve(Obs(A(S2, Source, s2ToV2), A(V2, Pivot, v2ToP)));
        check(partnerOnly.Relation == SwordWillRelation.Attributed && !partnerOnly.LocalTargeted && partnerOnly.PartnerTargeted &&
              !partnerOnly.LocalFirstLegObserved && partnerOnly.PartnerFirstLegObserved &&
              partnerOnly.FirstLegEdges == 1 && partnerOnly.TerminalEdges == 1,
              "B2 完整链剑源→转折点→搭档：归属搭档，第一段观测标志按槽位独立");
        var localPartial = Resolve(Obs(A(V1, Pivot, v1ToL)));
        check(localPartial.Relation == SwordWillRelation.Attributed && localPartial.LocalTargeted &&
              !localPartial.LocalFirstLegObserved && localPartial.FirstLegEdges == 0 && localPartial.TerminalEdges == 1,
              "B2 只读到最后一段追本机：仍归属本机，但明确标记未观测第一段");
        var partnerPartial = Resolve(Obs(A(V1, Pivot, v1ToP)));
        check(partnerPartial.Relation == SwordWillRelation.Attributed && !partnerPartial.LocalTargeted &&
              partnerPartial.PartnerTargeted && !partnerPartial.PartnerFirstLegObserved,
              "B2 只读到最后一段追搭档：仍归属搭档，不伪装完整两段");
        var bothFull = Resolve(Obs(A(S1, Source, s1ToV1), A(S2, Source, s2ToV2), A(V1, Pivot, v1ToL), A(V2, Pivot, v2ToP)));
        check(bothFull.Relation == SwordWillRelation.Attributed && bothFull.LocalTargeted && bothFull.PartnerTargeted &&
              bothFull.LocalFirstLegObserved && bothFull.PartnerFirstLegObserved &&
              bothFull.FirstLegEdges == 2 && bothFull.TerminalEdges == 2,
              "B2 两条独立链同时追一号和二号：双归属且两条第一段均已观测");
        var bothPartial = Resolve(Obs(A(V1, Pivot, v1ToL), A(V2, Pivot, v2ToP)));
        check(bothPartial.Relation == SwordWillRelation.Attributed && bothPartial.LocalTargeted && bothPartial.PartnerTargeted &&
              !bothPartial.LocalFirstLegObserved && !bothPartial.PartnerFirstLegObserved && bothPartial.FirstLegEdges == 0,
              "B2 两名不同转折点分别追两人：双归属；未观测第一段不抹去最后一段归属");

        var duplicates = Resolve(Obs(A(S1, Source, E(S1, V1, progress: 10), E(S1, V1, progress: 10), E(S1, V1, progress: 20)),
            A(V1, Pivot, E(V1, L, progress: 5), E(V1, L, progress: 99))));
        check(duplicates.Relation == SwordWillRelation.Attributed && duplicates.LocalTargeted &&
              duplicates.FirstLegEdges == 1 && duplicates.TerminalEdges == 1 &&
              duplicates == Resolve(Obs(A(S1, Source, E(S1, V1, progress: 1)), A(V1, Pivot, E(V1, L, progress: 2)))),
              "B2 同源同目标的重复或不同进度样本归一为同一条边；进度变化不改变归属投影");
        var ignoredIds = Resolve(Obs(A(S1, Source, E(S1, P, id: 370), E(S1, 999, id: 357)),
            A(V1, Pivot, E(V1, 999, id: 9), E(V1, S2, id: 370))));
        check(ignoredIds.Relation == SwordWillRelation.None && ignoredIds.FirstLegEdges == 0,
              "B2 非 TID 371 的线（含其他剑士线号和异常端点）全部忽略，不污染有向链");
        var deadStale = Resolve(Obs(A(S1, Source), Dead(V1, Pivot, v1ToL), A(V2, Pivot)));
        check(deadStale.Relation == SwordWillRelation.None,
              "B2 死亡转折点的残留 TID 371 全部忽略：不沿用旧追人目标");
        var aliveToDead = Resolve(Obs(A(S1, Source, s1ToV1), Dead(V1, Pivot, v1ToL)));
        check(aliveToDead.Relation == SwordWillRelation.Invalid && aliveToDead.Reason.Contains("已死亡"),
              "B2 存活剑源仍指向已死亡转折点：关系断裂阻断");

        check(Resolve(Obs(new SwordWillActorObservation(S1, Source, true, null!))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(new SwordWillActorObservation(S1, Source, true, TetherScan.Unavailable("合成")))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(new SwordWillActorObservation(S1, Source, true, TetherScan.Failed("合成")))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(new SwordWillActorObservation(S1, Source, true, new TetherScan(TetherScanState.Ok, null!, "")))).Relation == SwordWillRelation.Invalid,
              "B2 任一存活剑源/转折点的线容器未读取、失败或样本为 null：整帧 Invalid，不用部分链");
        check(Resolve(Obs(A(S1, Source, E(S2, V1)))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(A(S1, Source, E(S1, 99999)))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(A(S1, Source, E(S1, S2)))).Relation == SwordWillRelation.Invalid,
              "B2 TID 371 样本来源与所属对象不符、指向未知对象、剑源直接指向另一剑源：阻断");
        check(Resolve(Obs(A(S1, Source, E(S1, L)))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(A(V1, Pivot, E(V1, S2)))).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(A(V1, Pivot, E(V1, 99999)))).Relation == SwordWillRelation.Invalid,
              "B2 剑源直接追玩家或转折点指向剑源/未知端点：不符合有向两段，阻断");
        var splitPivot = Resolve(Obs(A(S1, Source), A(V1, Pivot, v1ToL, v1ToP)));
        var doubleTarget = Resolve(Obs(A(V1, Pivot, v1ToL), A(V2, Pivot, E(V2, L))));
        check(splitPivot.Relation == SwordWillRelation.Invalid && doubleTarget.Relation == SwordWillRelation.Invalid &&
              doubleTarget.Reason.Contains("多个不同转折点"),
              "B2 同一转折点分叉追两人、或两个不同转折点追同一人：阻断，不合并或任选");
        var tooMany = new List<SwordWillActorObservation>();
        for (ulong i = 0; i < 33; i++) tooMany.Add(new SwordWillActorObservation(7000 + i, Pivot, true, Scan()));
        check(Resolve(SwordWillObservation.Ok(tooMany)).Relation == SwordWillRelation.Invalid &&
              Resolve(Obs(A(0x7777, 0x1234))).Relation == SwordWillRelation.Invalid,
              "B2 候选数量越界或含未知基础 ID：阻断，不扫描无限集合");

        const string code = SwordWillLiveHintEvaluator.Code;
        List<ObservedStatus> WheelNow(params uint[] ids) => ids.Select(id => new ObservedStatus(id, 0, 8f)).ToList();
        ObservationSnapshot Snap(DuoSlot localSlot, SwordWillObservation? will, BossProfile? profile = null, bool ready = true,
            bool alive = true, bool visible = true, bool partnerAlive = true, bool partnerVisible = true,
            bool includePartner = true, List<ObservedStatus>? localStatuses = null, List<ObservedStatus>? partnerStatuses = null)
        {
            var b = profile ?? sword;
            var local = new ObservedPlayer(10, L, 11, true, alive, visible, new(1, 0), alive ? 100U : 0U, 100, 0, false,
                localStatuses ?? new List<ObservedStatus>());
            var partner = new ObservedPlayer(20, P, 22, false, partnerAlive, partnerVisible, new(2, 0), partnerAlive ? 100U : 0U, 100, 0, false,
                partnerStatuses ?? new List<ObservedStatus>());
            var players = includePartner ? new[] { local, partner } : new[] { local };
            var target = new ObservedTarget(9001, 33, b.Oid, b.Oid, true, true, new(0, 0), 0, false, 100000, 100000);
            return new ObservationSnapshot(7, 1, 100, true, b.ModuleType, "", target, "",
                new BossMatch(true, b, "ok"), new PartyResolution(true, ready, localSlot, localSlot.Other(),
                    new PartyMember(20, P, false, true, true), "ok"), players, "", null, will);
        }
        LiveHint Will(DuoSlot localSlot, SwordWillObservation? will) => SwordWillLiveHintEvaluator.Evaluate(Snap(localSlot, will));
        var localFull = Obs(A(S1, Source, s1ToV1), A(V1, Pivot, v1ToL));
        var partnerFull = Obs(A(S2, Source, s2ToV2), A(V2, Pivot, v2ToP));
        var bothFullObs = Obs(A(S1, Source, s1ToV1), A(S2, Source, s2ToV2), A(V1, Pivot, v1ToL), A(V2, Pivot, v2ToP));
        var bothPartialObs = Obs(A(V1, Pivot, v1ToL), A(V2, Pivot, v2ToP));

        check(Will(DuoSlot.One, Obs(A(S1, Source), A(V1, Pivot))).Kind == LiveHintKind.None &&
              SwordWillLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, localFull, profile: pari)).Kind == LiveHintKind.None &&
              SwordWillLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, localFull) with { Match = new BossMatch(false, sword, "no") }).Kind == LiveHintKind.None &&
              Will(DuoSlot.One, Obs(A(S1, Source), A(V1, Pivot))) is { Kind: LiveHintKind.None, Detail: var noneDetail } && noneDetail.Contains("不据此判断追人尚未发生"),
              "B2 非剑士/未识别：完全禁用；剑士成功扫描无 TID 371：不推断追人未开始或已解除");
        check(SwordWillLiveHintEvaluator.Evaluate(null).Kind == LiveHintKind.None &&
              SwordWillLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, localFull, ready: false)).Kind == LiveHintKind.None &&
              SwordWillLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, localFull) with { Party = new PartyResolution(false, false, null, null, null, "no") }).Kind == LiveHintKind.None,
              "B2 null、未识别队伍或双人队未就绪：不出提示，不消费剑源线");
        var missingPartner = SwordWillLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, localFull, includePartner: false));
        check(missingPartner.Kind == LiveHintKind.Blocked && missingPartner.Headline.Contains("搭档快照不完整") && missingPartner.Detail.Contains("不沿用旧追人目标"),
              "B2 队伍声称就绪但搭档玩家快照缺失：阻断，不把其余玩家当搭档");
        var duplicateSlots = SwordWillLiveHintEvaluator.Evaluate(Snap(DuoSlot.One, localFull) with
            { Party = new PartyResolution(true, true, DuoSlot.One, DuoSlot.One, new PartyMember(20, P, false, true, true), "ok") });
        check(duplicateSlots.Kind == LiveHintKind.Blocked && duplicateSlots.Headline.Contains("固定槽位重复") && duplicateSlots.Detail.Contains("不报归属"),
              "B2 两人固定槽位重复：阻断，不按本机/搭档任意映射");
        foreach (var (name, flags) in new[] {
            ("本机倒地", Snap(DuoSlot.One, localFull, alive: false)),
            ("本机不可见", Snap(DuoSlot.One, localFull, visible: false)),
            ("搭档倒地", Snap(DuoSlot.One, localFull, partnerAlive: false)),
            ("搭档不可见", Snap(DuoSlot.One, localFull, partnerVisible: false)) })
        {
            var h = SwordWillLiveHintEvaluator.Evaluate(flags);
            check(h.Kind == LiveHintKind.Blocked && h.Headline.Contains("存活/可见前景不完整") && h.Detail.Contains("不沿用旧追踪归属"),
                "B2 门禁：" + name + "时阻断归属并保留原生提示，不沿用旧目标");
        }
        check(Will(DuoSlot.One, null) is { Kind: LiveHintKind.Blocked, Headline: var uncollected } && uncollected.Contains("不完整或异常") &&
              Will(DuoSlot.One, SwordWillObservation.Failed("合成失败")) is { Kind: LiveHintKind.Blocked, Detail: var failedDetail } && failedDetail.Contains("扫描失败"),
              "B2 本帧未采集或读取失败：显示阻断，不展示暂无提示也不沿用上一帧");
        var blockedFirst = Will(DuoSlot.One, Obs(A(S1, Source, s1ToV1), A(V1, Pivot)));
        check(blockedFirst.Kind == LiveHintKind.Blocked && blockedFirst.Headline.Contains("只读到剑源→转折点") &&
              blockedFirst.Detail.Contains("不能把第一段当成追你或追搭档") && blockedFirst.Detail.Contains("不自行截线或换位") &&
              blockedFirst.MarkedSlot == null && blockedFirst.MeasuredDistance == null,
              "B2 实时只读到第一段：阻断追人归属，不把第一段当最后一段、不沿用旧目标");
        var blockedIncomplete = Will(DuoSlot.One, Obs(A(S1, Source, s1ToV1), new SwordWillActorObservation(V1, Pivot, true, TetherScan.Failed("合成"))));
        check(blockedIncomplete.Kind == LiveHintKind.Blocked && blockedIncomplete.Headline.Contains("关系不完整或异常") &&
              blockedIncomplete.Detail.Contains("至少一个存活剑源/转折点的线容器读取不完整") &&
              blockedIncomplete.Detail.Contains("不沿用上一帧归属") && blockedIncomplete.Detail.Contains("保留 BossMod 原生绘图"),
              "B2 实时任一存活相关线容器失败：阻断，不把失败当无线、不沿用旧目标");

        var localOne = Will(DuoSlot.One, localFull);
        check(localOne.Kind == LiveHintKind.Action && localOne.Code == code &&
              localOne.Headline.Contains("追你（一号位）") && localOne.Headline.Contains("最后一段由你控制") &&
              localOne.Detail.Contains("实际被追者只有一号位（你）") && localOne.Detail.Contains("搭档不要替被追者截走") &&
              localOne.Detail.Contains("读到该被追者对应的剑源→转折点→玩家两段") &&
              localOne.MarkedSlot == DuoSlot.One && localOne.MeasuredDistance == null,
              "B2 实时完整链追本机一号位：报最后一段归本人控制，搭档不得替被追者抢线");
        var localTwo = Will(DuoSlot.Two, localFull);
        check(localTwo.Kind == LiveHintKind.Action && localTwo.Headline.Contains("追你（二号位）") &&
              localTwo.Detail.Contains("实际被追者只有二号位（你）") && localTwo.Detail.Contains("搭档不要替被追者截走") &&
              localTwo.MarkedSlot == DuoSlot.Two,
              "B2 二号位本机视角：仍按实际被追者映射，不因本机身份交换最后一段归属");
        var partnerOne = Will(DuoSlot.One, partnerFull);
        check(partnerOne.Kind == LiveHintKind.Action && partnerOne.Headline.Contains("追搭档（二号位）") &&
              partnerOne.Headline.Contains("最后一段由搭档控制") && partnerOne.Detail.Contains("实际被追者只有二号位（搭档）") &&
              partnerOne.Detail.Contains("你不要替被追者截走") && partnerOne.MarkedSlot == DuoSlot.Two,
              "B2 实时完整链追搭档二号位：明确由搭档控制最后一段，本机不要截走");
        var partnerTwo = Will(DuoSlot.Two, partnerFull);
        check(partnerTwo.Kind == LiveHintKind.Action && partnerTwo.Headline.Contains("追搭档（一号位）") &&
              partnerTwo.Headline.Contains("最后一段由搭档控制") && partnerTwo.Detail.Contains("实际被追者只有一号位（搭档）") &&
              partnerTwo.MarkedSlot == DuoSlot.One,
              "B2 二号位视角看搭档一号位被追：不因槽位或本机视角反转归属");
        check(localOne.Detail.Contains("不读取转角朝向、受击、束缚、剑源初始位置或剩余时间") &&
              localOne.Detail.Contains("不给面向、直角路径、走位坐标或安全保证") &&
              localOne.Detail.Contains("不移动、不转向、不写 BossMod、不派发动作") &&
              partnerOne.Detail.Contains("最后一段即使经过转折点也归被追者本人处理"),
              "B2 实时归属提示不越权：不报朝向/路径/坐标/受击/解除，不派发动作");

        var partialLocal = Will(DuoSlot.One, Obs(A(V1, Pivot, v1ToL)));
        check(partialLocal.Kind == LiveHintKind.Action && partialLocal.Headline.Contains("追你（一号位）") &&
              partialLocal.Detail.Contains("只读到转折点→玩家的最后一段") &&
              partialLocal.Detail.Contains("不改变最后一段的归属，更不能据此说两段都已观测、交接完成、未命中或已解除") &&
              localOne.Detail.Contains("读到该被追者对应的剑源→转折点→玩家两段"),
              "B2 实时只读到追本机的最后一段：仍可报归属，但明确第一段未观测，不宣称两段已全读或交接/命中/解除");
        foreach (var slot in new[] { DuoSlot.One, DuoSlot.Two })
        {
            var before = Will(slot, localFull);
            var now = Will(slot, Obs(A(V1, Pivot, v1ToL)));
            check(before.MarkedSlot == slot && now.MarkedSlot == slot && before.Headline == now.Headline &&
                  before.Detail != now.Detail && now.Detail.Contains("只读到转折点→玩家的最后一段") && now.Detail.Contains("未读到该被追者对应转折点"),
                  "B2 帧间证据降级：" + slot + " 视角下缺失第一段仍保留最后一段归属，但不沿用完整两段的证据声明");
        }
        var partialPartner = Will(DuoSlot.One, Obs(A(V2, Pivot, v2ToP)));
        check(partialPartner.Kind == LiveHintKind.Action && partialPartner.Headline.Contains("追搭档（二号位）") &&
              partialPartner.Detail.Contains("只读到转折点→玩家的最后一段") && partialPartner.MarkedSlot == DuoSlot.Two,
              "B2 仅最后一段追搭档：仍由搭档控制，不误报本机或阻断归属");
        var bothPartialHint = Will(DuoSlot.Two, bothPartialObs);
        check(bothPartialHint.Kind == LiveHintKind.Action && bothPartialHint.Headline.Contains("分别追一号位、二号位") &&
              bothPartialHint.Detail.Contains("只读到转折点→玩家的最后一段") &&
              bothPartialHint.MarkedSlot == null && bothPartialHint.MeasuredDistance == null,
              "B2 双最后一段但缺两条第一段：仍分别归属，不标单人点名、不伪称完整两条链");

        var bothHint = Will(DuoSlot.One, bothFullObs);
        check(bothHint.Kind == LiveHintKind.Action && bothHint.Headline == "剑士 B2：实际读到 TID 371 最后一段分别追一号位、二号位，各解自己的剑" &&
              bothHint.Detail.Contains("同时读到两条完整链") && bothHint.Detail.Contains("两条剑的最后一段分别由一号位自己、二号位自己控制") &&
              bothHint.Detail.Contains("各解各的最后一段，不要替对方抢线或交换归属") && bothHint.MarkedSlot == null,
              "B2 实时两把剑分别追两人：读槽位分别报归属，各解自己的最后一段，不合并也不交换");
        foreach (var (view, hint) in new[] { ("一号位，追本机", localOne), ("二号位，追本机", localTwo), ("一号位，追搭档", partnerOne), ("二号位，追搭档", partnerTwo), ("双归属", bothHint) })
        {
            check(!hint.Headline.Contains("4101") && !hint.Detail.Contains("4101") && !hint.Headline.Contains("4202") && !hint.Detail.Contains("4202") &&
                  !hint.Detail.Contains("5101") && !hint.Detail.Contains("5102") && !hint.Detail.Contains("5201") && !hint.Detail.Contains("5202"),
                  "B2 归属文案不泄露原始对象 ID：" + view);
        }

        var combinedWill = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, bothFullObs,
            localStatuses: WheelNow(4773), partnerStatuses: WheelNow(4780)));
        var combinedBlocked = LiveHintEvaluator.EvaluateAll(Snap(DuoSlot.One, Obs(A(S1, Source, s1ToV1), A(V1, Pivot))));
        check(combinedWill.Count(h => h.Code == code) == 1 && combinedWill.Any(h => h.Code == code && h.Kind == LiveHintKind.Action) &&
              combinedWill.Any(h => h.Code == SwordLiveHintEvaluator.DirectionWheelCode && h.Kind == LiveHintKind.Action) &&
              combinedBlocked.Count(h => h.Code == code) == 1 && combinedBlocked.Any(h => h.Code == code && h.Kind == LiveHintKind.Blocked) &&
              !combinedBlocked.Any(h => h.Headline == "暂无实时机制提示"),
              "B2 接入统一只读提示：仅一条 B2，可与 B1 红面提示并存；B2 阻断不被通用暂无提示吞掉");

        var willLog = new ObservationLogRecord("local-observation", "0.18.0", 7, 1, 100, sword.ModuleType, true, "", "sword", "ok", true, true, "one", "two", "ok",
            Array.Empty<ObservationLogActor>(), "", SwordWillScan: "Ok", SwordWillSummary: "Ok; Attributed; Local=True; Partner=False; FirstLegs=1; Terminals=1; ");
        var willJson = JsonSerializer.Serialize(willLog);
        check(willJson.Contains("\"SwordWillScan\":\"Ok\"") && willJson.Contains("\"SwordWillSummary\":\"Ok; Attributed; Local=True; Partner=False; FirstLegs=1; Terminals=1; \"") &&
              !willJson.Contains("4101") && !willJson.Contains("4202") && !willJson.Contains("5201") && !willJson.Contains("GameObjectId"),
              "B2 脱敏日志仅追加扫描状态与匿名归属摘要，不写玩家/剑源/转折点原始对象 ID");
        var willFailedLog = JsonSerializer.Serialize(willLog with { SwordWillScan = "Failed", SwordWillSummary = "Failed" });
        check(willFailedLog.Contains("\"SwordWillScan\":\"Failed\"") && !willFailedLog.Contains("\"Local=True\""),
              "B2 失败帧日志不沿用上一帧的归属标志");
    }
}
