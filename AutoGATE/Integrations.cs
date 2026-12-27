using System.Numerics;
using Dalamud.Plugin;

namespace AutoGATE;

internal sealed class Travel(IDalamudPluginInterface pi, Diagnostics trace)
{
    private CancellationTokenSource? search;
    private Task<List<Vector3>>? pending;
    private Vector3 destination;
    private bool owned;
    private long retry;
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> running = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> ready = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> planning = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> allowed = pi.GetIpcSubscriber<bool>("vnavmesh.Path.GetMovementAllowed");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<List<Vector3>> waypoints = pi.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints");
    private Vector3? trialEnd;
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<List<Vector3>, bool, object> move = pi.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<object> stop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<Vector3,Vector3,bool,CancellationToken,Task<List<Vector3>>> find =
        pi.GetIpcSubscriber<Vector3,Vector3,bool,CancellationToken,Task<List<Vector3>>>("vnavmesh.Nav.PathfindCancelable");

    public bool Available => running.HasFunction && ready.HasFunction && move.HasAction && stop.HasAction && find.HasFunction;

    private int ownedCount;
    private long pendingSince;
    private Vector3 pendingOrigin;
    public string BeginTrial(Vector3 end,bool directManual=false)=>BeginPath([end],directManual);
    public string BeginPath(List<Vector3> path,bool directManual=false)
    {
        if(path.Count==0 || path.Any(p=>!float.IsFinite(p.LengthSquared())))return "无有效路径";
        var end=path[^1];
        if (owned || pending != null) return "已有导航任务";
        if (!running.HasFunction || !ready.HasFunction || !move.HasAction || !stop.HasAction ||
            !planning.HasFunction || !allowed.HasFunction || !waypoints.HasFunction)
        {
            trace.Event("TRIAL_IPC", $"running={running.HasFunction} ready={ready.HasFunction} move={move.HasAction} stop={stop.HasAction} planning={planning.HasFunction} allowed={allowed.HasFunction} waypoints={waypoints.HasFunction}");
            return "vnavmesh 移动接口不完整";
        }
        // A manually verified straight segment does not use Nav.Pathfind.
        if (!ready.InvokeFunc())
        {
            if(!directManual || path.Count!=1)return "vnavmesh 地图未就绪";
            trace.Event("TRIAL_DIRECT","手动单段移动，地图网格尚未就绪");
        }
        if (running.InvokeFunc() || planning.InvokeFunc()) return "vnavmesh 正在移动或寻路";
        if (!allowed.InvokeFunc()) return "vnavmesh 已禁止移动";
        trialEnd = end;
        owned = true;
        ownedCount=path.Count;
        try { move.InvokeAction(path,false); }
        catch(Exception ex)
        {
            trace.Failure("Trial.Move",ex);
            Stop();
            return "vnavmesh 未接受移动请求";
        }
        return "";
    }

    public bool OnTrialRoute()=>RemainingWaypoints()>0;
    public int RemainingWaypoints()
    {
        if (!owned || trialEnd == null || !running.HasFunction || !running.InvokeFunc() || !waypoints.HasFunction)
            return 0;
        var points = waypoints.InvokeFunc();
        return LeapPath.OwnsPath(points,trialEnd.Value,ownedCount) ? points!.Count : 0;
    }

    public string Go(Vector3 from, Vector3 to, bool direct)
    {
        trace.State("NAV", $"direct={direct} owned={owned} pending={pending != null}", 5,
            $" distance={Vector3.Distance(from,to):F2} dest={to:F2}");
        if (!Available || !planning.HasFunction || !allowed.HasFunction || !waypoints.HasFunction)
        { Stop();return "等待 vnavmesh"; }
        if(!allowed.InvokeFunc()){Stop();return "vnavmesh 已禁止移动";}
        if (Vector3.DistanceSquared(destination, to) > 1) { Stop(); destination = to; }
        if (running.InvokeFunc() || pending==null && planning.InvokeFunc())
        {
            if(owned && OnTrialRoute())return "移动中";
            Stop();
            return "等待其他导航结束";
        }
        owned=false;trialEnd=null;
        if (!ready.InvokeFunc()) return "等待地图就绪";
        if (pending is not null)
        {
            if(Environment.TickCount64-pendingSince>12000 || Vector3.DistanceSquared(from,pendingOrigin)>9)
            {
                trace.Event("NAV_RETRY","寻路超时或角色已离开起点");
                Stop();retry=Environment.TickCount64+250;return "重新定位";
            }
            if (!pending.IsCompleted) return "计算路线";
            var task = pending;
            pending = null;
            search?.Dispose();
            search = null;
            if (!task.IsCompletedSuccessfully || task.Result is not { Count: > 0 } path)
            {
                if (task.Exception != null) trace.Failure("Nav.Pathfind", task.Exception);
                trace.Event("NAV", $"path unavailable status={task.Status}");
                return "未找到路线，稍后重试";
            }
            trace.Event("NAV", $"MoveTo points={path.Count} final={path[^1]:F2}");
            var reason=BeginPath(path);
            if(reason!="")return reason;
        }
        else if (Environment.TickCount64 >= retry)
        {
            retry = Environment.TickCount64 + (direct ? 800 : 3500);
            if (direct)
            {
                var reason=BeginTrial(to);
                if(reason!="")return reason;
            }
            else
            {
                search = new CancellationTokenSource();
                pendingSince=Environment.TickCount64;pendingOrigin=from;
                pending = find.InvokeFunc(from, to, false, search.Token);
                _ = pending.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        return "前往目标";
    }

    public void Stop()
    {
        if (pending != null) trace.Event("NAV", "取消寻路");
        pending = null;
        search?.Cancel();
        search?.Dispose();
        search = null;
        if (!owned) return;
        if (trialEnd != null)
        {
            try
            {
                if (stop.HasAction && OnTrialRoute()) stop.InvokeAction();
            }
            finally { trialEnd = null; owned = false; }
            return;
        }
        owned = false;
        trace.Event("NAV","未确认路径归属，保留现有移动");
    }
}

internal sealed class Reborn(IDalamudPluginInterface pi, Diagnostics trace)
{
    // BossModReborn 7.5.8.35 registers its IPC under BossMod.
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string> get = pi.GetIpcSubscriber<string>("BossMod.Presets.GetActive");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string,bool> set = pi.GetIpcSubscriber<string,bool>("BossMod.Presets.SetActive");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> clear = pi.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
    private readonly PresetLease lease = new();
    public bool Available => get.HasFunction && set.HasFunction && clear.HasFunction;
    public bool Apply(string preset)
    {
        if (!Available) { trace.Event("BOSS", "IPC 不可用"); return false; }
        var current = get.InvokeFunc();
        var wasActive = lease.Active;
        var ok = lease.Apply(preset, current, name => set.InvokeFunc(name));
        if (!wasActive || !ok)
            trace.Event("BOSS", $"apply default={preset == "Movement Only"} hadPreset={!string.IsNullOrEmpty(current)} alreadySelected={current == preset} activeBefore={wasActive} ok={ok}");
        return ok;
    }

    public void Restore()
    {
        if (!lease.Active) return;
        if (!Available) throw new InvalidOperationException("BossModReborn 已断开");
        var action = "keep";
        if (!lease.Restore(get.InvokeFunc(), name =>
            {
                action = string.IsNullOrEmpty(name) ? "clear" : "restore";
                return string.IsNullOrEmpty(name) ? clear.InvokeFunc() : set.InvokeFunc(name);
            }))
            throw new InvalidOperationException("原预设恢复失败");
        trace.Event("BOSS", $"exit action={action} ok=true");
    }
}
