using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using PyrosBunny.Core;

namespace PyrosBunny;

internal sealed class Carrot(ICondition conditions) : ICarrot
{
    // EventItem.Singular row 2002482 in the CN client. Not the associated Action row.
    internal const uint Id = 2002482;
    public string Reason { get; private set; } = "";
    public unsafe UseResult TryUse(Action beforeUse)
    {
        Reason = "角色正在执行其他操作";
        if (conditions[ConditionFlag.InCombat] || conditions[ConditionFlag.Casting] || conditions[ConditionFlag.Casting87] ||
            conditions[ConditionFlag.Jumping] || conditions[ConditionFlag.Mounting] ||
            conditions[ConditionFlag.MountOrOrnamentTransition] || conditions[ConditionFlag.Occupied] ||
            conditions[ConditionFlag.OccupiedInEvent]) return UseResult.Wait;

        var manager = ActionManager.Instance();
        if (manager == null || manager->AnimationLock > 0 || manager->ActionQueued) return UseResult.Wait;
        var status = manager->GetActionStatus(ActionType.EventItem,Id);
        if (status != 0)
        {
            Reason = $"道具状态码 {status}";
            return UseResult.Wait;
        }
        Reason = "";
        beforeUse();
        return manager->UseAction(ActionType.EventItem,Id) ? UseResult.Sent : UseResult.Rejected;
    }
}
