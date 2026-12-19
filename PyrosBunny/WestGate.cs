using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using PyrosBunny.Core;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace PyrosBunny;

internal sealed unsafe class WestGate(IObjectTable objects, IGameGui gui, Coffers game) : IWestGate
{
    public string Issue { get; private set; } = "未找到岛内以太之光";

    public bool Open(PyrosShard shard)
    {
        var label = NorthRoutePlan.ShardName(shard);
        Issue = $"未找到{label}以太之光";
        if (game.Occupied || TargetSystem.Instance() == null) return false;
        var yes = gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        var menu = gui.GetAddonByName<AddonSelectString>("SelectString");
        if (yes != null && yes->IsVisible || menu != null && menu->IsVisible) return false;
        var baseId = NorthRoutePlan.ShardBaseId(shard);
        var pos = NorthRoutePlan.ShardPosition(shard);
        var node = objects.FirstOrDefault(o => o.ObjectKind == ObjectKind.EventObj && o.BaseId == baseId &&
            o.IsTargetable && Vector3.Distance(o.Position, pos) < 5);
        if (node == null) return false;
        TargetSystem.Instance()->InteractWithObject((NativeObject*)node.Address, true);
        Issue = "未收到传送菜单";
        return true;
    }

    public bool Select(PyrosShard destination)
    {
        var menu = gui.GetAddonByName<AddonSelectString>("SelectString");
        if (menu == null || !menu->IsVisible || !menu->IsReady || menu->PopupMenu.EntryNames == null ||
            menu->PopupMenu.EntryCount is <= 0 or > 32) return false;
        var target = NorthRoutePlan.ShardName(destination);
        bool pyrosMenu = false;
        for (int i = 0; i < menu->PopupMenu.EntryCount; i++)
        {
            var name = SeString.Parse(menu->PopupMenu.EntryNames[i].AsSpan()).TextValue;
            var trimmed = name.Trim();
            pyrosMenu |= trimmed.Contains("龙星观测站") || trimmed == "北点" ||
                trimmed.Contains("耐热实验场") || trimmed.Contains("碳酸岩挖掘场");
            bool match = destination == PyrosShard.Camp
                ? trimmed == target || trimmed.Contains(target)
                : trimmed.Contains(target);
            if (!match) continue;
            menu->FireCallbackInt(i);
            return true;
        }
        if (pyrosMenu) menu->Close(true);
        Issue = $"菜单中没有{target}，请检查是否已交感";
        return false;
    }

    public bool Confirm(PyrosShard destination)
    {
        var dialog = gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (dialog == null || !dialog->IsVisible || !dialog->IsReady || dialog->PromptText == null ||
            dialog->YesButton == null || !dialog->YesButton->IsEnabled) return false;
        var target = NorthRoutePlan.ShardName(destination);
        if (!SeString.Parse(dialog->PromptText->GetText().AsSpan()).TextValue.Contains(target)) return false;
        dialog->FireCallbackInt(0);
        return true;
    }
}
