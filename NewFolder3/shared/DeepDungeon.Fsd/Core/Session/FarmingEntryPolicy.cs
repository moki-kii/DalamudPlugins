// 简体中文界面修改，2026-12-18。
namespace DeepDungeon.Fsd.Core;

public enum FarmingEntryAction { Wait, Enter, Attach, Conflict }

/// <summary>Current observations only. Ready excludes loading and unavailable duty data.</summary>
public readonly record struct FarmingEntryFacts(bool Ready, bool InDuty, uint DungeonId, int Floor);

public readonly record struct FarmingEntryDecision(FarmingEntryAction Action, string Reason);

/// <summary>Select entry or attachment before this attempt has an active entry controller.</summary>
public static class FarmingEntryPolicy
{
    public static FarmingEntryDecision Decide(in FarmingEntryFacts facts, uint dungeonId, int entryFloor)
    {
        if (!facts.Ready || facts.InDuty && facts.Floor <= 0)
            return new(FarmingEntryAction.Wait, "等待过图、角色及副本数据。");
        if (!facts.InDuty)
            return new(FarmingEntryAction.Enter, "由入口确认来源并入场。");
        if (facts.DungeonId != dungeonId || facts.Floor < entryFloor || facts.Floor >= entryFloor + 10)
            return new(FarmingEntryAction.Conflict, "目前副本的地宫／层段与任务不符；保留副本与存档。");
        return new(FarmingEntryAction.Attach, "接管目前副本。");
    }
}
