using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using PyrosBunny.Core;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace PyrosBunny;

internal sealed unsafe class NpcRepair(IObjectTable objects, IGameGui gui) : IRepair
{
    private const uint Vendor=1026503;
    private ulong vendorId;
    private bool requested,confirmed;
    private int cost;

    public int? LowestPercent
    {
        get
        {
            var manager=InventoryManager.Instance();
            if (manager==null) return null;
            var bag=manager->GetInventoryContainer(InventoryType.EquippedItems);
            if (bag==null || !bag->IsLoaded || bag->Items==null) return null;
            int? min=null;
            for (int i=0;i<bag->Size;i++)
            {
                var item=bag->Items+i;
                if (item->ItemId==0 || i is 5 or 13) continue; // unused waist and soul crystal
                int value=item->GetCondition()/300; // 30,000 raw units = 100%, do not round 19.99% up
                min=Math.Min(min ?? value,value);
            }
            return min;
        }
    }

    public void Reset()
    {
        requested=confirmed=false;
        vendorId=0;
        cost=0;
    }

    public bool OpenShop()
    {
        var repair=gui.GetAddonByName<AddonRepair>("Repair");
        var prompt=gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (objects.LocalPlayer is not { } me || TargetSystem.Instance()==null ||
            repair!=null && repair->IsVisible || prompt!=null && prompt->IsVisible) return false;
        var npc=objects.FirstOrDefault(o=>o.ObjectKind==ObjectKind.EventNpc && o.BaseId==Vendor &&
            o.IsTargetable && o.Address!=0 && Vector3.Distance(o.Position,me.Position)<=4.5f);
        if (npc==null) return false;
        vendorId=npc.GameObjectId;
        TargetSystem.Instance()->InteractWithObject((NativeObject*)npc.Address,true);
        return true;
    }

    public RepairState Repair()
    {
        var window=gui.GetAddonByName<AddonRepair>("Repair");
        var dialog=gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (requested && LowestPercent is >=100)
        {
            if (dialog!=null && dialog->IsVisible) return RepairState.Waiting;
            if (window!=null && window->IsVisible) { window->Close(true); return RepairState.Waiting; }
            return RepairState.Done;
        }
        if (window==null || !window->IsReady || !window->IsVisible) return RepairState.Waiting;
        var agent=AgentRepair.Instance();
        var mgr=RepairManager.Instance();
        var inv=InventoryManager.Instance();
        if (agent==null || mgr==null || inv==null || vendorId==0 ||
            objects.SearchById(vendorId)?.BaseId!=Vendor || agent->IsSelfRepairOpen || agent->UseSelfRepair ||
            agent->NpcRepairCallback==null || agent->Filter!=AgentRepair.ItemFilter.Equipped)
            return RepairState.Failed;
        if (dialog!=null && dialog->IsVisible)
        {
            if (confirmed) return RepairState.Waiting;
            if (!requested || !dialog->IsReady || dialog->PromptText==null || dialog->YesButton==null ||
                !dialog->YesButton->IsEnabled) return RepairState.Waiting;
            var text=dialog->PromptText->GetText().ToString();
            // CN Addon 861 only. Never accept the all-inventories or self-repair prompt.
            if (agent->DialogAddonId>0 && dialog->Id!=agent->DialogAddonId) return RepairState.Failed;
            if (!text.StartsWith("要修理当前所有装备吗？") || !text.Contains("费用") ||
                !int.TryParse(string.Concat(text.Where(char.IsAsciiDigit)),out var amount) ||
                amount!=cost || amount>inv->GetGil()) return RepairState.Failed;
            confirmed=true;
            dialog->FireCallbackInt(0);
            return RepairState.Waiting;
        }
        if (requested || agent->IsAddonRefreshPending || agent->ShownRepairEntryAmount<1 ||
            agent->TotalRepairCost<=0) return RepairState.Waiting;
        cost=agent->TotalRepairCost;
        if (cost>inv->GetGil()) return RepairState.Failed;
        requested=true;
        return mgr->RepairEquipped(true) ? RepairState.Waiting : RepairState.Failed;
    }
}
