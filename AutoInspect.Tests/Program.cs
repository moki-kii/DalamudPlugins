using AutoInspect;

int checks = 0;
void Check(bool condition)
{
    checks++;
    if (!condition) throw new Exception($"Failed assertion {checks}");
}
var ids = Enumerable.Range(1, 60000).Select(x => (uint)x).Where(Batch.Supported).ToArray();
Check(ids.Length == 60 && ids.Count(Batch.Box) == 9);
uint[] records = [50411, 50412, 50413, 52093, 52094, 52095];
Check(ids.Where(Batch.Record).SequenceEqual(records));
Check(!Batch.Supported(50414) && !Batch.Supported(50415));
foreach (var record in records)
{
    var test = new Batch();
    Check(!Batch.Box(record) && Batch.RequiresSpace(record));
    test.Start(record, 0);
    Frame ready = new(2, 2, true, false, false);
    Check(test.Tick(ready, 1) == Step.Select);
    Check(test.Tick(ready with { Prompt = true }, 2) == Step.Confirm);
    Check(test.Tick(ready with { Result = true, CanRepeat = true, Stock = 1, Generation = 1 }, 3) == Step.Repeat);
    Check(test.Status == "连续鉴定中" && test.Target == record);
    Check(test.Tick(ready with { Result = true, CanRepeat = true, Stock = 0, Generation = 2 }, 4) == Step.CloseResult);
    Check(test.Tick(ready with { Stock = 0 }, 5) == Step.Wait && !test.Running && test.Done == 2);
}
var b = new Batch();
b.Start(17341, 0);
Check(!b.Running);
foreach (var id in ids)
{
    b.Start(id, 0);
    Frame frame = new(1, 3, true, false, false);
    Check(b.Tick(frame, 0) == Step.Select);
    Check(b.Tick(frame, 500) == Step.Wait);
    var prompt = frame with { Prompt = true };
    Check(b.Tick(prompt, 600) == Step.Confirm);
    Check(b.Tick(prompt, 1200) == Step.Wait);
    var result = frame with { Result = true };
    Check(b.Tick(result, 1500) == Step.Wait);
    result = result with { Stock = 2 };
    Check(b.Tick(result, 1600) == Step.CloseResult);
    Check(b.Tick(result, 2400) == Step.Wait && b.Done == 1);
    frame = frame with { Stock = 2 };
    Check(b.Tick(frame, 2500) == Step.Select);
    Check(b.Tick(result with { Free = 0, Stock = 1 }, 3200) == Step.CloseResult);
    Check(b.Tick(frame with { Free = 0, Stock = 1 }, 3900) == (Batch.RequiresSpace(id) ? Step.Wait : Step.Select));
    Check(b.Running != Batch.RequiresSpace(id));
    b.Stop("取消");
    Check(b.Tick(prompt, 4600) == Step.Wait);
}
Frame f = new(1, 2, true, false, false);
foreach (var blocked in new[] { f with { Free = -1 }, f with { Free = 0 }, f with { Stock = 0 },
    f with { Prompt = true }, f with { Result = true } })
{
    b.Start(31357, 0);
    Check(b.Tick(blocked, 0) == Step.Wait && !b.Running);
}
b.Start(33797, 0);
Check(b.Tick(f, 0) == Step.Select);
Check(b.Tick(f with { Free = 0, Prompt = true }, 550) == Step.Wait && !b.Running);
b.Start(22508, 0);
Check(b.Tick(f, 0) == Step.Select);
Check(b.Tick(f, 16000) == Step.Wait && !b.Running);
b.Start(24007, 0);
Check(b.Tick(f, 0) == Step.Select);
Check(b.Tick(f with { Stock = 0 }, 600) == Step.Wait && !b.Running);
foreach (uint id in ids)
{
    b.Start(id, 0);
    var current = new Frame(1, 16, true, false, false, true);
    Check(b.Tick(current, 0) == Step.Select);
    current = current with { Prompt = true };
    Check(b.Tick(current with { PromptReady = false }, 8) == Step.Wait);
    if (Batch.RequiresSpace(id))
    {
        Check(b.Tick(current, 16) == Step.Confirm);
        Check(b.Tick(current, 17) == Step.Wait);
        current = current with { Result = true, Prompt = false, Stock = 15, FrameNumber = 2, Generation = 1 };
        Check(b.Tick(current, 50) == Step.Wait);
        Check(b.Tick(current, 51) == Step.Wait);
        Check(b.Tick(current with { FrameNumber = 3 }, 58) == Step.Repeat);
        Check(b.Initial == 16 && b.Remaining == 15);
        Check(b.Tick(current with { FrameNumber = 4, Stock = 14 }, 90) == Step.Wait);
        current = current with { Generation = 2, FrameNumber = 5, Stock = 14 };
        Check(b.Tick(current, 100) == Step.Wait);
        current = current with { FrameNumber = 6, Free = 0 };
        Check(b.Tick(current, 108) == Step.CloseResult);
        Check(b.Done == 2 && b.SteadyRate == 20);
        Check(b.Tick(current with { Result = false }, 109) == Step.Wait && !b.Running);
        Check(b.Status == "普通背包已满");
    }
    else
    {
        Check(b.Tick(current, 16) == Step.Confirm);
        current = current with { Result = true, Prompt = false, Ready = false };
        for (int i = 1; i <= 16; i++)
        {
            current = current with { Stock = 16 - i };
            if (i > 1) Check(b.Tick(current, i * 62 - 8) == Step.Wait);
            current = current with { Generation = i };
            Check(b.Tick(current, i * 62) == (i == 16 ? Step.CloseResult : Step.Repeat));
            Check(b.Tick(current, i * 62 + 8) == Step.Wait && b.Done == i);
        }
        Check(b.Rate > 16 && b.Rate < 16.2);
        Check(b.Tick(current with { Result = false }, 1000) == Step.Wait && !b.Running);
    }
    b.Stop("停止");
}
var t = new Timing();
t.Start();
t.Submit(7, 100);
t.Inventory(7, 105);
t.Inventory(6, 170);
t.Inventory(6, 200);
t.Result(212);
t.Result(221);
t.Complete(Step.Repeat, 6, 225);
Check(t.Repeats == 1 && t.Fallbacks == 0 && t.Summary.Contains("扣减 70") &&
    t.Summary.Contains("结果 112") && t.Summary.Contains("处理 125"));
t.Submit(6, 226);
t.Result(250);
t.Inventory(5, 270);
t.Complete(Step.CloseResult, 5, 271);
Check(t.Fallbacks == 1 && t.Summary.Contains("结果 24"));
t.End();
Check(!t.Active);
t.Start();
Check(t.Active && t.Repeats == 0 && t.Fallbacks == 0);
b.Start(24007, 0);
Check(b.Tick(f, 0) == Step.Select);
Check(b.Tick(f with { Prompt = true }, 0) == Step.Confirm);
var rapid = new Frame(0, 1, false, false, true, true, 100);
Check(b.Tick(rapid, 476) == Step.Repeat);
Check(b.Tick(rapid, 476) == Step.Wait);
Check(b.Tick(rapid with { Generation = 101 }, 477) == Step.Wait);
Check(b.Tick(rapid with { Generation = 101, Stock = 0 }, 478) == Step.CloseResult);
Check(b.Tick(rapid with { Generation = 101, Stock = 0 }, 478) == Step.Wait && b.Done == 2);
Check(b.Tick(rapid with { Result = false, Stock = 0 }, 479) == Step.Wait && !b.Running);
// Replay a full bag's worth of rewards, including stacks and delayed arrivals.
foreach (var box in ids.Where(Batch.Box))
{
    foreach (var empty in new[] { 1, 2, 35, 139 })
    {
        b.Start(box, 0);
        var state = new Frame(empty, 400, true, false, false, true);
        Check(b.Tick(state, 0) == Step.Select);
        Check(b.Tick(state with { Prompt = true }, 1) == Step.Confirm);
        int left = empty;
        long tick = 2;
        for (int i = 1; left > 0; i++)
        {
            state = state with { Stock = 400 - i, Result = true, FrameNumber = tick };
            if (i > 1) Check(b.Tick(state, tick++) == Step.Wait);
            if (i % 2 == 0) left--;
            state = state with { Generation = i, Free = left, FrameNumber = tick };
            if (left == 1)
            {
                Check(b.Tick(state, tick++) == Step.Wait);
                state = state with { FrameNumber = tick };
            }
            Check(b.Tick(state, tick++) == (left == 0 ? Step.CloseResult : Step.Repeat));
            Check(b.Done == i);
            Check(b.Tick(state, tick++) == Step.Wait);
        }
        Check(b.Tick(state with { Result = false }, tick) == Step.Wait && !b.Running);
        Check(b.Done == empty * 2);
    }
    b.Start(box, 0);
    Check(b.Tick(f with { Free = 2 }, 0) == Step.Select);
    Check(b.Tick(f with { Free = 2, Prompt = true }, 1) == Step.Confirm);
    Check(b.Tick(f with { Free = 2, Stock = 1, Result = true, CanRepeat = true }, 2) == Step.Repeat);
    Check(b.Tick(f with { Free = 2, Stock = 0, Result = true, CanRepeat = true, Generation = 1 }, 3) == Step.CloseResult);
    Check(b.Tick(f with { Stock = 0 }, 4) == Step.Wait && !b.Running);
    b.Start(box, 0);
    Check(b.Tick(f, 0) == Step.Select);
    Check(b.Tick(f with { Prompt = true }, 1) == Step.Confirm);
    Check(b.Tick(rapid with { Free = 1 }, 2) == Step.Wait);
    b.Stop("停止");
    Check(b.Tick(rapid with { FrameNumber = 1, Free = 1 }, 3) == Step.Wait && b.Done == 0);
}
t.Start(827);
Check(t.Territory == 827 && t.Averages == "samples=0");
t.Submit(6, 0);
t.Inventory(5, 1000);
t.Result(1100);
t.Complete(Step.Repeat, 5, 1120);
Check(t.Averages == "samples=0");
t.Submit(5, 1120);
t.Inventory(4, 1200);
t.Result(1220);
t.Complete(Step.Repeat, 4, 1250);
t.Submit(4, 1250);
t.Result(1330);
t.Inventory(3, 1350);
t.Complete(Step.Repeat, 3, 1360);
Check(t.Averages.Contains("samples=2 stockMs=90") && t.Averages.Contains("resultMs=90") && t.Averages.Contains("afterBothMs=20"));
t.Submit(3, 1360);
t.Inventory(2, 1470);
t.Complete(Step.CloseResult, 2, 1490);
Check(t.Averages.StartsWith("samples=2 "));
t.Start(732);
Check(t.Territory == 732 && t.Averages == "samples=0");
var bag = new BagBatch();
foreach (uint id in new uint[] {10088,16777,22357,32161,33441,36635,36636,41667,51268,52450})
{
    Check(BagBatch.IsBox(id));
    bag.Start(id, 3, 42, 0);
    Check(bag.Tick(1, 1, 3, false, false, false) == BagAction.Wait);
    Check(bag.Tick(2, 1, 3, true, false, false) == BagAction.OpenMenu);
    Check(bag.Tick(2, 1, 3, true, false, false, true) == BagAction.Use);
    Check(bag.Tick(3, 1, 3, true, false, false) == BagAction.Wait);
    Check(bag.Tick(4, 1, 2, true, false, false) == BagAction.Wait && bag.Done == 0);
    Check(bag.Tick(5, 1, 2, true, false, false) == BagAction.Wait && bag.Done == 1);
    Check(bag.Tick(6, 1, 2, true, false, false) == BagAction.OpenMenu);
    Check(bag.Tick(6, 1, 2, true, false, false, true) == BagAction.Use);
    Check(bag.Tick(7, 1, 1, true, false, false) == BagAction.Wait && bag.Done == 1);
    Check(bag.Tick(8, 0, 1, true, false, false) == BagAction.Wait && bag.Done == 2);
    Check(bag.Tick(9, 0, 1, true, false, false) == BagAction.Wait && !bag.Running);
}
Check(!BagBatch.IsBox(47094) && !BagBatch.IsBox(4614));
bag.Start(5214, 2, 42, 0);
Check(bag.Tick(1, 4, 2, true, false, false) == BagAction.Use);
Check(bag.Tick(2, 4, 2, true, true, true) == BagAction.Wait);
Check(bag.Tick(3, 4, 1, true, true, false) == BagAction.Wait);
Check(bag.Tick(4, 4, 1, true, true, true) == BagAction.Close);
Check(bag.Tick(5, 4, 1, true, true, true) == BagAction.Wait && bag.Done == 1);
Check(bag.Tick(6, 4, 1, true, false, false) == BagAction.Use);
Check(bag.Tick(7, 4, 0, true, true, true) == BagAction.Close);
Check(bag.Tick(8, 4, 0, true, false, false) == BagAction.Wait && !bag.Running && bag.Done == 2);
bag.Start(36635, 5, 42, 0);
Check(bag.Tick(1, 0, 5, true, false, false) == BagAction.Wait && !bag.Running);
bag.Start(36635, 5, 42, 0);
Check(bag.Tick(1, 1, 5, true, false, false) == BagAction.OpenMenu);
Check(bag.Tick(1, 1, 5, true, false, false, true) == BagAction.Use);
Check(bag.Tick(2, 1, 3, true, false, false) == BagAction.Wait && bag.Running);
Check(bag.Tick(1202, 1, 3, true, false, false) == BagAction.Wait && !bag.Running);
Check(BagBatch.SlotParam(0, 0) == 0 && BagBatch.SlotParam(3, 34) == 0x322);
foreach (uint boxId in new uint[] { 36635, 36636 })
{
    bag.Start(boxId, 4, 42, 0);
    BagAction Read(long ms, int stock, bool ready = true) => bag.Tick(ms, 1, stock, ready, false, false);
    Check(Read(1, 3, false) == BagAction.Wait);
    Check(Read(2, 7) == BagAction.OpenMenu && bag.Initial == 7);
    Check(bag.Tick(2, 1, 7, true, false, false, true) == BagAction.Use);
    Check(Read(3, 0) == BagAction.Wait && bag.Phase == "resync");
    Check(Read(4, 7) == BagAction.Wait && bag.Pending);
    Check(Read(5, 6) == BagAction.Wait && bag.Phase == "verify");
    Check(Read(6, 7) == BagAction.Wait && bag.Done == 0);
    Check(Read(7, 6) == BagAction.Wait && bag.Pending);
    Check(Read(8, 6) == BagAction.Wait && bag.Done == 1);
    Check(Read(9, 8) == BagAction.Wait && bag.Running);
    Check(Read(10, 6, false) == BagAction.Wait);
    Check(Read(11, 6) == BagAction.OpenMenu);
    Check(bag.Tick(11, 1, 6, true, false, false, true) == BagAction.Use);
    Check(Read(15012, 6) == BagAction.Wait && !bag.Running && bag.Status.Contains("结算超时"));
    bag.Start(boxId, 4, 42, 0);
    Check(Read(15001, 4, false) == BagAction.Wait && !bag.Running && bag.Status.Contains("可用超时"));
}
bag.Start(5214, 2, 42, 0);
Check(bag.Tick(1, 1, 2, true, true, true) == BagAction.Wait && !bag.Running);
bag.Start(5214, 2, 42, 0);
Check(bag.Tick(1, 1, 2, true, false, false) == BagAction.Use);
Check(bag.Tick(16000, 1, 2, true, false, false) == BagAction.Wait && !bag.Running);
Check(BagBatch.UseEntry("使用", false) && !BagBatch.UseEntry("使用", true));
Check(!BagBatch.UseEntry("丢弃", false) && !BagBatch.UseEntry("无法使用", false));
foreach (uint item in new uint[] {36635, 36636})
{
    var pos = BagBatch.SlotParam(1, 1);
    void Open()
    {
        bag.Start(item, 6, 132, 0);
        Check(bag.Tick(1, 58, 6, true, false, false, false, pos) == BagAction.OpenMenu);
        Check(!bag.Pending && bag.Phase == "menu");
        Check(bag.Tick(60, 58, 6, true, false, false, false, pos) == BagAction.Wait);
    }
    bag.Start(item, 6, 132, 0);
    Check(bag.Tick(1, 58, 6, true, false, false, true, pos) == BagAction.Wait && !bag.Running);
    Open();
    Check(bag.Tick(80, 58, 6, true, false, false, true, pos + 1) == BagAction.Wait && !bag.Running);
    Open();
    Check(bag.Tick(80, 58, 5, true, false, false, true, pos) == BagAction.Wait && !bag.Running);
    Open();
    Check(bag.Tick(80, 0, 6, true, false, false, true, pos) == BagAction.Wait && !bag.Running);
    Open();
    Check(bag.Tick(2600, 58, 6, true, false, false, false, pos) == BagAction.Wait && !bag.Running);
    Open();
    bag.Stop("停止");
    Check(bag.Tick(80, 58, 6, true, false, false, true, pos) == BagAction.Wait);
    Open();
    Check(bag.Tick(80, 58, 6, true, false, false, true, pos) == BagAction.Use);
    Check(bag.Tick(90, 58, 6, true, false, false, true, pos) == BagAction.Wait && bag.Pending);
    Check(bag.Tick(100, 57, 5, true, false, false) == BagAction.Wait);
    Check(bag.Tick(110, 57, 5, true, false, false) == BagAction.Wait && bag.Done == 1);
    Check(bag.Tick(120, 57, 5, true, false, false, false, pos) == BagAction.OpenMenu);
    bag.Stop("停止");
}
var hint = new Dictionary<uint, int>();
BagBatch.CountBox(hint, 5214, 1);
BagBatch.CountBox(hint, 22508, 2);
BagBatch.CountBox(hint, 36635, 0);
Check(hint.Count == 0 && BagBatch.HintText(0, 4) == "");
BagBatch.CountBox(hint, 36635, 3);
BagBatch.CountBox(hint, 36635, 2);
BagBatch.CountBox(hint, 36636, 1);
Check(hint.Count == 2 && hint[36635] == 5 && hint[36636] == 1);
Check(BagBatch.HintText(hint.Values.Sum(), 1) == "连续开箱 · 6 箱");
Check(BagBatch.HintText(6, 0) == "背包已满 · 6 箱");
Check(BagBatch.HintText(6, -1) == "");
var title = InventoryLayout.Position(false, new(27, 33), 998, 1.5f, new(190, 40), 80, new(0, 0), new(1210, 1063));
Check(title.X == 431 && title.Y == 52);
var compact = InventoryLayout.Position(false, new(120, 180), 260, 1, new(180, 30), 65, new(0, 0), new(800, 600));
Check(compact.Y + 30 < 180);
var corner = InventoryLayout.Position(false, new(640, 0), 160, 1, new(180, 40), 65, new(0, 0), new(800, 600));
Check(corner.X + 180 < 640 && corner.X >= 0 && corner.Y == 0);
foreach (float scale in new[] { .8f, 1f, 1.5f, 2f })
foreach (int width in new[] { 260, 500, 998 })
foreach (int x in new[] { 0, 120, 640 })
foreach (int y in new[] { 0, 180 })
{
    var pick = InventoryLayout.Position(true, new(x, y), width, scale, new(80, 40), 80, new(0, 0), new(1000, 800));
    var box = InventoryLayout.Position(false, new(x, y), width, scale, new(190, 40), 80, new(0, 0), new(1000, 800));
    Check(pick.X >= x + 64 * scale && (box.X >= pick.X + 80 || box.X + 190 <= pick.X || Math.Abs(box.Y - pick.Y) >= 40));
}
var extra = new Batch();
extra.Start(17341, 0, singleItemRow: true);
Check(extra.Tick(new(1, 2, true, false, false), 1) == Step.Select);
Check(extra.Tick(new(0, 2, true, true, false), 2) == Step.Wait && !extra.Running);
Console.WriteLine($"PASS {checks} checks / {ids.Length} NPC items + bag batches");
