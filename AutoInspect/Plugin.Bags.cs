using Dalamud.Bindings.ImGui;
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

    private void StopAll(string reason)
    {
        if (bags.Running) bags.Stop(reason);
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
                if (target == null && id == bags.Id) target = slot;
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
        bool ready = actions->AnimationLock <= 0 &&
            (bags.Reduce || actions->GetActionStatus(ActionType.Item, bags.Id) == 0
                && actions->IsActionOffCooldown(ActionType.Item, bags.Id));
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
        switch (bags.Tick(now, free, count, ready, result != null, settled))
        {
            case BagAction.Use:
                if (target == null || target->ItemId != bags.Id) bags.Stop("目标物品已变化");
                else if (bags.Reduce) agent->ReduceItem(target);
                else if (!actions->UseAction(ActionType.Item, bags.Id, 0xE0000000UL, 0xFFFF))
                    bags.Stop("游戏未接受开箱请求");
                break;
            case BagAction.Close:
                result->FireCallbackInt(0);
                break;
        }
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
            if (ImGui.Button("停止连续操作")) bags.Stop("已手动停止");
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
