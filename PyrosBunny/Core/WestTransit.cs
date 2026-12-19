using System.Numerics;

namespace PyrosBunny.Core;

internal interface IWestGate
{
    bool Open(PyrosShard shard);
    bool Select(PyrosShard destination);
    bool Confirm(PyrosShard destination);
    string Issue { get; }
}

internal sealed partial class Survey
{
    public IWestGate? Gate { get; set; }
    public Func<bool>? UseWest { get; set; }
    internal static Vector3 Central => NorthRoutePlan.Central;
    internal static Vector3 Northwest => NorthRoutePlan.Northwest;
    private bool triedWest, openedWest, sentWest, confirmedWest;
    private long westDeadline, westNext;

    public bool OutboundWarping(long now) =>
        phase == Phase.Transit && sentWest && now < westDeadline;

    public bool Warping(long now) =>
        OutboundWarping(now) || loot?.Warping(now) == true;

    private bool WantsWest(Vector3 player) => hunt.North && !triedWest && Gate != null &&
        UseWest?.Invoke() == true && NorthRoutePlan.WantsOutboundWest(player, hunt.Locator.Candidates);

    private void StartWest(Vector3 player, long now)
    {
        openedWest = sentWest = confirmedWest = false;
        westNext = 0;
        westDeadline = now + 145000;
        phase = Phase.Transit;
        final = false;
        movingRequest = lastUse = -1;
        Status = "北兔西行，前往耐热实验场，接近听觉怪时静步。";
        if (Vector3.Distance(player, Central) > 4)
        {
            var approach = Central - Vector3.UnitZ * 1.5f;
            if (mesh.Project(approach) is { } floor && Vector3.Distance(floor, Central) < 3)
                approach = floor;
            nav.ToShard(approach, player, now);
        }
    }

    private void ResumeGround(Vector3 player, long now, string message)
    {
        if (nav.Active) nav.Stop("");
        triedWest = true;
        outbound = null;
        departed = false;
        if (hunt.Locator.Candidates.Count == 1) phase = Phase.Plan;
        else Settle(player, now);
        Status = message;
    }

    private void TransitTick(Vector3 player, long now, bool combat)
    {
        var gate = Gate!;
        if (Vector3.Distance(player, Northwest) < 35)
        {
            if (now < westDeadline && (!mesh.Available || !mesh.Ready || ride?.Occupied == true)) return;
            ResumeGround(player, now, "已到碳酸岩挖掘场，保留线索继续寻宝。");
            return;
        }
        if (now >= westDeadline || (!sentWest && UseWest?.Invoke() != true))
        {
            var reason = sentWest ? "未确认传送落地" : !triedWest ? "中转路线超时或已关闭" : gate.Issue;
            ResumeGround(player, now, $"北兔西行，{reason}，本轮改走地面。");
            return;
        }
        if (sentWest)
        {
            if (!confirmedWest && !combat && now >= westNext) confirmedWest = gate.Confirm(PyrosShard.Northwest);
            return;
        }
        if (!openedWest && !NorthRoutePlan.WantsOutboundWest(player, hunt.Locator.Candidates))
        {
            ResumeGround(player, now, "沿途复测已排除西北传送区，改走地面路线。");
            return;
        }
        if (Vector3.Distance(player, Central) > 4)
        {
            if (!nav.Active)
            {
                ResumeGround(player, now, "未能靠近耐热实验场，本轮改走地面。");
                return;
            }
            if (!combat && hunt.Locator.Candidates.Count > 1 && nav.IsMoving && movingRequest < 0 && now >= nextUse)
            {
                movingOrigin = player;
                movingRequest = now;
                if (Use(player, now) != UseResult.Sent) movingRequest = -1;
            }
            return;
        }
        if (nav.Active) nav.Stop("");
        if (!triedWest)
        {
            triedWest = true;
            westDeadline = now + 14000;
            Status = "已到耐热实验场，准备传送。";
        }
        if (combat || now < westNext) return;
        westNext = now + 200;
        if (!openedWest)
        {
            if (ride?.Mounted == true) { ride.Dismount(); westNext = now + 1200; return; }
            openedWest = gate.Open(PyrosShard.Central);
            westNext = now + 500;
            return;
        }
        if (!gate.Select(PyrosShard.Northwest)) return;
        sentWest = true;
        westNext = now + 300;
        westDeadline = now + 22000;
        Status = "已选择碳酸岩挖掘场，等待传送落地。";
    }
}
