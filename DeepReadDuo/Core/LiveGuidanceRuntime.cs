namespace DeepReadDuo.Core;

/// <summary>
/// 运行时持有的只读提示状态。只保存“本帧读到了哪一种读条/状态”的短期投影，用于把跨帧可见的变化
/// 转成更具体的行动短句；不保存角色身份到日志、不读取内存、不派发动作。
/// BeginObservation/Stop 时必须 Reset，旧代号的状态不得泄漏到新会话。
/// </summary>
public sealed class LiveHintRuntimeState
{
    public SwordNearFarGuidanceTracker SwordNearFar { get; } = new();
    public void Reset() => SwordNearFar.Reset();

    public IReadOnlyList<LiveHint> Evaluate(ObservationSnapshot? s) => new[]
    {
        DaryaAlluringOrderGuidanceEvaluator.Evaluate(s),
        PariDarkHandoverGuidanceEvaluator.Evaluate(s),
        SwordNearFar.Evaluate(s),
    };
}

/// <summary>
/// 海女 A7：按本机真实 2161–2164 与固定槽位给出“面向哪边”。只补回短 HUD 指令；
/// 不读取 SID 1257 的生效时刻、不计算落点/可走性，也不验证实际上是否被强制位移。
/// </summary>
public static class DaryaAlluringOrderGuidanceEvaluator
{
    public const string Code = "A7-alluring-order-guidance-live";
    public const uint Forward = 2161, AboutFace = 2162, LeftFace = 2163, RightFace = 2164;

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        if (s == null) return None("尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.Darya) return None("当前不是已识别的海女模块");
        if (!s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) || s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two))
            return None("真实双人队未就绪或未固定槽位");
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return Blocked("搭档快照不完整，不反推面向", "未能把队伍解析绑定到两名真实玩家。");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible)
            return Blocked("角色存活或可见性不完整，不反推面向", "只评估存活且可见的两名队员，不沿用旧状态。");
        var localReading = Read(local.Statuses);
        var partnerReading = Read(partner.Statuses);
        if (localReading.Conflict || partnerReading.Conflict)
            return Blocked("同时读到多个方向状态", "同一个人同时出现多个不同的 2161–2164，无法唯一确定面向；保留 BossMod 原生提示。");
        if (localReading.Status is not uint id)
            return None("本机本帧没有读到唯一的方向状态；不照搬搭档，也不推断无需转向");
        var slot = s.Party.LocalSlot.Value;
        var facing = FacingFor(slot, id);
        var target = slot == DuoSlot.One ? "东" : "西";
        var name = nameof(id) switch { _ => MarchName(id) };
        var hud = $"面向{facing}（{name} → 将向{target}移动）";
        return new(Code, LiveHintKind.Action,
            $"海女 A7：{name}，面向{facing}",
            $"本机本帧真实读到 {id}（{name}）。按固定槽位表，本机应面向{facing}，使强制移动指向{target}。只按本机自己的真实状态给面向指令；不读取 1257 生效时刻、不验证落点、可走性、水格或实际上是否已经移动，执行时机以 BossMod 原生危险区绘图和真实结算为准。不自动转向或移动。",
            Hud: hud);
    }

    private readonly record struct Reading(bool Readable, uint? Status, bool Conflict);
    private static Reading Read(IReadOnlyList<ObservedStatus>? statuses)
    {
        if (statuses == null) return new(false, null, false);
        uint? found = null;
        foreach (var st in statuses)
        {
            if (st.Id is < Forward or > RightFace) continue;
            if (found is uint prior && prior != st.Id) return new(true, null, true);
            found = st.Id;
        }
        return new(true, found, false);
    }
    private static string MarchName(uint id) => id switch { Forward => "前进", AboutFace => "后退", LeftFace => "左转", RightFace => "右转", _ => "未知方向" };
    // 状态是相对当前面向的强制位移；一号要向东、二号要向西，因此所需面向相反。
    private static string FacingFor(DuoSlot slot, uint id) => slot == DuoSlot.One
        ? id switch { Forward => "东", AboutFace => "西", LeftFace => "南", RightFace => "北", _ => "未知" }
        : id switch { Forward => "西", AboutFace => "东", LeftFace => "北", RightFace => "南", _ => "未知" };
    private static LiveHint None(string detail) => new(Code, LiveHintKind.None, "暂无实时机制提示", detail);
    private static LiveHint Blocked(string headline, string detail) => new(Code, LiveHintKind.Blocked, "海女 A7：" + headline, detail);
}

/// <summary>
/// 帕里 C3 的“当前线端 + 双方当前 3619”行动句。只回答此刻该让线、截线还是留住；
/// 不读 45475 命中、不累计刀数、不判断半场、不宣布交接成功。无法唯一确定时只返回 Blocked（HUD 不显示）。
/// </summary>
public static class PariDarkHandoverGuidanceEvaluator
{
    public const string Code = "C3-dark-handover-guidance-live";

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        if (s == null || !s.Match.Matched || s.Match.Profile?.Key != BossKey.PariOfPlenty) return None("当前不是已识别的帕里模块");
        if (!s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two)) return None("真实双人队未就绪或未固定槽位");
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId) return Blocked("搭档快照不完整", "不指定交线动作");
        if (local.TetherScan == null && partner.TetherScan == null && s.Target?.TetherScan == null) return None("本帧未采集线容器");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible || s.Target is not { IsAlive: true, IsTargetable: true })
            return Blocked("角色或首领前景不完整", "不沿用旧线，不指定接手");
        if (local.Statuses == null || partner.Statuses == null) return Blocked("状态列表读取失败", "不能判断 3619 资格");
        var projection = TetherProjectionBuilder.Build(s);
        var dark = DarkLinePolicy.Resolve(projection);
        if (dark.State == DarkLineState.Unknown) return Blocked("线容器不完整", "不判断持线者或交线动作");
        if (dark.State == DarkLineState.Conflict) return Blocked("暗线端点冲突", "不分配交接");
        if (dark.State == DarkLineState.None || dark.Holder == DuoRole.Unknown) return None("当前没有唯一的玩家端 TID 84");
        var holderLocal = dark.Holder == DuoRole.Local;
        var localDown = local.Statuses.Any(x => x.Id == LiveHintEvaluator.DarkResistance3619);
        var partnerDown = partner.Statuses.Any(x => x.Id == LiveHintEvaluator.DarkResistance3619);
        var holderDown = holderLocal ? localDown : partnerDown;
        var otherDown = holderLocal ? partnerDown : localDown;
        var who = holderLocal ? "你" : "搭档";
        var other = holderLocal ? "搭档" : "你";
        if (localDown && partnerDown) return Blocked("双方仍有 3619", "没有人具备明确承受条件，不指示碰线或抢线");
        if (holderDown)
        {
            // 持线者仍有 3619、另一人没有：持线者向外让线，另一人从内侧截线。
            var hud = holderLocal ? "你持线：退外侧，让出暗线" : "搭档持线且仍有暗抗：进内侧截线";
            return Action(hud, $"{who}当前持有唯一暗线端且仍有 3619，{other}当前没有 3619。{hud}。只在原生避险允许且端点真实变化后才按新帧继续；本句不读命中、不累计刀数、不指半场，也不宣布交接成功。");
        }
        if (otherDown)
        {
            var hud = holderLocal ? "你持线：留住这一刀，别交给搭档" : "搭档持线：退外侧别碰线";
            return Action(hud, $"{who}当前持有唯一暗线端且没有 3619，{other}仍带 3619、当前不能承受下一刀。{hud}。是否为本轮最后一刀仍以实际命中和原生提示为准；本句不宣布安全或解除。");
        }
        return Blocked("双方当前均无 3619", "无法仅凭当前关系区分第一刀前后，不猜由谁承接，也不累计未读取的命中");
    }

    private static LiveHint None(string detail) => new(Code, LiveHintKind.None, "暂无实时机制提示", detail);
    private static LiveHint Blocked(string headline, string detail) => new(Code, LiveHintKind.Blocked, "C3 暗线：" + headline, detail);
    private static LiveHint Action(string hud, string detail) => new(Code, LiveHintKind.Action, "C3 暗线：" + hud, detail, Hud: hud);
}

/// <summary>
/// 剑士 B3 的跨帧保守引导。运行时不读取命中/受击，只观察：首领 47562–47565 读条开始、
/// 47564/47565 对应的辅助首炸读条 46662/46663 是否真实出现、以及它从活跃变为消失。
/// 首拍阶段给“先去外/内圈”的短句；唯一首炸读条消失后，下一帧开始给出反向站位短句。
/// 消失只能证明读条投影结束，不等于命中或受击；没有看到唯一首炸读条就不切入第二拍。
/// </summary>
public sealed class SwordNearFarGuidanceTracker
{
    public const string Code = "B3-near-far-guided-live";
    private uint _castId;
    private DuoSlot? _markedSlot;
    private bool _sawFirstAid;
    private int _phase; // 0 idle, 1 first observed while/after boss cast, 2 first-aid cast ended -> reversed band
    private long _generation = -1;
    private ulong _targetObjectId;

    public void Reset()
    {
        _castId = 0; _markedSlot = null; _sawFirstAid = false; _phase = 0; _generation = -1; _targetObjectId = 0;
    }

    public LiveHint Evaluate(ObservationSnapshot? s)
    {
        if (s == null) return Idle("尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.LoneSwordmaster) { Reset(); return Idle("当前不是已识别的剑士模块"); }
        if (!s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) || s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two) || s.Party.LocalSlot == s.Party.PartnerSlot)
        { Reset(); return Idle("真实双人队未就绪或未固定槽位"); }
        var target = s.Target;
        if (target == null || target.BaseId != s.Match.Profile.Oid || !target.IsAlive) { Reset(); return Idle("没有存活的已识别剑士首领目标"); }
        if (_generation != s.SessionGeneration || _targetObjectId != target.GameObjectId) { Reset(); _generation = s.SessionGeneration; _targetObjectId = target.GameObjectId; }
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId || partnerId == 0) { Reset(); return Idle("搭档快照不完整，不给出站位"); }
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible) return Blocked("角色存活/可见性不完整", "不沿用上一帧的 B3 站位，保留 BossMod 原生提示");
        var localSlot = s.Party.LocalSlot.Value;
        var scan = s.SwordNearFarCasts;
        if (target.IsCasting && IsB3Cast(target.CastActionId))
        {
            var conflict = SwordNearFarCastPolicy.Conflict(target.CastActionId, scan);
            if (conflict != null)
            {
                _phase = 0; _castId = 0; _sawFirstAid = false; _markedSlot = null;
                return Blocked("首领读条与辅助圈不一致，暂停起手站位", conflict + "。不猜先躲内圈还是外圈，保留 BossMod 原生绘图。");
            }
            if (_phase != 1 || _castId != target.CastActionId)
            {
                _phase = 1; _castId = target.CastActionId; _sawFirstAid = false; _markedSlot = MarkedSlot(target, local, partner, localSlot, IsTwo(_castId));
            }
            if (scan is { State: LiveCastScanState.Ok, InnerFirstCount: int i, OuterFirstCount: int o } && i >= 0 && o >= 0 && i + o == 1) _sawFirstAid = true;
            return First(_castId, localSlot, _markedSlot);
        }
        // 首领起手读条已结束：不再用旧起手文案，只看是否曾见到唯一首炸读条及它是否已从活跃投影中消失。
        if (_phase == 1)
        {
            if (scan is not { State: LiveCastScanState.Ok } || scan.InnerFirstCount is not int inner || scan.OuterFirstCount is not int outer || inner < 0 || outer < 0)
            {
                if (_sawFirstAid) return Blocked("首炸读条扫描中断，等待重新读到清晰结果", "不根据缺失读数推断已经结算，也不继续用起手站位；保留 BossMod 原生绘图。");
                _phase = 0; _castId = 0; _markedSlot = null;
                return Idle("起手读条已结束，但没有可用的首炸圈投影；不推断第一拍已结算");
            }
            if (inner > 0 && outer > 0 || inner > 1 || outer > 1) return Blocked("首炸辅助读条数量异常，不判断内外圈", "等待唯一、清晰的下一帧");
            if (inner + outer == 1) { _sawFirstAid = true; return First(_castId, localSlot, _markedSlot); }
            if (_sawFirstAid) { _phase = 2; _sawFirstAid = false; return Second(_castId, localSlot, _markedSlot); }
            _phase = 0; _castId = 0; _markedSlot = null;
            return Idle("本机没有观察到唯一首炸读条从活跃变为消失；不推断首拍已经结算");
        }
        if (_phase == 2) return Second(_castId, localSlot, _markedSlot);
        return Idle("本帧没有正在进行的 B3 起手/已跟踪的首炸圈");
    }

    private static bool IsB3Cast(uint id) => id is 47562 or 47563 or 47564 or 47565;
    private static bool IsTwo(uint id) => id is 47564 or 47565;
    private static bool IsNear(uint id) => id is 47562 or 47564;
    private static DuoSlot? MarkedSlot(ObservedTarget target, ObservedPlayer local, ObservedPlayer partner, DuoSlot localSlot, bool two)
    {
        if (two || target.CastTargetGameObjectId is not ulong id || id == 0) return null;
        if (local.GameObjectId != 0 && id == local.GameObjectId) return localSlot;
        if (partner.GameObjectId != 0 && id == partner.GameObjectId) return localSlot.Other();
        return null;
    }
    private static string FirstHud(uint id, DuoSlot localSlot, DuoSlot? marked)
    {
        var near = IsNear(id);
        if (IsTwo(id)) return near ? "两人去外侧，同点贴住" : "两人进内圈，同点贴住";
        if (marked == localSlot) return near ? "你是被点者：去外侧独站" : "你是被点者：进内圈，独吃";
        if (marked is not null) return near ? "外侧站自己一侧，离被点者超过 5" : "进内圈，但离被点者超过 5";
        return near ? "先去外侧；被点者独吃，别进点名圈" : "先进内圈；被点者独吃，离他超过 5";
    }
    private static string SecondHud(uint id, DuoSlot? marked, DuoSlot localSlot)
    {
        var near = IsNear(id);
        if (near) return IsTwo(id) ? "首炸结束：立刻进内圈，两人贴住" : "首炸结束：立刻进内圈，仍要离搭档超过 5";
        return IsTwo(id) ? "首炸结束：立刻出内圈，到外侧贴住" : "首炸结束：立刻出内圈到外侧，离搭档超过 5";
    }
    private static string CastName(uint id) => id switch { 47562 => "近/一剑", 47563 => "远/一剑", 47564 => "近/两剑", _ => "远/两剑" };
    private static LiveHint First(uint id, DuoSlot localSlot, DuoSlot? marked)
    {
        var hud = FirstHud(id, localSlot, marked);
        var near = IsNear(id);
        var detail = $"本帧真实读到首领起手 {id}（{CastName(id)}）。首拍要求{(near ? "在外侧" : "在内圈")}；{(IsTwo(id) ? "两剑两人同点贴住，间距不超过 5，不适用一剑独吃规则。" : "一剑仅实际被点者独吃，两人保持大于 5 的距离；插件只按施法目标对象 ID 识别点名，未读到归属时以头顶橙标为准。")}之后是否切换由已观察到的唯一首炸读条消失驱动，不读取命中/受击/剩余秒数，实际时机与安全弧以 BossMod 原生绘图为准。";
        return new(Code, LiveHintKind.Action, $"剑士 B3 首拍：{hud}", detail, marked, Hud: hud);
    }
    private static LiveHint Second(uint id, DuoSlot localSlot, DuoSlot? marked)
    {
        var hud = SecondHud(id, marked, localSlot);
        var detail = $"此前观察到起手 {id} 对应的唯一首炸辅助读条，并且它已从本机活跃读条投影中消失，因此内外圈要求反向。消失只代表读条结束，不证明命中、受击或安全；若与原生危险区/受击不一致，以 BossMod 原生绘图和真实结算为准，必要时等待新的 47562–47565 起手重置。";
        return new(Code, LiveHintKind.Action, $"剑士 B3 第二拍：{hud}", detail, marked, Hud: hud);
    }
    private static LiveHint Idle(string detail) => new(Code, LiveHintKind.None, "暂无实时机制提示", detail);
    private static LiveHint Blocked(string headline, string detail) => new(Code, LiveHintKind.Blocked, "剑士 B3：" + headline, detail);
}
