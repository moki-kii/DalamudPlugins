using DeepReadDuo.Core;
using static DeepReadDuo.Core.DaryaPolicy;

/// <summary>P0 三项继承机制的离线契约：两拍剑士、成对 A7 预览、第三刀让线人。</summary>
public static class P0MechanicsTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P0 机制结构化：B3 两拍 / A7 成对预览 / C3 交接角色 ==");
        SwordNearFar();
        RetiredLiveHints(check);
        check(!SwordNearFarRule.TryCreate(99999, DuoSlot.One, SwordNearFarBeat.First, out _, out var unknownCast) && unknownCast.Contains("未知"), "B3 未知读条不映射");
        check(!SwordNearFarRule.TryCreate(47562, null, SwordNearFarBeat.First, out _, out var noTarget) && noTarget.Contains("目标"), "B3 一剑缺点名目标不猜");
        check(SwordNearFarRule.TryCreate(47564, null, SwordNearFarBeat.First, out var twoRule, out _) && twoRule != null && !twoRule.TwoSwords == false, "B3 两剑无单一点名也可规则化");
        check(!SwordNearFarRule.TryCreate(47564, null, (SwordNearFarBeat)99, out _, out var badBeat) && badBeat.Length > 0, "B3 非法拍类型拒绝");

        void SwordNearFar()
        {
            var boss = BossCatalog.Swordmaster;
            var p = new Planar(170, -815);
            SwordNearFarRule? R(uint cast, DuoSlot? target, SwordNearFarBeat beat) =>
                SwordNearFarRule.TryCreate(cast, target, beat, out var r, out _) ? r : null;
            SwordNearFarEvaluation E(SwordNearFarRule? rule, Planar one, Planar two) =>
                rule == null ? throw new InvalidOperationException("test rule") : SwordNearFarEvaluator.Assess(rule, p, one, two);

            var near1First = R(47562, DuoSlot.One, SwordNearFarBeat.First)!;
            var near1Second = R(47562, DuoSlot.One, SwordNearFarBeat.Second)!;
            var far1First = R(47563, DuoSlot.Two, SwordNearFarBeat.First)!;
            var far1Second = R(47563, DuoSlot.Two, SwordNearFarBeat.Second)!;
            check(near1First.Stage == "One:Near:First:Outer" && near1Second.Stage == "One:Near:Second:Inner", "B3 近一剑：先外后内，两拍连续");
            check(far1First.Stage == "One:Far:First:Inner" && far1Second.Stage == "One:Far:Second:Outer", "B3 远一剑：先内后外，第二拍反向，不复用首拍");
            check(near1First.MarkedSlot == DuoSlot.One && far1First.MarkedSlot == DuoSlot.Two, "B3 一剑保留真实被点者");

            var near1 = E(near1First, new(p.X - 15, p.Z), new(p.X + 15, p.Z));
            check(near1.Valid && near1.One!.RelationSatisfied && near1.One.InRequiredAssistantBand && near1.Two!.Action.Contains("未被点") && near1.One.Action.Contains("被点者独吃"), "B3 近一剑首拍：两人助手8外且>5，只有被点者吃圈");
            var nestedNear1 = E(near1First, new(p.X, p.Z), new(p.X + 4.9f, p.Z));
            check(!nestedNear1.Valid && nestedNear1.One!.RelationSatisfied == false && !nestedNear1.One.InRequiredAssistantBand, "B3 近一剑首拍：两人在助手圈内即使≤5也不满足首拍外圈与一剑分离");
            var innerEarly = E(near1First, new(p.X - 7.9f, p.Z), new(p.X + 15, p.Z));
            check(!innerEarly.Valid && !innerEarly.One!.InRequiredAssistantBand && innerEarly.Two!.InRequiredAssistantBand, "B3 近一剑首拍：提前进助手8内不合格");
            var near1After = E(near1Second, new(p.X - 3, p.Z), new(p.X + 4, p.Z));
            check(near1After.Valid && near1After.Two!.RelationSatisfied, "B3 近一剑第二拍：两人进8内且>5，反向");
            check(!E(near1Second, new(p.X - 15, p.Z), new(p.X + 15, p.Z)).Valid, "B3 近一剑第二拍：仍留在外侧不满足");

            var far1 = E(far1First, new(p.X - 2, p.Z), new(p.X + 6, p.Z));
            check(far1.Valid && far1.Two!.Action.Contains("被点者独吃"), "B3 远一剑首拍：两人都在助手8内且>5，被点者独吃点名圈");
            check(!E(far1First, new(p.X - 8.1f, p.Z), new(p.X + 6, p.Z)).Valid, "B3 远一剑首拍：一人在助手8外不满足");
            check(!E(far1First, new(p.X, p.Z), new(p.X + 5, p.Z)).Valid, "B3 远一剑首拍：间距等于5仍按圈内，不满足一剑>5");
            var far1After = E(far1Second, new(p.X - 15, p.Z), new(p.X + 15, p.Z));
            check(far1After.Valid, "B3 远一剑第二拍：反向离开到助手8外且>5");
            check(!E(far1Second, new(p.X - 2, p.Z), new(p.X + 6, p.Z)).Valid, "B3 远一剑第二拍：留在内侧不满足");

            var near2First = R(47564, DuoSlot.Two, SwordNearFarBeat.First)!;
            var near2Second = R(47564, DuoSlot.Two, SwordNearFarBeat.Second)!;
            var far2Second = R(47565, DuoSlot.Two, SwordNearFarBeat.Second)!;
            check(near2First.Stage == "Two:Near:First:Outer" && near2Second.Stage == "Two:Near:Second:Inner" && far2Second.Stage == "Two:Far:Second:Outer", "B3 两剑也有明确第二拍");
            var stackOut = E(near2First, new(p.X + 9, p.Z), new(p.X + 13, p.Z));
            check(stackOut.Valid && stackOut.One!.RelationSatisfied && stackOut.One.InRequiredAssistantBand && stackOut.Two!.InRequiredAssistantBand, "B3 两剑首拍：两人助手8外且≤5共同承受");
            check(!E(near2First, new(p.X - 15, p.Z), new(p.X + 15, p.Z)).Valid, "B3 两剑首拍：两人>5分开不满足");
            check(E(near2Second, new(p.X - 2, p.Z), new(p.X + 2, p.Z)).Valid, "B3 两剑第二拍：两人一起进内侧仍≤5，不拆开");
            check(!E(near2Second, new(p.X - 3, p.Z), new(p.X + 3, p.Z)).Valid, "B3 两剑第二拍：固定间距6超5不满足");
            check(E(far2Second, new(p.X - 13, p.Z), new(p.X - 9, p.Z)).Valid && !E(far2Second, new(p.X - 3, p.Z), new(p.X + 0.5f, p.Z)).Valid, "B3 远两剑第二拍：一起出外且≤5才满足");

            check(!E(near1First, new(float.NaN, p.Z), new(p.X + 15, p.Z)).Valid, "B3 NaN位置拒绝几何断言");
            var direct = SwordPolicy.ResolveNearFar(boss, 47565, DuoSlot.Two, false);
            check(direct.IsReady && direct.Stage == "Two:Far:First:Inner" && direct.One!.PreferredPoint == null && direct.Two!.PreferredPoint == null, "B3 纯规则提示不含移动目标点");
        }

        DaryaPreview();
        void DaryaPreview()
        {
            var boss = BossCatalog.Darya;
            var center = new Planar(boss.Center.X, boss.Center.Y);
            ForcedMarchInput I(DuoSlot slot, ForcedMarchState state, float dx, float dz, float dist = 18) =>
                new(slot, state, new(center.X + dx, center.Z + dz), dist);
            var okOne = I(DuoSlot.One, ForcedMarchState.Forward2161, 0, 0);
            var okTwo = I(DuoSlot.Two, ForcedMarchState.Forward2161, 0, 0);
            var pair = DaryaForcedMarchPairPlanner.Plan(boss, okOne, okTwo);
            check(pair.Valid && pair.IsPreviewOnly && pair.One is { Direction: Cardinal.East, RequiredFacing: Cardinal.East, IsPrimary: true } && pair.Two is { Direction: Cardinal.West, RequiredFacing: Cardinal.West, IsPrimary: true },
                "A7 成对预览：一号向东、二号向西，各自按本人 SID 反推面向；Forward=面朝行进方向");
            check(pair.One!.PredictedEnd.X > center.X && pair.Two!.PredictedEnd.X < center.X && pair.One.PredictedEnd.DistanceTo(pair.Two.PredictedEnd) > 15, "A7 预测终点是沿强制行进方向的结果，不是出发前位置");
            check(DaryaPolicy.RequiredFacing(Cardinal.East, ForcedMarchState.Backward2162) == Cardinal.West &&
                  DaryaPolicy.RequiredFacing(Cardinal.East, ForcedMarchState.Left2163) == Cardinal.South &&
                  DaryaPolicy.RequiredFacing(Cardinal.East, ForcedMarchState.Right2164) == Cardinal.North && DaryaPolicy.RequiredFacing(Cardinal.East, ForcedMarchState.Forward2161) == Cardinal.East,
                "A7 面向映射：前进同向、后退反向、左转面朝南右转面朝北（向东为例）");
            var backward = DaryaForcedMarchPairPlanner.Plan(boss, okOne with { State = ForcedMarchState.Backward2162 }, okTwo with { State = ForcedMarchState.Backward2162 });
            check(backward.Valid && backward.One!.RequiredFacing == Cardinal.West && backward.Two!.RequiredFacing == Cardinal.East, "A7 后退面向逐人计算，不共享同一面向");

            var fallback = DaryaForcedMarchPairPlanner.Plan(boss, okOne with { PrimaryBlocked = true }, okTwo);
            check(fallback.Valid && fallback.One is { Direction: Cardinal.North, IsPrimary: false } && fallback.One.PredictedEnd.Inside(boss) && fallback.Two is { Direction: Cardinal.West, IsPrimary: true },
                "A7 一号首选被阻断时按成对枚举改北，同时复核二号终点仍在场且间距足够");
            var none = DaryaForcedMarchPairPlanner.Plan(boss, okOne with { PrimaryBlocked = true, FallbackSouthAllowed = false }, okTwo with { PrimaryBlocked = true, FallbackSouthAllowed = false });
            check(!none.Valid && none.One == null && none.Two == null && none.Reason.Contains("间距"), "A7 双方只剩同一北/南候选导致间距不足：撤回双方预览，不各自贪心");
            var oneOnly = DaryaForcedMarchPairPlanner.Plan(boss, okOne, okTwo with { State = ForcedMarchState.Unknown });
            check(!oneOnly.Valid && oneOnly.Two == null && oneOnly.Reason.Contains("方向 SID 未知"), "A7 一人状态未知时不给另一方独立终点预览");
            check(!DaryaForcedMarchPairPlanner.Plan(boss, okOne with { Slot = DuoSlot.Two }, okTwo).Valid, "A7 输入编号必须固定一/二，不按数组顺序猜");
            check(DaryaForcedMarchPairPlanner.Plan(boss, okOne with { PredictedDistance = 21 }, okTwo).Valid == false || DaryaForcedMarchPairPlanner.Candidates(boss, okOne with { PredictedDistance = 21 }).All(c => c.IsPrimary == false || c.PredictedEnd.Inside(boss)),
                "A7 预测距离变化只允许仍落界内的候选");
            check(DaryaForcedMarchPairPlanner.Candidates(boss, okOne with { PredictedDistance = 0 }).Count == 0 && DaryaForcedMarchPairPlanner.Candidates(boss, okOne with { PredictedDistance = 31 }).Count == 0, "A7 越界预测距离不生成候选");
            check(DaryaForcedMarchPairPlanner.Candidates(boss, okOne with { State = ForcedMarchState.Unknown }).Count == 0 && DaryaForcedMarchPairPlanner.Candidates(boss, okOne with { Self = new(1, 1) }).Count == 0, "A7 状态未知/起点场外不生成候选");
            var boundary = DaryaForcedMarchPairPlanner.Candidates(boss, okOne with { PredictedDistance = 20 });
            check(boundary.Any(c => c.Direction == Cardinal.East && c.PredictedEnd.X == boss.Center.X + 20) && boundary.All(c => c.PredictedEnd.Inside(boss)),
                "A7 场界按闭区间保留恰好到边界的落点预测，仍仅只读预览");
            var plan = DaryaPolicy.ResolveForcedMarchPair(boss, okOne with { State = ForcedMarchState.Left2163 }, okTwo with { State = ForcedMarchState.Left2163 });
            check(plan.IsReady && plan.PauseRotation && plan.One!.PreferredPoint == null && plan.Two!.PreferredPoint == null && plan.Stage == "East/South|West/North" &&
                  plan.One.Action.Contains("预览仅预测") && plan.Two.Action.Contains("不是出发前目标") && plan.One.Detail.Contains("不派发移动"), "A7 政策输出只有预测文字、暂停旋转且无 PreferredPoint，不授权移动");
            check(!DaryaPolicy.ResolveForcedMarchPair(boss, okOne with { PrimaryBlocked = true, FallbackSouthAllowed = false }, okTwo with { PrimaryBlocked = true, FallbackSouthAllowed = false }).IsReady, "A7 两人无可行间距组合时政策阻断");
            check(!DaryaPolicy.ResolveForcedMarchPair(BossCatalog.Pari, okOne, okTwo).IsReady, "A7 非海女模块拒绝");
            var own = DaryaPolicy.ResolveForcedMarch(boss, okOne);
            check(own.IsReady && own.PauseRotation && own.One!.PreferredPoint == null && !own.One.Action.Contains("独吃首击"), "A7 单人旧入口同步降级为仅预览且不提供移动点");
        }

        PariRoles();
        void PariRoles()
        {
            var pari = BossCatalog.Pari;
            PariLongNightsRoles P(int round, DuoSlot first, int hits, DuoSlot? owner, bool? down, DuoSlot? hitTarget = null, bool consistent = true) =>
                PariLongNightsResolver.Resolve(pari, round, Cardinal.West, first, hits, owner, down, hitTarget, consistent);
            var thirdHold = P(2, DuoSlot.One, 2, DuoSlot.One, false);
            check(thirdHold.IsReady && thirdHold.Stage == "ThirdHoldOver" && thirdHold.ExpectedReceiver == DuoSlot.One && thirdHold.PreviousHitSlot == DuoSlot.Two, "C3 第三刀独立记录预定接手者与上一刀实际受击者");
            check(thirdHold.One is { Slot: DuoSlot.One, Action: PariLineAction.HoldInPlace, IsExpectedReceiver: true, IsYieldingSlot: false, MustStayInsideSafeHalf: true } && thirdHold.One.Text.Contains("维持"),
                "C3 线已在预定接手者身上：其在内侧核对并维持");
            check(thirdHold.Two is { Slot: DuoSlot.Two, Action: PariLineAction.YieldOuter, IsExpectedReceiver: false, IsYieldingSlot: true, MustStayInsideSafeHalf: false } && thirdHold.Two.Text.Contains("上一刀受击者") && thirdHold.Two.Text.Contains("外侧让线"),
                "C3 上一刀受击者才是让线人：去外侧让出首领到持线者的线");
            var planHold = thirdHold.ToRolePlan(pari, Cardinal.West);
            check(planHold.IsReady && planHold.One!.Action.Contains("维持") && planHold.One.Detail.Contains("内侧核对") && planHold.One.Detail.Contains("预定接手者") && planHold.Two!.Action.Contains("上一刀受击者") && planHold.Two.Action.Contains("外侧让线") && planHold.SharedRule.Contains("预定接手者=一号位") && planHold.SharedRule.Contains("上一刀实际受击者=二号位"),
                "C3 第三刀文字与结构化角色一致：预定接手者一号在内维持，上一刀受击者二号在外让线");

            var thirdGive = P(2, DuoSlot.One, 2, DuoSlot.Two, false);
            check(thirdGive.IsReady && thirdGive.One is { Action: PariLineAction.InterceptFromInside, MustStayInsideSafeHalf: true } && thirdGive.One.Text.Contains("截到") && thirdGive.Two is { Action: PariLineAction.YieldOuter, IsYieldingSlot: true },
                "C3 第三刀线仍在上一刀受击者二号：一号从安全半场内截线，二号外侧让线");
            var planGive = thirdGive.ToRolePlan(pari, Cardinal.West);
            check(planGive.One!.Action.Contains("截") && planGive.One.Detail.Contains("上一刀受击者 二号") && planGive.Two!.Action.Contains("外侧让线") && planGive.Two.Action.Contains("让") && !planGive.Two.Action.Contains("去外侧拦截"),
                "C3 第三刀介入文案：一号截线，上一刀受击者二号让线，角色不互换");

            var swapped = P(2, DuoSlot.Two, 2, DuoSlot.Two, false);
            check(swapped.IsReady && swapped.ExpectedReceiver == DuoSlot.Two && swapped.PreviousHitSlot == DuoSlot.One && swapped.Two.Action == PariLineAction.HoldInPlace && swapped.One.Action == PariLineAction.YieldOuter,
                "C3 首持人为二号时同样交替：第三刀二号承受，上一刀受击者一号让线，不写死槽位");
            var swappedGive = P(2, DuoSlot.Two, 2, DuoSlot.One, false);
            check(swappedGive.IsReady && swappedGive.Two.Action == PariLineAction.InterceptFromInside && swappedGive.One.Action == PariLineAction.YieldOuter, "C3 首持人为二号且线在一号：二号内截，一号外让");
            var beat1 = P(0, DuoSlot.One, 0, DuoSlot.One, false);
            check(beat1.IsReady && beat1.Stage == "Beat1" && beat1.One.Action == PariLineAction.HoldInPlace && beat1.Two.Action == PariLineAction.YieldOuter, "C3 第一刀：预定接手者一号持线维持，另一人外侧让线");
            var beat2Give = P(1, DuoSlot.Two, 1, DuoSlot.Two, false);
            check(beat2Give.IsReady && beat2Give.Stage == "Beat2" && beat2Give.One.Action == PariLineAction.InterceptFromInside && beat2Give.Two.Action == PariLineAction.YieldOuter,
                "C3 第二刀线仍在上一刀受击者二号：本刀预定接手者一号内截，二号外让");
            var beat2Hold = P(1, DuoSlot.Two, 1, DuoSlot.One, false);
            check(beat2Hold.IsReady && beat2Hold.Stage == "Beat2" && beat2Hold.One.Action == PariLineAction.HoldInPlace && beat2Hold.Two.Action == PariLineAction.YieldOuter && beat2Hold.One.IsExpectedReceiver && beat2Hold.Two.IsYieldingSlot,
                "C3 第二刀线已到预定接手者一号：一号维持，二号外侧让线");
            var fourth = P(3, DuoSlot.One, 3, DuoSlot.Two, false);
            check(fourth.IsReady && fourth.Stage == "FourthLast" && fourth.Two.Action == PariLineAction.HoldInPlace && fourth.One.Action == PariLineAction.YieldOuter, "C3 第四刀仍先核对3619与实际端点，不因即将命中提前结束");

            check(!P(0, DuoSlot.One, 0, DuoSlot.One, true).IsReady && P(0, DuoSlot.One, 0, DuoSlot.One, true).Stage == "ReceiverStillDown", "C3 接手者仍有3619拒绝接手");
            check(!P(2, DuoSlot.One, 2, DuoSlot.Two, true).IsReady, "C3 3619未消失时不能截线");
            check(!P(2, DuoSlot.One, 2, null, false).IsReady && P(2, DuoSlot.One, 2, null, false).Stage == "Unknown", "C3 没有实际持线端点不盲猜");
            check(!P(2, DuoSlot.One, 2, DuoSlot.One, null).IsReady, "C3 暗抗状态未知不等同于无3619");
            check(!P(2, DuoSlot.One, 1, DuoSlot.One, false).IsReady && P(2, DuoSlot.One, 1, DuoSlot.One, false).Stage == "HitNotConfirmed", "C3 未真实受击不能靠预定顺序补刀");
            check(!P(2, DuoSlot.One, 2, DuoSlot.One, false, DuoSlot.Two).IsReady && P(2, DuoSlot.One, 2, DuoSlot.One, false, DuoSlot.Two).Stage == "WrongTargetHit", "C3 45475命中与预定接手者不符立即停用旧计划");
            check(!P(2, DuoSlot.One, 2, DuoSlot.One, false, consistent: false).IsReady && P(2, DuoSlot.One, 2, DuoSlot.One, false, consistent: false).Stage == "EventMismatch", "C3 半场推进与命中事件失配撤回交接");
            check(!P(3, DuoSlot.One, 4, null, false).IsReady && P(3, DuoSlot.One, 4, null, false).Stage == "Complete", "C3 四击真实确认后清空本轮状态");
            check(!PariLongNightsResolver.Resolve(BossCatalog.Darya, 0, Cardinal.West, DuoSlot.One, 0, DuoSlot.One, false, null).IsReady, "C3 非帕里模块拒绝");
            check(!P(2, DuoSlot.Unassigned, 2, DuoSlot.One, false).IsReady, "C3 首持人未指定为固定一二号位拒绝");
            var blockedPlan = P(0, DuoSlot.One, 0, DuoSlot.One, true).ToRolePlan(pari, Cardinal.West);
            check(blockedPlan.State == PlanState.Blocked && blockedPlan.One == null && blockedPlan.Two == null && blockedPlan.BlockReason == P(0, DuoSlot.One, 0, DuoSlot.One, true).Reason, "C3 阻断计划不泄漏任何角色指令");
        }
    }

    private static void RetiredLiveHints(Action<bool, string> check)
    {
        foreach (var code in LegacyLiveHintRetirement.RetiredCodes)
        {
            var oldAction = new LiveHint(code, LiveHintKind.Action, "旧标题", "旧说明", DuoSlot.One, 1);
            var shown = LegacyLiveHintRetirement.Apply(oldAction);
            check(LegacyLiveHintRetirement.IsRetired(code) && shown.Code == code && shown.Kind == LiveHintKind.Blocked
                && shown.Headline.Contains("已停用") && shown.MarkedSlot == null && shown.MeasuredDistance == null,
                $"实时提示退役：{code} 的 Action 必须降级为无行动指针的 Blocked");
            var blocked = oldAction with { Kind = LiveHintKind.Blocked };
            check(ReferenceEquals(blocked, LegacyLiveHintRetirement.Apply(blocked)), $"实时提示退役：{code} 原已 Blocked 保持原样");
        }
        foreach (var keep in new[]
        {
            new LiveHint("C4-curse-status", LiveHintKind.Action, "保留", "保留"),
            new LiveHint("C3-dark-tether", LiveHintKind.None, "空", "空"),
            new LiveHint("A4-sea-shackles-tether", LiveHintKind.Action, "保留", "保留"),
        })
            check(ReferenceEquals(keep, LegacyLiveHintRetirement.Apply(keep)), $"实时提示退役：只拦截退役代码的 Action，{keep.Code}/{keep.Kind} 不受影响");
    }
}
