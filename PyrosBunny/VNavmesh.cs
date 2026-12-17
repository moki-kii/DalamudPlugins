using System.Numerics;
using Dalamud.Plugin;
using PyrosBunny.Core;

namespace PyrosBunny;

internal sealed class VNavmesh(IDalamudPluginInterface pi, Func<bool>? providerEnabled=null) : INavmesh
{
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<Vector3, float, float, Vector3?> project =
        pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
    public Vector3? Project(Vector3 point) => project.InvokeFunc(point, 10f, 22f);
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<Vector3, float, float, Vector3?> landing =
        pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
    public Vector3? ProjectLanding(Vector3 point)
    {
        return landing.HasFunction ? landing.InvokeFunc(point,1f,1f) : Project(point);
    }
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> ready =
        pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> running =
        pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> planning =
        pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<bool> allowed =
        pi.GetIpcSubscriber<bool>("vnavmesh.Path.GetMovementAllowed");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>> find =
        pi.GetIpcSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>("vnavmesh.Nav.PathfindCancelable");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<List<Vector3>, bool, object> move =
        pi.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<List<Vector3>> waypoints =
        pi.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints");
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<object> stop =
        pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");

    public bool Available => (providerEnabled?.Invoke() ?? true) && ready.HasFunction && running.HasFunction && planning.HasFunction &&
        allowed.HasFunction && find.HasFunction && move.HasAction && waypoints.HasFunction && stop.HasAction;
    public bool Ready => ready.InvokeFunc();
    public bool Busy => running.InvokeFunc() || planning.InvokeFunc();
    public bool MovementAllowed => allowed.InvokeFunc();
    public Task<List<Vector3>> Find(Vector3 from, Vector3 to, CancellationToken token) =>
        find.InvokeFunc(from, to, false, token);
    public void Move(List<Vector3> path) => move.InvokeAction(path, false);
    public List<Vector3> Waypoints() => waypoints.InvokeFunc();
    public void Stop() => stop.InvokeAction();
}
