using Dalamud.Plugin;
using System.Numerics;
namespace CarrotHunt;

internal sealed class Walk(IDalamudPluginInterface pi)
{
    private readonly Func<bool> ready = () => pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc();
    private readonly Func<bool> running = () => pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc();
    private readonly Func<bool> planning = () => pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").InvokeFunc();
    private CancellationTokenSource? cancel;
    private Task<List<Vector3>>? route;
    private Vector3 destination, end, previous;
    private long progress;
    private bool moving;

    public Vector3 Ahead(Vector3 fallback)
    {
        if (!moving) return fallback;
        var path = pi.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints").InvokeFunc();
        return path.Count > 0 ? path[0] : fallback;
    }

    private bool OwnsPath()
    {
        var path = pi.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints").InvokeFunc();
        return path.Count > 0 && Vector3.DistanceSquared(path[^1], end) < 0.01f;
    }

    public void Stop()
    {
        cancel?.Cancel();
        cancel?.Dispose();
        cancel = null;
        route = null;
        if (!moving) return;
        moving = false;
        if (running() && OwnsPath()) pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
    }

    public bool Advance(Vector3 from, Vector3 goal, long now)
    {
        if (!ready()) throw new InvalidOperationException("vnavmesh 网格未就绪");
        if (Vector3.DistanceSquared(destination, goal) > 0.04f) Stop();
        if (moving)
        {
            if (!running()) { moving = false; return false; }
            if (!OwnsPath()) throw new InvalidOperationException("导航已被接管");
            if (Vector3.Distance(previous, from) > 1)
            {
                previous = from;
                progress = now;
            }
            return now - progress < 12000;
        }
        if (running() || planning()) throw new InvalidOperationException("其他导航正在运行");
        if (route == null)
        {
            destination = goal;
            progress = now;
            previous = from;
            cancel = new();
            route = pi.GetIpcSubscriber<Vector3, Vector3, bool, CancellationToken, Task<List<Vector3>>>(
                "vnavmesh.Nav.PathfindCancelable").InvokeFunc(from, goal, false, cancel.Token);
            return true;
        }
        if (!route.IsCompleted) return now - progress < 20000;
        if (!route.IsCompletedSuccessfully) return false;
        var path = route.Result;
        if (path.Count == 0 || Vector3.Distance(path[^1], goal) > 12) return false;
        end = path[^1];
        progress = now;
        moving = true;
        pi.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo").InvokeAction(path, false);
        return true;
    }
}
