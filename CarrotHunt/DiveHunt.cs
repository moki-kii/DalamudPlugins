using System.Numerics;

namespace CarrotHunt;

internal enum DiveAction
{
    WaitHidden, MoveUnderground, Dismount, WaitSurface,
    UseCarrot, MoveGround, OpenBox, Stop,
}

// FollowTerrain is true only for legs that must remain hidden below the live ground surface.
// Intentional surfacing (Ascend/resuming a box) keeps the original direct three-dimensional route.
internal readonly record struct DiveCommand(DiveAction Action, string Label, Vector3 Goal = default, ulong Id = 0, bool FollowTerrain = false);

internal enum DivePhase
{
    Descent, Travel, Scan, WaitClear, Ascend, Retreat, Surface, AwaitBox, Done,
}

// Pure decision state machine. It never touches the game; the native adapter supplies observations
// and performs the returned action. All times use the same monotonic millisecond clock.
internal sealed class DiveHunt
{
    public const float EnemyRadius = 14f;
    public const long ScanDwellMs = 2500;
    public const long ClearMs = 350;
    public const long SurfaceSettleMs = 650;
    public const long DismountTimeoutMs = 5000;
    public const long BoxTimeoutMs = 60000;
    public const long UseResultTimeoutMs = 25000;
    public const long MissingMarkerMs = 1500;
    public const float GroundUseRadius = 2f;
    public const float RouteVertexRadius = 0.8f;

    private readonly bool repeat;
    private readonly float depth;
    private readonly List<Vector3> remaining;
    private Vector3 descentGoal, scanPoint, hidePoint, markerPos, anchor;
    private Vector3? waypoint;
    private ulong markerId, boxId;
    private long arrivedAt, clearSince, surfaceSince, issued, lastClick, missingSince;
    private long lostSince, mountedSince;
    private int clicks;
    private Vector2[] route = [];
    private int routeIndex;
    private readonly uint zone;
    private bool rescanAfterRetreat;
    public DivePhase Phase { get; private set; } = DivePhase.Descent;
    public int Left => remaining.Count;
    public UseCheck Use { get; private set; } = new();
    public int Done { get; private set; }
    public int Skipped { get; private set; }
    public float Depth => depth;
    public bool Repeat => repeat;
    public OptionalSpot EnabledSpots { get; }
    public IReadOnlyList<Vector2> Route => route;
    public int RouteIndex => routeIndex;
    // The southwest pocket is part of North Horn (1346) only. South Horn has a different map
    // and must never inherit this north-side restriction from persisted configuration.
    public bool AvoidsSouthwestFloatingIslands =>
        zone == 1346 && DiveRoute.AvoidSouthwest(EnabledSpots);
    public bool RoundComplete { get; private set; }
    // True only for a normal end of a non-continuous run (one opened box, or a whole patrol
    // round checked). Errors, timeouts and a zero-stock stop must never trigger a camp return.
    public bool ReturnReady { get; private set; }
    // A finished run must not be stored as a paused patrol: resuming it would immediately finish
    // again (or restart the camp-return countdown) instead of continuing the previous route.
    public bool CanPauseUnderground => Phase != DivePhase.Done;
    public string Label { get; private set; } = "准备潜入地下";

    public DiveHunt(uint zone, bool repeat, float depth, Vector3 start, bool resumeHere = false,
        OptionalSpot enabledSpots = OptionalSpot.All)
    {
        this.repeat = repeat;
        this.depth = Math.Clamp(depth, 20f, 80f);
        this.zone = zone;
        EnabledSpots = enabledSpots;
        remaining = [.. Spots.For(zone, enabledSpots)];
        descentGoal = new Vector3(start.X, start.Y - this.depth, start.Z);
        if (resumeHere) Phase = DivePhase.Travel;
    }

    private static bool Reached(Vector3 a, Vector3 b, float radius = 1f) =>
        Vector3.DistanceSquared(a, b) <= radius * radius;

    private static float FlatSquared(Vector3 a, Vector3 b)
    {
        float x = a.X - b.X, z = a.Z - b.Z;
        return x * x + z * z;
    }

    public static bool EnemyNear(Vector3 point, Vector3[] enemies, Vector3[] others)
    {
        foreach (var p in enemies)
            if (FlatSquared(p, point) <= EnemyRadius * EnemyRadius) return true;
        foreach (var p in others)
            if (Vector3.DistanceSquared(p, point) <= EnemyRadius * EnemyRadius) return true;
        return false;
    }

    private DiveCommand Reply(DiveAction action, string label, Vector3 goal = default, ulong id = 0, bool followTerrain = false)
    {
        Label = label;
        return new(action, label, goal, id, followTerrain);
    }

    public DiveCommand Tick(long now, Vector3 player, int stock, Sight[] visible,
        Vector3[] others, Vector3[] enemies, bool mounted, bool inCombat)
    {
        Use.Observe(0, stock);
        Use.ObserveBox(anchor, visible);
        if (mounted)
        {
            if (mountedSince == 0) mountedSince = now;
        }
        else mountedSince = 0;

        // A marker disappearing while we wait below ground is re-checked instead of trusted forever.
        bool markerLoaded = markerId != 0 && visible.Any(s => s.Type == Hunt.Marker && s.Id == markerId);
        switch (Phase)
        {
            case DivePhase.Descent:
                if (remaining.Count == 0) return Complete();
                if (stock <= 0) return Finish("没有胡萝卜（48096）");
                if (mounted)
                {
                    if (now - mountedSince >= DismountTimeoutMs) return Finish("无法下坐骑，请手动检查");
                    return Reply(DiveAction.Dismount, "先下坐骑再潜入");
                }
                // With live terrain following the settled depth is measured from the real ground,
                // which can differ slightly from the starting feet Y used for descentGoal. Accept
                // once we are horizontally at the descent column and well below its nominal floor;
                // the engine keeps sinking to the probed depth before it advances horizontally.
                bool descended = FlatSquared(player, descentGoal) <= 0.12f * 0.12f && player.Y <= descentGoal.Y + 1.5f;
                if (Reached(player, descentGoal) || descended) { Phase = DivePhase.Travel; waypoint = null; }
                else return Reply(DiveAction.MoveUnderground, $"潜入地下 {depth:F0} 米", descentGoal, followTerrain: true);
                goto case DivePhase.Travel;

            case DivePhase.Travel:
                if (remaining.Count == 0) return Complete();
                if (stock <= 0) return Finish("没有胡萝卜（48096）");
                if (waypoint is null)
                {
                    waypoint = remaining.MinBy(p => FlatSquared(p, player));
                    route = DiveRoute.Plan(player, waypoint.Value, AvoidsSouthwestFloatingIslands);
                    routeIndex = 0;
                }
                scanPoint = waypoint.Value with { Y = waypoint.Value.Y - depth };
                // FollowTerrain keeps the real altitude at live_ground - depth, which need not equal
                // waypoint.Y - depth. Arrival is therefore a horizontal decision; Hold then settles
                // and maintains the altitude while scanning.
                if (FlatSquared(player, scanPoint) <= 1f)
                {
                    Phase = DivePhase.Scan;
                    arrivedAt = now;
                    return Reply(DiveAction.WaitHidden, "到达候选点，开始地下扫描");
                }
                while (routeIndex < route.Length - 1 &&
                       FlatSquared(player, new Vector3(route[routeIndex].X, 0, route[routeIndex].Y)) <=
                       RouteVertexRadius * RouteVertexRadius)
                    routeIndex++;
                float left = MathF.Sqrt(FlatSquared(player, scanPoint));
                var leg = route.Length == 0 ? new Vector2(scanPoint.X, scanPoint.Z) : route[Math.Min(routeIndex, route.Length - 1)];
                var legGoal = new Vector3(leg.X, scanPoint.Y, leg.Y);
                string heading = routeIndex > 0 || route.Length > 1 ? "地下绕行浮岛外缘前往候选点" : "地下前往候选点";
                return Reply(DiveAction.MoveUnderground, $"{heading}  {left:F0} 米", legGoal, followTerrain: true);

            case DivePhase.Scan:
                if (stock <= 0) return Finish("没有胡萝卜（48096）");
                var marker = visible.Where(s => s.Type == Hunt.Marker && !IsUsedOrSkipped(s.Pos))
                    .OrderBy(s => Vector3.DistanceSquared(s.Pos, player)).FirstOrDefault();
                if (marker.Type == Hunt.Marker)
                {
                    markerId = marker.Id;
                    markerPos = marker.Pos;
                    hidePoint = scanPoint;
                    lostSince = 0;
                    clearSince = 0;
                    if (GameBoxNear(marker.Pos, visible))
                    {
                        markerId = 0;
                        return Finish("附近已有兔箱，请先手动核对");
                    }
                    Phase = DivePhase.WaitClear;
                    return WaitClear(now, player, visible, others, enemies, inCombat, markerLoaded: true);
                }
                if (now - arrivedAt < ScanDwellMs)
                    return Reply(DiveAction.WaitHidden, "在地下扫描好运胡萝卜标记");
                if (waypoint is Vector3 empty)
                {
                    remaining.Remove(empty);
                    waypoint = null;
                    Skipped++;
                    if (remaining.Count == 0) return Complete();
                }
                Phase = DivePhase.Travel;
                return Reply(DiveAction.WaitHidden, $"此候选点无标记，继续巡查（已排除 {Skipped}）");

            case DivePhase.WaitClear:
                return WaitClear(now, player, visible, others, enemies, inCombat, markerLoaded);

            case DivePhase.Ascend:
                if (inCombat || EnemyNear(player, enemies, []) || EnemyNear(markerPos, enemies, []))
                {
                    Phase = DivePhase.Retreat;
                    rescanAfterRetreat = false;
                    return Reply(DiveAction.MoveUnderground, "上浮时有敌人或进入战斗，返回地下", hidePoint, followTerrain: true);
                }
                // Any other player loaded by the client aborts the ascent. Stay in Ascend so the
                // native layer keeps the current position servo-held (collision bypass and input
                // lock stay active); once every other player has unloaded, ascent continues.
                if (others.Length > 0)
                    return Reply(DiveAction.WaitHidden, $"上浮途中检测到客户端已加载其他玩家 {others.Length} 人，立即停止上浮并原地等待");
                if (Vector3.Distance(player, markerPos) <= 1f)
                {
                    Phase = DivePhase.Surface;
                    surfaceSince = now;
                    lostSince = 0;
                    return Reply(DiveAction.WaitSurface, "到达地面，检查周围环境");
                }
                return Reply(DiveAction.MoveUnderground, "周围安全，上浮到地面交互位置", markerPos);

            case DivePhase.Retreat:
                // hidePoint.Y was derived from the map waypoint, not from the live terrain. The
                // follower reaches its own probed depth, so horizontal proximity is the arrival
                // criterion; Hold keeps regulating altitude while waiting below.
                if (FlatSquared(player, hidePoint) <= 1.2f * 1.2f)
                {
                    if (rescanAfterRetreat)
                    {
                        rescanAfterRetreat = false;
                        markerId = 0;
                        arrivedAt = now;
                        Phase = DivePhase.Scan;
                        return Reply(DiveAction.WaitHidden, "回到地下，重新确认标记");
                    }
                    clearSince = 0;
                    lostSince = 0;
                    Phase = DivePhase.WaitClear;
                    return Reply(DiveAction.WaitHidden, "已回到地下，等待周围恢复安全");
                }
                return Reply(DiveAction.MoveUnderground, "保持在地下，等待周围安全", hidePoint, followTerrain: true);

            case DivePhase.Surface:
                // The native layer has already released the input lock and collision bypass here.
                if (others.Length > 0)
                {
                    Phase = DivePhase.Retreat;
                    rescanAfterRetreat = false;
                    return Reply(DiveAction.MoveUnderground, $"地面检测到客户端已加载其他玩家 {others.Length} 人，立即退回地下", hidePoint, followTerrain: true);
                }
                if (inCombat || EnemyNear(player, enemies, []) || EnemyNear(markerPos, enemies, []))
                {
                    Phase = DivePhase.Retreat;
                    rescanAfterRetreat = false;
                    return Reply(DiveAction.MoveUnderground, "地面附近有敌人或进入战斗，立即下潜", hidePoint, followTerrain: true);
                }
                if (surfaceSince == 0) surfaceSince = now;
                if (!markerLoaded)
                {
                    if (lostSince == 0) lostSince = now;
                    if (now - lostSince >= MissingMarkerMs)
                    {
                        Phase = DivePhase.Retreat;
                        rescanAfterRetreat = true;
                        return Reply(DiveAction.MoveUnderground, "地面的标记不可见，返回地下重新识别", hidePoint, followTerrain: true);
                    }
                    return Reply(DiveAction.WaitSurface, "已到地面，等待标记加载");
                }
                lostSince = 0;
                if (now - surfaceSince < SurfaceSettleMs)
                    return Reply(DiveAction.WaitSurface, "已到地面，落稳并确认周围无人");
                if (mounted)
                {
                    if (now - mountedSince >= DismountTimeoutMs) return Finish("无法下坐骑，请手动检查");
                    return Reply(DiveAction.Dismount, "下坐骑");
                }
                if (stock <= 0) return Finish("没有胡萝卜（48096）");
                if (GameBoxNear(markerPos, visible)) return Finish("附近已有兔箱，请先手动核对");
                if (Vector3.Distance(player, markerPos) > GroundUseRadius)
                    return Finish("落点已偏离确认的标记，未使用道具，请手动检查地形和站位");
                return Reply(DiveAction.UseCarrot, "周围安全，使用好运胡萝卜", markerPos, markerId);

            case DivePhase.AwaitBox:
                return AwaitBox(now, player, stock, visible, others, enemies, inCombat, mounted);

            default:
                return new(DiveAction.Stop, Label);
        }
    }

    private DiveCommand WaitClear(long now, Vector3 player, Sight[] visible, Vector3[] others,
        Vector3[] enemies, bool inCombat, bool markerLoaded)
    {
        if (!markerLoaded)
        {
            if (lostSince == 0) lostSince = now;
            clearSince = 0;
            if (now - lostSince >= MissingMarkerMs)
            {
                markerId = 0;
                arrivedAt = now;
                Phase = DivePhase.Scan;
                return Reply(DiveAction.WaitHidden, "标记暂时不可见，重新扫描确认");
            }
            return Reply(DiveAction.WaitHidden, "标记暂时不可见，保持地下等待");
        }
        lostSince = 0;
        if (others.Length > 0)
        {
            clearSince = 0;
            return Reply(DiveAction.WaitHidden, $"客户端已加载其他玩家 {others.Length} 人，保持地下并暂停上浮");
        }
        if (inCombat || EnemyNear(markerPos, enemies, []))
        {
            clearSince = 0;
            return Reply(DiveAction.WaitHidden, "目标附近有敌人或角色在战斗，保持地下等待");
        }
        if (GameBoxNear(markerPos, visible)) return Finish("附近已有兔箱，请先手动核对");
        if (clearSince == 0) clearSince = now;
        if (now - clearSince < ClearMs)
            return Reply(DiveAction.WaitHidden, "周围暂无他人，确认地面安全");
        Phase = DivePhase.Ascend;
        return Reply(DiveAction.MoveUnderground, "周围安全，上浮到地面交互位置", markerPos);
    }

    private DiveCommand AwaitBox(long now, Vector3 player, int stock, Sight[] visible,
        Vector3[] others, Vector3[] enemies, bool inCombat, bool mounted)
    {
        // Using the carrot has already exposed the character. From this point until the chest is
        // opened or genuinely gone, never dive back underground because of players or enemies:
        // abandoning a freshly spawned chest is suspicious and may lose the loot. The player and
        // enemy checks still protect the earlier phases before SentUse has been called.
        var chest = visible.Where(s => s.Type == Hunt.Box && Vector3.Distance(s.Pos, anchor) <= 10
                && s.Targetable && (boxId == 0 || s.Id == boxId))
            .OrderBy(s => Vector3.DistanceSquared(s.Pos, anchor)).FirstOrDefault();
        if (chest.Type == Hunt.Box)
        {
            missingSince = 0;
            boxId = chest.Id;
            if (now - issued > BoxTimeoutMs) return Finish("兔箱交互超时，请手动检查");
            if (Vector3.Distance(player, chest.Pos) > 2f)
                return Reply(DiveAction.MoveGround, "靠近兔箱", chest.Pos);
            if (clicks > 0 && now - lastClick < 2500) return Reply(DiveAction.WaitSurface, "等待开箱结果");
            if (clicks >= 3) return Finish("兔箱仍可交互，请手动检查");
            return Reply(DiveAction.OpenBox, "尝试开启兔箱", chest.Pos, chest.Id);
        }
        if (clicks > 0)
        {
            if (Vector3.Distance(player, anchor) > 13f) return Finish("已远离兔箱，结果未知");
            if (missingSince == 0) missingSince = now;
            if (now - missingSince < 1800) return Reply(DiveAction.WaitSurface, "确认兔箱消失");
            Done++;
            if (!Use.Activated)
                return Finish("未见胡萝卜生效或兔箱出现，兔箱却已消失，请核对掉落");
            if (!repeat)
            {
                ReturnReady = true;
                return Finish("兔箱已消失，开箱流程完成");
            }
            if (waypoint is Vector3 finished) remaining.Remove(finished);
            waypoint = null;
            route = [];
            routeIndex = 0;
            anchor = default;
            Use = new();
            markerId = 0;
            boxId = 0;
            clicks = 0;
            missingSince = 0;
            lostSince = 0;
            if (remaining.Count == 0) return Complete();
            if (stock <= 0) return Finish("已开启兔箱，背包没有胡萝卜了");
            descentGoal = new Vector3(player.X, player.Y - depth, player.Z);
            mountedSince = 0;
            Phase = DivePhase.Descent;
            return Reply(DiveAction.WaitSurface, "兔箱处理完毕，准备潜入地下继续巡查");
        }
        if (now - issued >= UseResultTimeoutMs)
            return Finish(Use.Timeout);
        var decision = Use.Decide(now, stock, player, anchor, markerId, visible, GroundUseRadius);
        if (decision == UseDecision.Stop) return Finish(Use.Failure);
        if (decision == UseDecision.Retry)
        {
            if (mounted) return Finish("骑乘中，取消道具重试");
            return Reply(DiveAction.UseCarrot, "重试使用胡萝卜", anchor, markerId);
        }
        return Reply(DiveAction.WaitSurface, Use.Activated ? "已确认胡萝卜生效，等待兔箱" : "等待道具生效");
    }

    private DiveCommand Complete()
    {
        RoundComplete = repeat;
        ReturnReady = true;
        return Finish("本轮候选点已查完");
    }

    private DiveCommand Finish(string label)
    {
        Phase = DivePhase.Done;
        return Reply(DiveAction.Stop, label);
    }

    // Compare on the map plane: a genuine marker belongs to the current ground candidate, while
    // the character is deliberately depth metres below it. The old 3D comparison almost always
    // rejected the true marker at the default depth.
    private bool IsUsedOrSkipped(Vector3 pos) =>
        remaining.Count == 0 || waypoint is Vector3 current && FlatSquared(pos, current) > 25f * 25f;

    private static bool GameBoxNear(Vector3 carrot, Sight[] visible) =>
        visible.Any(s => s.Type == Hunt.Box && Vector3.Distance(s.Pos, carrot) <= 10f);

    // Resume the same run, keeping candidate progress, the chosen waypoint and interaction state.
    // Observation windows start fresh so pausing cannot count as scan time, marker-loss time or a
    // safety confirmation. Interaction deadlines (issued/lastClick and the UseCheck attempt) are
    // deliberately not reset: a pause must not manufacture extra carrot attempts or retries.
    public void ResumeAfterPause(long now)
    {
        arrivedAt = now;
        clearSince = 0;
        lostSince = 0;
        mountedSince = 0;
    }

    public void SentUse(long now, int stock)
    {
        if (Phase == DivePhase.AwaitBox && Use.Pending)
        {
            Use.Sent(now, stock);
            issued = now;
            return;
        }
        if (Phase != DivePhase.Surface) return;
        Use.Sent(now, stock);
        anchor = markerPos;
        issued = now;
        clicks = 0;
        lastClick = 0;
        missingSince = 0;
        boxId = 0;
        Phase = DivePhase.AwaitBox;
    }

    public void SentOpen(long now)
    {
        if (Phase != DivePhase.AwaitBox) return;
        clicks++;
        lastClick = now;
    }
}
