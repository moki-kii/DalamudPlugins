using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AutoErrand;

public sealed unsafe class MainWindow : Window
{
    private sealed class ExchangeItem
    {
        public uint ItemId;
        public string Name = string.Empty;
        public uint Seals;
        public uint Rank;
    }

    private static readonly string[] FilterLabels =
    {
        "显示所有物品",
        "隐去套装中的物品",
        "隐去兵装库中的物品",
    };

    private readonly Configuration config;
    private readonly Plugin plugin;
    private readonly List<ExchangeItem> exchangeItems = new();
    private string filter = string.Empty;
    private byte cachedGc;

    public MainWindow(Configuration config, Plugin plugin)
        : base("自动雇员与军票 AutoErrand###AutoErrandMain")
    {
        this.config = config;
        this.plugin = plugin;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 360),
            MaximumSize = new Vector2(900, 900),
        };
        this.Size = new Vector2(480, 560);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var enabled = this.config.Enabled;
        if (ImGui.Checkbox("启用插件", ref enabled))
        {
            this.config.Enabled = enabled;
            this.plugin.SaveConfig();
        }

        ImGui.SameLine();
        ImGui.TextDisabled(this.config.Enabled ? "运行中" : "已停用");
        ImGui.TextColored(new Vector4(0.65f, 0.85f, 1f, 1f), $"雇员：{this.plugin.RetainerStatus}");
        ImGui.TextColored(new Vector4(0.65f, 0.85f, 1f, 1f), $"军票：{this.plugin.GcStatus}");
        ImGui.TextWrapped("打开雇员列表会自动收取已完成委托，并按设置重派/派发快速探索；已出发且尚未完成的雇员会被跳过。列表保持打开时会持续等待，有雇员完成后自动继续。打开军队专家交付窗口会自动提交装备。雇员列表和专家交付窗口需由你手动打开。军票接近上限且配置了兑换时，插件会自动与附近的军票兑换员交互，买完后返回交付员；不包含寻路。");
        ImGui.Separator();

        ImGui.Text("雇员");
        var autoRetainers = this.config.AutoRetainers;
        if (ImGui.Checkbox("自动收雇员", ref autoRetainers))
        {
            this.config.AutoRetainers = autoRetainers;
            this.plugin.SaveConfig();
        }

        var autoRedeploy = this.config.AutoRedeploy;
        if (ImGui.Checkbox("收完后自动重派原委托", ref autoRedeploy))
        {
            this.config.AutoRedeploy = autoRedeploy;
            this.plugin.SaveConfig();
        }

        ImGui.TextDisabled("收取奖励后若未重派原委托，或雇员当前空闲，则为其派发快速探索。");
        var quickExplore = this.config.AssignQuickExploration;
        if (ImGui.Checkbox("空闲雇员派发快速探索", ref quickExplore))
        {
            this.config.AssignQuickExploration = quickExplore;
            this.plugin.SaveConfig();
        }

        ImGui.Separator();

        ImGui.Text("军票");
        var autoGc = this.config.AutoGcHandin;
        if (ImGui.Checkbox("自动交军票（专家交付）", ref autoGc))
        {
            this.config.AutoGcHandin = autoGc;
            this.plugin.SaveConfig();
        }

        var allowHq = this.config.AllowHq;
        if (ImGui.Checkbox("允许提交 HQ 装备", ref allowHq))
        {
            this.config.AllowHq = allowHq;
            this.plugin.SaveConfig();
        }

        ImGui.TextDisabled("关闭后遇到 HQ 确认会自动取消并跳过该物品；只提交不会让军票溢出的物品。");

        var deliveryFilter = Math.Clamp(this.config.ExpertDeliveryFilter, 0, 2);
        ImGui.SetNextItemWidth(280);
        if (ImGui.Combo("专家交付筛选", ref deliveryFilter, FilterLabels, FilterLabels.Length))
        {
            this.config.ExpertDeliveryFilter = deliveryFilter;
            this.plugin.SaveConfig();
        }

        ImGui.TextDisabled("筛选在打开专家交付窗口时生效；若窗口已经打开，请关闭后重新打开。");
        var exchangeWhenFull = this.config.ExchangeWhenFull;
        if (ImGui.Checkbox("军票满时兑换材料", ref exchangeWhenFull))
        {
            this.config.ExchangeWhenFull = exchangeWhenFull;
            this.plugin.SaveConfig();
        }

        this.DrawExchangePicker();

        ImGui.BeginDisabled(!this.config.ExchangeWhenFull);
        var quantity = this.config.ExchangeQuantity;
        ImGui.SetNextItemWidth(160);
        if (ImGui.InputInt("每次兑换数量", ref quantity))
        {
            this.config.ExchangeQuantity = Math.Clamp(quantity, 1, 999);
            this.plugin.SaveConfig();
        }

        ImGui.EndDisabled();
        ImGui.TextDisabled("军票接近上限（没有不会溢出的装备可交）时自动兑换，买完后返回继续交付；每次最多买满该数量，受背包与军票余额限制。");
        ImGui.Separator();

        var debugLog = this.config.DebugLog;
        if (ImGui.Checkbox("输出详细日志", ref debugLog))
        {
            this.config.DebugLog = debugLog;
            this.plugin.SaveConfig();
        }

        ImGui.Separator();
        ImGui.TextDisabled("使用提示：");
        ImGui.BulletText("打开雇员列表（传唤铃）后会自动逐个收取，不会帮你打开列表。");
        ImGui.BulletText("专家交付窗口需手动打开；兑换时请位于军票交付员/兑换员附近，插件不包含寻路。");
        ImGui.BulletText("若未找到可交互的 NPC，会在聊天框每 10 秒提示一次。");
        ImGui.Spacing();
        ImGui.TextDisabled("关闭窗口不影响自动功能；/autoerrand 重新打开本窗口。");
    }

    private void DrawExchangePicker()
    {
        if (!Svc.ClientState.IsLoggedIn || Svc.Objects.LocalPlayer == null)
        {
            ImGui.TextDisabled("兑换物品：登录角色后选择。");
            return;
        }

        var gc = PlayerState.Instance()->GrandCompany;
        if (gc is < 1 or > 3)
        {
            ImGui.TextDisabled("兑换物品：当前角色未加入军队。");
            return;
        }

        if (this.cachedGc != gc || this.exchangeItems.Count == 0)
        {
            this.RefreshExchangeItems(gc);
        }

        var preview = this.config.ExchangeItemId == 0
            ? "未选择（军票满时停止交付）"
            : $"{GameUi.ItemName(this.config.ExchangeItemId)}  #{this.config.ExchangeItemId}";

        ImGui.SetNextItemWidth(320);
        if (ImGui.BeginCombo("满军票兑换物品", preview))
        {
            ImGui.SetNextItemWidth(300);
            ImGui.InputTextWithHint("##exchangeFilter", "输入名称或物品 ID 搜索", ref this.filter, 64);
            var filter = this.filter.Trim();
            var count = 0;
            foreach (var item in this.exchangeItems)
            {
                if (filter.Length > 0 &&
                    !item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                    !item.ItemId.ToString().Contains(filter, StringComparison.Ordinal))
                {
                    continue;
                }

                var label = $"{item.Name}  军票 {item.Seals}  #{item.ItemId}";
                var selected = item.ItemId == this.config.ExchangeItemId;
                if (ImGui.Selectable(label + $"##ex{item.ItemId}", selected))
                {
                    this.config.ExchangeItemId = item.ItemId;
                    this.plugin.SaveConfig();
                }

                if (selected) ImGui.SetItemDefaultFocus();
                count++;
            }

            if (count == 0)
            {
                ImGui.TextDisabled(this.exchangeItems.Count == 0 ? "当前军队没有可用条目。" : "没有匹配的物品。");
            }

            ImGui.EndCombo();
        }

        if (this.config.ExchangeItemId != 0 && this.exchangeItems.All(x => x.ItemId != this.config.ExchangeItemId))
        {
            ImGui.TextColored(new Vector4(1f, 0.75f, 0.3f, 1f), "当前选择的物品不在本军队的兑换列表中，军票满时会停止并提示。");
        }

        if (this.config.ExchangeItemId != 0)
        {
            if (ImGui.Button("清除选择"))
            {
                this.config.ExchangeItemId = 0;
                this.plugin.SaveConfig();
            }
        }
    }

    private void RefreshExchangeItems(byte gc)
    {
        this.cachedGc = gc;
        this.exchangeItems.Clear();
        try
        {
            var categories = Svc.Data.GetExcelSheet<GCScripShopCategory>();
            var items = Svc.Data.GetSubrowExcelSheet<GCScripShopItem>();
            if (categories == null || items == null) return;

            var seen = new HashSet<uint>();
            foreach (var category in categories)
            {
                if (category.GrandCompany.RowId != gc) continue;
                if (category.RowId >= items.Count) continue;
                foreach (var entry in items[category.RowId])
                {
                    if (entry.CostGCSeals == 0 || entry.Item.RowId == 0) continue;
                    if (entry.Item.RowId is 6017 or 6018 or 6019 or 21072) continue;
                    if (!seen.Add(entry.Item.RowId)) continue;
                    this.exchangeItems.Add(new ExchangeItem
                    {
                        ItemId = entry.Item.RowId,
                        Name = GameUi.ItemName(entry.Item.RowId),
                        Seals = entry.CostGCSeals,
                        Rank = entry.RequiredGrandCompanyRank.RowId,
                    });
                }
            }

            this.exchangeItems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "读取军票兑换列表失败");
        }
    }
}
