namespace DeepReadDuo.Core;

/// <summary>
/// 剑士 B3 的起手读条只读提示。只消费当前已识别剑士首领真实读条 47562–47565 和固定槽位；
/// 若本帧还成功扫描到 46662/46663，则仅用于核对首圈方向的一致性，矛盾或多来源时阻断。
/// “内/外圈”仅指施法助手半径 8 的区域；“点名圈”专指被点玩家身边半径 5 的范围。
/// 不读取或猜测 Icon 648 归属，不读取 46658–46665 的结算、受击或剩余时间，不沿用已结束读条，
/// 不输出世界坐标、不写 BossMod、不转向、不移动、不派发动作。实际安全位置和切换时机以 BossMod 原生绘图为准。
/// </summary>
public static class SwordNearFarLiveHintEvaluator
{
    public const string Code = "B3-near-far-cast-live";
    public const uint NearOneSword = 47562;
    public const uint FarOneSword = 47563;
    public const uint NearTwoSwords = 47564;
    public const uint FarTwoSwords = 47565;

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        if (s == null) return None("尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.LoneSwordmaster)
            return None("当前未确认为剑士模块；不启用 B3 起手提示");
        if (!s.Party.Valid || !s.Party.Ready ||
            s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.LocalSlot == s.Party.PartnerSlot)
            return None("真实双人队未就绪或未固定有效槽位；不启用 B3 起手提示");

        var target = s.Target;
        if (target == null || target.BaseId != s.Match.Profile.Oid)
            return None("本帧未读到已识别剑士首领作为当前目标；不推断 B3 开始、结束或已结算");
        if (!target.IsAlive)
            return None("剑士首领当前已死亡；不沿用上一帧的 B3 读条");
        if (!target.IsCasting || !IsB3Cast(target.CastActionId))
            return None("本帧首领没有读到 B3 起手读条 47562–47565；不推断近/远、剑数、首击或结算进度");

        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return WrongPair("搭档快照不完整");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible)
            return WrongPair("角色存活/可见前景不完整");
        if (partnerId == 0)
            return WrongPair("搭档身份为空");

        var slot = LocalSlotOf(s);
        var castId = target.CastActionId;
        var conflict = SwordNearFarCastPolicy.Conflict(castId, s.SwordNearFarCasts);
        if (conflict != null)
            return new(Code, LiveHintKind.Blocked, "剑士 B3：首领起手与辅助范围读条不一致，暂停起手站位",
                "本帧真实读到首领起手 " + castId + "，但辅助活跃读条核对为：" + conflict +
                "。不凭任一读数猜测先躲内圈还是外圈，也不沿用旧提示；保留 BossMod 原生点名圈、危险区与安全区绘图，等待一致的新帧。");
        return castId switch
        {
            NearOneSword => NearOne(slot),
            FarOneSword => FarOne(slot),
            NearTwoSwords => NearTwo(),
            FarTwoSwords => FarTwo(),
            _ => None("未识别 B3 读条；不推断近/远、剑数或结算进度"),
        };
    }

    private static DuoSlot LocalSlotOf(ObservationSnapshot s) => s.Party.LocalSlot!.Value;

    private static LiveHint WrongPair(string problem) =>
        new(Code, LiveHintKind.Blocked, "剑士 B3：双人快照不完整，不给出起手站位",
            $"本次识别到首领 B3 起手读条，但{problem}；不能可靠绑定固定槽位，不猜测谁是一号位/二号位，也不沿用旧提示。保留 BossMod 原生点名圈、受击与安全区绘图。");

    private static LiveHint NearOne(DuoSlot slot) =>
        new(Code, LiveHintKind.Action,
            slot == DuoSlot.One
                ? "剑士 B3 · 47562 近/一剑：一号位外侧偏东独站；橙标者独吃"
                : "剑士 B3 · 47562 近/一剑：二号位外侧偏西独站；橙标者独吃",
            "本帧真实读到首领读条 47562：近、一剑。起手在外侧安全区走自身一侧：一号位外侧偏东，二号位外侧偏西；被点者在外侧独吃首击，另一人仍去自己那侧外侧并严禁进入被点者身边 5 范围的点名圈。两人保持大于 5 的距离，别为了躲圈贴身或穿过危险区。"
            + "之后按 BossMod 实际范围安全弧择位，只剩一侧可用时按同一安全弧两端或弧中集合，不机械硬走东西。"
            + OnlyMarkerCaveat + "首击实际结算后按原生范围提示内外反转：两人分别进东、西侧内圈；现在只是起手读条提示，不推断首击已发生、后续时刻或已结算。",
            null);

    private static LiveHint FarOne(DuoSlot slot) =>
        new(Code, LiveHintKind.Action,
            slot == DuoSlot.One
                ? "剑士 B3 · 47563 远/一剑：一号位内圈偏东，距被点者大于 5；橙标者独吃"
                : "剑士 B3 · 47563 远/一剑：二号位内圈偏西，距被点者大于 5；橙标者独吃",
            "本帧真实读到首领读条 47563：远、一剑。起手先到施法助手半径 8 的内圈，一号位内圈偏东，二号位内圈偏西；被点者独吃首击，另一人必须在被点者身边 5 范围的点名圈之外，与对方保持大于 5 的距离，不能因为两人都在内圈就贴近分摊。"
            + "实际安全弧受原生范围限制时按同一安全弧两端或弧中择位，别穿过危险区。"
            + OnlyMarkerCaveat + "首击实际结算后按原生范围提示反向向外离开内圈；现在只是起手读条提示，不推断首击已发生、后续时刻或已结算。",
            null);

    private static LiveHint NearTwo() =>
        new(Code, LiveHintKind.Action,
            "剑士 B3 · 47564 近/两剑：两人同去同一外侧安全点贴住，间距小于 5",
            "本帧真实读到首领读条 47564：近、两剑。一剑的独吃规则不适用于本次；无论橙标在谁头上，两人都必须在外侧选同一个安全点集合并保持小于 5 的距离。被点者先稳住位置，未被点者必须进入被点者身边 5 范围的点名圈，跟同一条安全路线，不能分站东西两侧，也不要误用一剑的单人站位。"
            + TwoSwordsCaveat + "首击实际结算后一起按原生范围提示进入内圈；现在只是起手读条提示，不推断首击已发生、后续时刻或已结算。",
            null);

    private static LiveHint FarTwo() =>
        new(Code, LiveHintKind.Action,
            "剑士 B3 · 47565 远/两剑：两人同在内圈集合贴住，间距小于 5",
            "本帧真实读到首领读条 47565：远、两剑。一剑的独吃规则不适用于本次；无论橙标在谁头上，两人都必须先到施法助手半径 8 的内圈同一安全点并保持小于 5 的距离。被点者先稳住位置，未被点者必须进入被点者身边 5 范围的点名圈，不能分站东西两端，也不要误用一剑的分散站位。"
            + TwoSwordsCaveat + "首击实际结算后两人一起从同侧向外离开内圈；现在只是起手读条提示，不推断首击已发生、后续时刻或已结算。",
            null);

    private const string OnlyMarkerCaveat =
        "本提示只读首领读条与固定槽位，不读取、不推断橙标归属：请各自以游戏内头顶橙标判断谁被点，不能把本提示理解为插件已确认你本人被点。";

    private const string TwoSwordsCaveat =
        "本提示只读首领读条与固定槽位，不读取、不推断橙标归属：请各自以游戏内头顶橙标确认谁被点；两剑时被点者独吃首击的规则不成立，少人进点名圈或未贴住会有强击退。实际共同落点以 BossMod 原生安全区绘图为准，不走危险区。";

    private static bool IsB3Cast(uint castId) =>
        castId is NearOneSword or FarOneSword or NearTwoSwords or FarTwoSwords;

    private static LiveHint None(string detail) => new(Code, LiveHintKind.None, "暂无实时机制提示", detail);
}
