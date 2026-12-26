namespace DeepReadDuo.Core;

/// <summary>一名真实队员的方向盘读取结果；不可读、冲突与“成功读取且当前无红区”严格区分。</summary>
public readonly record struct SwordWheelReading(bool Readable, bool Conflict, SwordWheel Wheel);

/// <summary>
/// 剑士 B1 的只读状态提示。方向盘只消费两人本帧真实状态列表里的 SID 4773–4787；
/// 传线只消费三份线容器完整投影中唯一的 TID 357–360（本机或搭档与当前首领之间）。
/// 封轴提前转交只按本帧完整方向盘判断：持线人当前无整轴全红，但承受本刀会首次封死一轴，
/// 且接班人可以承受并同样不会出现整轴全红。不推算后续刀次、世界坐标、截线路径、受击或交接成功；不移动、不写 BossMod、不派发动作。
/// </summary>
public static class SwordLiveHintEvaluator
{
    public const string DirectionWheelCode = "B1-direction-wheel-live";
    public const uint MaleficFirstStatus = 4773;
    public const uint MaleficLastStatus = 4787;

    public static SwordWheelReading ReadWheel(IReadOnlyList<ObservedStatus>? statuses)
    {
        if (statuses == null) return new(false, false, SwordWheel.Unknown);
        SwordWheel? found = null;
        foreach (var status in statuses)
        {
            if (status.Id is < MaleficFirstStatus or > MaleficLastStatus) continue;
            var decoded = SwordWheel.DecodeSid(status.Id);
            if (!decoded.Known) return new(true, true, SwordWheel.Unknown);
            if (found is { } prior)
            {
                if (prior.Red != decoded.Red) return new(true, true, SwordWheel.Unknown);
                continue;
            }
            found = decoded;
        }
        // 可读的状态列表里没有有效方向盘 SID：按约定表示当前确认无红区，而不是读取失败。
        return new(true, false, found ?? new SwordWheel(true, DirectionMask.None));
    }

    public static LiveHint Evaluate(ObservationSnapshot? s)
    {
        const string code = DirectionWheelCode;
        if (s == null) return None(code, "尚未开始观察");
        if (!s.Match.Matched || s.Match.Profile?.Key != BossKey.LoneSwordmaster)
            return None(code, "当前未确认为剑士模块；不启用 B1 方向盘/传线提示");
        if (!s.Party.Valid || !s.Party.Ready ||
            s.Party.LocalSlot is not (DuoSlot.One or DuoSlot.Two) ||
            s.Party.PartnerSlot is not (DuoSlot.One or DuoSlot.Two))
            return None(code, "真实双人队未就绪或未固定槽位；不启用剑士 B1 提示");
        var local = s.Players.FirstOrDefault(p => p.IsLocal);
        var partnerId = s.Party.Partner?.ContentId ?? 0;
        var partner = s.Players.FirstOrDefault(p => !p.IsLocal && p.ContentId == partnerId);
        if (local == null || partner == null || local.ContentId == partner.ContentId)
            return new(code, LiveHintKind.Blocked, "剑士 B1：搭档快照不完整，不判断方向盘或传线",
                "未能把队伍解析结果绑定到两名真实玩家对象；不猜测任何一人的红面，也不把缺失读数当作无红区。保留 BossMod 原生方向盘、传线与危险区提示。");
        if (!local.IsAlive || !partner.IsAlive || !local.IsVisible || !partner.IsVisible)
            return new(code, LiveHintKind.Blocked, "剑士 B1：角色存活/可见前景不完整，不判断方向盘或传线",
                "只评估当前存活且可见的两名真实队员。本次可能有一方倒地、尚未可见或对象未就绪；不沿用旧红面或旧线端，不指示接交线，保留 BossMod 原生提示与避险。");

        var localSlot = s.Party.LocalSlot.Value;
        var partnerSlot = s.Party.PartnerSlot!.Value;
        if (localSlot == partnerSlot)
            return new(code, LiveHintKind.Blocked, "剑士 B1：两人固定槽位重复，不判断方向盘或传线",
                "固定职责异常，不能把两个真实角色映射到不同的一号位/二号位；保留 BossMod 原生提示，等待有效的双人队解析。");

        var localReading = ReadWheel(local.Statuses);
        var partnerReading = ReadWheel(partner.Statuses);
        var localWheel = localReading.Wheel;
        var partnerWheel = partnerReading.Wheel;
        var oneWheel = localSlot == DuoSlot.One ? localWheel : partnerWheel;
        var twoWheel = localSlot == DuoSlot.One ? partnerWheel : localWheel;
        var oneReading = localSlot == DuoSlot.One ? localReading : partnerReading;
        var twoReading = localSlot == DuoSlot.Two ? localReading : partnerReading;
        var wheels = $"一号位方向盘：{WheelText(oneReading)}；二号位方向盘：{WheelText(twoReading)}。";

        var scansStarted = local.TetherScan != null || partner.TetherScan != null || s.Target?.TetherScan != null;
        TetherProjection projection;
        if (scansStarted)
        {
            projection = TetherProjectionBuilder.Build(s);
            if (!projection.Complete)
                return new(code, LiveHintKind.Blocked, "剑士 B1：线容器读取不完整，不判断传线",
                    wheels + "只有本帧本机、搭档与当前存活可选中的首领三份线容器均成功读取，才判断 357–360 传线。本次：" + projection.Reason +
                    "。读取失败或不完整不等于没有传线，不沿用旧线端；当前不指示任何接交线，保留 BossMod 原生提示与避险。");
        }
        else projection = new TetherProjection(false, Array.Empty<DuoDirectedTether>(), "本帧未采集线容器");

        var transfer = projection.Complete
            ? projection.Edges.Where(e => e.Id is >= 357 and <= 360).ToArray()
            : Array.Empty<DuoDirectedTether>();

        if (localReading.Conflict || partnerReading.Conflict)
            return new(code, LiveHintKind.Blocked, "剑士 B1：方向盘状态冲突，不判断传线资格",
                wheels + "至少一人同时读到多个不同方向盘状态，无法确认其红面。即使读到 357–360 传线，也不据此决定保持、让线或截线；保留 BossMod 原生提示与避险，等待唯一真实的状态。");

        if (transfer.Length == 0)
        {
            var anyKnownRed = (localReading.Readable && localWheel.Red != DirectionMask.None) ||
                              (partnerReading.Readable && partnerWheel.Red != DirectionMask.None);
            if (!anyKnownRed)
                return None(code, (localReading.Readable && partnerReading.Readable)
                    ? "两人状态列表可读且均未读到有效红面状态；不据此判断 B1 已开始、已结束或某方向线可以接"
                    : "本帧未读到红面状态且至少一方状态列表不可读；不把读取失败当作无红区");
            return new(code, LiveHintKind.Action, $"剑士 B1 方向盘：{RedSummary(oneReading, twoReading)}",
                wheels + "本帧只解读两人的真实方向盘状态：列出的方向为个人红面，不能承受来自该面的剑击；已读取者未列出的方向只是当前未红，标为未读取者不当作无红区；任何未红都不等于整个场地安全。" +
                "当前没有读到可归属的 TID 357–360 传线，因此不判断谁持线、是否交线或该让谁接。方向盘绑定世界方向，不随人物面向旋转；读取失败/冲突不会当作无红区，后续出现传线时按当帧红面重新评估。" +
                "最终危险区、方向与路径以 BossMod 原生绘图为准；本提示不转向、不移动、不派发动作。");
        }

        if (!localReading.Readable || !partnerReading.Readable)
            return new(code, LiveHintKind.Blocked, "剑士 B1：至少一人方向盘未读取，不判断传线资格",
                wheels + "状态列表不可读不等于无红区，也不能假定持线人可以承受或搭档可以接手。本次不给出接交线建议，保留 BossMod 原生提示与避险。");
        // 同一条物理线可能由首领与玩家两端分别报告（方向相反）。先校验所有端点，再按“持线者 + 线号”归一；
        // 两端报告同一组合法端点关系仍是一条线，不能把原始方向记录条数当成实际线数。
        var claims = new List<(DuoRole Holder, ushort Id)>();
        foreach (var edge in transfer)
        {
            var holder = edge.Source == DuoRole.Boss && edge.Target is DuoRole.Local or DuoRole.Partner
                ? edge.Target
                : edge.Source is DuoRole.Local or DuoRole.Partner && edge.Target == DuoRole.Boss
                    ? edge.Source
                    : DuoRole.Unknown;
            if (holder == DuoRole.Unknown)
                return new(code, LiveHintKind.Blocked, "剑士 B1：TID " + edge.Id + " 端点异常，不判断传线资格",
                    wheels + "TID 357–360 只按一名真实队员与当前首领之间的传递线解读；本次读到指向未知对象、另一名玩家或自身的端点。不能据此选择保持、让线或截线者，保留 BossMod 原生提示与避险。");
            claims.Add((holder, edge.Id));
        }
        var holderRoles = claims.Select(c => c.Holder).Distinct().ToArray();
        var transferIds = claims.Select(c => c.Id).Distinct().ToArray();
        if (holderRoles.Length != 1)
            return new(code, LiveHintKind.Blocked, "剑士 B1：同一帧出现两名玩家的 357–360 传递线，不判断交接",
                wheels + "双人规则只处理一条可归属的传递线；本次完整投影归一后同时出现本机端和搭档端（可能读数不同步、出现第二条线或异常数据）。不要盲接、让线或抢线；保留 BossMod 原生提示与避险，等待唯一一致的新帧。");
        if (transferIds.Length != 1)
            return new(code, LiveHintKind.Blocked, "剑士 B1：同一持线者同时出现多个不同 357–360 线号，不判断交接",
                wheels + "本次完整投影归一后，同一名玩家端点同时对应 " + string.Join("、", transferIds) +
                " 多个传递线号；不能任选一条解读面向。不要盲接、让线或抢线；保留 BossMod 原生提示与避险，等待唯一一致的新帧。");

        var holderRole = holderRoles[0];
        var transferId = transferIds[0];
        var holderSlot = holderRole == DuoRole.Local ? localSlot : partnerSlot;
        var receiverSlot = holderSlot.Other();
        var holderWheel = holderSlot == DuoSlot.One ? oneWheel : twoWheel;
        var receiverWheel = receiverSlot == DuoSlot.One ? oneWheel : twoWheel;
        var direction = SwordPolicy.LineDirection(transferId)!.Value;
        var di = CardinalMath.Zh(direction);
        var holderName = SlotName(holderSlot);
        var receiverName = SlotName(receiverSlot);
        var holderCan = holderWheel.CanTake(direction);
        var receiverCan = receiverWheel.CanTake(direction);
        var preventSeal = holderCan && receiverCan && holderWheel.WouldSealFirstAxis(direction) && !receiverWheel.WouldHaveFullAxisAfter(direction);
        var observed = $"本帧完整线投影归一后读到唯一 TID {transferId}，连接{holderName}与当前首领，表示{di}面传递线。{wheels}" +
                       $"{holderName}的{di}面：{(holderCan ? "未红，可承受该方向" : "红，不适合承受该方向")}；{receiverName}的{di}面：{(receiverCan ? "未红，可承受该方向" : "红，不能承受该方向")}。";
        const string caveat = "这里只解读本帧状态和线端：封轴提前转交只在持线人吃下会使自己首次封死一整条轴、搭档当前可承受且吃下后不会出现任何整轴全红时建议；不推算后续出线、受击、几何路径、剩余时间或是否已交接成功，不把单次建议当作后续必然有利。未红的单个方向不代表其他方向或整个场地安全。实际危险区、走线与原生提示以 BossMod 为准，本插件不移动、不转向、不写 BossMod、不派发动作。";

        if (!holderCan && !receiverCan)
            return new(code, LiveHintKind.Blocked, $"剑士 B1：{holderName}持 {transferId} 的{di}面线，两人该面都红，取消接交建议",
                observed + "当前持线人与搭档的该方向都属于个人红面，没有人具备按方向盘承受该线的条件。不要盲接、抢线或假定硬吃安全；停止双人交接指令，保留 BossMod 原生危险区与避险，等真实状态更新后再按新帧核对。" + caveat);

        if (holderCan && !preventSeal)
            return new(code, LiveHintKind.Action, $"剑士 B1：{holderName}持 {transferId} 的{di}面线且该面未红，保持当前持线者处理",
                observed + $"当前持线人的{di}面未红，按默认规则保留当前持线者处理这条线：{(holderRole == DuoRole.Local ? "你" : "搭档")}应留出不穿到另一名玩家的线段并站稳，不要主动把线塞给搭档；" +
                $"{receiverName}当前只应站在该传线之外，不要主动进入线段截线或抢线。即使两人都能承受，也默认保留当前持线人。只有真实线端改变、下一帧重新读取后才更新归属；46653 实际受击后的红面同样以新状态为准，不能沿用旧帧。" + caveat);

        if (holderCan)
        {
            // 能走到这里说明双方方向盘都可读且未冲突、当前线唯一且两人当前面均未红，
            // 持线人吃下会首次封死一条整轴，而接班人吃下后不会出现整轴全红。
            var opposite = CardinalMath.Zh(CardinalMath.Opposite(direction));
            var axis = direction is Cardinal.North or Cardinal.South ? "南北轴" : "东西轴";
            var earlyHolderInstruction = holderSlot == DuoSlot.One
                ? "一号位（当前持线人）主动向外让出首领到自己的线，等待真实线端转移；不要因为当前面未红就按默认保留硬吃，也不要在交接后走回线上。"
                : "二号位（当前持线人）主动向外让出首领到自己的线，等待真实线端转移；不要因为当前面未红就按默认保留硬吃，也不要在交接后走回线上。";
            return new(code, LiveHintKind.Action, $"剑士 B1：{holderName}持 {transferId} 的{di}面线，吃下会封死{axis}，建议提前交给{receiverName}",
                observed + $"{holderName}的{di}面当前虽未红，但已有{opposite}面红；若吃下这一刀，{opposite}、{di}两面都会红，首次封死{holderName}的{axis}。{receiverName}当前{di}面未红，吃下后不会出现整轴全红，因此交给{receiverName}可避免{holderName}此刻封轴。按固定分工：" +
                earlyHolderInstruction + ReceiverInstruction(receiverSlot, di) +
                "这是依据本帧方向盘为避免首次整轴全红而给出的提前转交方向提示，不是已经完成交接，也不保证后续出线一定更有利：只有下一帧真实读到端点已转到接手的槽位后，才按新的持线人重算；若端点尚未变化或同时出现异常线，不假定已经安全。" + caveat);
        }

        var holderInstruction = holderSlot == DuoSlot.One
            ? "一号位（当前持线人）向外让出首领到自己的线，等待线端转移；不要带红面硬吃，也不要在交接后走回线上。"
            : "二号位（当前持线人）向外让出首领到自己的线，等待线端转移；不要带红面硬吃，也不要在交接后走回线上。";
        var receiverInstruction = ReceiverInstruction(receiverSlot, di);
        return new(code, LiveHintKind.Action, $"剑士 B1：{holderName}的{di}面已红，{receiverName}该面未红，需要把 {transferId} 线交给{receiverName}",
            observed + $"当前持线人不能按方向盘承受{di}面线，而{receiverName}该面未红，具备接手条件。按固定分工：" + holderInstruction + receiverInstruction +
            "这是交接方向提示，不是已经完成交接：只有下一帧真实读到端点已转到接手的槽位后，才按新的持线人重算；若端点尚未变化或同时出现异常线，不假定已经安全。" + caveat);
    }

    private static string ReceiverInstruction(DuoSlot receiverSlot, string direction) =>
        receiverSlot == DuoSlot.One
            ? $"一号位（接手方）仅在 BossMod 原生绘图显示路线可行时，进入当前首领与持线人之间截取{direction}面传线，等真实端点转到自己后再站稳，不要提前按“已交接”走位。"
            : $"二号位（接手方）仅在 BossMod 原生绘图显示路线可行时，进入当前首领与持线人之间截取{direction}面传线，等真实端点转到自己后再站稳，不要提前按“已交接”走位。";

    private static string RedSummary(SwordWheelReading one, SwordWheelReading two) =>
        $"一号位红面：{WheelText(one)}；二号位红面：{WheelText(two)}";

    private static string WheelText(SwordWheelReading reading) =>
        reading.Conflict ? "状态冲突" : !reading.Readable ? "未读取" : RedText(reading.Wheel);

    private static string RedText(SwordWheel wheel) => wheel.Red == DirectionMask.None
        ? "无"
        : string.Join("、", new[] { Cardinal.North, Cardinal.East, Cardinal.South, Cardinal.West }
            .Where(d => wheel.Red.HasFlag(CardinalMath.Flag(d))).Select(CardinalMath.Zh));

    private static string SlotName(DuoSlot slot) => slot == DuoSlot.One ? "一号位" : "二号位";
    private static LiveHint None(string code, string detail) => new(code, LiveHintKind.None, "暂无实时机制提示", detail);
}
