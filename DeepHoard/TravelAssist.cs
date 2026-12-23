using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DeepDungeon.Fsd.Dalamud;
using DeepDungeon.Fsd.Dalamud.Actions;
using DeepDungeon.Fsd.Runtime;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace DeepHoard;

internal sealed class TravelAssist(FsdApplication app, Configuration cfg, IDalamudPluginInterface pi,
    IPluginLog log, IObjectTable objects, IPartyList party, ICondition conditions, IDataManager data)
{
    private readonly TravelPolicy policy = new();
    private const uint Sprint = 3, Peloton = 7557;
    private long suspendedUntil, lastSample, nextFoodScan;
    private Vector3 previous;
    private string status = "等待单人普通楼层";
    private string mealStatus = "";
    private readonly record struct Meal(uint Id, bool Hq);

    private string Name(Meal meal) => meal.Id == 0 ? "未选择" :
        (data.GetExcelSheet<Item>().GetRowOrDefault(meal.Id)?.Name.ExtractText() ?? "未知食品")
        + (meal.Hq ? " HQ" : " 普通");

    private unsafe Dictionary<Meal, int> Meals()
    {
        Dictionary<Meal, int> meals = [];
        var manager = InventoryManager.Instance();
        if (manager == null) return meals;
        var items = data.GetExcelSheet<Item>();
        for (int page = 0; page < 4; page++)
        {
            var bag = manager->GetInventoryContainer((InventoryType)((int)InventoryType.Inventory1 + page));
            if (bag == null || !bag->IsLoaded || bag->Size != 35) return [];
            for (int i = 0; i < 35; i++)
            {
                var slot = bag->GetInventorySlot(i);
                if (slot == null || slot->IsSymbolic || slot->ItemId == 0 || slot->Quantity <= 0 ||
                    slot->IsCollectable() || items.GetRowOrDefault(slot->ItemId) is not { } item ||
                    item.ItemUICategory.RowId != 46 || item.ItemAction.ValueNullable is not { } use ||
                    use.Data[0] != 48) continue;
                var key = new Meal(slot->ItemId, slot->IsHighQuality());
                meals[key] = meals.GetValueOrDefault(key) + slot->Quantity;
            }
        }
        return meals;
    }

    public void Suspend(long now)
    {
        suspendedUntil = now + 30000;
        status = "辅助检查异常，暂停 30 秒";
    }

    private long nextNotice;
    private string lastNotice = "";
    private byte noticeFloor;

    private void MealNotice(long now, string message, bool immediate = false)
    {
        if (!cfg.AutoMeal) return;
        mealStatus = message;
        byte floor = app.CurrentDeepDungeonState.Floor;
        if (!immediate && floor == noticeFloor && (message == lastNotice || now < nextNotice)) return;
        log.Information($"[Meal] floor={floor} item={cfg.MealId} hq={cfg.MealHq} {message}");
        lastNotice = message;
        noticeFloor = floor;
        nextNotice = now + 5000;
    }

    private unsafe bool TryMeal(long now, ActionManager* mgr)
    {
        if (cfg.MealId == 0) { MealNotice(now, "未选择食品"); return false; }
        if (app.MealBlock is { } block) { MealNotice(now, block); return false; }
        if (now < nextFoodScan) return false;
        nextFoodScan = now + 1000;
        var meal = new Meal(cfg.MealId, cfg.MealHq);
        if (!Meals().ContainsKey(meal))
        {
            MealNotice(now, "背包未就绪或缺少所选品质的食品");
            return false;
        }
        // Use the exact quality's native status. UseItem rechecks readiness and mechanic restrictions.
        uint code = mgr->GetActionStatus(ActionType.Item, meal.Id + (meal.Hq ? 1_000_000u : 0u));
        if (code != 0) { MealNotice(now, $"食品暂不可用 status={code}"); return false; }
        bool accepted = FsdItemExecutor.UseItem(meal.Id, meal.Hq);
        policy.Sent(now, TravelAction.Meal, accepted);
        MealNotice(now, accepted ? "已请求进食，等待效果确认" : "请求未受理，15 秒后重试", true);
        return true;
    }

    public unsafe void Tick(long now, bool fighting)
    {
        if (now < suspendedUntil) return;
        var s = app.CurrentDeepDungeonState;
        var p = objects.LocalPlayer;
        status = "等待单人普通楼层的安全赶路时机";
        if (cfg.Mode != CombatMode.BuiltIn || !app.IsRunActive || party.Length > 1 ||
            !s.IsValid || !s.IsInDuty || !s.IsInDeepDungeonTerritory || s.IsTransitioning ||
            s.Floor == 0 || s.FloorKind != DeepDungeonFloorKind.Mob ||
            p == null || p.IsDead || !p.IsTargetable || p.MaxHp == 0) return;

        var distance = Vector3.DistanceSquared(p.Position, previous);
        bool moving = now - lastSample <= 600 && distance is > .04f and < 36f;
        previous = p.Position;
        lastSample = now;
        bool fed = p.StatusList.Any(x => x.StatusId == 48);
        bool confirmed = fed && policy.AwaitingMeal;
        bool needFood = policy.CanCheckFood(now, fed) && cfg.AutoMeal;
        if (fed) MealNotice(now, confirmed ? "已确认进食效果" : "已有进食效果", confirmed);
        else if (policy.AwaitingMeal) MealNotice(now, "等待进食效果，暂不重复使用");
        if (!needFood && (!cfg.TravelSpeed || !moving)) return;
        if (policy.ActionLocked(now)) return;

        var obs = app.CombatObservation();
        var mgr = ActionManager.Instance();
        string? reason =
            fighting || app.CombatTarget != 0 || conditions[ConditionFlag.InCombat] ? "正在战斗或选敌" :
            conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
            conditions[ConditionFlag.OccupiedInCutSceneEvent] || conditions[ConditionFlag.OccupiedInEvent] ||
            conditions[ConditionFlag.SufferingStatusAffliction2] ? "正在切换或交互" :
            conditions[ConditionFlag.Casting] || p.IsCasting ? "正在施法" :
            cfg.Fsd.AutoUseRecoveryPotion && 100f * p.CurrentHp / p.MaxHp <= cfg.Fsd.RecoveryPotionHpThresholdPercent
                ? "优先回复药" :
            !obs.Ready || obs.Gate.Length != 0 ? "机制限制或观测未就绪" :
            mgr == null || mgr->ActionQueued || mgr->AnimationLock > 0 ||
            now - app.LastSkillAttempt().At < 1000 ? "等待动作结束" :
            pi.InstalledPlugins.Any(x => x.IsLoaded && (x.InternalName is "DeepHoard" or "NewFolder3" ||
                x.InternalName.StartsWith("RotationSolver", StringComparison.OrdinalIgnoreCase))) ? "存在冲突插件" : null;
        if (reason != null)
        {
            if (needFood) MealNotice(now, reason);
            return;
        }

        // Food checks also run during floor setup, at rest, and with travel buffs disabled.
        if (needFood && TryMeal(now, mgr)) return;
        if (!cfg.TravelSpeed || !moving || !app.CanUseTravelActions) return;
        bool boosted = p.StatusList.Any(x => x.StatusId is 50 or 1199 or 1985);
        bool ranged = p.ClassJob.RowId is 5 or 23 or 31 or 38 && p.Level >= 20;
        var action = policy.ChooseSpeed(now, moving, boosted,
            !boosted && mgr->GetActionStatus(ActionType.Action, Sprint) == 0,
            !boosted && ranged && mgr->GetActionStatus(ActionType.Action, Peloton) == 0);
        status = boosted ? "加速生效中" : "等待移动或冷却";
        if (action == TravelAction.None) return;
        bool accepted = FsdActionExecutor.TryUseAction(ActionType.Action,
            action == TravelAction.Sprint ? Sprint : Peloton, 0xE0000000UL, requireReady: true);
        policy.Sent(now, action, accepted);
        log.Information($"[Travel] floor={s.Floor} action={action} accepted={accepted}");
    }

    public void Draw()
    {
        ImGui.Separator();
        ImGui.TextUnformatted("单人赶路辅助 · 仅内置战斗模式");
        bool speed = cfg.TravelSpeed, food = cfg.AutoMeal;
        if (ImGui.Checkbox("自动疾跑与速行", ref speed))
        {
            cfg.TravelSpeed = speed;
            cfg.Save(cfg.Fsd);
        }
        if (ImGui.BeginCombo("背包食品", Name(new(cfg.MealId, cfg.MealHq))))
        {
            try
            {
                var meals = Meals();
                if (meals.Count == 0) ImGui.TextDisabled("普通背包中没有可用食品");
                foreach (var (meal, count) in meals)
                    if (ImGui.Selectable($"{Name(meal)} × {count}##{meal.Id}-{meal.Hq}", meal == new Meal(cfg.MealId, cfg.MealHq)))
                    {
                        cfg.MealId = meal.Id;
                        cfg.MealHq = meal.Hq;
                        mealStatus = "";
                        cfg.Save(cfg.Fsd);
                    }
            }
            finally { ImGui.EndCombo(); }
        }
        ImGui.BeginDisabled(cfg.MealId == 0);
        if (ImGui.Checkbox("入场无进食效果时自动吃，过期后补吃", ref food))
        {
            cfg.AutoMeal = food;
            cfg.Save(cfg.Fsd);
        }
        ImGui.EndDisabled();
        ImGui.TextWrapped("单人普通楼层脱战后即可进食，无需移动。保留已有食物效果，不切换品质。");
        ImGui.TextDisabled(status);
        if (cfg.AutoMeal && mealStatus.Length > 0) ImGui.TextDisabled(mealStatus);
    }
}
