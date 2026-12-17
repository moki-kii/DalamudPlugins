using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using PyrosBunny.Core;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace PyrosBunny;

internal sealed class Coffers(IObjectTable objects, ICondition flags) : ICoffers
{
    internal const uint MountRoulette = 9;
    public bool Occupied => flags[ConditionFlag.Occupied] || flags[ConditionFlag.OccupiedInEvent] ||
        flags[ConditionFlag.Casting87] || flags[ConditionFlag.Mounting71] || flags[ConditionFlag.MountImmobile] ||
        flags[ConditionFlag.Casting] || flags[ConditionFlag.Jumping] || flags[ConditionFlag.MountOrOrnamentTransition] ||
        flags[ConditionFlag.Mounting] || flags[ConditionFlag.OccupiedInQuestEvent];
    public bool Mounted => flags[ConditionFlag.Mounted] || flags[ConditionFlag.RidingPillion];
    public unsafe bool JumpBlocked
    {
        get
        {
            var actions=ActionManager.Instance();
            return Occupied || flags[ConditionFlag.Jumping61] || actions==null ||
                actions->ActionQueued || actions->AnimationLock>0;
        }
    }
    public unsafe bool TryJump()
    {
        var actions=ActionManager.Instance();
        // A route can cross another FATE. Respect jump availability without dropping the route.
        if (JumpBlocked || actions==null || actions->GetActionStatus(ActionType.GeneralAction,2)!=0) return false;
        return actions->UseAction(ActionType.GeneralAction,2);
    }
    public unsafe UseResult Mount()
    {
        var actions = ActionManager.Instance();
        if (Mounted || Occupied || flags[ConditionFlag.InCombat] || actions==null ||
            actions->ActionQueued || actions->AnimationLock>0 ||
            actions->GetActionStatus(ActionType.GeneralAction,MountRoulette)!=0)
            return UseResult.Wait;
        return actions->UseAction(ActionType.GeneralAction,MountRoulette) ? UseResult.Sent : UseResult.Rejected;
    }
    public unsafe Shards? ReadShards()
    {
        var inv=InventoryManager.Instance();
        if (inv==null) return null;
        var healing=inv->GetInventoryItemCount(24009);
        var protective=inv->GetInventoryItemCount(24011);
        return healing<0 || protective<0 ? null : new(healing,protective);
    }

    public unsafe uint? Gil
    {
        get
        {
            var inv=InventoryManager.Instance();
            return inv==null ? null : inv->GetGil();
        }
    }
    public unsafe void Dismount()
    {
        var actions = ActionManager.Instance();
        if (Mounted && !Occupied && actions!=null && !actions->ActionQueued && actions->AnimationLock<=0)
            actions->UseAction(ActionType.GeneralAction,23);
    }

    private static uint Kind(IGameObject obj) =>
        obj.ObjectKind is ObjectKind.EventObj or ObjectKind.Treasure ? obj.BaseId : 0;

    public IReadOnlyList<Coffer> Nearby()
    {
        var list = new List<Coffer>();
        if (objects.LocalPlayer is not { } player) return list;
        foreach(var obj in objects)
        {
            var id=Kind(obj);
            if (!Coffer.Valid(id) || Vector3.DistanceSquared(obj.Position,player.Position)>1600) continue;
            if (obj.OwnerId is not (0 or 0xE0000000) && obj.OwnerId!=player.EntityId) continue;
            list.Add(new(obj.GameObjectId,id,obj.Position,obj.IsTargetable));
        }
        return list;
    }

    public unsafe bool Interact(Coffer chest)
    {
        if (Occupied || Mounted || flags[ConditionFlag.InCombat] || !Coffer.Valid(chest.Kind) || objects.LocalPlayer is not { } player) return false;
        // Resolve again on the framework thread. Never retain a native pointer between frames.
        var obj=objects.FirstOrDefault(o=>o.GameObjectId==chest.Key && Kind(o)==chest.Kind);
        if (obj==null || !obj.IsTargetable || obj.Address==0 ||
            Vector3.Distance(player.Position,obj.Position)>3.8f ||
            Vector3.Distance(obj.Position,chest.Position)>1.5f) return false;
        var system=TargetSystem.Instance();
        if (system==null) return false;
        system->InteractWithObject((NativeObject*)obj.Address, true);
        return true;
    }
}
