// Adapted from the local AutoLogos 1.1 project.
namespace PyrosBunny.Core.Mixing;

internal enum Phase : byte
{
    Ready = 4, Resetting = 5, Extracting = 6, Animation = 7, Result = 8,
    Previous = 9, Replace = 13, Store = 14
}

internal record Frame(Phase Phase, bool Dual, bool Updating, int[] Stock, byte[] Slots,
    byte FirstResult, byte SecondResult, bool Blocked = false)
{
    public string? Obstacle => Phase switch
    {
        Phase.Replace or Phase.Store or Phase.Previous => "请先处理魔素板上的待存储技能。",
        not Phase.Ready => "等待融合器就绪…",
        _ when Updating || Blocked => "等待融合器就绪…",
        _ when Slots.Any(x => x != 0) => "请先取回已放入的碎晶。",
        _ => null
    };
}

internal enum Operation { Place, Extract, Confirm }
internal readonly record struct Input(Operation Operation, int Side = 0, byte Shard = 0);

internal enum FusionOutcome { None, Success, InsufficientShards, AttemptsExhausted }

internal sealed class Fusion
{
    private enum Step { Idle, Filling, Pending, Reset }
    private Step step;
    private Selection choice;
    private int maxAttempts;
    public FusionOutcome Outcome { get; private set; }
    private int[] before = [];
    private int[] after = [];
    private readonly byte[] expected = new byte[6];
    private long earliest, deadline;

    public bool Running => step != Step.Idle;
    public Plan? Current { get; private set; }
    public int Attempts { get; private set; }
    public string Message { get; private set; } = "";

    public void Stop(string reason, FusionOutcome outcome = FusionOutcome.None)
    {
        Outcome = outcome;
        step = Step.Idle;
        Message = reason;
        Current = null;
    }

    public void Start(Frame state, Selection selection, long now, int limit)
    {
        if (Running) return;
        Attempts = 0;
        Outcome = FusionOutcome.None;
        if (!selection.IsValid || limit is < 1 or > 10) { Stop("文理组合或提取次数无效。"); return; }
        maxAttempts = limit;
        if (state.Obstacle is { } obstacle) { Stop(obstacle); return; }
        if (!state.Dual && selection.Second != 0) { Stop("尚未解锁灵极融合器。"); return; }
        choice = selection;
        BeginAttempt(state.Stock, now);
    }

    private void BeginAttempt(int[] inventory, long now)
    {
        if (!choice.Locked || Current == null) Current = Planner.Choose(choice, inventory);
        if (Current == null || Current.Available(inventory) < 1)
        {
            Stop(choice.Locked || choice.Astral != 0 || choice.Umbral != 0
                ? "指定配方的碎晶不足。" : "碎晶不足，无法凑齐配方。", FusionOutcome.InsufficientShards);
            return;
        }
        before = (int[])inventory.Clone();
        after = Current.Deduct(before);
        Array.Clear(expected);
        step = Step.Filling;
        Message = $"第 {Attempts + 1} 次 · 正在放入碎晶…";
        earliest = now + 200;
        deadline = now + 6000;
    }

    // Only the framework thread calls Tick. Never repeat a command on a timeout.
    public Input? Tick(Frame state, long now)
    {
        if (!Running || now < earliest) return null;
        if (now >= deadline)
        {
            Stop("等待游戏更新超时，已停止。请检查融合器。");
            return null;
        }
        if (choice.Second != 0 && !state.Dual) { Stop("灵极融合器不可用，已停止。"); return null; }

        switch (step)
        {
            case Step.Filling:
                if (state.Phase != Phase.Ready || state.Blocked ||
                    !before.AsSpan().SequenceEqual(state.Stock) ||
                    !expected.AsSpan().SequenceEqual(state.Slots))
                {
                    Stop("材料或界面发生变化，已停止。请检查槽位。");
                    return null;
                }
                if (state.Updating) return null;
                for (var i = 0; i < expected.Length; i++)
                {
                    if (expected[i] != 0 || Current!.Slots[i] == 0) continue;
                    expected[i] = Current.Slots[i];
                    earliest = now + 200;
                    return new(Operation.Place, i / 3, expected[i]);
                }
                Attempts++;
                step = Step.Pending;
                Message = $"第 {Attempts} 次 · 等待提取结果…";
                deadline = now + 30000;
                return new(Operation.Extract);

            case Step.Pending:
                if (state.Phase is Phase.Extracting or Phase.Animation) return null;
                if (state.Phase is Phase.Replace or Phase.Store)
                {
                    Stop("提取结束，请手动处理魔素板上的技能。");
                    return null;
                }
                if (state.Phase != Phase.Result)
                {
                    Stop("未能确认提取结果，已停止。");
                    return null;
                }
                // Zero in both result slots is the game's explicit failure state.
                if (state.FirstResult != 0 || state.SecondResult != 0)
                {
                    if (state.FirstResult != choice.First || state.SecondResult != choice.Second)
                    {
                        Stop("提取结果与目标不符，请手动检查。");
                        return null;
                    }
                    Stop($"第 {Attempts} 次提取成功。", FusionOutcome.Success);
                    return new(Operation.Confirm);
                }
                if (Attempts >= maxAttempts)
                {
                    Stop($"第 {Attempts} 次提取失败，已达到本次换岛的提取上限。", FusionOutcome.AttemptsExhausted);
                    return new(Operation.Confirm);
                }
                step = Step.Reset;
                Message = $"第 {Attempts} 次失败，正在核对剩余碎晶…";
                earliest = now + 400;
                deadline = now + 8000;
                return new(Operation.Confirm);

            case Step.Reset:
                if (state.Phase is Phase.Result or Phase.Resetting || state.Updating) return null;
                if (state.Obstacle != null) { Stop("融合器状态改变，已停止。"); return null; }
                // A delayed inventory update must never fund another attempt.
                if (!after.AsSpan().SequenceEqual(state.Stock)) return null;
                BeginAttempt(state.Stock, now);
                return null;
            default:
                return null;
        }
    }
}
