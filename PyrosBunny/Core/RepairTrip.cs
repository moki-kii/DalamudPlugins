using System.Numerics;

namespace PyrosBunny.Core;

internal enum RepairState { Waiting, Done, Failed }

internal interface IRepair
{
    int? LowestPercent { get; }
    bool OpenShop();
    RepairState Repair();
    void Reset();
}

internal sealed class RepairTrip(IRepair service, ICoffers game)
{
    // CN Pyros event NPC 1026503, planevent 7636131.
    public static readonly Vector3 Shop=new(-268.6056f,680.8194f,116.5853f);
    private long started, next;
    private bool opened;
    public bool Needed => service.LowestPercent is >=0 and <20;

    public void Reset()
    {
        started=next=0;
        opened=false;
        service.Reset();
    }

    public void PauseFor(long elapsed)
    {
        if (started!=0) started+=elapsed;
        if (next!=0) next+=elapsed;
    }

    public RepairState Tick(Vector3 player,long now)
    {
        if (started==0) started=now;
        if (now-started>22000 || Vector3.Distance(player,Shop)>5) return RepairState.Failed;
        if (now<next) return RepairState.Waiting;
        next=now+400;
        if (opened) return service.Repair();
        if (game.Occupied) return RepairState.Waiting;
        if (game.Mounted)
        {
            game.Dismount();
            next=now+1500;
            return RepairState.Waiting;
        }
        if (!Needed) return service.LowestPercent==null ? RepairState.Waiting : RepairState.Done;
        opened=service.OpenShop();
        next=now+1200;
        return RepairState.Waiting;
    }
}
