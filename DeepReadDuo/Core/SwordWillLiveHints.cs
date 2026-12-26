namespace DeepReadDuo.Core;

/// <summary>
/// 剑士 B2「不灭之剑」的真实 TID 371 有向关系只读提示。
/// 只消费本帧本机对象表中剑源/转折点的线容器或等价离线投影；不读取朝向、坐标、受击或剩余时间。
/// 最后一段追谁由真实读数决定，归被追者本人；这不是自动碰撞规避，也不宣称交接、命中或解除。
/// </summary>
public static class SwordWillLiveHintEvaluator
{
    public const string Code = "B2-unyielding-will-ownership-live";

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        const string code = Code;
        if (s == null) return None(code, "尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.LoneSwordmaster)
            return None(code, "当前未确认为剑士模块；不启用 B2 TID 371 追人归属提示");
        if (!s.Party.Valid || !s.Party.Ready ||
            s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two))
            return None(code, "真实双人队未就绪或未固定槽位；不启用剑士 B2 提示");
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return new(code, LiveHintKind.Blocked, "剑士 B2：搭档快照不完整，不判断 TID 371 追谁",
                "未能把队伍解析结果绑定到两名真实玩家对象；不猜测最后一段的归属，不沿用旧追人目标，保留 BossMod 原生绘图与避险。");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible)
            return new(code, LiveHintKind.Blocked, "剑士 B2：角色存活/可见前景不完整，不判断 TID 371 追谁",
                "只评估当前存活且可见的两名真实队员。本次可能有一方倒地、尚未可见或对象未就绪；不沿用旧追踪归属，不据此截线或换位，保留 BossMod 原生提示与避险。");
        var localSlot = s.Party.LocalSlot.Value;
        var partnerSlot = s.Party.PartnerSlot!.Value;
        if (localSlot == partnerSlot)
            return new(code, LiveHintKind.Blocked, "剑士 B2：两人固定槽位重复，不判断 TID 371 追谁",
                "固定职责异常，不能把两个真实角色映射到不同的一号位/二号位；不报归属，保留 BossMod 原生提示。");

        var projection = SwordWillPolicy.Resolve(s.SwordWill, local.GameObjectId, partner.GameObjectId);
        switch (projection.Relation)
        {
            case SwordWillRelation.None:
                return None(code, "本帧剑源/转折点线容器读取成功且未读到 TID 371；不据此判断追人尚未发生、已解除或可以站位安全");
            case SwordWillRelation.FirstLegOnly:
                return new(code, LiveHintKind.Blocked, "剑士 B2：只读到剑源→转折点，尚不能判断追谁",
                    $"本帧相关线容器虽已读取，但只证明 TID 371 存在于剑源到转折点的第一段，未读到任何转折点到玩家的最后一段。不能把第一段当成追你或追搭档，也不能据此宣布追人尚未开始或交接完成；不自行截线或换位，保留 BossMod 原生绘图、伤害与位移显示，等待完整的新一帧。");
            case SwordWillRelation.Invalid:
                return new(code, LiveHintKind.Blocked, "剑士 B2：TID 371 关系不完整或异常，不判断追谁",
                    $"本次观察未形成可确认的追人归属：{projection.Reason}。读取失败或异常不等于没有追人，也不等于旧目标仍有效；不沿用上一帧归属，不自行截线、换位或抢最后一段，保留 BossMod 原生绘图、伤害与位移显示。");
        }

        var localName = SlotName(localSlot);
        var partnerName = SlotName(partnerSlot);
        var targets = projection.LocalTargeted && projection.PartnerTargeted
            ? $"{localName}与{partnerName}"
            : projection.LocalTargeted ? localName : partnerName;
        string headline;
        string ownership;
        DuoSlot? marked;
        if (projection.LocalTargeted && projection.PartnerTargeted)
        {
            headline = $"剑士 B2：实际读到 TID 371 最后一段分别追一号位、二号位，各解自己的剑";
            ownership = $"实际被追者为{localName}与{partnerName}：两条剑的最后一段分别由{localName}自己、{partnerName}自己控制；两人各有自己的剑时各解各的最后一段，不要替对方抢线或交换归属。";
            marked = null;
        }
        else if (projection.LocalTargeted)
        {
            headline = $"剑士 B2：实际读到 TID 371 追你（{localName}）；最后一段由你控制";
            ownership = $"实际被追者只有{localName}（你）：追向{localName}的最后一段归你本人控制，搭档不要替被追者截走、抢线或交换归属。";
            marked = localSlot;
        }
        else
        {
            headline = $"剑士 B2：实际读到 TID 371 追搭档（{partnerName}）；最后一段由搭档控制";
            ownership = $"实际被追者只有{partnerName}（搭档）：追向{partnerName}的最后一段归搭档本人控制，你不要替被追者截走、抢线或交换归属。";
            marked = partnerSlot;
        }

        var chains = (projection.LocalTargeted, projection.LocalFirstLegObserved, projection.PartnerTargeted, projection.PartnerFirstLegObserved) switch
        {
            (true, true, true, true) => "本帧同时读到两条完整链：各自的剑源→转折点，以及各自的转折点→玩家最后一段。",
            (true, true, false, false) => "本帧读到该被追者对应的剑源→转折点→玩家两段。",
            (false, false, true, true) => "本帧读到该被追者对应的剑源→转折点→玩家两段。",
            _ => "本帧只读到转折点→玩家的最后一段；未读到该被追者对应转折点的剑源→转折点第一段。这只说明第一段本帧未读到，不改变最后一段的归属，更不能据此说两段都已观测、交接完成、未命中或已解除。"
        };
        return new(code, LiveHintKind.Action, headline,
            $"本帧从剑源/转折点的 TID 371 有向线读到最后一段追向{targets}。{chains}{ownership}" +
            "这里只报当前帧真实读到的最后一段归属，不读取转角朝向、受击、束缚、剑源初始位置或剩余时间，不给面向、直角路径、走位坐标或安全保证；最后一段即使经过转折点也归被追者本人处理，不因两人都使用插件而交换。" +
            "实际危险区、路径与原生提示以 BossMod 为准；本插件不移动、不转向、不写 BossMod、不派发动作。", marked);
    }

    private static string SlotName(DuoSlot slot) => slot == DuoSlot.One ? "一号位" : "二号位";
    private static LiveHint None(string code, string detail) => new(code, LiveHintKind.None, "暂无实时机制提示", detail);
}
