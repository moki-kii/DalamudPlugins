// Adapted from RotationSolverReborn 7.5.8.25 (The CombatReborn Team).
// Host owns lifecycle, targeting, final validation and dispatch.
using Dalamud.Plugin;
using ECommons;
using ECommons.DalamudServices;
using RotationSolver.Integrations.IPC;
using RotationSolver.UI;
using RotationSolver.UI.TeachingMode.ElementSpecial;
using RotationSolver.Updaters;

namespace RotationSolver;

// Unused upstream UI references. No plugin entry point or event registration.
internal static class RotationSolverPlugin
{
    public static string Name => "DeepHoard.RotationCore";
    internal static readonly List<DrawingHighlightHotbarBase> _drawingElements = [];
    internal static IPCProvider IPCProvider => throw new NotSupportedException();
    internal static void OpenChangelog() {}
    internal static void OpenConfigWindow() {}
    internal static void OpenFirstStartTutorial() {}
    internal static void OpenStateControlWindow() {}
    internal static void OpenTicTacToe() {}
    internal static void ShowChangelogIfUpdated() {}
    internal static void ShowConfigWindow(MainWindowTab? tab = null) {}
    internal static void ShowFirstStartTutorialIfNeeded() {}
    internal static void ToggleStateControlWindow() {}
    internal static void UpdateDisplayWindow() {}
}

public sealed class RotationCore : IDisposable
{
    private bool disposed, observing;
    public static string Reason { get; private set; } = "";
    internal static bool Gate(string reason, bool result)
    {
        Reason = reason;
        return result;
    }

    public uint Candidate { get; private set; }
    public float Remaining { get; private set; }
    public float Ahead { get; private set; }
    public uint NextGcd => ActionUpdater.NextGCDAction?.AdjustedID ?? 0;
    public string Rotation => DataCenter.CurrentRotation?.GetType().Name ?? "无可用循环";

    public RotationCore(IDalamudPluginInterface pi, IDalamudPlugin host)
    {
        try
        {
            ECommonsMain.Init(pi, host, ECommons.Module.ObjectFunctions);
            Service.Config.AoEType = RotationSolver.Configuration.ConfigTypes.AoEType.Cleave;
            RotationUpdater.LoadBuiltInRotations();

        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Reset()
    {
        if (observing)
        {
            Watcher.Disable();
            observing = false;
        }
        DataCenter.State = DataCenter.IsManual = false;
        DataCenter.InCombat = false;
        ActionUpdater.ClearNextAction();
        DataCenter.ResetCombatRecords();
        DataCenter.CurrentRotation = null;
    }

    public (uint Action, ulong Target) Decide(ulong target)
    {
        Candidate = 0;
        Remaining = Ahead = 0;
        Reason = "核心不可用或目标已切换";
        if (disposed || !MajorUpdater.IsValid || DataCenter.IsPvP ||
            Svc.Targets.Target?.GameObjectId != target) return default;
        if (!observing)
        {
            Watcher.ObserveSelf();
            observing = true;
        }
        DataCenter.State = DataCenter.IsManual = true;
        ActionUpdater.UpdateCombatInfo();
        RotationUpdater.UpdateRotation();
        TargetUpdater.UpdateTargets();
        StateUpdater.UpdateState();
        RotationUpdater.UpdateRotationFrame();
        ActionUpdater.UpdateNextAction();
        Reason = "";
        Candidate = ActionUpdater.NextAction?.AdjustedID ?? 0;
        Remaining = DataCenter.DefaultGCDRemain;
        Ahead = DataCenter.CalculatedActionAhead;
        if (!ActionUpdater.CanDoAction()) return default;
        if (ActionUpdater.NextAction is not BaseAction skill || skill.TargetInfo.IsTargetArea ||
            Svc.Objects.LocalPlayer is not { } player)
        {
            Reason = "不支持的动作或角色不可用";
            return default;
        }
        var id = skill.Target.Target?.GameObjectId ?? player.GameObjectId;
        if (id != player.GameObjectId && id != target)
        {
            Reason = "循环选择了未授权目标";
            return default;
        }
        return (skill.AdjustedID, id);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { if (observing) Watcher.Disable(); }
        finally { ECommonsMain.Dispose(); }
    }
}
