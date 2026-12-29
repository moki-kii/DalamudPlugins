using AutoErrand.Automation;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;
using System.Numerics;

namespace AutoErrand;

public sealed unsafe partial class MainWindow
{
    private bool mainHand, offHand, armor, accessories, allowHq;
    private long refreshAt;
    private int shownFilter = -1;
    private readonly List<uint> candidates = new();

    internal void ResetDelivery()
    {
        (mainHand, offHand, armor, accessories, allowHq) = config.LastDelivery;
        refreshAt = 0;
        shownFilter = -1;
        candidates.Clear();
    }

    internal void DrawDelivery()
    {
        var gc = plugin.Gc;
        var supply = GameUi.GetAddon(GameUi.GrandCompanySupplyList);
        if (!config.Enabled || !config.AutoGcHandin || !Svc.ClientState.IsLoggedIn ||
            (!gc.IsBusy && !GameUi.IsReady(supply)))
        {
            if (shownFilter >= 0) ResetDelivery();
            return;
        }

        ImGui.SetNextWindowSize(new Vector2(520, 0), ImGuiCond.FirstUseEver);
        var visible = ImGui.Begin("军票交付  ·  AutoErrand###AutoErrandDelivery", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
        try
        {
            if (!visible) return;
            if (gc.IsBusy)
            {
                ImGui.TextUnformatted(gc.Status);
                if (ImGui.Button("停止本轮")) gc.Reset();
                return;
            }

            if (!GcAutomation.CanConfirm(supply))
            {
                ImGui.TextUnformatted("尚未开始。请切到「专家交付」页，并关闭已有确认框。");
                return;
            }

            var current = ((AddonGrandCompanySupplyList*)supply)->SelectedFilter;
            if (current is < 0 or > 2) return;
            if (shownFilter != current)
            {
                if (shownFilter < 0) ResetDelivery();
                refreshAt = 0;
                shownFilter = current;
            }
            ImGui.TextUnformatted($"当前筛选：{FilterLabels[current]}（在游戏列表中切换）");
            if (current == 0)
                ImGui.TextColored(new Vector4(1, .65f, .3f, 1), "注意：套装和兵装库中的装备也可能被交付。");
            ImGui.Separator();
            var changed = ImGui.Checkbox("主手", ref mainHand);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("副手", ref offHand);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("防具", ref armor);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("饰品", ref accessories);
            changed |= ImGui.Checkbox("允许提交 HQ 装备", ref allowHq);
            if (allowHq) ImGui.TextColored(new Vector4(1, .65f, .3f, 1), "本轮包含 HQ 装备。");
            else ImGui.TextDisabled("检测到同款 HQ 时，普通品质也一并跳过。");
            if (changed || Environment.TickCount64 >= refreshAt)
            {
                ReadCandidates(supply, candidates);
                refreshAt = Environment.TickCount64 + 300;
            }
            ImGui.TextUnformatted($"候选 {candidates.Count} 件（请核对下方清单）");
            if (candidates.Count > 0)
            {
                if (ImGui.BeginChild("Candidates", new Vector2(450, ImGui.GetTextLineHeightWithSpacing() * 5)))
                    foreach (var id in candidates) ImGui.TextUnformatted(GameUi.ItemName(id));
                ImGui.EndChild();
            }
            ImGui.Separator();
            DrawExchangeSettings();
            var exchange = config.ExchangeWhenFull && config.ExchangeItemId != 0;
            var unavailable = exchange && (config.ExchangeQuantity < 1 ||
                !exchangeItems.Any(item => item.ItemId == config.ExchangeItemId));
            if (unavailable) ImGui.TextUnformatted("请重新选择兑换物品和数量，或关闭兑换。");
            else if (!exchange) ImGui.TextUnformatted("军票接近上限时停止，不兑换。");
            else ImGui.TextUnformatted($"每次最多兑换 {GameUi.ItemName(config.ExchangeItemId)} × {config.ExchangeQuantity}，然后继续交付。");

            ImGui.BeginDisabled(candidates.Count == 0 || unavailable);
            if (ImGui.Button($"确认并批量交付（{candidates.Count} 件）", new Vector2(250, 0)))
            {
                var fresh = new List<uint>();
                ReadCandidates(supply, fresh);
                if (fresh.SequenceEqual(candidates) && gc.Confirm(new DeliveryPlan(
                    current, allowHq, exchange, config.ExchangeItemId, config.ExchangeQuantity, fresh.CountBy(id => id).ToDictionary())))
                {
                    config.LastDelivery = new(mainHand, offHand, armor, accessories, allowHq);
                    config.ExpertDeliveryFilter = current;
                    plugin.SaveConfig();
                    ResetDelivery();
                }
                else
                    refreshAt = 0;
            }
            ImGui.EndDisabled();
            ImGui.TextDisabled("下次沿用本次确认的设置，仍需手动开始。");
        }
        finally { ImGui.End(); }
    }

    private void ReadCandidates(FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase* supply, List<uint> result)
    {
        result.Clear();
        if (!mainHand && !offHand && !armor && !accessories) return;
        var sheet = Svc.Data.GetExcelSheet<Item>();
        foreach (var (_, id, seals) in GcAutomation.ReadExpertItems(supply))
        {
            if (id == 0 || seals == 0 || sheet.GetRowOrDefault(id) is not { } item) continue;
            var slot = item.EquipSlotCategory.Value;
            var selected = slot.MainHand > 0 ? mainHand : slot.OffHand > 0 ? offHand :
                slot.Head > 0 || slot.Body > 0 || slot.Gloves > 0 || slot.Legs > 0 || slot.Feet > 0 ? armor :
                (slot.Ears > 0 || slot.Neck > 0 || slot.Wrists > 0 || slot.FingerR > 0 || slot.FingerL > 0) && accessories;
            if (selected && GcAutomation.CheckQuality(id, allowHq)) result.Add(id);
        }
    }
}
