namespace DeepReadDuo.Core;

public enum LiveHintKind { None, Action, Blocked }

/// <summary>只能由完整、当前帧的真实快照得出的只读提示；不包含坐标或执行授权。MeasuredDistance 为两名真实玩家的中心平面距离（游戏坐标），不可信时为空。
/// Hud 是发给本机玩家的短行动句；为空时由 CombatHudPolicy 按 Code/Headline 生成。Hud 同样不是执行授权。</summary>
public sealed record LiveHint(string Code, LiveHintKind Kind, string Headline, string Detail, DuoSlot? MarkedSlot = null, double? MeasuredDistance = null, string? Hud = null);

/// <summary>
/// 真实状态驱动的帕里提示：C4 的 4615/4616 与 C3 的 3619。
/// 仅消费两端都成功读取的玩家状态及可信时的位置距离；不推断宝石合法格，不写目标或移动。
/// 双 4615 只提示分散关系，单 4616 只提示贴住点名者；坐标由 BossMod/实际安全区决定。
/// 3619 只提示谁当前不能承受暗线，不从状态倒推刀次，也不替代线端与半场事件。
/// </summary>
public static class LiveHintEvaluator
{
    public const uint Curse4615 = 4615;
    public const uint Curse4616 = 4616;
    public const uint DarkResistance3619 = 3619;
    public const ushort CharmedChainTetherId = 9;
    public const uint FireOfVictoryCastId = 45518;
    private const uint PariBaseId = 0x4A6D;

    /// <summary>按 UI 需要的顺序给出当前相关提示；全部不相关时保留一条通用的“暂无提示”。</summary>
    public static IReadOnlyList<LiveHint> EvaluateAll(ObservationSnapshot? s, LiveHintRuntimeState? runtime = null)
    {
        var c4 = Evaluate(s);
        var c3 = EvaluateDarkResistance(s);
        var tether = EvaluateDarkTether(s);
        var chain = EvaluateConstraintChain(s);
        var daryaAir = DaryaLiveHintEvaluator.EvaluateDaryaSwimmingInTheAir(s);
        var daryaShackles = DaryaLiveHintEvaluator.EvaluateDaryaSeaShackles(s);
        var daryaMarch = DaryaLiveHintEvaluator.EvaluateDaryaAlluringOrder(s);
        var swordWheel = SwordLiveHintEvaluator.Evaluate(s);
        var swordWill = SwordWillLiveHintEvaluator.Evaluate(s);
        var swordNearFar = SwordNearFarLiveHintEvaluator.Evaluate(s);
        var swordNearFarRange = SwordNearFarRangeHintEvaluator.Evaluate(s);
        var swordEchoingHeat = SwordEchoingHeatLiveHintEvaluator.Evaluate(s);
        var spread = EvaluateFireOfVictory(s);
        var active = new List<LiveHint>();
        if (runtime != null)
        {
            // 0.35：旧版整段退役的 A7/C3/B3 由下面三个保守实时评估器接替。
            // 旧评估器及 LegacyLiveHintRetirement 保留给历史回放/回归测试，不再进入运行时提示。
            var guided = runtime.Evaluate(s);
            foreach (var h in guided) if (h.Kind != LiveHintKind.None) active.Add(h);
        }
        if (c3.Kind != LiveHintKind.None) active.Add(c3);
        if (tether.Kind != LiveHintKind.None) active.Add(tether);
        if (chain.Kind != LiveHintKind.None) active.Add(chain);
        if (daryaAir.Kind != LiveHintKind.None) active.Add(daryaAir);
        if (daryaShackles.Kind != LiveHintKind.None) active.Add(daryaShackles);
        if (daryaMarch.Kind != LiveHintKind.None) active.Add(daryaMarch);
        if (swordWheel.Kind != LiveHintKind.None) active.Add(swordWheel);
        if (swordWill.Kind != LiveHintKind.None) active.Add(swordWill);
        if (swordNearFar.Kind != LiveHintKind.None) active.Add(swordNearFar);
        if (swordNearFarRange.Kind != LiveHintKind.None) active.Add(swordNearFarRange);
        if (swordEchoingHeat.Kind != LiveHintKind.None) active.Add(swordEchoingHeat);
        if (spread.Kind != LiveHintKind.None) active.Add(spread);
        if (c4.Kind != LiveHintKind.None) active.Add(c4);
        if (active.Count == 0) active.Add(c4);
        for (var i = 0; i < active.Count; i++) active[i] = LegacyLiveHintRetirement.Apply(active[i]);
        return active;
    }

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        const string code = "C4-curse-status";
        if (s == null) return None(code, "尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.PariOfPlenty)
            return None(code, "当前未确认识别为深读帕里；不启用帕里诅咒提示");
        if (!s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two))
            return None(code, "真实双人队未就绪或未固定槽位；不启用实时机制提示");
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return new(code, LiveHintKind.Blocked, "C4 诅咒：搭档快照不完整", "未能把队伍解析结果绑定到两名真实玩家对象；不猜测状态，保留原生避险。");
        if (local.Statuses == null || partner.Statuses == null)
            return new(code, LiveHintKind.Blocked, "C4 诅咒：状态列表读取失败", "至少一人的状态列表本次不可读（null），不等于没有诅咒；不集合也不假定分散，保留原生避险，等待下一次完整读取。");
        var localStatus = Classify(local.Statuses);
        var partnerStatus = Classify(partner.Statuses);
        var slot = s.Party.LocalSlot.Value;
        // 策略的 one/two 是固定一号/二号，不是“本机/搭档”。二号位视角必须交换映射。
        var one = slot == DuoSlot.One ? localStatus : partnerStatus;
        var two = slot == DuoSlot.One ? partnerStatus : localStatus;
        if (one == CurseStatus.Unknown || two == CurseStatus.Unknown)
            return new(code, LiveHintKind.Blocked, "C4 诅咒：状态组合冲突", "同一玩家同时读到 4615 与 4616 或状态分类异常；不猜测，保留原生避险。");
        if (one == CurseStatus.Alone4615 && two == CurseStatus.Alone4615)
        {
            var distance = TrustedDistance(local, partner);
            var measurement = distance == null ? ""
                : distance.Value > 15 ? $" 实测两名玩家中心平面距离约 {distance.Value:0.0}，当前读数已大于 15；保持各自在合法区域，别为了追输出重新靠近。"
                : $" 实测两名玩家中心平面距离约 {distance.Value:0.0}，当前读数尚未超过 15；继续分开，但别为了拉距穿过宝石十字或危险区。";
            return new(code, LiveHintKind.Action, "C4 双 4615 · 双孤独：两人分开站", (slot == DuoSlot.One
                ? "你与搭档都读到了 4615。一号（甲）应去靠东、同列靠北的合法格，与搭档保持大于 15 的距离并站稳到结算。"
                : "你与搭档都读到了 4615。二号（乙）应去不与甲重叠的另一合法格，与搭档保持大于 15 的距离并站稳到结算。")
                + measurement + " 本提示只确认分散关系，不指定坐标；具体合法格仍以实际宝石十字和 BossMod 原生提示为准，别穿危险区。", null, distance);
        }
        if (one == CurseStatus.Alone4616 && two == CurseStatus.None || one == CurseStatus.None && two == CurseStatus.Alone4616)
        {
            var carrier = one == CurseStatus.Alone4616 ? DuoSlot.One : DuoSlot.Two;
            var markedLocal = carrier == slot;
            var distance = TrustedDistance(local, partner);
            var measurement = distance == null ? ""
                : distance.Value <= 15 ? $" 实测两名玩家中心平面距离约 {distance.Value:0.0}，当前读数已进入 15 范围；保持贴住到实际结算解除。"
                : $" 实测两名玩家中心平面距离约 {distance.Value:0.0}，当前仍超过 15；两人都需要继续靠拢到点名者的 15 范围内，避开宝石十字与危险区。";
            return new(code, LiveHintKind.Action, "C4 唯一 4616：两人同格贴住", (markedLocal
                ? "你被读为唯一 4616。请与搭档集合在同一处并贴住，确保搭档实际在你半径 15 内；点名者不要独自远离。具体集合格以原生避险后的安全位置为准，等实际结算解除。"
                : "搭档被读为唯一 4616，你当前没有该图标。仍必须主动进入搭档的半径 15 内并贴住，不能因为自己没有图标就远离。具体集合格以原生避险后的安全位置为准，等实际结算解除。")
                + measurement, carrier, distance);
        }
        if (one == CurseStatus.None && two == CurseStatus.None)
            return None(code, "两人当前均未读到 4615/4616：没有 C4 诅咒提示");
        return new(code, LiveHintKind.Blocked, "C4 诅咒：状态组合不在双人标准表", "例如只读到一人 4615 或两人同时 4616。不要据此外推集合或分散；保留 BossMod 原生避险，等待实际结算或完整状态。");
    }

    public static CurseStatus Classify(IReadOnlyList<ObservedStatus> statuses)
    {
        var has4615 = statuses.Any(x => x.Id == Curse4615);
        var has4616 = statuses.Any(x => x.Id == Curse4616);
        if (has4615 && has4616) return CurseStatus.Unknown;
        return has4615 ? CurseStatus.Alone4615 : has4616 ? CurseStatus.Alone4616 : CurseStatus.None;
    }

    /// <summary>
    /// C3 的只读状态提示。3619 是暗抗下降：有状态的人不能吃下一刀。
    /// 这里不读取 TID 84 的端点、暗线命中或当前半场，所以不宣布下一刀该由谁接，也不推算交线时刻。
    /// </summary>
    public static LiveHint EvaluateDarkResistance(ObservationSnapshot? s)
    {
        const string code = "C3-dark-resistance";
        if (!TryGetPair(s, out var local, out var partner, out var slot))
            return None(code, "当前未确认为可评估的深读帕里真实双人队；不启用暗抗提示");
        if (local.Statuses == null || partner.Statuses == null)
            return None(code, "状态列表本次不可读；无法判断 3619，状态读取失败由状态阻断提示负责");
        var localDown = local.Statuses.Any(x => x.Id == DarkResistance3619);
        var partnerDown = partner.Statuses.Any(x => x.Id == DarkResistance3619);
        if (!localDown && !partnerDown)
            return None(code, "双方当前均未读到 3619；不据此判断 C3 是否进行中或下一刀由谁接");
        if (localDown && partnerDown)
            return new(code, LiveHintKind.Action, "C3 暗抗下降：两人都仍有 3619，暂勿接暗线",
                "两边都读到 3619，当前没有人具备安全承受下一刀的明确状态条件。不要为了换手碰线或截线；保留 BossMod 原生避险，等至少一人状态真实消失后再重读。不要拿剩余时间猜解除。");
        if (localDown)
            return new(code, LiveHintKind.Action, "C3 暗抗下降：你仍有 3619，暂勿接暗线",
                "你的 3619 尚未消失，当前不能承受下一刀。不要主动碰 TID 84 暗线或抢着截线；若正在持线交界的风险动作中，优先退回外侧并保持原生避险，等状态真实消失后再评估。不要拿剩余时间猜解除。");
        return new(code, LiveHintKind.Action, "C3 暗抗下降：搭档仍有 3619，别把下一刀交给搭档",
            "搭档的 3619 尚未消失。若你当前持有暗线且刚实际吃过一刀，下一刀应保留给可安全承受者，不要交给仍带 3619 的搭档；若你不能确定自己是否可接，或线与半场事件未就绪，只提示风险并保留原生避险，不凭秒数抢线。");
    }

    /// <summary>
    /// C3 的本帧关系提示：只使用成功读到的本机、搭档、首领三份线容器，以及两端真实 3619 状态。
    /// 不读取 45475 命中事件，所以不累计刀数、不宣称换手完成；只描述当前线端与当前谁不具备承受条件。
    /// </summary>
    public static LiveHint EvaluateDarkTether(ObservationSnapshot? s)
    {
        const string code = "C3-dark-tether";
        if (!TryGetPair(s, out var local, out var partner, out _))
            return None(code, "当前未确认为可评估的深读帕里真实双人队；不启用暗线关系提示");
        // null 表示本帧根本没有进入线扫描（例如旧快照或非帕里模块），不制造读取失败提示。
        // 一旦开始采集，任一份缺失、不可用或异常都由投影阻断，不沿用旧端点。
        if (local.TetherScan == null && partner.TetherScan == null && s!.Target?.TetherScan == null)
            return None(code, "本帧未采集角色线容器；不启用暗线关系提示");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible ||
            s!.Target is not { IsAlive: true, IsTargetable: true })
            return new(code, LiveHintKind.Blocked, "C3 暗线关系：角色存活/可见前景不完整，不解释线端",
                "只评估当前存活且可见的两名玩家与存活可选中的当前首领。本次可能有一方死亡、尚未可见或容器未采集；不沿用旧线，不指定接手，保留原生避险。");
        if (local.Statuses == null || partner.Statuses == null)
            return new(code, LiveHintKind.Blocked, "C3 暗线关系：状态列表读取失败", "至少一人的状态列表本次不可读；即使读到线，也不能据此判断 3619 资格。不指定由谁接手，保留原生避险。");
        var projection = TetherProjectionBuilder.Build(s);
        var dark = DarkLinePolicy.Resolve(projection);
        if (dark.State == DarkLineState.Unknown)
            return new(code, LiveHintKind.Blocked, "C3 暗线关系：读取不完整，不判断持线者",
                "只有本帧本机、搭档和当前首领的只读线容器均成功才分析暗线。本次：" + projection.Reason + "。读取失败或不可用不等于没有线，不沿用旧端点，不指定接手，保留原生避险。");
        if (dark.State == DarkLineState.Conflict)
            return new(code, LiveHintKind.Blocked, "C3 暗线关系：端点冲突，不分配交接",
                "TID 84 不能唯一归到一个玩家端（可能同时出现两名持线者、出现无法归属的端点，或读取到异常关系）。不据此选择吃刀或截线者，保留原生避险，等待完整一致的新观测。");
        if (dark.State == DarkLineState.None)
            return None(code, "完整投影中当前未观察到 TID 84 暗线；不沿用已经消失的持线者");
        var holderIsLocal = dark.Holder == DuoRole.Local;
        var localDown = local.Statuses.Any(x => x.Id == DarkResistance3619);
        var partnerDown = partner.Statuses.Any(x => x.Id == DarkResistance3619);
        var holderDown = holderIsLocal ? localDown : partnerDown;
        var otherDown = holderIsLocal ? partnerDown : localDown;
        var holderName = holderIsLocal ? "你" : "搭档";
        var otherName = holderIsLocal ? "搭档" : "你";
        var observed = $"本帧读到 TID 84 的玩家端为{holderName}。";
        if (localDown && partnerDown)
            return new(code, LiveHintKind.Blocked, "C3 暗线：双方都有 3619，不指示交线",
                observed + "两人当前都带 3619，没有人具备明确的承受状态条件。不要为了交接碰线或抢线；保留 BossMod 原生避险，等至少一人状态真实消失后再按新帧重读。");
        if (holderDown)
            return new(code, LiveHintKind.Action, $"C3 暗线：{holderName}持线且仍有 3619，{otherName}是当前唯一可承接者",
                observed + (holderIsLocal
                    ? "你仍带 3619，当前不能承受下一刀；搭档当前没有 3619，是当前唯一具备状态条件的承接者。只有实际线端转到搭档才表示交接发生，本提示不宣布交接成功。"
                    : "搭档仍带 3619，当前不能承受下一刀；你当前没有 3619，是当前唯一具备状态条件的承接者。只有你实际读到线端变为自己，才可按新帧继续判断；在那之前不要当作已经接手。")
                + " 截线或让线只能在原生避险允许的安全条件下进行，本提示不提供路线或时间点。");
        if (otherDown)
            return new(code, LiveHintKind.Action, $"C3 暗线：{holderName}持线且当前无 3619，应由持线者保留这一刀",
                observed + holderName + "当前没有 3619，" + otherName + "仍带 3619、当前不能承受下一刀。不要让仍带 3619 的" + otherName + "抢线或承接；保持由当前持线者处理这一刀，实际安全与走位仍以原生避险为准。");
        return new(code, LiveHintKind.Blocked, $"C3 暗线：{holderName}持线，但双方均无 3619，不能只凭状态决定下一刀",
            observed + "当前两人都没有 3619；这可能是尚未承受第一刀，也可能是状态曾经出现后已消退。本版本尚未接入 45475 实际命中计数，不能区分两者，因此不据此宣布由谁承受或已经可以换手。保留原生避险，不靠时间或秒数推断。");
    }

    /// <summary>
    /// C2 束缚链的只读关系提示：只认 TID 9 且端点必须恰好是匿名本机与搭档。
    /// 不从线号推断安全半场、断链距离或点名的实际来源；缺失、冲突时不宣布已经成链或脱链。
    /// </summary>
    public static LiveHint EvaluateConstraintChain(ObservationSnapshot? s)
    {
        const string code = "C2-charmed-chain";
        if (!TryGetPair(s, out var local, out var partner, out _))
            return None(code, "当前未确认为可评估的深读帕里真实双人队；不启用束缚链提示");
        if (local.TetherScan == null && partner.TetherScan == null && s!.Target?.TetherScan == null)
            return None(code, "本帧未采集角色线容器；不启用束缚链提示");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible ||
            s!.Target is not { IsAlive: true, IsTargetable: true })
            return new(code, LiveHintKind.Blocked, "C2 束缚链：角色存活/可见前景不完整，不判断锁链",
                "只评估当前存活且可见的两名玩家与存活可选中的当前首领。本次可能有一方死亡、尚未可见或容器未采集；不沿用旧锁链，不宣布已脱链，保留原生避险。");
        var projection = TetherProjectionBuilder.Build(s);
        if (!projection.Complete)
            return new(code, LiveHintKind.Blocked, "C2 束缚链：读取不完整，不判断锁链",
                "只有本帧本机、搭档和当前首领的只读线容器均成功才分析 TID 9。本次：" + projection.Reason + "。读取失败或不可用不等于没有锁链，不沿用旧端点，保留原生避险。");
        var edges = projection.Edges.Where(e => e.Id == CharmedChainTetherId).ToArray();
        if (edges.Length == 0)
            return None(code, "完整投影中当前未读到 TID 9 束缚链；不沿用已消失的锁链");
        var valid = edges.All(e =>
            (e.Source == DuoRole.Local && e.Target == DuoRole.Partner) ||
            (e.Source == DuoRole.Partner && e.Target == DuoRole.Local));
        if (!valid)
            return new(code, LiveHintKind.Blocked, "C2 束缚链：TID 9 端点异常，不判断两人是否成链",
                "TID 9 只按“两名真实玩家之间”的关系解读；本次读到无法归属的端点或指向首领/未知对象的关系。保留 BossMod 原生锁链提示与避险，不据此外推。");
        return new(code, LiveHintKind.Action, "C2 束缚链：实际读到 TID 9 连接两名玩家",
            "本帧两名玩家之间存在束缚链，它是 C2 的断链机制，不是 C3 暗线。需要拉断时两人朝相反方向拉开，不要一起向同一侧或贴墙同向跑；按原生提示脱链后立刻停止继续向墙移动，先避开十字与斩击，等安全后再回中。具体安全缝、能否先拉断以及实际脱链时点以 BossMod 原生绘图和真实解除为准；本提示不判断安全半场、不规定断链距离，也不宣布已经脱链。");
    }

    /// <summary>
    /// C2 的单人圆形远离。只认当前首领实际正在读条 45518；有可信施法目标时指出本机或搭档，未知/异常则阻断。
    /// </summary>
    public static LiveHint EvaluateFireOfVictory(ObservationSnapshot? s)
    {
        const string code = "C2-fire-of-victory";
        if (!TryGetPair(s, out var local, out var partner, out var localSlot))
            return None(code, "当前未确认为可评估的深读帕里真实双人队；不启用单点远离提示");
        var target = s!.Target;
        if (target == null || target.BaseId != PariBaseId || !target.IsAlive || !target.IsTargetable)
            return None(code, "未读到存活可选中的帕里本体目标读条；不启用单点远离提示");
        if (!target.IsCasting || target.CastActionId != FireOfVictoryCastId)
            return None(code, "当前首领没有正在读条 Fire of Victory（45518）");
        var about = "当前首领目标正在读条 45518。这是点名单人的圆形远离（BossMod 队友追踪组件半径 4），不是双人分摊：被点者远离搭档，另一人不要贴过去，应离开被点者周围。若同时存在束缚链或十字危险区，仍先按原生避险处理。";
        if (target.CastTargetGameObjectId == null)
            return new(code, LiveHintKind.Action, "C2 单点远离：Fire of Victory（45518）读条中，不是双人分摊",
                about + " 本次施法目标未读取，因此不宣布谁被点名，只以 BossMod 原生标记/绘图及实际结算为准。");
        if (local.GameObjectId == 0 || partner.GameObjectId == 0 || local.GameObjectId == partner.GameObjectId)
            return new(code, LiveHintKind.Blocked, "C2 单点远离：玩家对象身份不完整，不能归属 45518 目标",
                "当前读到 45518 读条，但两名真实玩家的对象身份为空或不唯一，无法把施法目标可靠绑定到本人或搭档。不要假定是谁被点名或改成分摊，保留 BossMod 原生标记/绘图。");
        var measured = TrustedDistance(local, partner);
        var measurement = measured == null ? ""
            : measured.Value > 4 ? $" 实测两名玩家中心平面距离约 {measured.Value:0.0}，当前读数已大于 4；继续保持分开，别为了追输出重新贴近。"
            : $" 实测两名玩家中心平面距离约 {measured.Value:0.0}，当前读数尚未超过 4；继续分开，别为了贪输出停在点名者附近或穿过危险区。";
        const string evidence = " 这是本帧实际施法目标对象 ID 对当前两名真实队员的匹配，不是对结算时是否命中或已经安全的保证。";
        if (target.CastTargetGameObjectId.Value == local.GameObjectId)
            return new(code, LiveHintKind.Action, "C2 单点远离：你被 45518 点名，立刻远离搭档", "你被读为本帧 45518 的施法目标。" + about + " 你应远离搭档，让搭档处于以你为中心的半径 4 之外；搭档不要追着你贴住。" + measurement + evidence, localSlot, measured);
        if (target.CastTargetGameObjectId.Value == partner.GameObjectId)
            return new(code, LiveHintKind.Action, "C2 单点远离：搭档被 45518 点名，你应离开搭档周围", "搭档被读为本帧 45518 的施法目标。" + about + " 搭档应远离你，你应主动离开搭档周围，不要追着搭档贴过去。" + measurement + evidence, localSlot.Other(), measured);
        if (target.CastTargetGameObjectId.Value == 0)
            return new(code, LiveHintKind.Blocked, "C2 单点远离：读到 45518 但施法目标为空", "首领正在读条 45518，本次施法目标对象 ID 却是 0，不能判断你或搭档谁被点名。不要假定是双人分摊，也不要靠向首领脚下；保留 BossMod 原生标记/绘图，等待目标可读。" + evidence);
        return new(code, LiveHintKind.Blocked, "C2 单点远离：45518 目标不属于当前两名真实队员", "首领正在读条 45518，但读到的施法目标既不是你也不是已绑定的搭档。可能是转场残留、对象切换或读取时序不一致；不能据此指定移动或分摊，保留 BossMod 原生标记/绘图。" + evidence);
    }

    /// <summary>日志用的施法目标匿名角色；绝不返回原始对象 ID。未读取与确实读到空目标严格分开。</summary>
    public static string DescribeCastTargetRole(ObservationSnapshot? s)
    {
        if (s?.Target == null) return "unknown";
        var id = s.Target.CastTargetGameObjectId;
        if (id == null) return "not-read";
        if (id.Value == 0) return "none";
        if (!TryGetPair(s, out var local, out var partner, out _)) return "unbound";
        if (local.GameObjectId != 0 && id.Value == local.GameObjectId) return "local";
        if (partner.GameObjectId != 0 && id.Value == partner.GameObjectId) return "partner";
        return "other";
    }

    private static bool TryGetPair(ObservationSnapshot? s, out ObservedPlayer local, out ObservedPlayer partner, out DuoSlot slot)
    {
        local = null!;
        partner = null!;
        slot = default;
        if (s == null || !s.Match.Matched || s.Match.Profile?.Key != BossKey.PariOfPlenty) return false;
        if (!s.Party.Valid || !s.Party.Ready || s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two)) return false;
        var l = s.Players.FirstOrDefault(p => p.IsLocal);
        var pid = s.Party.Partner?.ContentId ?? 0;
        var p = s.Players.FirstOrDefault(x => !x.IsLocal && x.ContentId == pid);
        if (l == null || p == null || l.ContentId == p.ContentId) return false;
        local = l;
        partner = p;
        slot = s.Party.LocalSlot.Value;
        return true;
    }

    private static double? TrustedDistance(ObservedPlayer local, ObservedPlayer partner) =>
        local.IsAlive && partner.IsAlive && local.IsVisible && partner.IsVisible ? local.Position.DistanceTo(partner.Position) : null;

    private static LiveHint None(string code, string detail) => new(code, LiveHintKind.None, "暂无实时机制提示", detail);
}
