using Dalamud.Plugin;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

internal sealed class ExternalAutomation
{
    private readonly BossModControlLease boss;
    private readonly AutomationPause actions, navigation, plans;
    private readonly PresetPause preset;
    public AeAssistPause Ae { get; }
    public AeMovementBridge AeControl { get; }
    private readonly Func<string> stopRsr;
    private readonly Action<string> notify;
    private bool rsrStopped;
    private long next;
    private PauseScope last;
    public string Status { get; private set; } = "";

    public ExternalAutomation(IDalamudPluginInterface pi, BossModControlLease control, Action<string> notice)
    {
        AeControl=new(pi);
        var aeActive=pi.GetIpcSubscriber<bool>("AEAssist4.AutorotationActive");
        var aeNoCast=pi.GetIpcSubscriber<float,object>("AEAssist4.TriggerNoCasting");
        Ae=new(()=>aeActive.HasFunction ? aeActive.InvokeFunc() : null,seconds=>
        {
            if (!aeNoCast.HasAction) return false;
            aeNoCast.InvokeAction(seconds);
            return true;
        });
        boss=control;
        notify=notice;
        actions=new(()=>boss.TryReadActionsForbidden(out var value) ? value : null,
                    value=>boss.TryWriteActionsForbidden(value));

        var allowed=pi.GetIpcSubscriber<bool>("vnavmesh.Path.GetMovementAllowed");
        var allow=pi.GetIpcSubscriber<bool,object>("vnavmesh.Path.SetMovementAllowed");
        var allowFunc=pi.GetIpcSubscriber<bool,bool>("vnavmesh.Path.SetMovementAllowed");
        navigation=new(()=>allowed.HasFunction && (allow.HasAction || allowFunc.HasFunction) ? !allowed.InvokeFunc() : null,
            pause=> { if (allow.HasAction) allow.InvokeAction(!pause); else allowFunc.InvokeFunc(!pause); });

        var current=pi.GetIpcSubscriber<string>("BossMod.AI.GetPreset");
        var select=pi.GetIpcSubscriber<string,object>("BossMod.AI.SetPreset");
        preset=new(()=>current.HasFunction && select.HasAction ? current.InvokeFunc() ?? "" : null,
            name=>select.InvokeAction(name));
        var disabled=pi.GetIpcSubscriber<bool>("BossMod.Presets.GetForceDisabled");
        var disable=pi.GetIpcSubscriber<bool>("BossMod.Presets.SetForceDisabled");
        var clear=pi.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
        plans=new(()=>disabled.HasFunction && disable.HasFunction && clear.HasFunction && current.HasFunction &&
                       string.IsNullOrEmpty(current.InvokeFunc()) ? disabled.InvokeFunc() : null,
            pause=> { if (pause) disable.InvokeFunc(); else clear.InvokeFunc(); });

        // External RotationSolver only. The bundled combat adapter does not publish these IPCs.
        var rsr=pi.GetIpcSubscriber<bool>("RotationSolverReborn.AutorotationActive");
        var mode=pi.GetIpcSubscriber<string,object>("RotationSolverReborn.ChangeOperatingMode");
        stopRsr=()=>
        {
            if (!rsr.HasFunction || !rsr.InvokeFunc()) return "";
            if (!mode.HasAction) return "外置 RSR 无停用接口";
            mode.InvokeAction("Off");
            rsrStopped=true;
            return rsr.InvokeFunc() ? "外置 RSR 停用待确认" : "";
        };
    }

    public void Sync(PauseScope scope,bool stopRotation=false)
    {
        long now=Environment.TickCount64;
        if (last==scope && now<next) return;
        last=scope; next=now+500;
        if (scope==default && !boss.IsMovementCaptured && !actions.Owned && !plans.Owned &&
            !navigation.Owned && !preset.Owned && !rsrStopped) { Status=""; return; }
        var parts=new List<string>();
        if (scope.Movement)
        {
            if (boss.IsMovementControlAvailable)
                parts.Add(boss.TrySetMovementPaused(true,captureOnlyOnChange:true) ? "BossMod 移动暂停" : "BossMod 移动未确认");
        }
        else if (boss.IsMovementCaptured && !boss.RestoreMovement() && boss.IsMovementCaptured)
            parts.Add("BossMod 移动待恢复");
        if (!navigation.Sync(scope.Movement)) parts.Add("vnavmesh 设置未确认");
        else if (scope.Movement && navigation.Current==true) parts.Add("vnavmesh 暂停");

        if (!actions.Sync(scope.Combat)) parts.Add("BossMod 动作设置未确认");
        else if (scope.Combat && actions.Current==true) parts.Add("BossMod AI 动作暂停");
        // ClearActive also clears the selected preset. Release plan suspension before restoring the preset.
        if (scope.Combat && !preset.Sync(true)) parts.Add("BossMod 预设暂停失败");
        if (!plans.Sync(scope.Combat)) parts.Add("BossMod 计划设置未确认");
        if (!scope.Combat && !preset.Sync(false)) parts.Add("BossMod 预设待恢复");
        if (scope.Combat && stopRotation)
        {
            try
            {
                var warning=stopRsr();
                if (warning.Length>0) parts.Add(warning);
                else if (rsrStopped) parts.Add("外置 RSR 已关");
            }
            catch { parts.Add("外置 RSR 停用未确认"); }
        }
        else if (rsrStopped)
        {
            rsrStopped=false;
            notify("外置 RSR 的原模式无法读取，已保持关闭。需要时请手动恢复。");
        }
        Status=string.Join(" · ",parts);
    }

    public void Release() { AeControl.Release(); Ae.Sync(false,0); next=0; Sync(default); }
}
