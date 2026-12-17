using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Memory;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AutoErrand;

/// <summary>任务对话文本表（按表名读取，例如雇员传唤铃与军队人事官菜单）。</summary>
[Sheet]
internal struct QuestDialogueText(ExcelPage page, uint offset, uint row) : IExcelRow<QuestDialogueText>
{
    public ExcelPage ExcelPage => page;
    public ReadOnlySeString Key => page.ReadString(offset, offset);
    public ReadOnlySeString Value => page.ReadString(offset + 4, offset);
    public uint RowOffset => offset;
    public uint RowId => row;

    public static QuestDialogueText Create(ExcelPage page, uint offset, uint row) => new(page, offset, row);
}

/// <summary>对游戏原生界面（addon）的底层操作封装。</summary>
internal static unsafe class GameUi
{
    public const string RetainerList = "RetainerList";
    public const string RetainerTaskResult = "RetainerTaskResult";
    public const string RetainerTaskAsk = "RetainerTaskAsk";
    public const string RetainerTaskSupply = "RetainerTaskSupply";
    public const string SelectString = "SelectString";
    public const string SelectYesno = "SelectYesno";
    public const string GrandCompanySupplyList = "GrandCompanySupplyList";
    public const string GrandCompanySupplyReward = "GrandCompanySupplyReward";
    public const string GrandCompanyExchange = "GrandCompanyExchange";
    public const string ShopExchangeCurrencyDialog = "ShopExchangeCurrencyDialog";
    public const string RetainerBellSheet = "custom/000/CmnDefRetainerCall_00010";
    public const string GcOfficerSheet = "custom/000/ComDefGrandCompanyOfficer_00073";

    // 游戏文本表在运行期间不会变化，缓存查询结果，避免每个 tick 反复查 Excel。
    private static readonly Dictionary<uint, string> AddonTextCache = new();
    private static readonly Dictionary<uint, string> RetainerBellTextCache = new();
    private static readonly Dictionary<uint, string> ItemNameCache = new();
    private static string? gcDeliveryOptionCache;

    /// <summary>通过名字获取 addon，不存在时返回 null。</summary>
    public static AtkUnitBase* GetAddon(string name)
    {
        try
        {
            var ptr = Svc.GameGui.GetAddonByName(name, 1);
            return ptr.IsNull ? null : (AtkUnitBase*)ptr.Address;
        }
        catch
        {
            return null;
        }
    }

    public static T* GetAddon<T>(string name) where T : unmanaged => (T*)GetAddon(name);

    public static bool IsReady(AtkUnitBase* addon) => addon != null && addon->IsReady && addon->IsVisible;

    public static bool IsReady(string name)
    {
        var addon = GetAddon(name);
        return IsReady(addon);
    }

    public static AtkValue Int(int value) => new() { Type = AtkValueType.Int, Int = value };

    public static AtkValue UInt(uint value) => new() { Type = AtkValueType.UInt, UInt = value };

    public static AtkValue Bool(bool value) => new() { Type = AtkValueType.Bool, Bool = value };

    public static AtkValue Zero => new() { Type = AtkValueType.Undefined };

    public static void Fire(AtkUnitBase* addon, params AtkValue[] values)
    {
        if (addon == null) return;
        if (values.Length == 0)
        {
            addon->FireCallback(0, null, true);
            return;
        }

        fixed (AtkValue* ptr = values)
        {
            addon->FireCallback((uint)values.Length, ptr, true);
        }
    }

    public static bool ClickButton(AtkUnitBase* addon, AtkComponentButton* button)
    {
        if (addon == null || button == null || !button->IsEnabled) return false;
        var owner = button->OwnerNode;
        if (owner == null) return false;
        return SendClick(addon, &owner->AtkResNode);
    }

    public static bool ClickRadioButton(AtkUnitBase* addon, AtkComponentRadioButton* button)
    {
        if (addon == null || button == null || !button->IsEnabled) return false;
        var owner = button->OwnerNode;
        if (owner == null) return false;
        return SendClick(addon, &owner->AtkResNode);
    }

    public static bool ClickRadioNode(AtkUnitBase* addon, uint nodeId)
    {
        if (addon == null) return false;
        var node = addon->GetNodeById(nodeId);
        if (node == null) return false;
        var radio = node->GetAsAtkComponentRadioButton();
        if (radio == null) return false;
        return ClickRadioButton(addon, radio);
    }

    private static bool SendClick(AtkUnitBase* addon, AtkResNode* node)
    {
        if (addon == null || node == null) return false;
        var evt = node->AtkEventManager.Event;
        if (evt == null) return false;
        addon->ReceiveEvent(evt->State.EventType, (int)evt->Param, evt);
        return true;
    }

    public static string ReadString(AtkValue value)
    {
        if (value.Type is not (AtkValueType.String or AtkValueType.ConstString
            or AtkValueType.ManagedString or AtkValueType.WideString))
            return "";
        try
        {
            var ptr = value.Type == AtkValueType.WideString
                ? (nint)value.WideString
                : (nint)value.String.Value;
            return ptr == 0 ? "" : MemoryHelper.ReadStringNullTerminated(ptr);
        }
        catch
        {
            return "";
        }
    }

    public static string GetYesnoText(AddonSelectYesno* addon)
    {
        if (addon == null || addon->PromptText == null) return "";
        try
        {
            return addon->PromptText->NodeText.ExtractText();
        }
        catch
        {
            return "";
        }
    }

    public static string GetSelectStringTitle(AddonSelectString* addon)
    {
        if (addon == null) return "";
        try
        {
            var node = addon->GetTextNodeById(2);
            return node == null ? "" : node->NodeText.ExtractText();
        }
        catch
        {
            return "";
        }
    }

    public static List<(int Index, string Text)> GetSelectStringEntries(AddonSelectString* addon)
    {
        var result = new List<(int, string)>();
        if (addon == null) return result;
        try
        {
            var menu = &addon->PopupMenu.PopupMenu;
            for (var i = 0; i < menu->EntryCount; i++)
            {
                var ptr = menu->EntryNames[i].Value;
                var text = ptr == null ? "" : MemoryHelper.ReadSeStringNullTerminated((nint)ptr).TextValue;
                result.Add((i, text));
            }
        }
        catch
        {
            // 界面正处于刷新中，下一次 tick 再读取。
        }

        return result;
    }

    /// <summary>选择 SelectString 中第一个已启用且文本以指定文本开头的选项。</summary>
    public static bool TrySelectString(AtkUnitBase* addon, params string[] candidates)
    {
        if (addon == null || candidates.Length == 0) return false;
        return TrySelectString(addon, GetSelectStringEntries((AddonSelectString*)addon), candidates);
    }

    /// <summary>使用已经读取好的选项列表进行匹配，避免同一帧重复解析菜单文本。</summary>
    public static bool TrySelectString(AtkUnitBase* addon, List<(int Index, string Text)> entries, params string[] candidates)
    {
        if (addon == null || entries.Count == 0 || candidates.Length == 0) return false;

        var list = addon->GetComponentListById(3);
        var wanted = new List<string>(candidates.Length);
        foreach (var candidate in candidates)
        {
            var normalizedCandidate = Normalize(candidate);
            if (normalizedCandidate.Length > 0) wanted.Add(normalizedCandidate);
        }

        if (wanted.Count == 0) return false;
        foreach (var (index, text) in entries)
        {
            var normalized = Normalize(text);
            if (normalized.Length == 0) continue;
            var matched = false;
            foreach (var candidate in wanted)
            {
                if (!normalized.StartsWith(candidate, StringComparison.OrdinalIgnoreCase)) continue;
                matched = true;
                break;
            }

            if (!matched) continue;

            if (list != null)
            {
                var renderer = list->GetItemRenderer(index);
                if (renderer == null || !renderer->IsEnabled) continue;
            }

            Fire(addon, Int(index));
            return true;
        }

        return false;
    }

    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (!char.IsWhiteSpace(c)) sb.Append(c);
        }

        return sb.ToString();
    }

    public static bool SameText(string? a, string? b)
    {
        var na = Normalize(a);
        return na.Length > 0 && na.Equals(Normalize(b), StringComparison.OrdinalIgnoreCase);
    }

    public static string AddonText(uint row)
    {
        if (AddonTextCache.TryGetValue(row, out var cached)) return cached;
        try
        {
            var text = Svc.Data.GetExcelSheet<Addon>()?.GetRowOrDefault(row)?.Text.ToDalamudString().TextValue ?? "";
            AddonTextCache[row] = text;
            return text;
        }
        catch
        {
            return "";
        }
    }

    /// <summary>从任务对话文本表读取一条文本；onlyFirstMacro 为 true 时只取第一个宏之前的部分。</summary>
    public static string SheetText(string sheetName, uint row, bool onlyFirstMacro = false)
    {
        try
        {
            var sheet = Svc.Data.GetExcelSheet<QuestDialogueText>(name: sheetName);
            if (sheet == null) return "";
            var rowData = sheet.GetRowOrDefault(row);
            if (rowData == null) return "";
            var se = rowData.Value.Value.ToDalamudString();
            if (!onlyFirstMacro) return se.TextValue;
            var sb = new StringBuilder();
            foreach (var payload in se.Payloads)
            {
                if (payload is not TextPayload text) break;
                sb.Append(text.Text);
            }

            return sb.ToString();
        }
        catch
        {
            return "";
        }
    }

    /// <summary>雇员传唤铃对话文本（含“快速探索”“查看委托报告”“重新委托”“离开”等选项）。</summary>
    public static string RetainerBellText(uint row)
    {
        if (RetainerBellTextCache.TryGetValue(row, out var cached)) return cached;
        var text = SheetText(RetainerBellSheet, row);
        RetainerBellTextCache[row] = text;
        return text;
    }

    /// <summary>军队人事官对话中的“筹备军需品 / 专家交付”选项，客户端语言自动适配。</summary>
    public static string GcDeliveryOption()
    {
        if (gcDeliveryOptionCache != null) return gcDeliveryOptionCache;
        var text = SheetText(GcOfficerSheet, 69, true);
        if (text.Length > 0) gcDeliveryOptionCache = text;
        return text;
    }

    public static readonly string[] GcDeliveryFallbacks =
    {
        "筹备军需品", "专家交付", "筹备军需", "Expert Delivery", "Provisioning", "Supply", "専門納品", "軍需品調達",
    };

    public static string[] GcDeliveryOptions()
    {
        var localized = GcDeliveryOption();
        return string.IsNullOrWhiteSpace(localized)
            ? GcDeliveryFallbacks
            : new[] { localized }.Concat(GcDeliveryFallbacks).ToArray();
    }

    public static string ItemName(uint itemId)
    {
        if (itemId == 0) return "未设置";
        if (ItemNameCache.TryGetValue(itemId, out var cached)) return cached;
        try
        {
            var name = Svc.Data.GetExcelSheet<Item>()?.GetRowOrDefault(itemId)?.Name.ToString() ?? $"#{itemId}";
            ItemNameCache[itemId] = name;
            return name;
        }
        catch
        {
            return $"#{itemId}";
        }
    }
}
