namespace DeepReadDuo.Core;

/// <summary>
/// 剑士 B3 辅助范围读条的只读投影：只统计本帧活跃读条 46662（In1 内圈先炸）与 46663（Out1 外圈先炸）的不同施法者数。
/// 不保存施法者身份、位置、目标、剩余时间、命中或受击。未采集/失败/成功零个严格区分。
/// </summary>
public sealed record SwordNearFarCastObservation(LiveCastScanState State, int? InnerFirstCount, int? OuterFirstCount, string Note)
{
    public static SwordNearFarCastObservation Ok(int innerFirstCount, int outerFirstCount) =>
        new(LiveCastScanState.Ok, innerFirstCount, outerFirstCount, "");
    public static SwordNearFarCastObservation Unavailable(string note) =>
        new(LiveCastScanState.Unavailable, null, null, note);
    public static SwordNearFarCastObservation Failed(string note) =>
        new(LiveCastScanState.Failed, null, null, note);
}

/// <summary>
/// 纯投影：仅从当前 IsCasting 的样本中识别 46662/46663。相同施法者重复样本只计一次；
/// 任一相关读条的施法者身份为零则整帧失败，不把未知来源计作有效范围读条，也不返回部分计数。
/// 46664/46665（In2/Out2）不在此读取；本插件没有实现命中或事件监听，不能据此宣布第一段已结算。
/// </summary>
public static class SwordNearFarCastProjector
{
    public const uint InnerFirst = 46662;
    public const uint OuterFirst = 46663;

    public static SwordNearFarCastObservation Classify(IEnumerable<LiveCastSample>? samples)
    {
        if (samples == null) return SwordNearFarCastObservation.Unavailable("没有可用的本帧活跃读条样本");
        try
        {
            var inner = new HashSet<ulong>();
            var outer = new HashSet<ulong>();
            foreach (var sample in samples)
            {
                if (!sample.IsCasting || (sample.ActionId != InnerFirst && sample.ActionId != OuterFirst)) continue;
                if (sample.CasterGameObjectId == 0)
                    return SwordNearFarCastObservation.Failed("读到 46662/46663 的活跃读条，但施法者身份为空；不把未知来源计作有效范围读条");
                if (sample.ActionId == InnerFirst) inner.Add(sample.CasterGameObjectId);
                else outer.Add(sample.CasterGameObjectId);
            }
            return SwordNearFarCastObservation.Ok(inner.Count, outer.Count);
        }
        catch (Exception ex)
        {
            return SwordNearFarCastObservation.Failed("辅助范围读条投影失败：" + ex.GetType().Name);
        }
    }
}

/// <summary>
/// B3 起手与辅助读条的保守一致性检查。只有成功扫描到唯一相关辅助读条时才核对；
/// 未读到或扫描失败不阻断原来仅依赖首领读条的提示。多施法者、内外同时出现或近远映射矛盾时阻断。
/// </summary>
public static class SwordNearFarCastPolicy
{
    /// <summary>BossMod HeavensConfluence：In1 先排内圈，Out1 先排外圈；近行 47562/47564 对应 In1，远行 47563/47565 对应 Out1。</summary>
    public static uint ExpectedFirstAid(uint bossCastId) => bossCastId switch
    {
        SwordNearFarLiveHintEvaluator.NearOneSword or SwordNearFarLiveHintEvaluator.NearTwoSwords => SwordNearFarCastProjector.InnerFirst,
        SwordNearFarLiveHintEvaluator.FarOneSword or SwordNearFarLiveHintEvaluator.FarTwoSwords => SwordNearFarCastProjector.OuterFirst,
        _ => 0,
    };

    /// <summary>返回非空表示读数异常或相互矛盾；返回 null 表示没有相关辅助读条（不确认）或唯一读数与起手一致。</summary>
    public static string? Conflict(uint bossCastId, SwordNearFarCastObservation? scan)
    {
        if (scan is not { State: LiveCastScanState.Ok }) return null;
        if (scan.InnerFirstCount is not int inner || scan.OuterFirstCount is not int outer || inner < 0 || outer < 0)
            return "扫描状态为成功，但计数缺失或为负，无法确认第一个危险区";
        if (inner > 0 && outer > 0)
            return $"同一帧同时读到内圈辅助读条 46662（{inner} 个不同施法者）与外圈辅助读条 46663（{outer} 个不同施法者），无法确认唯一首炸";
        if (inner > 1)
            return $"同一帧读到 {inner} 个不同施法者的内圈辅助读条 46662，无法确认唯一首炸";
        if (outer > 1)
            return $"同一帧读到 {outer} 个不同施法者的外圈辅助读条 46663，无法确认唯一首炸";
        if (inner == 0 && outer == 0) return null;
        var expected = ExpectedFirstAid(bossCastId);
        if (expected == 0) return null;
        var observed = inner == 1 ? SwordNearFarCastProjector.InnerFirst : SwordNearFarCastProjector.OuterFirst;
        if (observed == expected) return null;
        var expectedName = expected == SwordNearFarCastProjector.InnerFirst ? "内圈先炸 46662（In1）" : "外圈先炸 46663（Out1）";
        var observedName = observed == SwordNearFarCastProjector.InnerFirst ? "内圈先炸 46662（In1）" : "外圈先炸 46663（Out1）";
        return $"首领起手 {bossCastId} 按 BossMod 对应{expectedName}，但活跃读条扫描只读到{observedName}，两者不一致";
    }
}

/// <summary>
/// B3 辅助范围读条的只读几何提示。仅在剑士模块、真实双人固定槽位且本帧成功扫描到唯一的 46662 或 46663 时启用。
/// 内容只解释 BossMod 的“内圈圆 → 外圈环”或反向顺序；不读取命中、受击、剩余时间或第二段活跃读条，
/// 不推断首炸是否已发生、不读取橙标归属、不输出世界坐标或派发动作。实际切内外圈以原生危险区绘图和真实结算为准。
/// </summary>
public static class SwordNearFarRangeHintEvaluator
{
    public const string Code = "B3-heavens-confluence-live";
    public const uint InnerFirst = SwordNearFarCastProjector.InnerFirst;
    public const uint OuterFirst = SwordNearFarCastProjector.OuterFirst;
    private const string TimingCaveat =
        "扫描只读到辅助读条正在施放，没有读取命中事件、受击、剩余秒数或第二段读条，不能确认首炸已经发生；BossMod 按首个激活时刻加 2 秒排定第二段，实际切换与落点以原生危险区绘图和真实结算为准。" +
        "若同帧有首领 B3 起手提示，点名圈仍按该提示的固定槽位、近远一剑/两剑及各自头顶橙标处理；本条只解读 HeavensConfluence 的内外圈反转，不改变独吃、分摊或集合规则。" +
        "不读取或推断橙标归属，不指定世界坐标，不移动、不转向、不写 BossMod、不派发动作。";

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        if (s == null) return None("尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.LoneSwordmaster)
            return None("当前未确认为剑士模块；不启用 B3 辅助范围读条提示");
        if (!s.Party.Valid || !s.Party.Ready ||
            s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.LocalSlot == s.Party.PartnerSlot)
            return None("真实双人队未就绪或未固定有效槽位；不启用 B3 辅助范围读条提示");
        if (s.Target is { IsAlive: false } deadTarget && deadTarget.BaseId == s.Match.Profile.Oid)
            return None("已识别剑士首领当前死亡；即使活跃读条或辅助计数残留也不提示，不沿用上一帧");
        var scan = s.SwordNearFarCasts;
        if (scan is not { State: LiveCastScanState.Ok })
            return None("本帧未取得成功的 B3 辅助范围读条扫描；没有额外确认，不把未采集或失败当作没有范围读条");
        if (scan.InnerFirstCount is not int inner || scan.OuterFirstCount is not int outer || inner < 0 || outer < 0)
            return new(Code, LiveHintKind.Blocked, "剑士 B3：辅助范围读条计数异常，暂停内外圈站位",
                "扫描状态声称成功，但 46662/46663 的计数缺失或为负，不能据此猜测首炸类型或内外圈。保留 BossMod 原生危险区绘图与实际避险。");
        if (inner > 0 && outer > 0)
            return new(Code, LiveHintKind.Blocked, "剑士 B3：内外圈辅助读条同帧并存，暂停范围站位",
                $"本帧同时读到 {inner} 个 46662 内圈读条与 {outer} 个 46663 外圈读条。可能是读条切换、多个范围来源或扫描异常，不能判断先躲哪一圈；不凭任一编号给站位，保留 BossMod 原生危险区绘图与实际避险。");
        if (inner > 1 || outer > 1)
            return new(Code, LiveHintKind.Blocked, "剑士 B3：辅助范围读条出现多个施法者，暂停范围站位",
                $"本帧读到 46662 的不同施法者 {inner} 个、46663 的不同施法者 {outer} 个。不能确认只有一个范围中心或哪一个序列有效；不把多个来源合并成同一个圈，保留 BossMod 原生危险区绘图与实际避险。");
        if (inner == 0 && outer == 0)
            return None("本帧活跃读条扫描成功，但未读到 46662 或 46663；不据此推断 B3 未开始、已结算或可以安全站位");

        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return WrongPair("搭档快照不完整");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible)
            return WrongPair("角色存活/可见前景不完整");
        if (partnerId == 0)
            return WrongPair("搭档身份为空");

        var target = s.Target;
        if (target != null && target.BaseId == s.Match.Profile.Oid && target.IsAlive && target.IsCasting)
        {
            var conflict = SwordNearFarCastPolicy.Conflict(target.CastActionId, scan);
            if (conflict != null)
                return new(Code, LiveHintKind.Blocked, "剑士 B3：辅助范围读条与当前首领起手矛盾，暂停站位",
                    $"{conflict}。不凭任一读数指示先躲内圈还是外圈，也不沿用上一帧；保留 BossMod 原生点名圈、危险区与受击绘图，等下一次一致的真实读数。");
        }

        return inner == 1 ? InnerFirstHint() : OuterFirstHint();
    }

    private static LiveHint InnerFirstHint() =>
        new(Code, LiveHintKind.Action, "剑士 B3 · 读到 46662 内圈首炸：首炸结算前在外侧，结算后再进内圈",
            "本帧活跃读条扫描成功，读到唯一辅助读条 46662（In1，按施法者身份去重后为 1 个）。按 BossMod HeavensConfluence：第一个危险区是半径 8 的内圈圆形，约 2 秒后的第二段反向为外圈环形。" +
            "首炸实际命中前先留在外侧，避开半径 8 的内圈，不要提前进入；首炸确实结算后立即进入内圈，避开之后的外圈环形。" + TimingCaveat);

    private static LiveHint OuterFirstHint() =>
        new(Code, LiveHintKind.Action, "剑士 B3 · 读到 46663 外圈首炸：首炸结算前在内圈，结算后再出内圈",
            "本帧活跃读条扫描成功，读到唯一辅助读条 46663（Out1，按施法者身份去重后为 1 个）。按 BossMod HeavensConfluence：第一个危险区是半径 8 至 60 的外圈环形（半径 8 的内圈当前可站），约 2 秒后的第二段反向为半径 8 的内圈圆形。" +
            "首炸实际命中前先留在内圈，不要提前外移；首炸确实结算后立即离内圈到外侧安全处，避开之后的内圈圆形。" + TimingCaveat);

    private static LiveHint WrongPair(string problem) =>
        new(Code, LiveHintKind.Blocked, "剑士 B3：双人快照不完整，不给出范围站位",
            $"本次真实读到辅助范围读条，但{problem}；不能确认两名队员都存活可见，不给出内圈/外圈行动提示，也不沿用旧提示。保留 BossMod 原生点名圈、危险区与安全区绘图。");

    private static LiveHint None(string detail) => new(Code, LiveHintKind.None, "暂无实时机制提示", detail);
}
