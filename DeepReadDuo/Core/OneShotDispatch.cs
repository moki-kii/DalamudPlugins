namespace DeepReadDuo.Core;

/// <summary>核心求值的原始结果只留在内存边界；脱敏副本供面板使用。本类型没有任何游戏写入能力。</summary>
public sealed record CoreEvaluation(uint Action, ulong TargetObjectId, CoreCandidateTarget TargetKind, CoreProbeReading Reading);

public sealed record DispatchTicket(
    long SessionEpoch, long CapabilityEpoch, RunCapability Capability, long Frame, long Sequence,
    uint Action, ulong TargetObjectId, long IssuedAtMs, long ExpiresAtMs);

/// <summary>
/// 独立执行器验权用的单次许可：会话、能力代、帧、动作、目标、TTL 全部相等才可消费一次。
/// 本类不派发；调用方仍需 RunGate/Sandbox 的最终验证。
/// </summary>
public sealed class OneShotDispatchLedger
{
    private readonly HashSet<long> _consumed = new();
    private long _sequence;

    public DispatchTicket Issue(RunGate gate, RunLease? lease, long frame, uint action, ulong targetObjectId,
        long nowMs, long ttlMs)
    {
        if (lease == null || !gate.Validate(lease) || action == 0 || targetObjectId == 0 || ttlMs <= 0)
            throw new InvalidOperationException("无可用的当前授权");
        return new DispatchTicket(gate.SessionEpoch, gate.CapabilityEpoch(lease.Capability), lease.Capability,
            frame, ++_sequence, action, targetObjectId, nowMs, nowMs + ttlMs);
    }

    public bool TryConsume(DispatchTicket? ticket, RunGate gate, long frame, long nowMs,
        RunCapability capability, uint action, ulong targetObjectId)
    {
        if (ticket == null || ticket.Capability != capability || ticket.Action != action ||
            ticket.TargetObjectId != targetObjectId || ticket.Frame != frame) return false;
        if (nowMs < ticket.IssuedAtMs || nowMs > ticket.ExpiresAtMs) return false;
        if (ticket.SessionEpoch != gate.SessionEpoch || ticket.CapabilityEpoch != gate.CapabilityEpoch(capability)) return false;
        if (!gate.Allows(capability)) return false;
        return _consumed.Add(ticket.Sequence);
    }
}
