using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using PyrosBunny.Core;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace PyrosBunny;

internal sealed unsafe class IslandDoor(IObjectTable objects, IGameGui gui, Coffers game) : IIslandDoor
{
    private const uint Rodney=1024517;
    private static readonly Vector3 Entrance=new(-133.1472f,-5.020264f,149.2831f);
    public float? RemainingSeconds
    {
        get
        {
            var director=EventFramework.GetPublicContentDirectorByType(PublicContentDirectorType.Eureka);
            return director==null ? null : director->ContentTimeLeft;
        }
    }

    public DoorResult Leave(bool requested,int minutes)
    {
        if (game.Occupied || !EventFramework.CanLeaveCurrentContent()) return DoorResult.Wait;
        if (!requested && !IslandCycle.ShouldRenew(RemainingSeconds,minutes)) return DoorResult.Mismatch;
        EventFramework.LeaveCurrentContent(false);
        return DoorResult.Sent;
    }

    public DoorResult Greet()
    {
        if (objects.LocalPlayer is not { } me || game.Occupied || TargetSystem.Instance()==null) return DoorResult.Wait;
        if (Vector3.Distance(me.Position,Entrance)>10) return DoorResult.Mismatch;
        var old=gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        var menu=gui.GetAddonByName<AddonSelectString>("SelectString");
        if (old!=null && old->IsVisible || menu!=null && menu->IsVisible) return DoorResult.Mismatch;
        var npc=objects.FirstOrDefault(o=>o.ObjectKind==ObjectKind.EventNpc && o.BaseId==Rodney &&
            o.Address!=0 && o.IsTargetable && Vector3.Distance(o.Position,me.Position)<=6);
        if (npc==null) return DoorResult.Wait;
        TargetSystem.Instance()->InteractWithObject((NativeObject*)npc.Address,true);
        return DoorResult.Sent;
    }

    public DoorResult Choose()
    {
        var menu=gui.GetAddonByName<AddonSelectString>("SelectString");
        if (menu==null || !menu->IsVisible || !menu->IsReady || menu->PopupMenu.EntryNames==null ||
            menu->PopupMenu.EntryCount<=0) return DoorResult.Wait;
        if (menu->PopupMenu.EntryCount>32) return DoorResult.Mismatch;
        for (int i=0;i<menu->PopupMenu.EntryCount;i++)
        {
            if (!IslandCycle.PyrosMenu(SeString.Parse(menu->PopupMenu.EntryNames[i].AsSpan()).TextValue)) continue;
            menu->FireCallbackInt(i);
            return DoorResult.Sent;
        }
        return DoorResult.Mismatch;
    }

    public DoorResult Confirm()
    {
        var dialog=gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (dialog==null || !dialog->IsVisible || !dialog->IsReady || dialog->PromptText==null ||
            dialog->YesButton==null || !dialog->YesButton->IsEnabled) return DoorResult.Wait;
        if (!IslandCycle.PyrosPrompt(SeString.Parse(dialog->PromptText->GetText().AsSpan()).TextValue)) return DoorResult.Mismatch;
        dialog->FireCallbackInt(0);
        return DoorResult.Sent;
    }

    public DoorResult Commence()
    {
        var addon=gui.GetAddonByName<AddonContentsFinderConfirm>("ContentsFinderConfirm");
        var finder=ContentsFinder.Instance();
        if (finder==null || addon==null || !addon->IsVisible || !addon->IsReady ||
            addon->CommenceButton==null || !addon->CommenceButton->IsEnabled) return DoorResult.Wait;
        var q=finder->GetQueueInfo();
        if (q==null || q->QueueState!=ContentsFinderQueueState.Ready) return DoorResult.Wait;
        if (q->PoppedQueueEntry.ContentType!=ContentsType.Regular || q->PoppedQueueEntry.Id!=IslandCycle.PyrosDuty)
            return DoorResult.Mismatch;
        addon->FireCallbackInt(8);
        return DoorResult.Sent;
    }
}
