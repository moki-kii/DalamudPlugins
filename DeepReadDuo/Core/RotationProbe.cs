namespace DeepReadDuo.Core;

/// <summary>只读核心探测的阶段。Sample 只表示成功取得一次候选读数，不表示已授权派发。</summary>
public enum RotationProbeState
{
    Disabled,
    NotObserving,
    CoreNotAttached,
    WaitingForTarget,
    HeldByNative,
    Sample,
    Faulted,
}

public enum CoreCandidateTarget
{
    None,
    CurrentBoss,
    LocalPlayer,
    Rejected,
}

public sealed record RotationProbeDecision(RotationProbeState State, string Reason, bool ShouldSample);

/// <summary>宿主对只读核心实例进行的一次状态转换；ResetCore 只是清理上游内存态，不是派发。</summary>
public enum RotationProbeGateAction
{
    None,
    Evaluate,
    ResetCore,
}

public sealed record RotationProbeGateDecision(RotationProbeState State, string Reason, RotationProbeGateAction Action);

/// <summary>
/// 只读求值的会话门闩。一次采样绑定到同一位已识别首领的模块、GameObjectId 与 EntityId；
/// 目标失效、切换身份、退出观察、原生停手或双人不完整时，清除绑定并要求宿主重置核心内存态。
/// 只有实际进入过 Decide 的实例才需要重置；某一帧没有采样并不代表上一帧的核心状态自动消失。
/// 这个类不保存坐标、不访问游戏对象、不派发动作，也不表示实机目标语义已经验证。
/// </summary>
public sealed class RotationProbeSession
{
    private bool _bound;
    private BossKey _boundProfile;
    private ulong _boundObjectId;
    private ulong _boundEntityId;
    private bool _mayHoldCoreState;

    public bool HasBoundTarget => _bound;
    public bool CoreMayHoldState => _mayHoldCoreState;

    /// <summary>手动释放/关闭开关时清除全部本地会话信息；不代替适配器的 Reset/Dispose。</summary>
    public void Forget()
    {
        _bound = false;
        _boundProfile = default;
        _boundObjectId = 0;
        _boundEntityId = 0;
        _mayHoldCoreState = false;
    }

    /// <summary>一次 Decide 已返回读数（包括零动作或主动角色目标）后调用，之后失去资格必须重置。</summary>
    public void MarkSampled() => _mayHoldCoreState = true;

    public RotationProbeGateDecision Step(bool enabled, bool observing, bool attached, bool bossConfirmed,
        bool targetValid, bool duoReady, NativeOutputAssessment? native,
        BossKey? targetProfile, ulong targetObjectId, ulong targetEntityId)
    {
        var decision = RotationProbePolicy.Evaluate(enabled, observing, attached, bossConfirmed, targetValid, duoReady, native);
        if (!decision.ShouldSample)
        {
            // 禁用由 DisableProbe 走 Detach；未观察/未附加时适配器本就没有实例或已由 SuspendProbe 清理。
            var mustReset = attached && _mayHoldCoreState &&
                decision.State is not (RotationProbeState.Disabled or RotationProbeState.CoreNotAttached);
            Forget();
            return new(decision.State, decision.Reason, mustReset ? RotationProbeGateAction.ResetCore : RotationProbeGateAction.None);
        }

        // 即使上层布尔值齐备，也必须有明确的已识别首领、非零对象身份和非零实例身份才能绑定。
        if (targetProfile == null || targetObjectId == 0 || targetEntityId == 0)
        {
            var mustReset = _mayHoldCoreState;
            Forget();
            return new(RotationProbeState.WaitingForTarget,
                "首领或目标身份不完整（缺模块/对象/实例号）；不调用核心并清除旧对象绑定。", mustReset ? RotationProbeGateAction.ResetCore : RotationProbeGateAction.None);
        }

        if (_bound && (_boundProfile != targetProfile.Value || _boundObjectId != targetObjectId || _boundEntityId != targetEntityId))
        {
            var mustReset = _mayHoldCoreState;
            Forget();
            return new(RotationProbeState.WaitingForTarget,
                "只读求值绑定的首领模块或实例已变化；本轮不调用核心，下一帧仅对当前识别目标重新建立干净绑定。",
                mustReset ? RotationProbeGateAction.ResetCore : RotationProbeGateAction.None);
        }

        if (!_bound)
        {
            _bound = true;
            _boundProfile = targetProfile.Value;
            _boundObjectId = targetObjectId;
            _boundEntityId = targetEntityId;
        }
        return new(decision.State, decision.Reason, RotationProbeGateAction.Evaluate);
    }
}

/// <summary>只读探测的纯策略：仅当开关、观察、核心实例、目标、双人队和原生预检全部满足时才允许调用 Decide。</summary>
public static class RotationProbePolicy
{
    public static RotationProbeDecision Evaluate(bool enabled, bool observing, bool attached, bool bossConfirmed,
        bool targetValid, bool duoReady, NativeOutputAssessment? native)
    {
        if (!enabled) return new(RotationProbeState.Disabled, "只读核心探测未开启；不加载、不调用 RotationCore。", false);
        if (!observing) return new(RotationProbeState.NotObserving, "尚未开始观察；不调用 RotationCore。", false);
        if (!attached) return new(RotationProbeState.CoreNotAttached, "随包核心尚未手动初始化；不会隐式加载或调用。", false);
        if (!bossConfirmed) return new(RotationProbeState.WaitingForTarget, "尚未确认当前战斗目标是支持的首领；不调用核心。", false);
        if (!targetValid) return new(RotationProbeState.WaitingForTarget, "当前目标未满足存活且可选中的只读快照条件；不调用核心。", false);
        if (!duoReady) return new(RotationProbeState.WaitingForTarget, "双人队伍未就绪（需恰为两名存活且可见的队员）；不调用核心。", false);
        if (native is null || native.Verdict != NativeOutputVerdict.Clear)
            return new(RotationProbeState.HeldByNative, "BossMod 原生输出预检不是明确的 Clear；本轮不调用核心求值。", false);
        return new(RotationProbeState.Sample, "只读求值条件齐备：调用 Decide 取得候选；结果仅用于观察，不写入、不派发。", true);
    }

    /// <summary>核心返回非零动作时，目标只能指向请求的首领或本机角色；不能仅凭候选动作号就认为结果有效。</summary>
    public static CoreCandidateTarget ClassifyCandidate(uint action, ulong returnedTarget, ulong expectedTarget, ulong localObjectId)
    {
        if (action == 0) return CoreCandidateTarget.None;
        if (returnedTarget == 0) return CoreCandidateTarget.Rejected;
        if (expectedTarget != 0 && returnedTarget == expectedTarget) return CoreCandidateTarget.CurrentBoss;
        if (localObjectId != 0 && returnedTarget == localObjectId) return CoreCandidateTarget.LocalPlayer;
        return CoreCandidateTarget.Rejected;
    }
}

/// <summary>脱敏的只读求值读数；不保存目标 GameObjectId，也不包含任何派发入口。</summary>
public sealed record CoreProbeReading(
    uint Action,
    uint NextGcd,
    string Rotation,
    string Reason,
    float Remaining,
    float Ahead,
    CoreCandidateTarget TargetKind)
{
    public bool UsableCandidate => Action != 0 && TargetKind is CoreCandidateTarget.CurrentBoss or CoreCandidateTarget.LocalPlayer;
}
