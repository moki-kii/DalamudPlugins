using Dalamud.Plugin;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 内置核心的宿主边界。默认完全禁用；显式开启自动战斗或手动初始化探测后才延迟加载随包核心。
/// 即使求值成功，这里也只保留脱敏候选读数：没有派发方法、没有 ActionManager 引用、没有输出租约。
/// </summary>
public sealed class RotationHost : IDisposable
{
    private readonly Plugin _plugin;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly RotationCoreAdapter _adapter = new();
    internal RotationCoreAdapter Adapter => _adapter;
    internal bool AttachBattle() => !_disposed && (_adapter.Attached || _adapter.TryAttach(_pluginInterface,_plugin));
    private readonly RotationProbeSession _probe = new();
    private bool _disposed;

    /// <summary>只读核心实例是否已创建；不代表允许派发。</summary>
    public bool Available => _adapter.Attached;
    /// <summary>v0.12 不提供任何自动派发授权。保留属性供既有只读调用方使用。</summary>
    public bool Authorized => false;
    public RotationProbeState ProbeState { get; private set; } = RotationProbeState.Disabled;
    public string ProbeStatus { get; private set; } = "只读核心探测未开启；不加载、不调用 RotationCore。";
    public string ProbeDetail { get; private set; } = "";
    public CoreProbeReading? LastReading { get; private set; }
    /// <summary>仅供独立执行边界同帧验权的原始结果；最多保留 200ms，永不进入日志或面板。</summary>
    public CoreEvaluation? PendingEvaluation { get; private set; }
    private long _pendingUntilMs;
    public string Status => "内置 RSR 只读探测：" + ProbeStatus + "（未派发）";
    public uint LastAction => LastReading?.UsableCandidate == true ? LastReading.Action : 0;
    public uint LastCandidate => LastReading?.Action ?? 0;
    public string LastBlockReason => ProbeStatus;

    public RotationHost(Plugin plugin, IDalamudPluginInterface pluginInterface)
    {
        _plugin = plugin;
        _pluginInterface = pluginInterface;
    }

    /// <summary>仅由用户点击按钮调用；要求开关已开启且当前处于本地观察，不在构造/加载时隐式调用。</summary>
    public bool InitializeProbe()
    {
        if (_disposed) return false;
        if (!_plugin.Configuration.EnableReadOnlyCoreProbe)
        {
            ProbeState = RotationProbeState.Disabled;
            ProbeStatus = "只读核心探测未开启；不加载、不调用 RotationCore。";
            return false;
        }
        if (_plugin.Coordinator is not { IsObserving: true })
        {
            ProbeState = RotationProbeState.NotObserving;
            ProbeStatus = "请先开始本地观察，再手动初始化只读核心；未加载。";
            return false;
        }
        if (_adapter.Attached) return true;
        _probe.Forget();
        LastReading = null;
        PendingEvaluation = null;
        ProbeDetail = "";
        if (_adapter.TryAttach(_pluginInterface, _plugin))
        {
            ProbeState = RotationProbeState.CoreNotAttached;
            ProbeStatus = "只读核心实例已手动创建；等待安全条件齐备后才调用 Decide。";
            return true;
        }
        ProbeState = RotationProbeState.Faulted;
        ProbeStatus = "核心只读初始化失败，实例未保留；未派发任何动作。";
        ProbeDetail = _adapter.LastError;
        return false;
    }

    /// <summary>
    /// 每帧由 Coordinator 调用。任何不满足条件的帧都不会进入核心求值；
    /// 曾求值后目标失效、实例切换或原生停手时先重置核心状态，再次求值必须为同一已识别首领重新绑定。
    /// </summary>
    public void UpdateProbe(bool enabled, bool observing, bool bossConfirmed, bool targetValid, bool duoReady,
        NativeOutputAssessment native, ulong targetObjectId, ulong localObjectId, ulong targetEntityId, BossKey? targetProfile)
    {
        if (_disposed) return;
        if (PendingEvaluation != null && Environment.TickCount64 > _pendingUntilMs) PendingEvaluation = null;
        if (!enabled)
        {
            DisableProbe();
            return;
        }
        var gate = _probe.Step(enabled, observing, _adapter.Attached, bossConfirmed, targetValid, duoReady, native,
            targetProfile, targetObjectId, targetEntityId);
        if (gate.Action == RotationProbeGateAction.Evaluate)
        {
            var evaluation = _adapter.EvaluateOnce(targetObjectId, localObjectId);
            if (evaluation == null)
            {
                _probe.Forget();
                LastReading = null;
                PendingEvaluation = null;
                ProbeState = RotationProbeState.Faulted;
                ProbeStatus = "核心只读求值异常；已释放实例，等待手动重试；未派发。";
                ProbeDetail = string.IsNullOrEmpty(_adapter.LastError) ? "核心未返回读数" : _adapter.LastError;
                return;
            }
            var reading = evaluation.Reading;
            if (reading.TargetKind == CoreCandidateTarget.Rejected)
            {
                _probe.Forget();
                _adapter.Detach();
                LastReading = null;
                PendingEvaluation = null;
                ProbeState = RotationProbeState.Faulted;
                ProbeStatus = "核心返回了未授权目标归属的候选；已释放只读实例，等待手动重试；未派发。";
                ProbeDetail = string.IsNullOrEmpty(_adapter.LastError) ? "" : _adapter.LastError;
                return;
            }
            _probe.MarkSampled();
            LastReading = reading;
            PendingEvaluation = reading.Action != 0 ? evaluation : null;
            _pendingUntilMs = Environment.TickCount64 + 200;
            ProbeDetail = "";
            ProbeState = RotationProbeState.Sample;
            ProbeStatus = reading.Action == 0
                ? "核心本次没有返回可执行候选（这只读求值，不派发）。"
                : "核心本次返回候选读数；仅用于观察与排障，未派发。";
            return;
        }

        LastReading = null;
        PendingEvaluation = null;
        if (gate.Action == RotationProbeGateAction.ResetCore)
        {
            if (!_adapter.Reset())
            {
                _probe.Forget();
                ProbeState = RotationProbeState.Faulted;
                ProbeStatus = "核心只读重置异常；实例已释放，等待手动重试；未派发。";
                ProbeDetail = _adapter.LastError;
                return;
            }
            ProbeDetail = "";
        }
        ProbeState = gate.State;
        ProbeStatus = gate.Reason;
    }

    /// <summary>停止观察时清除上游内存态。只有已经手动创建的实例才会被回调。</summary>
    public void SuspendProbe()
    {
        _probe.Forget();
        LastReading = null;
        PendingEvaluation = null;
        if (_adapter.Attached && !_adapter.Reset())
        {
            ProbeState = RotationProbeState.Faulted;
            ProbeStatus = "核心只读重置异常；实例已释放，等待手动重试；未派发。";
            ProbeDetail = _adapter.LastError;
        }
        else if (_plugin.Configuration.EnableReadOnlyCoreProbe)
        {
            ProbeState = RotationProbeState.NotObserving;
            ProbeStatus = "尚未开始观察；不调用 RotationCore。";
            ProbeDetail = "";
        }
    }

    /// <summary>由人工释放当前只读实例，保留实验开关供下次观察手动重新初始化。</summary>
    public void ReleaseProbe()
    {
        _probe.Forget();
        LastReading = null;
        PendingEvaluation = null;
        if (_adapter.Attached) _adapter.Detach();
        ProbeDetail = "";
        ProbeState = RotationProbeState.CoreNotAttached;
        ProbeStatus = "只读核心实例已释放；不会隐式重新加载。";
    }

    /// <summary>用户关闭实验开关时立即释放实例，不等待下一帧。</summary>
    public void DisableProbe()
    {
        _probe.Forget();
        if (_adapter.Attached) _adapter.Detach();
        LastReading = null;
        PendingEvaluation = null;
        ProbeDetail = "";
        ProbeState = RotationProbeState.Disabled;
        ProbeStatus = "只读核心探测未开启；不加载、不调用 RotationCore。";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _probe.Forget();
        LastReading = null;
        PendingEvaluation = null;
        _adapter.Dispose();
    }
}
