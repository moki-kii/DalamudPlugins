namespace DeepReadDuo.Core;

public enum PariLineAction { None, HoldInPlace, InterceptFromInside, YieldOuter }

/// <summary>C3 每刀由结构化字段同时推导行动与文字；首持顺序与每刀实际受击者是两份独立数据。</summary>
public sealed record PariLongNightsRoles(
    PlanState State, string Stage, string Reason,
    DuoSlot FirstHolder, int ConfirmedHits, DuoSlot ExpectedReceiver, DuoSlot PreviousHitSlot,
    DuoSlot ActualLineOwner, bool ReceiverDownKnown, LongNightsRole One, LongNightsRole Two)
{
    public bool IsReady => State == PlanState.Ready;
    public LongNightsRole For(DuoSlot slot) => slot == DuoSlot.One ? One : Two;
}

public sealed record LongNightsRole(
    DuoSlot Slot, PariLineAction Action, bool IsExpectedReceiver, bool IsYieldingSlot,
    bool MustStayInsideSafeHalf, string Text, string Detail);

public static class PariLongNightsResolver
{
    public const string MechanicId = "C3-four-long-nights";

    public static DuoSlot ExpectedFor(int hitIndex, DuoSlot firstHolder) => hitIndex % 2 == 0 ? firstHolder : firstHolder.Other();

    public static PariLongNightsRoles Resolve(BossProfile boss, int roundIndex, Cardinal safeHalf,
        DuoSlot firstHolder, int confirmedHits, DuoSlot? actualLineOwner, bool? receiverDownKnown,
        DuoSlot? actualHitTarget, bool halfLineConsistent = true)
    {
        var receiver = firstHolder is DuoSlot.One or DuoSlot.Two && roundIndex is >= 0 and <= 3 ? ExpectedFor(roundIndex, firstHolder) : firstHolder;
        var previous = firstHolder is DuoSlot.One or DuoSlot.Two && roundIndex is >= 1 and <= 3 ? ExpectedFor(roundIndex - 1, firstHolder) : receiver;
        var owner = actualLineOwner is DuoSlot.One or DuoSlot.Two ? actualLineOwner.Value : receiver;
        var down = receiverDownKnown ?? false;
        PariLongNightsRoles Bad(string reason, string stage = "Blocked") => new(PlanState.Blocked, stage, reason, firstHolder, confirmedHits, receiver, previous, owner, down,
            new(receiver, PariLineAction.None, true, false, false, "", reason),
            new(receiver.Other(), PariLineAction.None, false, previous == receiver.Other(), false, "", reason));
        if (boss.Key != BossKey.PariOfPlenty) return Bad("不是帕里模块");
        if (roundIndex is < 0 or > 3 || confirmedHits is < 0 or > 4) return Bad("只有四刀、四个 45475 受击；已满四击清空");
        if (firstHolder is not (DuoSlot.One or DuoSlot.Two)) return Bad("首持人必须是固定一或二号位");
        if (confirmedHits >= 4) return Bad("四击 45475 均已确认，清空本轮暗线与交接状态", "Complete");
        if (!halfLineConsistent) return Bad("当前半场推进与暗线/命中事件失配，撤回自动交接", "EventMismatch");
        if (roundIndex != confirmedHits) return Bad($"轮次={roundIndex + 1} 而实际确认受击={confirmedHits}；重复 84、转移重连或 45475 漏记都不能凭空补刀，等实际命中", "HitNotConfirmed");
        if (actualHitTarget is { } hit && hit != receiver) return Bad("45475 实际命中的不是本轮预定持线人，停止用旧计划", "WrongTargetHit");
        if (actualLineOwner is not (DuoSlot.One or DuoSlot.Two) || receiverDownKnown == null) return Bad("线端或暗抗下降 3619 尚未完整读取；不等同于无状态", "Unknown");
        var stage = roundIndex == 2 ? "ThirdHoldOver" : roundIndex == 3 ? "FourthLast" : $"Beat{roundIndex + 1}";
        var other = receiver.Other();
        var third = roundIndex == 2;
        var half = CardinalMath.Zh(safeHalf);
        if (actualLineOwner == receiver)
        {
            if (down) return Bad($"预定接手者 {receiver.Label()} 仍有 SID 3619：不能吃下一刀；等真实状态消失，不能猜持续时间", "ReceiverStillDown");
            var recv = new LongNightsRole(receiver, PariLineAction.HoldInPlace, true, false, true,
                "暗线已在实际持有人身上且你没有 3619：维持，确认本轮 45475 命中后才记一刀",
                third ? $"第三刀：你是本刀预定接手者，线已在你身上；在{half}半场内侧核对线端并维持，实际受击前不换手、不移动去外侧" : "先看当前 3619 与实际持线；重复 84、断线重现不额外加刀");
            var yield = new LongNightsRole(other, PariLineAction.YieldOuter, false, true, false,
                $"你是上一刀受击者：在{half}半场外侧让线，不要因留在同半场再次接线；端点真正变化才确认交接",
                third ? "第三刀：让线人是上一刀实际受击者，不是本刀接手者；你退外侧让出首领到持线者的线" : "按实际端点与受击者判断，不凭同半场就接线");
            return Ready(receiver, firstHolder, confirmedHits, previous, owner, down, stage, safeHalf, recv, yield, third);
        }
        if (down) return Bad($"预定接手者 {receiver.Label()} 仍有 SID 3619，尚不能截线；等状态实际消失", "ReceiverStillDown");
        var intercept = new LongNightsRole(receiver, PariLineAction.InterceptFromInside, true, false, true,
            $"新 84 线还在 {other.Label()} 身上：在{half}安全半场内进入首领与持线者之间，从内侧截到自己；端点变成自己并命中才算接成",
            third ? $"第三刀：你是本刀预定接手者，在内侧核对并截线；上一刀受击者 {other.Label()} 在外侧让线" : "先看当前 3619 与实际持线；端点真正变化才确认交接");
        var give = new LongNightsRole(other, PariLineAction.YieldOuter, false, true, false,
            $"你是当前持线人（上一刀受击者）：在本次{half}半场外侧让线，向外让出首领到自己的线，交接后不要走回线上",
            third ? $"第三刀：你是上一刀实际受击者，在外侧让线；不要留在内侧抢线，让预定接手者 {receiver.Label()} 截线" : "按实际端点与受击者判断，不凭同半场就接线");
        return Ready(receiver, firstHolder, confirmedHits, previous, owner, down, stage, safeHalf, intercept, give, third);
    }

    private static PariLongNightsRoles Ready(DuoSlot receiver, DuoSlot firstHolder, int hits, DuoSlot previous,
        DuoSlot owner, bool down, string stage, Cardinal safeHalf, LongNightsRole recv, LongNightsRole other, bool third)
    {
        var one = receiver == DuoSlot.One ? recv : other;
        var two = receiver == DuoSlot.Two ? recv : other;
        return new(PlanState.Ready, stage, "", firstHolder, hits, receiver, previous, owner, down, one, two);
    }

    public static RolePlan ToRolePlan(this PariLongNightsRoles roles, BossProfile boss, Cardinal safeHalf)
    {
        if (!roles.IsReady) return RolePlan.Blocked(MechanicId, roles.Stage, roles.Reason);
        var one = new RoleDirective(DuoSlot.One, roles.One.Text, roles.One.Detail);
        var two = new RoleDirective(DuoSlot.Two, roles.Two.Text, roles.Two.Detail);
        var third = roles.Stage == "ThirdHoldOver";
        return RolePlan.Ready(MechanicId, roles.Stage,
            $"首持人={roles.FirstHolder.Label()}，预定顺序四刀交替；已确认实际受击 {roles.ConfirmedHits} 刀；半场 {safeHalf}。" +
            (third ? $"第三刀：本刀预定接手者={roles.ExpectedReceiver.Label()} 在内侧核对/截线；上一刀实际受击者={roles.PreviousHitSlot.Label()} 在外侧让线。" : ""),
            one, two);
    }
}
