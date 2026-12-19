using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    // z3fc west shelf at N25. Keep both bends in the movement path so the
    // ordinary arrival tolerance cannot cut the corner next to the sleeper.
    internal static readonly Vector3 DragonWest=new(447.38f,675.46f,-367.21f);
    internal static readonly Vector3 DragonSouth=new(448.43f,675.25f,-361.89f);
    private static readonly Vector3 DragonCenter=new(455.4437f,675.803f,-366.0663f);
    private long dragonRetry;
    private readonly List<(Vector3 Origin,Vector3 Blocker,Vector3 Direction,long Until)> stepHistory=[];
    private List<Vector3>? previewFirst;
    private bool previewBend;
    private bool DragonPass=>bypass==DragonWest;

    private static Vector3 Heading(Vector3 delta)
    {
        delta.Y=0;
        return delta.LengthSquared()>0.01f ? Vector3.Normalize(delta) : default;
    }

    private bool RepeatedStep(Vector3 player,Vector3 point,Vector3 blocker,long now)
    {
        stepHistory.RemoveAll(x=>now>=x.Until);
        var dir=Heading(point-player);
        return stepHistory.Any(x=>Vector3.DistanceSquared(player,x.Origin)<64 &&
            Vector3.DistanceSquared(blocker,x.Blocker)<9 && Vector3.Dot(dir,x.Direction)>0.9f);
    }

    private void QueueDragonPass(Vector3 player,Location target,NorthDanger danger,IReadOnlyList<NorthThreat> threats,long now)
    {
        if (now<dragonRetry || !North || !hunt.Guided || target.Number!=25 || routeVia!=null ||
            !avoidance.CanWalk || player.Z>DragonWest.Z || Vector3.Distance(player,DragonWest)>60 ||
            Vector3.Distance(danger.Position,DragonCenter)>2 ||
            !threats.Any(t=>t.Id==danger.Id && t.Detection==Sense.SleepingDragon && !t.Pursuing)) return;
        bypassQueue.Enqueue(DragonWest);
    }

    private void PreviewFrom(Vector3 from,Vector3 to,long now)
    {
        started=now;
        cancel=new();
        pending=mesh.Find(from,to,cancel.Token);
        Status=DragonPass ? "预检 #25 睡龙西侧通道。" : "预检近身换位后的路线。";
    }

    private bool StartPreview(List<Vector3> path,Location target,long now)
    {
        if (!DragonPass && (!MakingSpace || stepBlocker==null)) return false;
        previewFirst=new(path);
        previewBend=DragonPass;
        PreviewFrom(path[^1],previewBend ? DragonSouth : NorthGoal(target),now);
        return true;
    }

    // Use the normal cancellable request slot, never a second concurrent IPC.
    // The short step is still rechecked against live threats before movement.
    private List<Vector3>? FinishPreview(Vector3 player,List<Vector3>? tail,Location target,long now)
    {
        var first=previewFirst!;
        previewFirst=null;
        var goal=previewBend ? DragonSouth : NorthGoal(target);
        if (tail is not {Count:>0} || !Arrived(tail[^1],goal) || Vector3.Distance(player,start)>1.5f)
        { FailBypass(player,target,now); return null; }

        var mobs=Threats?.Invoke() ?? [];
        avoidance.CanWalk=Quiet.Prepare(player,mobs);
        if (DragonPass)
        {
            // Some mesh providers repeat the previous endpoint as vertex zero.
            if (Vector3.DistanceSquared(first[^1],tail[0])<0.01f) first.AddRange(tail.Skip(1));
            else first.AddRange(tail);
            float length=0;
            var prev=player;
            foreach (var v in first) { length+=Vector3.Distance(prev,v); prev=v; }
            if (!avoidance.CanWalk || length>Vector3.Distance(player,target.World)+22 ||
                !avoidance.IsClear(player,first,mobs))
            { FailBypass(player,target,now); return null; }
            if (previewBend)
            {
                previewBend=false;
                previewFirst=first;
                PreviewFrom(first[^1],target.World,now);
                return null;
            }
            bypass=null;
            bypassQueue.Clear();
            spaceSteps.Clear();
            return first;
        }

        // Other obstacles farther along the route get their own bypass later.
        var blockers=mobs.Where(t=>stepBlocker is { } b && Vector3.DistanceSquared(t.Position,b)<9).ToArray();
        var previous=first[^1];
        var backtrack=false;
        foreach (var v in tail)
        {
            if (NorthAvoidance.Distance(previous,v,stepOrigin).Distance<1.75f)
            { backtrack=true; break; }
            previous=v;
            if (Locator.Horizontal(v-stepOrigin)>16) break;
        }
        if (backtrack || !avoidance.IsClear(first[^1],tail,blockers))
        { FailBypass(player,target,now); return null; }
        return first;
    }
}
