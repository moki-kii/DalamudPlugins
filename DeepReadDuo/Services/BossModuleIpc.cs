using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

/// <summary>
/// 只订阅 BossMod 的两个只读时间线端点、八个公开只读原生信号和公开 AI.NaviTargetPos 只读端点。
/// 不订阅任何写作端点、不反射 BossMod 内部对象。导航点只留在内存，不写日志或对端。
/// 每次读取失败都返回 Ok=false，由调用方丢弃上一帧成功值。
/// </summary>
public sealed class BossModuleIpc
{
    private readonly ICallGateSubscriber<bool> _hasActive;
    private readonly ICallGateSubscriber<string?> _moduleType;
    private readonly ICallGateSubscriber<bool> _cancelMechanic;
    private readonly ICallGateSubscriber<bool> _cancelOther;
    private readonly ICallGateSubscriber<bool> _aiCancelMechanic;
    private readonly ICallGateSubscriber<bool> _aiCancelOther;
    private readonly ICallGateSubscriber<bool> _nonManualQueue;
    private readonly ICallGateSubscriber<bool> _forcedMovementOrHold;
    private readonly ICallGateSubscriber<bool> _moveRequested;
    private readonly ICallGateSubscriber<bool> _navigating;
    private readonly ICallGateSubscriber<Vector3?> _naviTargetPos;

    private readonly ICallGateSubscriber<bool> _knockback, _drawIn, _march;
    public DisplacementGuard ReadGuard() => new(Blocking(_knockback), Blocking(_drawIn), Blocking(_march));
    private static bool? Blocking(ICallGateSubscriber<bool> ipc)
    {
        try { return ipc.HasFunction ? ipc.InvokeFunc() : null; }
        catch { return null; }
    }

    public BossModuleIpc(IDalamudPluginInterface pluginInterface)
    {
        _knockback = pluginInterface.GetIpcSubscriber<bool>("Unshaken.IsKnockbackBlocking");
        _drawIn = pluginInterface.GetIpcSubscriber<bool>("Unshaken.IsDrawInBlocking");
        _march = pluginInterface.GetIpcSubscriber<bool>("Unshaken.IsForcedMovementBlocking");
        _hasActive = pluginInterface.GetIpcSubscriber<bool>("BossMod.HasActiveModule");
        _moduleType = pluginInterface.GetIpcSubscriber<string?>("BossMod.ActiveModuleType");
        _cancelMechanic = pluginInterface.GetIpcSubscriber<bool>("BossMod.Hints.ForceCancelCastMechanic");
        _cancelOther = pluginInterface.GetIpcSubscriber<bool>("BossMod.Hints.ForceCancelCastOther");
        _aiCancelMechanic = pluginInterface.GetIpcSubscriber<bool>("BossMod.Hints.ForceCancelCastMechanicAI");
        _aiCancelOther = pluginInterface.GetIpcSubscriber<bool>("BossMod.Hints.ForceCancelCastOtherAI");
        _nonManualQueue = pluginInterface.GetIpcSubscriber<bool>("BossMod.Rotation.ActionQueue.HasEntries");
        _forcedMovementOrHold = pluginInterface.GetIpcSubscriber<bool>("BossMod.Movement.IsMoving");
        _moveRequested = pluginInterface.GetIpcSubscriber<bool>("BossMod.Movement.IsMoveRequested");
        _navigating = pluginInterface.GetIpcSubscriber<bool>("BossMod.AI.IsNavigating");
        _naviTargetPos = pluginInterface.GetIpcSubscriber<Vector3?>("BossMod.AI.NaviTargetPos");
    }

    public BossModuleReading Read()
    {
        try
        {
            var active = _hasActive.InvokeFunc();
            var type = _moduleType.InvokeFunc();
            return new BossModuleReading(true, active, type, "");
        }
        catch (Exception ex)
        {
            return new BossModuleReading(false, false, null, ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>
    /// 每个信号独立读取；异常/未提供者记为 null，不沿用上帧值，不把失败当 false。
    /// 这些是 BossMod 7.5.8.19 已核对的公开端点，非手动队列只覆盖 BossMod 的第一组行动队列。
    /// </summary>
    public NativeOutputSignals ReadNativeOutputSignals()
    {
        static bool? One(ICallGateSubscriber<bool> subscriber)
        {
            try { return subscriber.InvokeFunc(); }
            catch { return null; }
        }
        return new NativeOutputSignals(
            One(_cancelMechanic), One(_cancelOther), One(_aiCancelMechanic), One(_aiCancelOther),
            One(_nonManualQueue), One(_forcedMovementOrHold), One(_moveRequested), One(_navigating));
    }

    /// <summary>
    /// 只读取 BossMod 公开 AI.NaviTargetPos。异常、非有限值都记为本次未读到并丢弃旧基线；
    /// 返回 null 才表示端点明确报告当前没有原生导航点。不写目的地、不调用寻路。
    /// </summary>
    public NativeNavigationSample ReadNativeNavigation(Planar? localPosition)
    {
        try
        {
            var raw = _naviTargetPos.InvokeFunc();
            if (raw is not { } destination) return new NativeNavigationSample(true, null, localPosition);
            if (!float.IsFinite(destination.X) || !float.IsFinite(destination.Z))
                return new NativeNavigationSample(false, null, localPosition, "原生导航点包含非有限数值");
            return new NativeNavigationSample(true, new Planar(destination.X, destination.Z), localPosition);
        }
        catch (Exception ex)
        {
            return new NativeNavigationSample(false, null, localPosition, ex.GetType().Name + ": " + ex.Message);
        }
    }
}

public sealed record BossModuleReading(bool Ok, bool Active, string? Type, string Error);
