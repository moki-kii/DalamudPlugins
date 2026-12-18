// 简体中文界面修改，2026-12-18。
namespace DeepDungeon.Fsd.Core;

public readonly record struct FarmingAttemptResult(int EntryFloor, bool DutyCompleted,
    bool DutyFailed, bool HarvestCompleted, bool Aborted);

public readonly record struct FarmingSessionDecision(bool CountCycle, int NextFloor,
    bool DeleteOwnedSave, bool RecoverFailure, string Error);

public static class FarmingSessionPolicy
{
    public static FarmingSessionDecision Decide(FarmingPlan plan, in FarmingAttemptResult result)
    {
        bool ownsSave = plan.SaveUse == SaveUse.Create;
        if (plan.SaveUse == SaveUse.Attached && (result.DutyFailed || result.Aborted))
            return new(false, result.EntryFloor, false, false, "诊断已停止；保留副本与存档，等待人工处理。");
        if (result.DutyFailed)
            return !plan.ProtectedSource && plan.ContinueOnFailure
                ? new(false, ownsSave ? plan.StartFloor : 0, ownsSave, true, string.Empty)
                : new(false, result.EntryFloor, false, false, "本次攻略失败，未计完成次数。");
        if (result.Aborted)
            return new(false, plan.StartFloor, ownsSave, false, "本次入本已中止，未计完成次数。");
        if (plan.ReusesSave)
            return new(result.HarvestCompleted, 0, false, false,
                result.HarvestCompleted ? string.Empty : "采集未正常收尾，未计完成次数。");
        if (!result.DutyCompleted)
            return new(false, result.EntryFloor, false, false, "未观测到通关或败北；保留存档，停止接续。");
        if (plan.Mode == FarmingMode.DeepProgression)
        {
            int terminalEntry = plan.DungeonId == 1 ? 191 : 91;
            if (result.EntryFloor < 1 || result.EntryFloor > terminalEntry || result.EntryFloor % 10 != 1)
                return new(false, result.EntryFloor, false, false, "攻略起点无效，停止接续。");
            return result.EntryFloor >= terminalEntry
                ? new(true, plan.StartFloor, ownsSave, false, string.Empty)
                : new(false, result.EntryFloor + 10, false, false, string.Empty);
        }
        return new(true, plan.StartFloor, ownsSave, false, string.Empty);
    }
}
