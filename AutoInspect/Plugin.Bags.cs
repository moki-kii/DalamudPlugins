using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace AutoInspect;

public sealed unsafe partial class Plugin
{
    private readonly BagBatch bags = new();
    private readonly Dictionary<uint, int> choices = [];
    private bool showBags;
    private long lastBagLog;
    private (int Count, int Free, string Phase, uint Action, bool Ready) lastBagState;
    private void LogBagStop() =>
        log.Information($"AutoInspect bag={bags.Id} done={bags.Done} rate={bags.Rate:F2}/s territory={bags.Zone} phase={bags.Phase} initial={bags.Initial} expected={bags.Expected} lastStock={lastBagState.Count} free={free} stop={bags.Status}");

    private void StopAll(string reason)
    {
        if (bags.Running) { bags.Stop(reason); LogBagStop(); }
        if (batch.Running) batch.Stop(reason);
    }

    private void PollBags(long now)
    {
        choices.Clear();
        if (!visible || !client.IsLoggedIn || bags.Running && bags.Zone != client.TerritoryType)
        {
            free = -1;
            if (bags.Running) bags.Stop("角色或区域已切换");
            return;
        }
        var sheet = data.GetExcelSheet<Item>();
        var manager = InventoryManager.Instance();
        InventoryItem* target = null;
        uint slotParam = 0;
        free = -1;
        int empty = 0;
        for (int page = 0; page < 4; page++)
        {
            var bag = manager == null ? null : manager->GetInventoryContainer((InventoryType)page);
            if (bag == null || !bag->IsLoaded || bag->Size != 35 || bag->Items == null)
            {
                choices.Clear();
                if (bags.Running) bags.Stop("无法读取普通背包");
                return;
            }
            for (int i = 0; i < 35; i++)
            {
                var slot = bag->Items + i;
                uint id = slot->ItemId;
                if (id == 0) { empty++; continue; }
                if (bags.Running && id != bags.Id) continue;
                if (!BagBatch.IsBox(id) && (!slot->IsCollectable() || slot->Quantity != 1
                    || !sheet.TryGetRow(id, out var item) || item.AetherialReduce == 0)) continue;
                if (!names.ContainsKey(id)) names[id] = sheet.GetRow(id).Name.ExtractText();
                choices[id] = choices.GetValueOrDefault(id) + slot->Quantity;
                if (target == null && id == bags.Id)
                {
                    target = slot;
                    slotParam = BagBatch.SlotParam(page, i);
                }
            }
        }
        free = empty;
        if (!bags.Running) return;
        var actions = ActionManager.Instance();
        var agent = AgentPurify.Instance();
        var result = Find("PurifyResult");
        if (actions == null || agent == null || Find("SelectYesno") != null ||
            Find("PurifyDialog") != null || Find("PurifyAutoDialog") != null ||
            Find("ItemInspectionResult") != null || Find("ItemInspectionList") != null)
        {
            bags.Stop("请先处理其他窗口或操作");
            return;
        }
        // Use the game's item status. A separate recast group check can
        // disagree for items with no conventional action cooldown.
        uint actionStatus = bags.Reduce || target == null ? 0 : actions->GetActionStatus(ActionType.Item, bags.Id);
        bool ready = actions->AnimationLock <= 0 && actionStatus == 0;
        // CN PurifyResult value 13 changes from animation to results. Button 19 is OK.
        bool settled = false;
        if (result != null && result->NumBlockingAddons == 0 && result->AtkValuesCount > 13
            && result->AtkValues != null && result->AtkValues[13].Type == AtkValueType.UInt
            && result->AtkValues[13].UInt != 0)
        {
            var ok = result->GetComponentButtonById(19);
            settled = ok != null && ok->IsEnabled && agent->ResultAddonId == result->Id
                && agent->ResultItemId == bags.Id;
        }
        int count = choices.GetValueOrDefault(bags.Id);
        int expected = bags.Expected, done = bags.Done;
        var menu = Find("ContextMenu");
        var step = bags.Tick(now, free, count, ready, result != null, settled, menu != null, slotParam);
        var state = (count, free, bags.Phase, actionStatus, ready);
        if (state != lastBagState || step != BagAction.Wait || !bags.Running ||
            done != bags.Done || now - lastBagLog >= 2000)
        {
            lastBagState = state;
            lastBagLog = now;
            long elapsed = bags.SentAt == 0 ? 0 : now - bags.SentAt;
            log.Information($"AutoInspect bag={bags.Id} phase={bags.Phase} step={step} done={bags.Done} expected={expected} stock={count} free={free} ready={ready} actionStatus={actionStatus} lock={actions->AnimationLock:F3} elapsedMs={elapsed} result={result != null} settled={settled} status={bags.Status}");
        }
        switch (step)
        {
            case BagAction.OpenMenu:
                var inventory = AgentInventory.Instance();
                var context = AgentInventoryContext.Instance();
                if (context == null || inventory == null || target == null || target->ItemId != bags.Id ||
                    Find("InputNumeric") != null || Find("SelectOk") != null)
                {
                    bags.Stop("当前无法打开背包菜单");
                    break;
                }
                log.Information($"AutoInspect bag={bags.Id} openMenu page={(slotParam >> 8) + 1} slot={(slotParam & 255) + 1} stock={count} free={free}");
                context->OpenForItemSlot((InventoryType)(slotParam >> 8), (int)(slotParam & 255), 0, inventory->GetAddonId());
                break;
            case BagAction.Use:
                if (target == null || target->ItemId != bags.Id) bags.Stop("目标物品已变化");
                else if (bags.Reduce) agent->ReduceItem(target);
                else UseBoxMenu(menu, target, slotParam);
                break;
            case BagAction.Close:
                result->FireCallbackInt(0);
                break;
        }
    }

    private void UseBoxMenu(AtkUnitBase* menu, InventoryItem* target, uint position)
    {
        var context = AgentInventoryContext.Instance();
        var page = (InventoryType)(position >> 8);
        int slot = (int)(position & 255);
        if (menu == null || menu->NumBlockingAddons != 0 || context == null ||
            context->TargetInventoryId != page || context->TargetInventorySlotId != slot ||
            context->TargetInventorySlot != target || target->ItemId != bags.Id || target->Quantity <= 0 ||
            menu->AtkValues == null || menu->AtkValuesCount < 9 ||
            Find("InputNumeric") != null || Find("SelectOk") != null)
        {
            bags.Stop("背包菜单与目标箱子不匹配");
            return;
        }
        uint count = menu->AtkValues[0].UInt;
        if (count is 0 or > 32 || count + 8 > menu->AtkValuesCount)
        {
            bags.Stop("无法读取背包菜单");
            return;
        }
        // Menu entries vary with the item and installed context-menu plugins.
        for (int i = 0; i < count; i++)
        {
            var entry = menu->AtkValues[8 + i];
            if (entry.Type is not (AtkValueType.String or AtkValueType.ManagedString) || entry.String.Value == null) continue;
            string label = MemoryHelper.ReadSeStringNullTerminated((nint)entry.String.Value).TextValue;
            if (!BagBatch.UseEntry(label, context->IsContextItemDisabled(i))) continue;
            var args = stackalloc AtkValue[3];
            args[0] = new() { Type = AtkValueType.Int, Int = 0 };
            args[1] = new() { Type = AtkValueType.Int, Int = i };
            args[2] = new() { Type = AtkValueType.UInt, UInt = 0 };
            log.Information($"AutoInspect bag={bags.Id} request={bags.Done + 1} method=ContextMenu page={(int)page + 1} slot={slot + 1} useIndex={i} stock={bags.Expected} free={free}");
            menu->FireCallback(3, args, true);
            return;
        }
        bags.Stop("背包菜单没有可点击的「使用」选项");
    }

    private readonly Dictionary<uint, int> hintBoxes = [];
    private long hintRefresh;
    private string hintLabel = "";

    private void DrawBoxHint()
    {
        if (!supported || !client.IsLoggedIn || session != 0 || batch.Running || bags.Running)
        {
            hintRefresh = 0;
            return;
        }
        var bag = Find("InventoryExpansion");
        if (bag == null) bag = Find("InventoryLarge");
        if (bag == null) bag = Find("Inventory");
        if (bag == null)
        {
            hintRefresh = 0;
            return;
        }

        long now = Environment.TickCount64;
        if (now >= hintRefresh)
        {
            hintRefresh = now + 300;
            hintLabel = "";
            hintBoxes.Clear();
            try
            {
                int empty = ReadBags(0, out _, hintBoxes);
                if (empty < 0) return;
                foreach (var id in hintBoxes.Keys)
                    if (!names.ContainsKey(id)) names[id] = data.GetExcelSheet<Item>().GetRow(id).Name.ExtractText();
                hintLabel = BagBatch.HintText(hintBoxes.Values.Sum(), empty);
            }
            catch (Exception ex)
            {
                hintRefresh = now + 5000;
                log.Error(ex, "AutoInspect inventory hint");
                return;
            }
        }
        if (hintLabel.Length == 0 || bag->NumBlockingAddons != 0 || Find("ContextMenu") != null) return;

        var viewport = ImGui.GetMainViewport();
        var origin = viewport.Pos + new Vector2(bag->X, bag->Y);
        var edge = origin + new Vector2(bag->GetScaledWidth(true), bag->GetScaledHeight(true));
        var style = ImGui.GetStyle();
        var size = ImGui.CalcTextSize(hintLabel) + 2 * (style.FramePadding + style.WindowPadding);
        var limit = viewport.Pos + viewport.Size - size;
        var pos = new Vector2(edge.X + 3, origin.Y);
        if (pos.X > limit.X) pos.X = origin.X - size.X - 3;
        if (pos.X < viewport.Pos.X)
            pos = new Vector2(edge.X - size.X, origin.Y - size.Y - 3 >= viewport.Pos.Y
                ? origin.Y - size.Y - 3 : edge.Y + 3);
        ImGui.SetNextWindowPos(Vector2.Clamp(pos, viewport.Pos, Vector2.Max(viewport.Pos, limit)));
        ImGui.SetNextWindowSize(size);
        bool draw = ImGui.Begin("###AutoInspectBoxHint", ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBackground);
        try
        {
            if (!draw) return;
            if (ImGui.Button(hintLabel))
            {
                showBags = false;
                choices.Clear();
                OpenPanel();
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.BeginTooltip();
                foreach (var (id, count) in hintBoxes)
                    ImGui.TextUnformatted($"{names[id]} × {count}");
                ImGui.TextDisabled("点击选择箱子，手动开始开箱");
                ImGui.EndTooltip();
            }
        }
        finally { ImGui.End(); }
    }

    private void DrawBags()
    {
        if (showBags && bags.Id != 0)
        {
            ImGui.TextUnformatted($"{names[bags.Id]}    {bags.Done} / {bags.Initial}    {bags.Rate:F2} 件/秒");
            ImGui.TextUnformatted(bags.Status);
        }
        if (bags.Running)
        {
            if (ImGui.Button("停止连续操作")) StopAll("已手动停止");
            return;
        }
        ImGui.TextDisabled("打开 NPC 鉴定列表可连续鉴定或开锁箱。");
        if (choices.Count == 0)
        {
            ImGui.TextUnformatted("普通背包中未找到支持的箱子或可精选收藏品。");
            return;
        }
        ImGui.TextUnformatted("精选会消耗所选同名收藏品，包含所有收藏价值。");
        ImGui.BeginChild("bagItems", new(480, Math.Min(choices.Count, 9) * ImGui.GetFrameHeightWithSpacing()));
        foreach (var (id, count) in choices)
        {
            ImGui.BeginDisabled(free <= 0);
            if (ImGui.Button($"{(BagBatch.IsBox(id) ? "连续开箱" : "连续精选")}##bag{id}"))
            {
                bags.Start(id, count, client.TerritoryType, Environment.TickCount64);
                lastBagState = (count, free, "start", 0, false);
                log.Information($"AutoInspect bag={id} start stock={count} free={free} territory={bags.Zone}");
                showBags = true;
                next = 0;
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextUnformatted($"{names[id]} × {count}");
        }
        ImGui.EndChild();
    }
}
