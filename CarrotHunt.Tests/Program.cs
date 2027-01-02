using System.Numerics;
using CarrotHunt;

int passed = 0;
void Check(bool ok, string title)
{
    if (!ok) throw new Exception(title);
    Console.WriteLine($"PASS {++passed}: {title}");
}
var origin = Vector3.Zero;
var mark = new Sight(1, Hunt.Marker, origin, false);
var box = new Sight(2, Hunt.Box, Vector3.UnitX, true);
var far = new Vector3(30, 0, 0);
Check(Spots.For(1252).Distinct().Count() == 25 && Spots.For(1346).Distinct().Count() == 25 &&
    Spots.For(0).Length == 0, "地图范围");
var allNorth = Spots.For(1346);
var standardNorth = Spots.For(1346, OptionalSpot.None);
Check(standardNorth.Length == 21 && standardNorth.SequenceEqual(allNorth.Where((_, i) => i is not (2 or 3 or 19 or 24))) &&
    Spots.For(1252, OptionalSpot.None).SequenceEqual(Spots.For(1252)),
    "点位开关: 全部关闭时北区保留21个普通点，四个特殊点与南区不受误伤");
Check(Spots.Optional.Length == 4 &&
    Spots.Optional.All(s => s.Number is 3 or 4 or 20 or 25 && allNorth[s.Number - 1] == s.Position &&
        !standardNorth.Contains(s.Position) && Spots.For(1346, s.Flag).Length == 22 &&
        Spots.For(1346, s.Flag).Contains(s.Position)),
    "点位开关: 浮岛A、浮岛B、浮岛C、高塔分别对应北区#3、#25、#20、#4且可独立恢复");
Check(Spots.Optional.Single(s => s.Flag == OptionalSpot.NorthFloatingIslandA).Position == new Vector3(-581, 161, 795) &&
    Spots.Optional.Single(s => s.Flag == OptionalSpot.NorthFloatingIslandB).Position == new Vector3(-956, 158, 720) &&
    Spots.Optional.Single(s => s.Flag == OptionalSpot.NorthFloatingIslandC).Position == new Vector3(-604, 160, 939) &&
    Spots.Optional.Single(s => s.Flag == OptionalSpot.NorthTower).Position == new Vector3(287, 143, -367) &&
    Spots.For(1346, OptionalSpot.NorthFloatingIslandA | OptionalSpot.NorthFloatingIslandB).Length == 23 &&
    Spots.For(1346, OptionalSpot.NorthFloatingIslandC).Length == 22 &&
    Spots.For(1346, OptionalSpot.All).SequenceEqual(allNorth),
    "点位开关: 用户确认的坐标映射固定，任意组合与全选正确");
Check(new Hunt(1346, false, OptionalSpot.None).Left == 21 &&
    new DiveHunt(1346, false, 40, origin, enabledSpots: OptionalSpot.None) is { Left: 21, EnabledSpots: OptionalSpot.None } &&
    new DiveHunt(1346, true, 40, origin, enabledSpots: OptionalSpot.NorthTower) is { Left: 22, EnabledSpots: OptionalSpot.NorthTower },
    "点位开关: 地表与地下巡查实际使用筛选后的候选集合并保留本轮选择");
var run = new Hunt(1252, false);
Check(run.Next(10, origin, 0, [mark]).Action == Act.Stop, "无库存");
Check(run.Next(20, origin, 1, [box]).Action == Act.Move, "不直接开已有箱");
Check(run.Next(30, origin, 1, [mark, box]).Action == Act.Stop, "旧箱防误用");
Check(run.Next(40, far, 1, [mark]).Goal == origin, "实际标记优先");
var use = run.Next(50, origin, 1, [mark]);
Check(use.Action == Act.Use && run.Next(60, origin, 1, [mark]) == use, "未发送不计消耗");
run.Sent(use, 60, 1);
Check(run.Next(300, origin, 1, [mark]).Action == Act.Wait, "不重复使用");
Check(run.Next(900, origin, 0, [box with {Pos = far}]).Action == Act.Wait, "忽略远箱");
Check(run.Next(1200, origin, 0, [box with {Targetable = false}]).Action == Act.Wait, "等待箱可选");
Check(run.Next(1400, origin, 0, [box with {Pos = new(4,0,0)}]).Action == Act.Move, "最后一根也追箱");
var open = run.Next(1500, origin, 0, [box]);
Check(open.Action == Act.Open && open.Id == 2, "锁定兔箱");
run.Sent(open, 1500, 0);
Check(run.Next(2000, origin, 0, []).Action == Act.Wait && run.Done == 0, "短暂消失不计数");
Check(run.Next(2300, origin, 0, [box]).Action == Act.Wait, "交互节流");
run.Next(3000, origin, 0, []);
Check(run.Next(5000, origin, 0, []).Action == Act.Stop && run.Done == 1, "持续消失结束单箱");
run = new(1346, true);
run.Sent(use, 100, 2);
Check(!run.Skip(origin) && run.Next(26000, origin, 1, [mark]).Action == Act.Stop, "用后超时停机");
for (int i = 0; i < 3; i++)
{
    var t = 27000 + i * 3000;
    var attempt = run.Next(t, origin, 1, [box]);
    Check(attempt.Action == Act.Open, "尝试交互");
    run.Sent(attempt, t, 1);
}
Check(run.Next(37000, origin, 1, [box]).Action == Act.Stop, "限制重试");
run = new(1252, true);
run.Sent(use, 100, 2);
run.Sent(run.Next(500, origin, 1, [box]), 500, 1);
run.Next(1000, origin, 1, []);
run.Next(3000, origin, 1, []);
Check(run.Next(4000, origin, 1, [mark]).Action != Act.Use, "循环不重复旧标记");
Check(run.Next(5000, origin, 1, [mark with { Id = 3 }]).Action == Act.Use, "同点新标记");
run = new(1252, false);
run.Sent(use, 100, 2);
var refilledOpen = run.Next(500, origin, 2, [box]);
Check(refilledOpen.Action == Act.Open && run.Use.BoxSeen && run.Use.Activated,
    "地表库存回补: 请求后兔箱已出现并交互即记为生效");
run.Sent(refilledOpen, 500, 2);
run.Next(1000, origin, 2, [mark with { Id = 3 }]);
var refilledDone = run.Next(2800, origin, 2, [mark with { Id = 3 }]);
Check(refilledDone.Action == Act.Stop && run.Done == 1 && run.ReturnReady && refilledDone.Label.Contains("开箱流程完成"),
    "地表库存回补: 兔箱消失后按单箱成功结束，新刷出的同点胡萝卜不导致误判失败");
Check(Danger.Near(origin, far, new(21,0,0)) && !Danger.Near(origin, far, new(-21,0,0)), "前方预警");
run = new(1252, true);
for (int i = 0; i < 25; i++)
{
    var t = 10000 * i + 1;
    var spot = run.Next(t, origin, 1, []).Goal;
    run.Next(t+1, spot, 1, []);
    run.Next(t+3000, spot, 1, []);
}
Check(run.Left == 0 && run.Next(300000, origin, 1, []).Action == Act.Stop, "空图有限巡查");
DiveTests.Run(Check);
TerrainTests.Run(Check);
var book = new MarkerBook();
Check(book.Remember(mark) && book.Points.Single() == mark.Pos, "不可选标记单次命中即保存");
Check(!book.Remember(box) && !book.Remember(mark with { Id = 99 }), "箱子与同点重载不重复提醒");
Check(book.Remember(mark with { Pos = far }) && book.Points.Count == 2, "同编号新位置独立记录");
book.Reset();
Check(book.Points.Count == 0 && book.Remember(mark), "新一轮重新提醒");
Hunt PendingUse()
{
    var h = new Hunt(1346, true);
    h.Sent(h.Next(100, origin, 2, [mark]), 100, 2);
    return h;
}
var pending = PendingUse();
for (var n = 1; n <= 2; n++)
{
    var at = 100 + n * UseCheck.Interval;
    Check(pending.Next(at-1, origin, 2, [mark]).Action == Act.Wait, "等待库存同步");
    var again = pending.Next(at, origin, 2, [mark]);
    Check(again.Action == Act.Use && again.Id == mark.Id, "仅重试原标记");
    pending.Sent(again, at, 2);
}
Check(pending.Next(9100, origin, 2, [mark]).Action == Act.Stop && pending.Use.Attempts == 3, "三次无响应停止");
pending = PendingUse();
pending.Use.Observe(Hunt.Item, 2);
Check(pending.Next(3100, origin, 2, [mark]).Action == Act.Wait, "读条已开始但尚未扣除");
pending = PendingUse();
Check(pending.Next(3100, origin, 1, [mark]).Action == Act.Wait, "错过读条但已扣除");
Check(pending.Next(3300, origin, 2, [mark]).Action == Act.Wait, "库存回升也不再补用");
pending = PendingUse();
pending.Next(1000, origin, 2, [mark, box with { Targetable=false }]);
Check(pending.Next(3100, origin, 2, [mark]).Action == Act.Wait, "看到过不可选兔箱也不再使用");
Check(PendingUse().Next(3100, origin, 2, [mark with { Id=20 }]).Action == Act.Stop, "标记已换停止");
Check(PendingUse().Next(3100, far, 2, [mark]).Action == Act.Stop, "移出使用范围停止");
pending = PendingUse();
pending.Use.Observe(21, 2);
Check(pending.Next(3100, origin, 2, [mark]).Action == Act.Use, "其他读条不当作胡萝卜");
var trip = new CampReturn(100, 1346);
Check(trip.Next(749,1346,false,0)==ReturnStep.Wait && trip.Next(750,1346,false,0)==ReturnStep.Request, "停稳后请求亚返回");
Check(!trip.AwaitingConfirmation, "亚返回未受理不点击确认框");
trip.Requested(750,582,false);
Check(!trip.AwaitingConfirmation, "亚返回被拒绝时不点击确认框");
Check(trip.Next(1000,1346,false,0)==ReturnStep.Wait && trip.Next(2250,1346,false,0)==ReturnStep.Request, "亚返回不可用时节流");
trip.Requested(2250,0,true);
Check(trip.AwaitingConfirmation && trip.LastConfirmationAt == 0, "亚返回受理后等待原生确认框");
trip.Confirm(2600);
Check(trip.LastConfirmationAt == 2600 && trip.AwaitingConfirmation, "确认框已点“是”后继续等待读条且不重复请求技能");
Check(trip.Next(4500,1346,false,41343)==ReturnStep.Wait && trip.CastSeen &&
    trip.Next(5500,1346,false,0)==ReturnStep.Wait, "受理后只等待切区");
Check(!trip.AwaitingConfirmation, "亚返回开始读条后不再点击确认框");
Check(trip.Next(5700,1346,true,0)==ReturnStep.Release, "加载时释放控制");
Check(new CampReturn(0,1252).Next(15000,1252,false,0)==ReturnStep.Abort, "亚返回超时不继续巡逻");
Check(new CampReturn(0,1252).Next(1200,1346,false,0)==ReturnStep.Release, "切区不请求返回");
Check(new CampReturn(0,1).Next(1200,1,false,0)==ReturnStep.Abort, "岛外禁止使用返回");
var exhausted = new Hunt(1346,true);
Check(exhausted.Next(10,origin,0,[]).Action==Act.Stop && !exhausted.RoundComplete && !exhausted.ReturnReady,
    "库存不足不是正常完成，不自动亚返回");
var checkedAll = new Hunt(1252,false);
for (int i = 0; i < 25; i++)
{
    var at = 20000 + i * 10000;
    var spot = checkedAll.Next(at, origin, 1, []).Goal;
    checkedAll.Next(at + 1, spot, 1, []);
    checkedAll.Next(at + 3000, spot, 1, []);
}
var checkedEnd = checkedAll.Next(400000, origin, 1, []);
Check(checkedEnd.Action == Act.Stop && checkedAll.ReturnReady && !checkedAll.RoundComplete,
    "地表单箱模式查完一轮虽不续轮，也允许接亚返回");
RouteAndWhitelistTests.Run(Check);
GuardTests.Run(Check, args);
