using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using PyrosBunny.Core;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace PyrosBunny;

internal sealed unsafe class MagiaUi(IObjectTable objects,ITargetManager targets,IGameGui gui,IPluginLog log) : IMagia
{
    public MagiaState? Read()
    {
        var state=(PublicContentEureka*)EventFramework.GetPublicContentDirectorByType(PublicContentDirectorType.Eureka);
        if (state==null) return null;
        var s=state->State;
        return new(s.Fire,s.Ice,s.Wind,s.Earth,s.Lightning,s.Water,s.MagiaAether);
    }
    private static void Send(string command)
    {
        var ui=UIModule.Instance();
        if (ui==null) return;
        var message=Utf8String.FromString(command);
        try { ui->ProcessChatBoxEntry(message,0,false); }
        finally { message->Dtor(true); }
    }
    public bool Attack(bool north)
    {
        // Water enemies are weak to lightning, earth enemies to water.
        bool Suitable(IBattleNpc npc)=>npc.Address!=0 && npc.IsTargetable && !npc.IsDead &&
            npc.CurrentHp>0 && ((BattleChara*)npc.Address)->IsHostile &&
            ((BattleChara*)npc.Address)->ForayInfo.Element==(north ? 4 : 6);
        if (targets.SoftTarget==null && targets.Target is IBattleNpc selected && Suitable(selected))
        {
            Send("/magiaattack");
            return true;
        }
        if (targets.Target!=null || targets.SoftTarget!=null || objects.LocalPlayer is not { } me ||
            me.Address==0 || ((BattleChara*)me.Address)->InCombat) return false;
        var match=objects.OfType<IBattleNpc>().FirstOrDefault(o=>Suitable(o) && Vector3.Distance(o.Position,me.Position)<40);
        if (match==null) return false;
        targets.Target=match;
        try
        {
            if (targets.Target?.GameObjectId!=match.GameObjectId) return false;
            Send("/magiaattack");
            return true;
        }
        finally { if (targets.Target?.GameObjectId==match.GameObjectId) targets.Target=null; }
    }
    public void Spin(bool left)=>Send(left ? "/magialeft" : "/magiaright");
    private AtkUnitBase* Editor=>(AtkUnitBase*)gui.GetAddonByName("EurekaElementalEdit").Address;
    public bool Open()
    {
        if (objects.LocalPlayer is not { } me || TargetSystem.Instance()==null ||
            Editor!=null && Editor->IsVisible) return false;
        var device=objects.FirstOrDefault(o=>o.ObjectKind==ObjectKind.EventObj && o.BaseId==2009622 &&
            o.Address!=0 && o.IsTargetable && Vector3.Distance(o.Position,MagiaTrip.Device)<3 &&
            Vector3.Distance(o.Position,me.Position)<4.5f);
        if (device==null) return false;
        TargetSystem.Instance()->InteractWithObject((NativeObject*)device.Address,true);
        return true;
    }
    public void Close()
    {
        var editor=Editor;
        if (editor!=null && editor->IsVisible && editor->IsReady) editor->Close(true);
    }
    public void Report(string message)=>log.Information("魔素板 {Status}",message);
}
