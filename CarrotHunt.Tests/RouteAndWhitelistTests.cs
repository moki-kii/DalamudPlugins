using System.Numerics;
using CarrotHunt;

internal static class RouteAndWhitelistTests
{
    public static void Run(Action<bool, string> check)
    {
        // Selecting any floating-island target is an explicit opt-in for the southwest pocket.
        check(DiveRoute.AvoidSouthwest(OptionalSpot.None) && DiveRoute.AvoidSouthwest(OptionalSpot.NorthTower),
            "路线避让: 未选任何浮岛点时启用，只选高塔不解除");
        foreach (var only in new[]
                 {
                     OptionalSpot.NorthFloatingIslandA, OptionalSpot.NorthFloatingIslandB,
                     OptionalSpot.NorthFloatingIslandC,
                 })
            check(!DiveRoute.AvoidSouthwest(only) &&
                  !DiveRoute.AvoidSouthwest(only | OptionalSpot.NorthTower),
                $"路线避让: 选择 {only} 即明确解除限制");
        check(!DiveRoute.AvoidSouthwest(OptionalSpot.All), "路线避让: 全选后不再绕行");

        var origin = new Vector3(443, 70, 530);
        var north = new DiveHunt(1346, false, 40, origin, enabledSpots: OptionalSpot.None);
        var south = new DiveHunt(1252, false, 40, origin, enabledSpots: OptionalSpot.None);
        var northWithFloating = new DiveHunt(1346, false, 40, origin,
            enabledSpots: OptionalSpot.NorthFloatingIslandC);
        check(north.AvoidsSouthwestFloatingIslands && !northWithFloating.AvoidsSouthwestFloatingIslands &&
              !south.AvoidsSouthwestFloatingIslands,
            "路线避让: 仅北区1346生效，南区1252不继承北区禁区");

        Vector2 target = new(226, 904);
        check(DiveRoute.Plan(new Vector2(906, 906), target, true).SequenceEqual([target]),
            "路线避让: 安全侧直达不增加路点");
        Vector2 inside = new(-650, 700);
        check(DiveRoute.Plan(inside, target, false).SequenceEqual([target]),
            "路线避让: 玩家选择浮岛点时完全解除限制，允许原直线");
        check(!DiveRoute.Plan(inside, target, false).Any(p => p != target),
            "路线避让: 解除后不会偷偷插入绕行点");

        var ordinaryTargets = Spots.For(1346, OptionalSpot.None).Select(p => new Vector2(p.X, p.Z)).ToArray();
        check(ordinaryTargets.Length == 21, "路线避让: 默认北区21个普通目标");
        bool allSafe = true;
        foreach (var destination in ordinaryTargets)
        {
            // Every ordinary target is on the main-land side of the coast. From a normal
            // start northeast of the pocket the straight segment must remain usable.
            allSafe &= DiveRoute.Plan(new Vector2(906, 906), destination, true).SequenceEqual([destination]);
            var detour = DiveRoute.Plan(inside, destination, true);
            if (detour.Length < 2 || detour[^1] != destination || InsideOrOn(detour[0])) allSafe = false;
            for (int i = 1; i < detour.Length; i++)
                allSafe &= Clear(detour[i - 1], detour[i]);
        }
        check(allSafe, "路线避让: 非法起点的所有普通目标均先沿最近海岸出口离开，之后仅经过安全侧");

        // An outside-to-outside segment can still cross the convex forbidden area. Verify
        // the visibility-graph detour stays outside it and is longer than the blocked chord.
        Vector2 west = new(-2500, 900);
        var around = DiveRoute.Plan(west, target, true);
        bool aroundSafe = around.Length >= 3 && around[^1] == target && Clear(west, around[0]);
        for (int i = 1; i < around.Length; i++)
            aroundSafe &= !InsideOrOn(around[i]) && Clear(around[i - 1], around[i]);
        check(aroundSafe && Length(west, around) > Vector2.Distance(west, target) + 1f,
            "路线避让: 外部起终点直线穿越禁区时经安全侧顶点绕行，不穿岛下");

        // The controller starts from a resume point inside the pocket: the first tick must
        // use the planned coast guard and advance along it, not aim straight through the hull.
        var startInside = new Vector3(-650, 70, 700);
        var run = new DiveHunt(1346, false, 40, startInside, resumeHere: true,
            enabledSpots: OptionalSpot.None);
        var first = run.Tick(1000, startInside, 3, [], [], [], false, false);
        check(first.Action == DiveAction.MoveUnderground && run.Route.Count >= 2 &&
              !InsideOrOn(run.Route[0]) && Math.Abs(first.Goal.X - run.Route[0].X) < 0.001f &&
              Math.Abs(first.Goal.Z - run.Route[0].Y) < 0.001f && run.RouteIndex == 0 &&
              first.Label.Contains("绕行浮岛外缘", StringComparison.Ordinal),
            "路线避让: 地下巡查从禁区起步时先驶向安全侧，不沿原直线穿行");
        var atGuard = new Vector3(run.Route[0].X, startInside.Y, run.Route[0].Y);
        var afterGuard = run.Tick(1100, atGuard, 3, [], [], [], false, false);
        check(run.RouteIndex == 1 && afterGuard.Action == DiveAction.MoveUnderground &&
              Math.Abs(afterGuard.Goal.X - run.Route[1].X) < 0.001f &&
              Math.Abs(afterGuard.Goal.Z - run.Route[1].Y) < 0.001f,
            "路线避让: 到达0.8米路点半径后推进到下一段");

        var unrestricted = new DiveHunt(1346, false, 40, startInside, resumeHere: true,
            enabledSpots: OptionalSpot.NorthFloatingIslandC);
        var direct = unrestricted.Tick(1000, startInside, 3, [], [], [], false, false);
        check(unrestricted.Route.Count == 1 && !direct.Label.Contains("绕行浮岛外缘", StringComparison.Ordinal) &&
              Math.Abs(direct.Goal.X - unrestricted.Route[0].X) < 0.001f,
            "路线避让: 勾选浮岛C后控制器直达，无绕行状态");
        var southRun = new DiveHunt(1252, false, 40, new Vector3(-700, 80, 800), resumeHere: true,
            enabledSpots: OptionalSpot.None);
        var southMove = southRun.Tick(1000, new Vector3(-700, 80, 800), 3, [], [], [], false, false);
        check(southRun.Route.Count == 1 && !southMove.Label.Contains("绕行浮岛外缘", StringComparison.Ordinal),
            "路线避让: 南区地下路线不使用北区禁区");

        // Name-list rules are deliberately strict: blank or unknown names never open the gate.
        check(!PlayerWhitelist.Allows(null, "小雨") && !PlayerWhitelist.Allows([], "小雨") &&
              !PlayerWhitelist.Allows([""], "") && !PlayerWhitelist.Allows(["小雨"], "  ") &&
              !PlayerWhitelist.Allows([""], "小雨") && !PlayerWhitelist.Allows(["小雨"], "小雨晴"),
            "白名单: 空名单、空名字、空候选与不同名字均不放行");
        check(PlayerWhitelist.Normalize("  小雨  ") == "小雨" &&
              PlayerWhitelist.Allows([" 小雨 "], "小雨") &&
              PlayerWhitelist.Allows(["Alpha Beta"], "  ALPHA BETA  "),
            "白名单: 去首尾空白并按角色名大小写不敏感精确匹配");
        var names = new List<string>();
        check(PlayerWhitelist.Add(names, "  小雨 ") && names.SequenceEqual(["小雨"]) &&
              !PlayerWhitelist.Add(names, "小雨") && !PlayerWhitelist.Add(names, "  小雨 ") &&
              !PlayerWhitelist.Add(names, null) && !PlayerWhitelist.Add(names, "   "),
            "白名单: 加入时规范化，重复或空白不新增");
        check(!PlayerWhitelist.Add(names, "ALPHA BETA") || names.Count == 2,
            "白名单: 不同角色名可分别加入");
        check(PlayerWhitelist.Add(names, "第二人") && names.Count == 3 &&
              PlayerWhitelist.Remove(names, "  第二人 ") && names.SequenceEqual(["小雨", "ALPHA BETA"]) &&
              !PlayerWhitelist.Remove(names, "不存在") && PlayerWhitelist.Allows(names, "alpha beta"),
            "白名单: 移除以规范化名字匹配且不影响其他人");
        names.Add(" 第二人 ");
        names.Add("第二人");
        check(names.Count(n => PlayerWhitelist.Allows(names, n)) == 4 &&
              PlayerWhitelist.Remove(names, "第二人") && names.Count == 2,
            "白名单: 清理同名项不影响其他人，运行中增删即时由Allows反映");
    }

    private static float Length(Vector2 from, Vector2[] path)
    {
        float total = 0;
        foreach (var point in path)
        {
            total += Vector2.Distance(from, point);
            from = point;
        }
        return total;
    }

    // Inclusive point-in-convex-polygon test, independent of DiveRoute's own clipping math.
    private static bool InsideOrOn(Vector2 point)
    {
        bool positive = false, negative = false;
        var polygon = DiveRoute.SouthwestFloatingIslands;
        for (int i = 0; i < polygon.Length; i++)
        {
            Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Length];
            double cross = (b.X - a.X) * (point.Y - a.Y) - (b.Y - a.Y) * (point.X - a.X);
            if (cross > 1e-4) positive = true;
            if (cross < -1e-4) negative = true;
        }
        return !(positive && negative);
    }

    // Dense sampling is enough here because the navigation vertices keep a six-metre
    // clearance from the measured polygon.
    private static bool Clear(Vector2 a, Vector2 b)
    {
        for (int i = 0; i <= 512; i++)
        {
            float t = i / 512f;
            if (InsideOrOn(Vector2.Lerp(a, b, t))) return false;
        }
        return true;
    }
}
