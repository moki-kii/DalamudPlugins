namespace DeepReadDuo.Core;

/// <summary>一次本帧活跃读条扫描的结果；不是行动授权，也不证明命中、目标或安全位置。</summary>
public enum LiveCastScanState { Ok, Unavailable, Failed }

/// <summary>单个游戏对象本帧的活跃读条样本。原始施法者 ID 只留在内存中，不写入日志或网络。</summary>
public readonly record struct LiveCastSample(ulong CasterGameObjectId, uint ActionId, bool IsCasting);

/// <summary>
/// 海女 A5 辅助读条的只读投影。仅保留两个目标读条的计数，不保存施法者身份、目标、坐标或命中结果。
/// 未采集用 null 表示；扫描失败与成功读到零个严格分开。
/// </summary>
public sealed record DaryaCastObservation(LiveCastScanState State, int? Spread45811Count, int? Unexpected47089Count, string Note)
{
    public static DaryaCastObservation Ok(int spread45811Count, int unexpected47089Count) =>
        new(LiveCastScanState.Ok, spread45811Count, unexpected47089Count, "");
    public static DaryaCastObservation Unavailable(string note) =>
        new(LiveCastScanState.Unavailable, null, null, note);
    public static DaryaCastObservation Failed(string note) =>
        new(LiveCastScanState.Failed, null, null, note);
}

/// <summary>
/// 纯投影：从本帧活跃读条样本数出不同施法者上的 45811 与 47089。
/// 只读正在读条的技能 ID；不把残留 CastActionId、死亡来源、目标归属或历史帧算进去。
/// </summary>
public static class DaryaCastProjector
{
    public const uint Spread45811 = 45811;
    public const uint Unexpected47089 = 47089;

    public static DaryaCastObservation Classify(IEnumerable<LiveCastSample>? samples)
    {
        if (samples == null) return DaryaCastObservation.Unavailable("没有可用的本帧活跃读条样本");
        try
        {
            var spread = new HashSet<ulong>();
            var unexpected = new HashSet<ulong>();
            foreach (var sample in samples)
            {
                if (!sample.IsCasting || (sample.ActionId != Spread45811 && sample.ActionId != Unexpected47089)) continue;
                if (sample.CasterGameObjectId == 0)
                    return DaryaCastObservation.Failed("读到相关的活跃读条，但施法者对象身份为空；不把未知来源计作有效读条");
                if (sample.ActionId == Spread45811) spread.Add(sample.CasterGameObjectId);
                else unexpected.Add(sample.CasterGameObjectId);
            }
            return DaryaCastObservation.Ok(spread.Count, unexpected.Count);
        }
        catch (Exception ex)
        {
            return DaryaCastObservation.Failed("活跃读条投影失败：" + ex.GetType().Name);
        }
    }
}

/// <summary>
/// 海女 A5 的只读提示。只消费本帧活动 BossMod 模块已精确识别为海女、真实双人队就绪时的活跃读条计数。
/// 双份 45811 只给“双分散大圈、别合拢、中心距离大于 15”的关系提示；不输出安全角或坐标。
/// 未读取隐形泡泡、目标归属、剩余安全角、命中或结算；扫描失败不沿用旧帧，47089 出现即撤销双分散预判。
/// </summary>
public static class DaryaLiveHintEvaluator
{
    public const string SwimmingInTheAirCode = "A5-swimming-in-the-air-live";
    public const string SeaShacklesCode = "A4-sea-shackles-tether";
    public const string AlluringOrderCode = "A7-alluring-order-facing";
    public const ushort ShacklesTooCloseTether = 376;
    public const ushort ShacklesStretchedTether = 377;
    public const uint MarchForward = 2161;
    public const uint MarchAboutFace = 2162;
    public const uint MarchLeftFace = 2163;
    public const uint MarchRightFace = 2164;

    public static LiveHint EvaluateDaryaSwimmingInTheAir(ObservationSnapshot? s)
    {
        const string code = SwimmingInTheAirCode;
        if (s == null) return None(code, "尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.Darya)
            return None(code, "当前未确认为海女模块；不启用 A5 辅助读条提示");
        if (!s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two))
            return None(code, "真实双人队未就绪或未固定槽位；不启用海女 A5 提示");
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return new(code, LiveHintKind.Blocked, "海女 A5：搭档快照不完整，不判断双分散",
                "未能把队伍解析结果绑定到两名真实玩家对象；不猜测谁被点名，也不把缺失读数当作没有机制。保留 BossMod 原生避险。");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible)
            return new(code, LiveHintKind.Blocked, "海女 A5：角色存活/可见前景不完整，不判断双分散",
                "只评估当前存活且可见的两名真实队员。本次可能有一方倒地、尚未可见或对象未就绪；不沿用旧读条，不向队友靠近，保留 BossMod 原生避险。");
        var casts = s.DaryaCasts;
        if (casts == null)
            return None(code, "本帧未采集海女 A5 活跃读条；不沿用上一帧，也不据此判断没有机制");
        if (casts.State == LiveCastScanState.Unavailable)
            return new(code, LiveHintKind.Blocked, "海女 A5：活跃读条扫描不可用，不判断双分散",
                "本帧对象表或活跃读条样本不可用。不可用不等于没有点名；不沿用上一帧，也不据此外推靠近、分摊或移动，保留 BossMod 原生避险。");
        if (casts.State == LiveCastScanState.Failed)
            return new(code, LiveHintKind.Blocked, "海女 A5：活跃读条扫描失败，不判断双分散",
                "本帧对象表读取异常或施法者身份不完整。读取失败不等于没有 A5 点名；不沿用上一帧，也不据此外推靠近、分摊或移动，保留 BossMod 原生避险。");
        if (casts.State != LiveCastScanState.Ok ||
            casts.Spread45811Count is not int spread || casts.Unexpected47089Count is not int unexpected ||
            spread < 0 || unexpected < 0)
            return new(code, LiveHintKind.Blocked, "海女 A5：活跃读条扫描结果不完整，不判断双分散",
                "扫描状态与计数不一致；不把缺失或异常计数当作零，不沿用旧帧，也不据此分配站位或分摊，保留 BossMod 原生避险。");
        if (unexpected > 0)
            return new(code, LiveHintKind.Blocked, "海女 A5：意外读到 47089 分摊读条，撤销双分散预判",
                "当前帧读到至少一个活跃的 47089 分摊读条。不要继续按 45811 的双分散预判向彼此靠近或硬做双人分配；撤销 A5 双分散提示，改按 BossMod 原生分摊/分散标记与绘图处理。本提示只报告意外读条 ID 出现，不读取人数或目标归属、不判断谁应分摊、不派发动作。");
        if (spread == 2)
            return new(code, LiveHintKind.Action, "海女 A5：读到两份 45811 双分散大圈，两人不要合拢",
                "当前帧读到两名不同施法者各有一份活跃的 45811。两份都是半径约 15 的大圈，不是双人分摊：你与搭档不要合拢或向彼此靠近，按 BossMod 原生提示各自前往合法安全位置，并保持两名玩家的中心距离大于 15，直到大圈实际结束。本提示不指定坐标，不读取隐形泡泡、点名目标、剩余安全角或命中结果；具体站位仍以 BossMod 原生绘图和真实结算为准。");
        if (spread > 2)
            return new(code, LiveHintKind.Blocked, "海女 A5：45811 活跃读条数量异常，不套用双人双分散",
                "本帧读到超过两份由不同施法者正在读条的 45811，不能对应既定的双人双分散模型。不要据此外推谁该靠近或分散，撤销该提示并保留 BossMod 原生提示与避险。");
        return None(code, spread == 1
            ? "本帧只读到一份 45811 活跃读条；不足以确认双分散大圈，也不把它当作没有机制或去靠近队友"
            : "本帧未读到活跃的 45811/47089；不据此判断 A5 尚未开始、已经结束或可以合拢");
    }

    /// <summary>
    /// 海女 A4/A6 的 Sea Shackles：只读本帧完整线投影中的 TID 376/377，且两端必须是本机与搭档。
    /// 376 只提示当前线距不足、沿互补安全方向拉开；377 只提示当前合格、保持并不要主动靠近或拉断。
    /// 不读取或计算安全格、击退落点、剩余时间、实际阈值；混合线号或异常端点一律阻断。
    /// </summary>
    public static LiveHint EvaluateDaryaSeaShackles(ObservationSnapshot? s)
    {
        const string code = SeaShacklesCode;
        var gate = CheckDuo(s, code, "海女 A4", "不判断拉距", out var local, out var partner);
        if (gate != null) return gate;
        if (local.TetherScan == null && partner.TetherScan == null && s!.Target?.TetherScan == null)
            return None(code, "本帧未采集海女 A4 的线容器；不沿用上一帧，也不据此判断没有拉线");
        var projection = TetherProjectionBuilder.Build(s);
        if (!projection.Complete)
            return new(code, LiveHintKind.Blocked, "海女 A4：线容器读取不完整，不判断拉距",
                "需要本机、搭档与当前首领三份线容器均成功读取，才把 TID 376/377 投影为两人关系；本次：" + projection.Reason +
                "。读取失败或不完整不等于没有拉线，不沿用旧帧端点，也不据此外推靠近、拉开、已合格或已解除，保留 BossMod 原生拉距提示与避险。");
        var relevant = projection.Edges.Where(e => e.Id is ShacklesTooCloseTether or ShacklesStretchedTether).ToArray();
        if (relevant.Length == 0)
            return None(code, "完整投影中本帧未读到 TID 376/377；不推断 A4/A6 未开始、已结束、线距合格或可以合拢");
        if (relevant.Any(e => !((e.Source == DuoRole.Local && e.Target == DuoRole.Partner) ||
                                (e.Source == DuoRole.Partner && e.Target == DuoRole.Local))))
            return new(code, LiveHintKind.Blocked, "海女 A4：TID 376/377 端点异常，不判断两人线距",
                "TID 376/377 只按本机与搭档两名真实玩家之间的关系解读；本帧读到指向首领、未知对象或自身的关系，不能当成两人的拉线状态。不据此外推靠近、拉开或保持，保留 BossMod 原生提示与避险，等待完整一致的新观测。");
        var bad = relevant.Any(e => e.Id == ShacklesTooCloseTether);
        var good = relevant.Any(e => e.Id == ShacklesStretchedTether);
        if (bad && good)
            return new(code, LiveHintKind.Blocked, "海女 A4：同帧读到 376 与 377，不判断该拉开还是保持",
                "两人关系里同时出现距离不足 376 与当前合格 377（可能来自不同线容器的更新时序）。这不是可以任选其一的建议；不要据此靠近、贴住或拉断，保留 BossMod 原生提示与避险，等待一致的新帧。");
        if (bad)
            return new(code, LiveHintKind.Action, "海女 A4：读到 TID 376，线距不足，两人沿互补路线拉开",
                "本帧本机与搭档之间存在 TID 376，表示当前距离不足：不要继续贴在一起、一起向同一侧挪或朝对方靠近。两人沿互补且各自可行的方向拉开，同时保留 BossMod 原生水格、两波击退与后续扇形/移动水墙的避险；若拉开方向与眼前危险冲突，先按原生绘图避开真实危险，再在可行方向上维持拉距。本提示不指定左右、安全格或击退落点，也不按固定距离或秒数判定合格、结束或解除；A6 再次出现仍沿用本规则，只有线号真实变化或线消失才更新，不自行宣布已安全。");
        return new(code, LiveHintKind.Action, "海女 A4：读到 TID 377，当前线距合格，保持拉开",
            "本帧本机与搭档之间存在 TID 377，只说明当前线距状态为合格：继续沿各自安全方向保持距离，不要主动靠近或贴到一起，也不需要把好线拉断。水格、击退、第二波水流与扇形仍以 BossMod 原生绘图和真实结算为准；377 若变回 376 会重新提示拉开。不要按固定秒数或剩余时间宣布机制结束、解除或已经安全。");
    }

    /// <summary>
    /// 海女 A7 Alluring Order：只读两人真实状态列表里的方向状态 SID 2161–2164，并按固定槽位表反推所需面向。
    /// 一号始终规划向东、二号向西，本提示不计算南北备选或终点。搭档状态不可读或本机状态未出现时不照搬。
    /// </summary>
    public static LiveHint EvaluateDaryaAlluringOrder(ObservationSnapshot? s)
    {
        const string code = AlluringOrderCode;
        var gate = CheckDuo(s, code, "海女 A7", "不反推强制行进面向", out var local, out var partner);
        if (gate != null) return gate;
        var localReading = ReadMarch(local.Statuses);
        var partnerReading = ReadMarch(partner.Statuses);
        if (localReading.Conflict || partnerReading.Conflict)
            return new(code, LiveHintKind.Blocked, "海女 A7：同一人读到多个不同方向状态，不套用转向表",
                "方向状态必须唯一。本次" +
                (localReading.Conflict ? "本机" : "") + (localReading.Conflict && partnerReading.Conflict ? "与搭档" : "") +
                (partnerReading.Conflict && !localReading.Conflict ? "搭档" : "") +
                "同时读到多个不同的 2161–2164。不能确定应该面向哪边，不据此外推行进方向、不照搬另一个人的状态，也不自动转向或移动；保留 BossMod 原生提示与避险，等待唯一、真实的状态。");
        var localId = localReading.StatusId;
        var partnerId = partnerReading.StatusId;
        if (localId == null && partnerId == null)
            return None(code, localReading.Readable && partnerReading.Readable
                ? "本帧两人的状态列表里都未读到 2161–2164；不据此判断 A7 未开始、已结束或无需移动"
                : "本帧未读到 2161–2164，且至少一人的状态列表不可读；不据此判断 A7 或没有强制行进");

        var localSlot = s!.Party.LocalSlot!.Value;
        var partnerSlot = s.Party.PartnerSlot!.Value;
        const string caveat =
            "本表仅按固定槽位反推期望朝向：一号向东、二号向西；不验证东西是否可行、不采用南北备选，不计算终点、安全格、越界、水格、击退飞行或两人间距，也不证明实际位移。最终以 BossMod 原生提示、真实 SID 1257 与落点为准；本插件不自动转向、不移动、不派发输出。";
        if (localId is uint li && partnerId is uint pi)
        {
            var lf = FacingFor(localSlot, li);
            var pf = FacingFor(partnerSlot, pi);
            return new(code, LiveHintKind.Action, $"海女 A7：按各自状态，{SlotName(localSlot)}应面向{lf}，{SlotName(partnerSlot)}应面向{pf}",
                $"{SlotName(localSlot)}本帧读到{MarchName(li)}（{li}），固定目标为向{ExpectedDirection(localSlot)}，按表应面向{lf}；{SlotName(partnerSlot)}读到{MarchName(pi)}（{pi}），固定目标为向{ExpectedDirection(partnerSlot)}，按表应面向{pf}。两人各按自己的真实状态，不因站位相近就照搬对方朝向。" + caveat);
        }
        if (localId is uint onlyLocal)
        {
            var facing = FacingFor(localSlot, onlyLocal);
            var partnerNote = partnerReading.Readable
                ? "搭档的状态列表本帧可读，但尚未读到 2161–2164"
                : "搭档的状态列表本帧不可读";
            return new(code, LiveHintKind.Action, $"海女 A7：本机读到{MarchName(onlyLocal)}，应面向{facing}，期望向{ExpectedDirection(localSlot)}移动",
                $"本机（{SlotName(localSlot)}）本帧真实读到{MarchName(onlyLocal)}（{onlyLocal}），固定目标为向{ExpectedDirection(localSlot)}，按表应面向{facing}。" + partnerNote +
                "；不推断搭档没有强制移动，也不替搭档指定面向或照搬你的朝向。" + caveat);
        }
        var partnerOnly = partnerId!.Value;
        var partnerFacing = FacingFor(partnerSlot, partnerOnly);
        var localNote = localReading.Readable ? "本机状态列表可读但尚未读到 2161–2164" : "本机状态列表不可读";
        return new(code, LiveHintKind.Blocked, $"海女 A7：搭档读到{MarchName(partnerOnly)}，你的方向状态尚未读到，不照搬朝向",
            $"搭档（{SlotName(partnerSlot)}）本帧真实读到{MarchName(partnerOnly)}（{partnerOnly}），固定目标为向{ExpectedDirection(partnerSlot)}，按表应面向{partnerFacing}；但{localNote}。不能把搭档的朝向套用到你身上，也不假定本机无需移动；等本机状态真实可读后再按自己的方向状态核对，当前保留 BossMod 原生提示与避险。" + caveat);
    }

    private static LiveHint? CheckDuo(ObservationSnapshot? s, string code, string label, string subject, out ObservedPlayer local, out ObservedPlayer partner)
    {
        local = null!;
        partner = null!;
        if (s == null) return None(code, "尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.Darya)
            return None(code, $"当前未确认为海女模块；不启用{label}提示");
        if (!s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two))
            return None(code, $"真实双人队未就绪或未固定槽位；不启用{label}提示");
        var foundLocal = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var foundPartner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (foundLocal == null || foundPartner == null || foundLocal.ContentId == foundPartner.ContentId)
            return new(code, LiveHintKind.Blocked, $"{label}：搭档快照不完整，{subject}",
                "未能把队伍解析结果绑定到两名真实玩家对象；不猜测另一人的状态或线号，也不把缺失读数当作没有机制。保留 BossMod 原生提示与避险。");
        if (!foundLocal.IsAlive || !foundPartner.IsAlive || !foundLocal.IsVisible || !foundPartner.IsVisible)
            return new(code, LiveHintKind.Blocked, $"{label}：角色存活/可见前景不完整，{subject}",
                "只评估当前存活且可见的两名真实队员。本次可能有一方倒地、尚未可见或对象未就绪；不沿用旧状态或旧线，不向队友靠近，保留 BossMod 原生提示与避险。");
        local = foundLocal;
        partner = foundPartner;
        return null;
    }

    private readonly record struct MarchReading(bool Readable, uint? StatusId, bool Conflict);

    private static MarchReading ReadMarch(IReadOnlyList<ObservedStatus>? statuses)
    {
        if (statuses == null) return new(false, null, false);
        uint? found = null;
        foreach (var status in statuses)
        {
            if (status.Id is < MarchForward or > MarchRightFace) continue;
            if (found is uint prior && prior != status.Id) return new(true, null, true);
            found = status.Id;
        }
        return new(true, found, false);
    }

    private static string SlotName(DuoSlot slot) => slot == DuoSlot.One ? "一号位" : "二号位";
    private static string ExpectedDirection(DuoSlot slot) => slot == DuoSlot.One ? "东" : "西";
    private static string MarchName(uint id) => id switch
    {
        MarchForward => "前进",
        MarchAboutFace => "后退",
        MarchLeftFace => "左转",
        MarchRightFace => "右转",
        _ => "未知方向",
    };

    // 固定槽位表：一号规划向东；二号规划向西。状态表示强制位移相对当前面向的方向，故所需面向随槽位不同。
    private static string FacingFor(DuoSlot slot, uint id) => slot == DuoSlot.One
        ? id switch { MarchForward => "东", MarchAboutFace => "西", MarchLeftFace => "南", MarchRightFace => "北", _ => "未知" }
        : id switch { MarchForward => "西", MarchAboutFace => "东", MarchLeftFace => "北", MarchRightFace => "南", _ => "未知" };

    private static LiveHint None(string code, string detail) => new(code, LiveHintKind.None, "暂无实时机制提示", detail);
}
