namespace DeepReadDuo.Core;

/// <summary>纯本地运行闸门。授权只属于一次观察会话，不携带任何联机状态。</summary>
public enum RunPhase { Stopped, Observing, Authorized }

public enum RunCapability { Movement, Rotation }

public sealed record RunLease(RunCapability Capability, long Generation, string Purpose, long IssuedAtMs,
    long SessionEpoch = 0, long CapabilityEpoch = 0);

public sealed class RunGate
{
    private readonly Func<long> _clockMs;
    private bool _movement;
    private bool _rotation;
    private long _movementEpoch;
    private long _rotationEpoch;

    public RunGate(Func<long>? clockMs = null) => _clockMs = clockMs ?? (() => Environment.TickCount64);

    public RunPhase Phase { get; private set; } = RunPhase.Stopped;
    /// <summary>一次观察会话的代号；只有停止、重开观察或整次运行失效时才变化。</summary>
    public long SessionEpoch { get; private set; }
    public long CapabilityEpoch(RunCapability capability) => capability == RunCapability.Movement ? _movementEpoch : _rotationEpoch;
    public long Generation { get; private set; }
    public long LastTransitionMs { get; private set; } = -1;
    public string LastTransition { get; private set; } = "初始停止";
    public bool MovementAuthorized => Phase == RunPhase.Authorized && _movement;
    public bool RotationAuthorized => Phase == RunPhase.Authorized && _rotation;
    public bool AnyAuthorized => MovementAuthorized || RotationAuthorized;

    private void Transition(string reason)
    {
        LastTransitionMs = _clockMs();
        LastTransition = reason;
    }

    /// <summary>停止是幂等的；每次调用仍使旧代号失效，但不会产生任何动作。</summary>
    public void Stop(string reason = "本机手动停止")
    {
        Generation++;
        SessionEpoch++;
        _movement = false;
        _rotation = false;
        Phase = RunPhase.Stopped;
        Transition(reason);
    }

    public bool BeginObservation(string reason = "开始只读观察")
    {
        if (Phase != RunPhase.Stopped) return false;
        Generation++;
        SessionEpoch++;
        _movement = false;
        _rotation = false;
        Phase = RunPhase.Observing;
        Transition(reason);
        return true;
    }

    public bool Authorize(RunCapability capability, string purpose)
    {
        if (Phase == RunPhase.Stopped) return false;
        if (purpose.Length == 0) return false;
        var was = capability == RunCapability.Movement ? _movement : _rotation;
        if (was) return true;
        // 每次新增权限都换代，旧租约不能借新开关复活。
        Generation++;
        if (capability == RunCapability.Movement) _movementEpoch++; else _rotationEpoch++;
        if (capability == RunCapability.Movement) _movement = true; else _rotation = true;
        Phase = RunPhase.Authorized;
        Transition($"授权 {capability}：{purpose}");
        return true;
    }

    /// <summary>撤销单项权限也会换代，调用方必须重新领取租约。</summary>
    public bool Revoke(RunCapability capability, string reason)
    {
        var was = capability == RunCapability.Movement ? _movement : _rotation;
        if (!was) return false;
        Generation++;
        if (capability == RunCapability.Movement) _movementEpoch++; else _rotationEpoch++;
        if (capability == RunCapability.Movement) _movement = false; else _rotation = false;
        Phase = (_movement || _rotation) ? RunPhase.Authorized : RunPhase.Observing;
        Transition($"撤销 {capability}：{reason}");
        return true;
    }

    /// <summary>死亡、换首领、失明、团灭等使本次授权失效，但保留只读观察。</summary>
    public bool InvalidateForRun(string reason)
    {
        if (Phase == RunPhase.Stopped) return false;
        Generation++;
        SessionEpoch++;
        _movement = false;
        _rotation = false;
        Phase = RunPhase.Observing;
        Transition("本次运行授权失效：" + reason);
        return true;
    }

    public RunLease? TryAcquire(RunCapability capability, string purpose)
    {
        if (!Allows(capability)) return null;
        return new RunLease(capability, Generation, purpose, _clockMs(), SessionEpoch, CapabilityEpoch(capability));
    }

    public bool Allows(RunCapability capability) =>
        Phase == RunPhase.Authorized && (capability == RunCapability.Movement ? _movement : _rotation);

    public bool Validate(RunLease? lease)
    {
        if (lease == null || Phase != RunPhase.Authorized || lease.SessionEpoch != SessionEpoch ||
            lease.CapabilityEpoch != CapabilityEpoch(lease.Capability)) return false;
        return lease.Capability == RunCapability.Movement ? _movement : _rotation;
    }
}
