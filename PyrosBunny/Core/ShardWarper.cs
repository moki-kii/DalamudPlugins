using System.Numerics;

namespace PyrosBunny.Core;

internal enum WarpResult { Working, Reached, Failed }

// Shared single-leg Pyros aetheryte warp state machine used by LootRun (return/repair)
// and FateLoop (cross-region travel in dual-bunny mode).
internal sealed partial class ShardWarper
{
    public bool Active { get; private set; }
    public bool Sent { get; private set; }
    public PyrosShard From { get; private set; }
    public PyrosShard To { get; private set; }
    public string Status { get; private set; } = "";

    public bool Committed => opened || Sent;
    public bool FarFromShard(Vector3 player) => !Active ||
        (!reachedFrom && Vector3.Distance(player,NorthRoutePlan.ShardPosition(From))>12f);
    private bool reachedFrom, opened, confirmed;
    private long deadline, next;

    public bool Warping(long now) => Active && Sent && now < deadline;

    public void Reset()
    {
        CancelPlateau();
        Active = Sent = reachedFrom = opened = confirmed = false;
        deadline = next = 0;
        Status = "";
    }

    public bool Start(PyrosShard from, PyrosShard to, Vector3 player, Navigation nav, INavmesh mesh, long now, string label, bool rushSouth = false)
    {
        Reset();
        From = from;
        To = to;
        Active = true;
        deadline = now + 145000;
        if (to==PyrosShard.Central && from is PyrosShard.Camp or PyrosShard.Observatory &&
            nav.North && OnPlateau(player))
        {
            plateau=Plateau.Compare;
            origin=player;
            compareUntil=now+5000;
            Status="正在比较高台下跳至北点和龙星观测站的路线。";
            return true;
        }
        return ApproachShard(player,nav,mesh,now,label,rushSouth);
    }

    private bool ApproachShard(Vector3 player,Navigation nav,INavmesh mesh,long now,string label,bool rushSouth=false)
    {
        var from=From;
        var to=To;
        var fromPos = NorthRoutePlan.ShardPosition(from);
        var fromName = NorthRoutePlan.ShardName(from);
        var toName = NorthRoutePlan.ShardName(to);
        Status = $"{label}，前往{fromName}传送至{toName}。";
        if (Vector3.Distance(player, fromPos) > 4f)
        {
            var approach = fromPos - Vector3.UnitZ * 1.5f;
            if (mesh.Project(approach) is { } floor && Vector3.Distance(floor, fromPos) < 3f)
                approach = floor;
            nav.ToShard(approach, player, now, rushSouth);
            if (!nav.Active)
            {
                Reset();
                return false;
            }
        }
        return true;
    }

    public WarpResult Tick(Vector3 player, Navigation nav, INavmesh mesh, ICoffers game, IWestGate gate,
        bool allowed, long now, bool inCombat)
    {
        if (!Active) return WarpResult.Failed;
        var fromPos = NorthRoutePlan.ShardPosition(From);
        var toPos = NorthRoutePlan.ShardPosition(To);
        var toName = NorthRoutePlan.ShardName(To);
        if (Vector3.Distance(player, toPos) < 35f)
        {
            if (now < deadline && (!mesh.Available || !mesh.Ready || game.Occupied))
                return WarpResult.Working;
            if (nav.Active) nav.Stop("");
            Reset();
            Status = $"已传送到{toName}。";
            return WarpResult.Reached;
        }
        if (now >= deadline || (!Sent && !allowed))
        {
            var reason = Sent ? "未确认传送落地" : !reachedFrom ? "水晶中转超时或已关闭" : gate.Issue;
            if (nav.Active) nav.Stop("");
            Reset();
            Status = $"岛内传送失败（{reason}），改走地面。";
            return WarpResult.Failed;
        }
        if (plateau!=Plateau.Off)
            return PlateauTick(player,nav,mesh,game,now,inCombat);
        if (Sent)
        {
            if (!confirmed && !inCombat && now >= next) confirmed = gate.Confirm(To);
            return WarpResult.Working;
        }
        if (Vector3.Distance(player, fromPos) > 4f)
        {
            if (!nav.Active)
            {
                Reset();
                Status = $"未能靠近{NorthRoutePlan.ShardName(From)}，改走地面。";
                return WarpResult.Failed;
            }
            return WarpResult.Working;
        }
        if (nav.Active) nav.Stop("");
        if (!reachedFrom)
        {
            reachedFrom = true;
            deadline = now + 14000;
            Status = $"已到{NorthRoutePlan.ShardName(From)}，准备传送至{toName}。";
        }
        if (inCombat || now < next) return WarpResult.Working;
        next = now + 200;
        if (!opened)
        {
            if (game.Mounted) { game.Dismount(); next = now + 1200; return WarpResult.Working; }
            opened = gate.Open(From);
            next = now + 500;
            return WarpResult.Working;
        }
        if (!gate.Select(To)) return WarpResult.Working;
        Sent = true;
        next = now + 300;
        deadline = now + 22000;
        Status = $"已选择{toName}，等待传送落地。";
        return WarpResult.Working;
    }
}
