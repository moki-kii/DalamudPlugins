using System.Numerics;
using CarrotHunt;

// Offline contract tests for the underground planner. These do not execute any native hook.
internal static class DiveTests
{
    public static void Run(Action<bool, string> check)
    {
        var groundSpot = Spots.For(1346)[0];
        Sight MarkerAt(Vector3 p, ulong id = 11) => new(id, Hunt.Marker, p, false);
        Sight BoxAt(Vector3 p, bool targetable = true, ulong id = 22) => new(id, Hunt.Box, p, targetable);

        // A helper that follows the normal no-hazard path to the underground confirmation phase.
        DiveHunt ReachScan(out Vector3 scan, out Vector3 carrotPos, out Sight marker, bool repeat = false,
            int stock = 1, float depth = 40f, long start = 1000)
        {
            var d = new DiveHunt(1346, repeat, depth, groundSpot);
            check(d.Phase == DivePhase.Descent && d.Left == 25 && d.Depth == depth, "地下: 初始候选点与深度");
            var down = d.Tick(start, groundSpot, stock, [], [], [], false, false);
            check(down.Action == DiveAction.MoveUnderground && down.Goal == new Vector3(groundSpot.X, groundSpot.Y - depth, groundSpot.Z),
                "地下: 从起点垂直下潜");
            var atScan = d.Tick(start + 16, down.Goal, stock, [], [], [], false, false);
            check(atScan.Action == DiveAction.WaitHidden && d.Phase == DivePhase.Scan && down.Goal.Y == groundSpot.Y - depth,
                "地下: 垂直下潜到最近候选点的扫描层后停住");
            scan = down.Goal;
            carrotPos = groundSpot + new Vector3(2, 1, -1);
            marker = MarkerAt(carrotPos);
            var firstLook = d.Tick(start + 32, scan, stock, [marker], [], [], false, false);
            check(firstLook.Action == DiveAction.WaitHidden && d.Phase == DivePhase.WaitClear, "首次命中立即记点");
            return d;
        }

        // Happy path: identify, wait, ascend, settle, use, walk/open, confirm disappearance.
        {
            long t = 1000;
            var d = ReachScan(out var scan, out var carrot, out var marker);
            var early = d.Tick(t + 32 + DiveHunt.ClearMs - 1, scan, 1, [marker], [], [], false, false);
            check(early.Action == DiveAction.WaitHidden, "地下: 安全窗口未满不上浮");
            t += 32 + DiveHunt.ClearMs;
            var ascend = d.Tick(t, scan, 1, [marker], [], [], false, false);
            check(ascend.Action == DiveAction.MoveUnderground && ascend.Goal == carrot && d.Phase == DivePhase.Ascend, "地下: 确认安全后上浮到标记");
            t += 16;
            var surface = d.Tick(t, carrot, 1, [marker], [], [], false, false);
            check(surface.Action == DiveAction.WaitSurface && d.Phase == DivePhase.Surface, "地下: 抵达地面先交还移动控制并落稳");
            check(d.Tick(t + DiveHunt.SurfaceSettleMs - 1, carrot, 1, [marker], [], [], false, false).Action == DiveAction.WaitSurface,
                "地下: 未落稳不使用");
            t += DiveHunt.SurfaceSettleMs;
            var use = d.Tick(t, carrot, 1, [marker], [], [], false, false);
            check(use.Action == DiveAction.UseCarrot && use.Id == marker.Id && use.Goal == carrot,
                $"地下: 无人无敌人时使用好运胡萝卜 [{use.Label}; phase={d.Phase}; t={t}]");
            var repeated = d.Tick(t + 1, carrot, 1, [marker], [], [], false, false);
            check(repeated.Action == DiveAction.UseCarrot && repeated.Id == marker.Id && d.Phase == DivePhase.Surface,
                "地下: 原生层未确认发送时只重发使用指令，不进入开箱阶段");
            d.SentUse(t, 1);
            check(d.Phase == DivePhase.AwaitBox, "地下: 发送使用后等待兔箱");
            var box = BoxAt(carrot + Vector3.UnitX);
            var far = BoxAt(carrot + new Vector3(11, 0, 0), true, 23);
            var untargetable = BoxAt(carrot, false, 24);
            check(d.Tick(t + 100, carrot, 0, [marker, untargetable], [], [], false, false).Action == DiveAction.WaitSurface,
                "地下: 不打开不可选兔箱");
            check(d.Tick(t + 200, carrot, 0, [marker, far], [], [], false, false).Action == DiveAction.WaitSurface,
                "地下: 不追远处已有兔箱");
            var open = d.Tick(t + 300, carrot, 0, [marker, box], [], [], false, false);
            check(open.Action == DiveAction.OpenBox && open.Id == box.Id && open.Goal == box.Pos, "地下: 走近后开启新出现的兔箱");
            d.SentOpen(t + 300);
            check(d.Tick(t + 400, carrot, 0, [marker, box], [], [], false, false).Action == DiveAction.WaitSurface,
                "地下: 交互节流期间等待");
            check(d.Tick(t + 2100, carrot, 0, [marker], [], [], false, false).Action == DiveAction.WaitSurface && d.Done == 0,
                "地下: 兔箱短暂消失不立即计数");
            check(d.Tick(t + 3000, carrot, 0, [marker], [], [], false, false).Action == DiveAction.WaitSurface,
                "地下: 兔箱消失确认中");
            var finish = d.Tick(t + 3900, carrot, 0, [marker], [], [], false, false);
            check(finish.Action == DiveAction.Stop && d.Done == 1 && d.Phase == DivePhase.Done && finish.Label.Contains("兔箱已消失") &&
                d.ReturnReady && !d.RoundComplete,
                "地下: 单次模式正常开箱后结束，允许接自动亚返回且不续轮");
        }

        // Inventory gates and validation.
        {
            // Real case: the inventory is replenished while the chest is being opened, and a new
            // carrot can already be visible at the same spot. The earlier drop is sticky evidence;
            // the final stock check must not turn this confirmed interaction into a failure.
            var stock = new UseCheck();
            stock.Sent(100, 2);
            stock.Observe(0, 1);
            stock.Observe(0, 2);
            check(stock.Consumed && stock.Activated && !stock.Pending,
                "库存回补: 已观察到的胡萝卜消耗在库存恢复后仍保留为成功依据");

            var d = ReachScan(out var scan, out var carrot, out var marker, repeat: true, stock: 2);
            long u = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(u, scan, 2, [marker], [], [], false, false);
            u += 16;
            d.Tick(u, carrot, 2, [marker], [], [], false, false);
            u += DiveHunt.SurfaceSettleMs;
            d.SentUse(u, 2);
            var box = BoxAt(carrot + Vector3.UnitX);
            var open = d.Tick(u + 100, carrot, 1, [marker, box], [], [], false, false);
            check(open.Action == DiveAction.OpenBox && d.Use.Consumed && d.Use.Activated,
                "库存回补: 使用后观察到库存2降到1并发现兔箱");
            d.SentOpen(u + 100);
            var replenished = MarkerAt(carrot + new Vector3(1, 1, 0), 51);
            var refilled = d.Tick(u + 200, carrot, 2, [replenished], [], [], false, false);
            check(refilled.Action == DiveAction.WaitSurface && d.Done == 0 && d.Use.Activated && d.Use.Consumed,
                "库存回补: 兔箱消失、库存回到2且原地有新胡萝卜时仍等待确认而非报失败");
            var finish = d.Tick(u + 2100, carrot, 2, [replenished], [], [], false, false);
            check(finish.Action == DiveAction.WaitSurface && d.Done == 1 && d.Phase == DivePhase.Descent &&
                d.Left == 24 && finish.Label.Contains("兔箱处理完毕") && !finish.Label.Contains("核对掉落"),
                "库存回补: 兔箱持续消失后判定本箱已处理，记录点位并继续下一目标而非误报失败");
        }
        {
            // Fallback evidence for an inventory miss: the targetable chest actually appeared after
            // our use request. Even if no tick sampled the lower stock, disappearance is success.
            var d = ReachScan(out var scan, out var carrot, out var marker, stock: 2);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 2, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 2, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            d.SentUse(t, 2);
            var box = BoxAt(groundSpot + new Vector3(2, 0, 0));
            var open = d.Tick(t + 100, groundSpot, 2, [box], [], [], false, false);
            check(open.Action == DiveAction.OpenBox && d.Use.BoxSeen && d.Use.Activated && !d.Use.Consumed,
                "库存回补: 即便错过库存下降，只要请求后真实出现可选兔箱也记录为生效");
            d.SentOpen(t + 100);
            d.Tick(t + 200, groundSpot, 2, [MarkerAt(groundSpot, 51)], [], [], false, false);
            var finish = d.Tick(t + 2100, groundSpot, 2, [MarkerAt(groundSpot, 51)], [], [], false, false);
            check(finish.Action == DiveAction.Stop && d.Done == 1 && finish.Label.Contains("开箱流程完成") && d.ReturnReady,
                "库存回补: 已出现并交互过的兔箱消失后按成功收尾，不因当前库存恢复而误判");
        }
        {
            // A usage request that produced neither evidence remains a failure.
            var d = ReachScan(out var scan, out var carrot, out var marker, repeat: true, stock: 2);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 2, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 2, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            d.SentUse(t, 2);
            d.SentOpen(t + 100);
            d.Tick(t + 200, carrot, 2, [MarkerAt(carrot, 51)], [], [], false, false);
            var failed = d.Tick(t + 2100, carrot, 2, [MarkerAt(carrot, 51)], [], [], false, false);
            check(failed.Action == DiveAction.Stop && failed.Label.Contains("核对掉落") && !d.ReturnReady &&
                d.Phase == DivePhase.Done && d.Left == 25 && !d.Use.Activated,
                "库存回补: 未观察到消耗且请求后从未出现兔箱时仍报失败，不把单纯库存回升当成功");
        }
        check(new DiveHunt(0, false, 40, groundSpot).Tick(1000, groundSpot, 5, [], [], [], false, false).Action == DiveAction.Stop,
            "地下: 非目标区域不启动");
        var empty = new DiveHunt(1346, false, 40, groundSpot);
        check(empty.Tick(1000, groundSpot, 0, [], [], [], false, false).Action == DiveAction.Stop && empty.Done == 0,
            "地下: 无胡萝卜不消耗也不潜行");
        var clampLow = new DiveHunt(1346, false, 1, groundSpot);
        var clampHigh = new DiveHunt(1346, false, 999, groundSpot);
        check(clampLow.Depth == 20f && clampHigh.Depth == 80f, "地下: 扫描深度限制在安全范围");

        // Mounted at start: dismount first, then time out if still mounted.
        {
            var d = new DiveHunt(1346, false, 40, groundSpot);
            check(d.Tick(1000, groundSpot, 1, [], [], [], true, false).Action == DiveAction.Dismount, "地下: 下潜前先下坐骑");
            check(d.Tick(5999, groundSpot, 1, [MarkerAt(groundSpot)], [], [], true, false).Action == DiveAction.Dismount,
                "地下: 下坐骑未完成继续等待");
            check(d.Tick(6000, groundSpot, 1, [MarkerAt(groundSpot)], [], [], true, false).Action == DiveAction.Stop,
                "地下: 无法下坐骑时停止而不是带坐骑下潜");
            var okay = new DiveHunt(1346, false, 40, groundSpot);
            okay.Tick(1000, groundSpot, 1, [], [], [], true, false);
            check(okay.Tick(1500, groundSpot, 1, [], [], [], false, false).Action == DiveAction.MoveUnderground,
                "地下: 下坐骑后开始下潜");
        }

        // Nearby players: keep waiting underground, then surface only after the area clears.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32;
            var stranger = new Vector3(123456, 9999, -65432);
            for (int i = 0; i < 10; i++)
            {
                var wait = d.Tick(t + DiveHunt.ClearMs + i * 500, scan, 1, [marker], [stranger], [], false, false);
                check(wait.Action == DiveAction.WaitHidden && d.Phase == DivePhase.WaitClear, "地下: 附近有人时保持地下等待");
            }
            long clearedAt = t + 7000;
            var startClear = d.Tick(clearedAt, scan, 1, [marker], [], [], false, false);
            check(startClear.Action == DiveAction.WaitHidden, "地下: 玩家离开后重新计算安全窗口");
            var ascend = d.Tick(clearedAt + DiveHunt.ClearMs, scan, 1, [marker], [], [], false, false);
            check(ascend.Action == DiveAction.MoveUnderground && ascend.Goal == carrot, "地下: 其他玩家离开后才上浮");
            var mid = Vector3.Lerp(scan, carrot, 0.4f);
            var paused = d.Tick(clearedAt + DiveHunt.ClearMs + 10, mid, 1, [marker], [stranger], [], false, false);
            check(paused.Action == DiveAction.WaitHidden && d.Phase == DivePhase.Ascend && paused.Label.Contains("停止上浮"),
                "地下: 上浮到一半即使加载了极远玩家也立即原地停住");
            var held = d.Tick(clearedAt + DiveHunt.ClearMs + 500, mid, 1, [marker], [stranger], [], false, false);
            check(held.Action == DiveAction.WaitHidden && d.Phase == DivePhase.Ascend,
                "地下: 玩家仍加载时持续原位保持，不继续上浮也不提前落地");
            var resume = d.Tick(clearedAt + DiveHunt.ClearMs + 520, mid, 1, [marker], [], [], false, false);
            check(resume.Action == DiveAction.MoveUnderground && resume.Goal == carrot && d.Phase == DivePhase.Ascend,
                "地下: 所有其他玩家从客户端消失后继续上浮");
        }

        // Enemy / combat pins below ground; a surface interrupt immediately retreats.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32;
            var enemy = carrot + new Vector3(DiveHunt.EnemyRadius - 0.5f, 0, 0);
            var wait = d.Tick(t + 10000, scan, 1, [marker], [], [enemy], false, false);
            check(wait.Action == DiveAction.WaitHidden && d.Phase == DivePhase.WaitClear, "地下: 目标附近有敌人不应用道具");
            var combat = d.Tick(t + 10500, scan, 1, [marker], [], [], false, true);
            check(combat.Action == DiveAction.WaitHidden && d.Phase == DivePhase.WaitClear, "地下: 战斗状态不上浮");
            check(d.Tick(t + 11000, scan, 1, [marker], [], [], false, false).Action == DiveAction.WaitHidden,
                "地下: 脱战后重新等待安全窗口");
            var ascend = d.Tick(t + 11000 + DiveHunt.ClearMs, scan, 1, [marker], [], [], false, false);
            check(ascend.Action == DiveAction.MoveUnderground && ascend.Goal == carrot, "地下: 敌情消失且脱战后才上浮");
            // Mid-ascent appearance of an enemy: go back to the underground hold point.
            var mid = Vector3.Lerp(scan, carrot, 0.6f);
            var retreat = d.Tick(t + 11400, mid, 1, [marker], [], [enemy], false, false);
            check(retreat.Action == DiveAction.MoveUnderground && retreat.Goal == scan && d.Phase == DivePhase.Retreat,
                "地下: 上浮途中出现敌人立即退回");
            var back = d.Tick(t + 11416, scan, 1, [marker], [], [enemy], false, false);
            check(back.Action == DiveAction.WaitHidden && d.Phase == DivePhase.WaitClear, "地下: 退回原扫描层继续等待");
        }
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32;
            t += DiveHunt.ClearMs;
            check(d.Tick(t, scan, 1, [marker], [], [], false, false).Action == DiveAction.MoveUnderground, "地下: 正常进入上浮");
            check(d.Tick(t + 16, carrot, 1, [marker], [], [], false, false).Action == DiveAction.WaitSurface, "地下: 正常到达地面");
            var stranger = carrot + new Vector3(3, 0, 0);
            var retreat = d.Tick(t + 200, carrot, 1, [marker], [stranger], [], false, false);
            check(retreat.Action == DiveAction.MoveUnderground && retreat.Goal == scan && d.Phase == DivePhase.Retreat,
                "地下: 地面突然来其他人立即下潜");
            check(d.Tick(t + 1000, carrot, 1, [marker], [], [], false, true).Action == DiveAction.MoveUnderground &&
                d.Phase == DivePhase.Retreat, "地下: 下潜途中进入战斗仍保持地下目标");
            d.Tick(t + 2000, scan, 1, [marker], [], [], false, false);
            check(d.Phase == DivePhase.WaitClear, "地下: 回到地下后重新检查安全");
        }
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            check(d.Tick(t, scan, 1, [marker], [], [], false, false).Action == DiveAction.MoveUnderground, "地下: 准备验证落地后的全量玩家检测");
            check(d.Tick(t + 16, carrot, 1, [marker], [], [], false, false).Action == DiveAction.WaitSurface && d.Phase == DivePhase.Surface,
                "地下: 验证落地后的全量玩家检测时先正常落地");
            var veryFar = new Vector3(-987654, 43210, 543210);
            var retreat = d.Tick(t + 32, carrot, 1, [marker], [veryFar], [], false, false);
            check(retreat.Action == DiveAction.MoveUnderground && retreat.Goal == scan && d.Phase == DivePhase.Retreat &&
                retreat.FollowTerrain && retreat.Label.Contains("立即退回地下"),
                "地下: 已到地面后只要客户端加载了任意远处玩家也立即退回地下");
        }

        // Existing chest near a confirmed marker must never consume a carrot.
        {
            long t = 1000;
            var d = ReachScan(out var scan, out var carrot, out var marker, stock: 2);
            var box = BoxAt(carrot + Vector3.UnitX);
            var old = d.Tick(t + 32 + DiveHunt.ClearMs, scan, 2, [marker, box], [], [], false, false);
            check(old.Action == DiveAction.Stop && d.Done == 0 && old.Label.Contains("已有兔箱"), "地下: 地下扫描到旧箱则停止，不浮面不使用");
            check(d.Left == 25, "地下: 异常结束不把候选点误记为已处理");
        }

        // Missing ground marker sends us back down and requires a fresh confirmation.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 1, [marker], [], [], false, false);
            var lost = d.Tick(t + 10, carrot, 1, [], [], [], false, false);
            check(lost.Action == DiveAction.WaitSurface && d.Phase == DivePhase.Surface, "地下: 地面标记晚加载时先等待");
            check(d.Tick(t + 10 + DiveHunt.MissingMarkerMs - 1, carrot, 1, [], [], [], false, false).Action == DiveAction.WaitSurface,
                "地下: 标记短暂不可见不立刻下潜");
            var retreat = d.Tick(t + 10 + DiveHunt.MissingMarkerMs, carrot, 1, [], [], [], false, false);
            check(retreat.Action == DiveAction.MoveUnderground && retreat.Goal == scan && d.Phase == DivePhase.Retreat,
                "地下: 地面标记持续不可见则回地下重新识别");
            var back = d.Tick(t + 20 + DiveHunt.MissingMarkerMs, scan, 1, [marker], [], [], false, false);
            check(back.Action == DiveAction.WaitHidden && d.Phase == DivePhase.Scan && d.Done == 0, "地下: 回地下后重扫而非消耗道具");
        }

        // No marker at all: each of 25 candidates gets a full dwell and is ruled out, then stop.
        {
            var d = new DiveHunt(1346, false, 40, groundSpot);
            long t = 1000;
            var pos = groundSpot;
            var cmd = d.Tick(t, pos, 1, [], [], [], false, false);
            check(cmd.Action == DiveAction.MoveUnderground, "空图: 开始下潜");
            pos = cmd.Goal;
            for (int i = 0; i < 25; i++)
            {
                if (i > 0)
                {
                    cmd = d.Tick(++t, pos, 1, [], [], [], false, false);
                    check(cmd.Action == DiveAction.MoveUnderground, $"空图: 第{i + 1}个候选点在地下前往");
                    pos = cmd.Goal;
                }
                cmd = d.Tick(++t, pos, 1, [], [], [], false, false);
                check(cmd.Action == DiveAction.WaitHidden && d.Phase == DivePhase.Scan, $"空图: 第{i + 1}个候选点开始扫描");
                check(d.Tick(t + DiveHunt.ScanDwellMs - 1, pos, 1, [], [], [], false, false).Action == DiveAction.WaitHidden,
                    $"空图: 第{i + 1}个点扫描未满不下结论");
                cmd = d.Tick(t + DiveHunt.ScanDwellMs, pos, 1, [], [], [], false, false);
                if (i < 24) check(cmd.Action == DiveAction.WaitHidden && d.Skipped == i + 1 && d.Phase == DivePhase.Travel,
                    $"空图: 第{i + 1}个点无标记则记录并继续");
                t += DiveHunt.ScanDwellMs;
            }
            check(d.Skipped == 25 && d.Left == 0 && d.Done == 0 && d.Phase == DivePhase.Done && cmd.Action == DiveAction.Stop,
                "空图: 满25点后结束且不浮面不耗道具");
            check(!d.RoundComplete && d.ReturnReady, "单箱模式不续轮；整轮查完可接一次亚返回");
            var patrol = new DiveHunt(1346, true, 40, pos, true);
            var resumed = patrol.Tick(++t, pos, 1, [], [], [], false, false);
            check(patrol.Phase == DivePhase.Scan && patrol.Left == 25 && resumed.Action == DiveAction.WaitHidden,
                "原位置开始下一轮，不再次下潜");
            for (int i = 0; i < 25; i++)
            {
                patrol.Tick(t += DiveHunt.ScanDwellMs, pos, 1, [], [], [], false, false);
                if (i == 24) break;
                pos = patrol.Tick(++t, pos, 1, [], [], [], false, false).Goal;
                patrol.Tick(++t, pos, 1, [], [], [], false, false);
            }
            check(patrol.RoundComplete && patrol.ReturnReady && patrol.Left == 0, "巡查模式正常完成可亚返回或续轮");
        }

        // Previously processed points do not reuse a marker seen from the old position.
        {
            var d = new DiveHunt(1346, false, 40, groundSpot);
            long t = 1000;
            var down = d.Tick(t, groundSpot, 1, [], [], [], false, false);
            var atScan = d.Tick(t + 16, down.Goal, 1, [], [], [], false, false);
            check(atScan.Action == DiveAction.WaitHidden, "关联: 初始点进入扫描");
            var oldPos = down.Goal;
            var oldMarker = MarkerAt(oldPos + new Vector3(2, 1, 0), 31);
            d.Tick(t + 32, oldPos, 1, [], [], [], false, false);
            var skipped = d.Tick(t + 32 + DiveHunt.ScanDwellMs, oldPos, 1, [], [], [], false, false);
            check(skipped.Action == DiveAction.WaitHidden && d.Skipped == 1, "关联: 第一点无标记已记录");
            var next = d.Tick(t + 33 + DiveHunt.ScanDwellMs, oldPos, 1, [oldMarker], [], [], false, false);
            check(next.Action == DiveAction.MoveUnderground && next.Goal != oldPos, "关联: 前往下一点");
            var newPos = next.Goal;
            var newcomer = MarkerAt(newPos + new Vector3(1, 1, 0), 32);
            var arrive = d.Tick(t + 34 + DiveHunt.ScanDwellMs, newPos, 1, [oldMarker, newcomer], [], [], false, false);
            check(arrive.Action == DiveAction.WaitHidden && d.Phase == DivePhase.Scan, "关联: 抵达新候选点后开始识别");
            var look = d.Tick(t + 35 + DiveHunt.ScanDwellMs, newPos, 1, [oldMarker, newcomer], [], [], false, false);
            check(look.Action == DiveAction.WaitHidden && d.Phase == DivePhase.WaitClear, "关联: 旧标记不干扰新目标确认");
            var ascend = d.Tick(t + 35 + DiveHunt.ScanDwellMs + DiveHunt.ClearMs, newPos, 1, [oldMarker, newcomer], [], [], false, false);
            check(ascend.Action == DiveAction.MoveUnderground && ascend.Goal == newcomer.Pos, "关联: 上浮到新确认的标记而不是旧点");
        }

        // Use delays and failure reporting.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 1, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            var use = d.Tick(t, carrot, 1, [marker], [], [], false, false);
            check(use.Action == DiveAction.UseCarrot, "使用: 进入使用阶段");
            d.SentUse(t, 1);
            var waited = d.Tick(t + UseCheck.Interval - 1, carrot, 1, [marker], [], [], false, false);
            check(waited.Action == DiveAction.WaitSurface && d.Done == 0, "使用: 道具未消耗时先等待结果");
            var retry = d.Tick(t + UseCheck.Interval, carrot, 1, [marker], [], [], false, false);
            check(retry.Action == DiveAction.UseCarrot && retry.Id == marker.Id, "无读条无消耗时重试原标记");
            t += UseCheck.Interval;
            d.SentUse(t, 1);
            d.Use.Observe(Hunt.Item, 1);
            check(d.Tick(t + UseCheck.Interval, carrot, 1, [marker], [], [], false, false).Action == DiveAction.WaitSurface &&
                d.Use.Attempts == 2, "第二次发起读条后停止重试");
            var timeout = d.Tick(t + DiveHunt.UseResultTimeoutMs, carrot, 1, [marker], [], [], false, false);
            check(timeout.Action == DiveAction.Stop && d.Done == 0 && timeout.Label.Contains("读条"), "使用: 读条后库存未变时明确停机");
            var ignored = new DiveHunt(1346, false, 40, groundSpot);
            ignored.SentUse(1, 1);
            ignored.SentOpen(2);
            check(ignored.Phase == DivePhase.Descent, "使用: 非预期阶段不接受原生结果回调");
        }
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 1, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            d.SentUse(t, 1);
            var timeout = d.Tick(t + DiveHunt.UseResultTimeoutMs, carrot, 0, [marker], [], [], false, false);
            check(timeout.Action == DiveAction.Stop && timeout.Label.Contains("已消耗道具") && d.Done == 0, "使用: 道具已扣但箱未出现要人工检查");
        }

        // Chest walking, throttled retries, and limit.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 1, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            d.SentUse(t, 1);
            var chestPos = carrot + new Vector3(4, 0, 0);
            var box = BoxAt(chestPos);
            var move = d.Tick(t + 100, carrot, 0, [marker, box], [], [], false, false);
            check(move.Action == DiveAction.MoveGround && move.Goal == chestPos, "开箱: 距离超过两米交给地表导航靠近");
            var open = d.Tick(t + 300, chestPos, 0, [marker, box], [], [], false, false);
            check(open.Action == DiveAction.OpenBox, "开箱: 到两米内请求交互");
            d.SentOpen(t + 300);
            check(d.Tick(t + 2799, chestPos, 0, [marker, box], [], [], false, false).Action == DiveAction.WaitSurface, "开箱: 重试有节流");
            check(d.Tick(t + 2800, chestPos, 0, [marker, box], [], [], false, false).Action == DiveAction.OpenBox, "开箱: 第一次无结果后重试");
            d.SentOpen(t + 2800);
            check(d.Tick(t + 5300, chestPos, 0, [marker, box], [], [], false, false).Action == DiveAction.OpenBox, "开箱: 第二次无结果后第三次尝试");
            d.SentOpen(t + 5300);
            var limit = d.Tick(t + 7800, chestPos, 0, [marker, box], [], [], false, false);
            check(limit.Action == DiveAction.Stop && limit.Label.Contains("仍可交互"), "开箱: 三次仍可选则停机交由人检查");
            check(d.Tick(t + 8000, chestPos, 0, [marker, box], [], [], false, false).Action == DiveAction.Stop &&
                d.Done == 0, "开箱: 失败尝试不虚报已开箱");
        }

        // Repeat mode: only a consumed carrot advances to the next candidate; re-enter descent from ground.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker, repeat: true, stock: 2);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 2, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 2, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            var use = d.Tick(t, carrot, 2, [marker], [], [], false, false);
            check(use.Action == DiveAction.UseCarrot, "循环: 使用前库存两根");
            d.SentUse(t, 2);
            var box = BoxAt(carrot + Vector3.UnitX);
            var open = d.Tick(t + 100, carrot, 1, [marker, box], [], [], false, false);
            check(open.Action == DiveAction.OpenBox, "循环: 使用后库存降到一根并发现兔箱");
            d.SentOpen(t + 110);
            d.Tick(t + 200, carrot, 1, [marker], [], [], false, false);
            t += 200 + 1800;
            var next = d.Tick(t, carrot, 1, [marker], [], [], false, false);
            check(next.Action == DiveAction.WaitSurface && d.Phase == DivePhase.Descent && d.Done == 1 && d.Left == 24,
                "循环: 开箱确认后记录已处理点并从地面准备再次下潜");
            var down = d.Tick(t + 16, carrot, 1, [marker], [], [], false, false);
            check(down.Action == DiveAction.MoveUnderground && down.Goal == new Vector3(carrot.X, carrot.Y - 40, carrot.Z),
                "循环: 从当前位置重新垂直下潜");
        }
        {
            var d = ReachScan(out var scan, out var carrot, out var marker, repeat: true, stock: 1);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 1, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            d.SentUse(t, 1);
            var box = BoxAt(carrot + Vector3.UnitX);
            d.SentOpen(t + 100);
            d.Tick(t + 200, carrot, 0, [marker], [], [], false, false);
            var finish = d.Tick(t + 2100, carrot, 0, [marker], [], [], false, false);
            check(finish.Action == DiveAction.Stop && d.Done == 1 && finish.Label.Contains("没有胡萝卜"), "循环: 最后一根已消耗则结束循环而非提前停");
            var fresh = ReachScan(out scan, out carrot, out marker, repeat: true, stock: 2);
            long u = 1000 + 32 + DiveHunt.ClearMs;
            fresh.Tick(u, scan, 2, [marker], [], [], false, false);
            u += 16;
            fresh.Tick(u, carrot, 2, [marker], [], [], false, false);
            u += DiveHunt.SurfaceSettleMs;
            fresh.SentUse(u, 2);
            var ghost = BoxAt(carrot + Vector3.UnitX);
            fresh.SentOpen(u + 100);
            fresh.Tick(u + 200, carrot, 2, [marker], [], [], false, false);
            var unconsumed = fresh.Tick(u + 2100, carrot, 2, [marker], [], [], false, false);
            check(unconsumed.Action == DiveAction.Stop && fresh.Done == 1 && fresh.Left == 25 && fresh.Label.Contains("核对掉落"),
                "循环: 库存未减少时停止而不是误判消耗继续");
        }

        // Surface dismount and nearby enemies, checked through public predictions as well.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            check(d.Tick(t, carrot, 1, [marker], [], [], true, false).Action == DiveAction.WaitSurface, "下坐骑: 到达地面");
            var dismount = d.Tick(t + DiveHunt.SurfaceSettleMs, carrot, 1, [marker], [], [], true, false);
            check(dismount.Action == DiveAction.Dismount && d.Phase == DivePhase.Surface, "下坐骑: 地面落稳后先下坐骑再使用");
            check(d.Tick(t + DiveHunt.SurfaceSettleMs + 100, carrot, 1, [marker], [], [], false, false).Action == DiveAction.UseCarrot,
                "下坐骑: 下坐骑后允许使用");

            var e = ReachScan(out var eScan, out var eCarrot, out var eMarker);
            long u = 1000 + 32 + DiveHunt.ClearMs;
            e.Tick(u, eScan, 1, [eMarker], [], [], false, false);
            u += 16;
            e.Tick(u, eCarrot, 1, [eMarker], [], [], false, false);
            var enemy = eCarrot + new Vector3(3, 0, 0);
            var flee = e.Tick(u + DiveHunt.SurfaceSettleMs, eCarrot, 1, [eMarker], [], [enemy], false, false);
            check(flee.Action == DiveAction.MoveUnderground && flee.Goal == eScan && e.Phase == DivePhase.Retreat,
                "地下: 地面附近出现敌人则在使用前撤回地下");
        }

        // A surface position that drifted away from the confirmed marker must not consume a carrot.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 1, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            var offset = carrot + new Vector3(DiveHunt.GroundUseRadius + 0.1f, 0, 0);
            var stopped = d.Tick(t, offset, 1, [marker], [], [], false, false);
            check(stopped.Action == DiveAction.Stop && d.Done == 0 && stopped.Label.Contains("偏离"),
                "地下: 地面上浮落点偏离标记时不使用道具");
        }

        // Once the carrot request has been sent, opening the chest is a committed action. Nearby
        // enemies, combat and other players (even far-away loaded ones) must never send us back
        // underground or break off the interaction; only a real result/timeout ends the attempt.
        {
            var d = ReachScan(out var scan, out var carrot, out var marker);
            long t = 1000 + 32 + DiveHunt.ClearMs;
            d.Tick(t, scan, 1, [marker], [], [], false, false);
            t += 16;
            d.Tick(t, carrot, 1, [marker], [], [], false, false);
            t += DiveHunt.SurfaceSettleMs;
            d.SentUse(t, 1);
            var box = BoxAt(carrot + new Vector3(5, 0, 0));
            var enemy = carrot + new Vector3(3, 0, 0);
            var stranger = new Vector3(-987654, 43210, 543210);
            long u = t + 100;
            var approach = d.Tick(u, carrot, 0, [marker, box], [stranger], [enemy], false, true);
            check(approach.Action == DiveAction.MoveGround && approach.Goal == box.Pos && !approach.FollowTerrain &&
                d.Phase == DivePhase.AwaitBox,
                "开箱绑定: 已使用胡萝卜后即使有人、敌人或进战斗也继续走向兔箱，绝不回地下");
            var near = box.Pos;
            var openAfterUse = d.Tick(u + 200, near, 0, [marker, box], [stranger], [enemy], false, true);
            check(openAfterUse.Action == DiveAction.OpenBox && openAfterUse.Id == box.Id && d.Phase == DivePhase.AwaitBox,
                "开箱绑定: 玩家靠近或切状态时仍继续交互兔箱");
            d.SentOpen(u + 200);
            var waiting = d.Tick(u + 400, near, 0, [marker, box], [stranger], [enemy], false, true);
            check(waiting.Action == DiveAction.WaitSurface && d.Phase == DivePhase.AwaitBox,
                "开箱绑定: 点过兔箱后有人围观也留在原地等结果，不中断逃跑");
            var strangerGone = d.Tick(u + 2300, near, 0, [marker], [], [enemy], false, true);
            check(strangerGone.Action == DiveAction.WaitSurface && d.Done == 0 && d.Phase == DivePhase.AwaitBox,
                "开箱绑定: 兔箱消失后的确认窗口内同样不会提前下潜");
            var doneAt = u + 4100;
            var finished = d.Tick(doneAt, near, 0, [marker], [], [enemy], false, true);
            check(finished.Action == DiveAction.Stop && d.Done == 1 && d.Phase == DivePhase.Done &&
                d.ReturnReady && finished.Label.Contains("开箱流程完成"),
                "开箱绑定: 兔箱消失并确认开箱后正常收尾并接亚返回，不因仍有人或战斗判失败");
        }

        // Resuming a paused run keeps its progress and phase, but time spent hovering does not
        // count as scanning or as the safety confirmation before ascending.
        {
            const long resumeAt = 10_000_000;
            var scanRun = new DiveHunt(1346, false, 40, groundSpot);
            var scanDown = scanRun.Tick(1000, groundSpot, 1, [], [], [], false, false);
            var scanPoint = scanDown.Goal;
            var atScan = scanRun.Tick(1016, scanPoint, 1, [], [], [], false, false);
            check(atScan.Action == DiveAction.WaitHidden && scanRun.Phase == DivePhase.Scan && scanRun.Skipped == 0,
                "暂停恢复: 无标记的空扫描进入观察窗口");
            scanRun.ResumeAfterPause(resumeAt);
            var justBefore = scanRun.Tick(resumeAt + DiveHunt.ScanDwellMs - 1, scanPoint, 1, [], [], [], false, false);
            check(justBefore.Action == DiveAction.WaitHidden && scanRun.Phase == DivePhase.Scan && scanRun.Skipped == 0,
                "暂停恢复: 扫描停留时间从恢复时重新计算，保留当前候选点与进度");
            var finishedDwell = scanRun.Tick(resumeAt + DiveHunt.ScanDwellMs, scanPoint, 1, [], [], [], false, false);
            check(finishedDwell.Action == DiveAction.WaitHidden && scanRun.Phase == DivePhase.Travel && scanRun.Skipped == 1,
                "暂停恢复: 恢复后的完整扫描窗口结束才排除无标记点");

            var clearRun = ReachScan(out var clearScan, out var clearCarrot, out var clearMarker);
            clearRun.ResumeAfterPause(resumeAt);
            var observedAt = resumeAt + 100;
            var beforeClear = clearRun.Tick(observedAt, clearScan, 1, [clearMarker], [], [], false, false);
            check(beforeClear.Action == DiveAction.WaitHidden && clearRun.Phase == DivePhase.WaitClear,
                "暂停恢复: 已确认的标记保留，但上浮前安全确认重新计时");
            var afterClear = clearRun.Tick(observedAt + DiveHunt.ClearMs, clearScan, 1, [clearMarker], [], [], false, false);
            check(afterClear.Action == DiveAction.MoveUnderground && afterClear.Goal == clearCarrot && clearRun.Phase == DivePhase.Ascend,
                "暂停恢复: 满足新的安全窗口后沿原标记路线继续上浮");
            clearRun.ResumeAfterPause(resumeAt + 100_000);
            var mid = Vector3.Lerp(clearScan, clearCarrot, 0.5f);
            var again = clearRun.Tick(resumeAt + 100_016, mid, 1, [clearMarker], [], [], false, false);
            check(again.Action == DiveAction.MoveUnderground && again.Goal == clearCarrot && clearRun.Phase == DivePhase.Ascend,
                "暂停恢复: 上浮途中暂停后继续飞向原确认的地面标记");
            check(clearRun.CanPauseUnderground, "暂停恢复: 上浮途中仍属于可暂停恢复的巡查阶段");
            clearRun.ResumeAfterPause(resumeAt + 100_032);
            var landed = clearRun.Tick(resumeAt + 100_048, clearCarrot, 1, [clearMarker], [], [], false, false);
            check(landed.Action == DiveAction.WaitSurface && clearRun.Phase == DivePhase.Surface && clearRun.CanPauseUnderground,
                "暂停恢复: 已交还地面控制、等待落稳时仍可中止并返回安全地面");
            // Once a run has finished, pressing stop while it is only waiting for the camp-return
            // action must not store it as a resumable patrol. It is done and must stay finished.
            var single = new DiveHunt(1346, false, 40, groundSpot);
            var descent = single.Tick(1_000, groundSpot, 1, [], [], [], false, false);
            check(descent.Action == DiveAction.MoveUnderground, "暂停恢复: 单轮巡查正常进入下潜阶段");
            single.ResumeAfterPause(resumeAt);
            check(single.CanPauseUnderground, "暂停恢复: 未完成的单轮巡查允许暂停");
            // Drive the real state machine to a normal finish using a tiny already-finished case:
            // no remaining stock is a Finish (not a normal round completion), so exercise the
            // round-complete path separately through a patrol with candidates exhausted.
            var done = new DiveHunt(1346, true, 40, groundSpot);
            var down = done.Tick(2_000, groundSpot, 1, [], [], [], false, false);
            check(done.CanPauseUnderground && down.Action == DiveAction.MoveUnderground,
                "暂停恢复: 尚未结束的巡逻可以暂停并恢复");
            // A marker-bearing run cannot exhaust all candidates until every waypoint is skipped or
            // completed, which needs full game observations; CanPauseUnderground's invariant is also
            // checked directly at the transitions below via a stock-zero finish.
            var finished = new DiveHunt(1346, false, 40, groundSpot);
            var exhausted = finished.Tick(3_000, groundSpot, 0, [], [], [], false, false);
            check(exhausted.Action == DiveAction.Stop && finished.Phase == DivePhase.Done && !finished.CanPauseUnderground,
                "暂停恢复: 已结束（Done）的巡查不得保存为可恢复进度");
        }

        // Enemy proximity is independent of the now-unbounded player visibility rule.
        check(DiveHunt.EnemyNear(new(0, 100, 0), [new(13.9f, 0, 0)], []) &&
            !DiveHunt.EnemyNear(new(0, 100, 0), [new(14.1f, 0, 0)], []), "半径: 地表敌人按水平14米警戒");
        check(DiveHunt.EnemyNear(new(0, 100, 0), [], [new(0, 100 + 13.9f, 0)]) &&
            !DiveHunt.EnemyNear(new(0, 100, 0), [], [new(0, 100 + 14.1f, 0)]), "半径: 其他玩家按三维距离作敌人预警");
    }
}
