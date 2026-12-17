using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using PyrosBunny.Core.Mixing;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Component.GUI;
using PyrosBunny.Core;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace PyrosBunny;

internal sealed unsafe class LogosUi(IObjectTable objects,IGameGui gui,Coffers game,IPluginLog log) : ILogosUi
{
    private const string Synthesis="EurekaMagiciteItemSynthesis";
    private readonly LogosMixer mixer=new();
    private Fusion fusion=new();
    private bool closed,toggled,selected,started;
    private LogosStep lastStep;
    private ushort mixerWindow;
    private int existing;
    private uint sentBuff;
    public LogosSetup Setup { private get; set; }=null!;
    public string Problem { get; private set; }="";
    public uint Job=>objects.LocalPlayer?.ClassJob.RowId ?? 0;
    public Vector3 Position=>objects.LocalPlayer?.Position ?? default;
    private bool HasStatus(uint id)=>objects.LocalPlayer?.StatusList.Any(s=>s.StatusId==id)==true;
    public bool Active=>Setup.Complete(Duty(0),Duty(1),HasStatus);
    private static uint Duty(ushort slot)=>DutyActionManager.GetInstanceIfReady()==null ? 0 : DutyActionManager.GetDutyActionId(slot);
    public bool Equipped=>Setup.Equipped(Duty(0),Duty(1),HasStatus);
    public bool OtherDuty=>Duty(0)!=0 || Duty(1)!=0;

    public void Reset()
    {
        closed=toggled=selected=started=false;
        fusion=new();
        sentBuff=0;
        lastStep=LogosStep.Inspect;
        mixerWindow=0;
        existing=0;
        Problem="";
    }

    private LogosReply Fail(string reason)
    {
        Problem=reason;
        return LogosReply.Error;
    }

    private AtkUnitBase* Visible(string name)
    {
        var unit=(AtkUnitBase*)gui.GetAddonByName(name).Address;
        return unit!=null && unit->IsVisible && unit->IsReady ? unit : null;
    }

    private static bool Click(AtkUnitBase* window,AtkComponentButton* button)
    {
        if (button==null || !button->IsEnabled || button->OwnerNode==null || !button->OwnerNode->IsVisible()) return false;
        // Dispatch the button's own registered event, never a guessed confirmation parameter.
        for (var e=button->OwnerNode->AtkEventManager.Event;e!=null;e=e->NextEvent)
        {
            if (e->State.EventType!=AtkEventType.ButtonClick || e->Listener!=&window->AtkEventListener) continue;
            var copy=*e;
            AtkEventData data=default;
            window->ReceiveEvent(AtkEventType.ButtonClick,(int)copy.Param,&copy,&data);
            return true;
        }
        return false;
    }

    public LogosReply Execute(LogosStep step)
    {
        if (step!=lastStep) { Problem=""; lastStep=step; }
        if (Visible("SelectYesno")!=null || Visible("SelectString")!=null)
            return Fail("出现额外确认窗口，已停止，未点击确认。");
        var window=Visible(Synthesis);
        if (step==LogosStep.Open)
        {
            if (!mixer.Supported) return Fail("客户端版本与文理融合器适配版本不符，未投料。");
            if (window!=null) return Fail("文理融合器已被打开，请检查原有配方。");
            if (game.Occupied || game.Mounted || TargetSystem.Instance()==null) return LogosReply.Wait;
            var device=objects.FirstOrDefault(o=>o.ObjectKind==ObjectKind.EventObj && o.BaseId==LogosRun.ObjectId &&
                o.IsTargetable && o.Address!=0 && Vector3.Distance(o.Position,LogosRun.Mixer)<3 &&
                Vector3.Distance(o.Position,Position)<=4.5f);
            if (device==null) { Problem="未看到可交互的文理融合器。"; return LogosReply.Wait; }
            TargetSystem.Instance()->InteractWithObject((NativeObject*)device.Address,true);
            return LogosReply.Done;
        }
        if (step==LogosStep.Cast)
        {
            if (sentBuff!=0 && !HasStatus(sentBuff)) return LogosReply.Wait;
            var skill=Setup.NextBuff(HasStatus);
            if (skill==null) return LogosReply.Done;
            if (!Equipped || game.Occupied || game.Mounted || window!=null || objects.LocalPlayer is not { } player)
                return LogosReply.Wait;
            var mgr=ActionManager.Instance();
            if (mgr==null || mgr->ActionQueued || mgr->AnimationLock>0 ||
                mgr->GetActionStatus(ActionType.Action,skill.Action,player.GameObjectId)!=0) return LogosReply.Wait;
            if (mgr->UseAction(ActionType.Action,skill.Action,player.GameObjectId))
            {
                sentBuff=skill.Buff;
                Problem=$"正在确认「{skill.Name}」生效。";
            }
            return LogosReply.Wait;
        }
        if (step==LogosStep.Inherit)
        {
            if (Equipped) return LogosReply.Done;
            if (game.Occupied || window!=null || selected) return LogosReply.Wait;
            if (OtherDuty) return Fail("任务指令已改变，未覆盖。");
            return Inherit();
        }
        if (window==null)
        {
            if (step==LogosStep.Close) return game.Occupied ? LogosReply.Wait : LogosReply.Done;
            if (mixerWindow!=0) return Fail("文理融合器已关闭，不再继续投料。");
            Problem="等待文理融合器打开。";
            return LogosReply.Wait;
        }
        if (mixerWindow!=0 && mixerWindow!=window->Id) return Fail("文理融合器窗口已切换。");
        mixerWindow=window->Id;
        var state=mixer.Read(window,out var reason);
        if (state==null)
        {
            if (started) return Fail("融合器数据已改变，未继续操作。"+reason);
            Problem=reason;
            return LogosReply.Wait;
        }
        if (state.Phase is Phase.Previous or Phase.Store or Phase.Replace)
            return Fail("请手动处理魔素板，未替换或舍弃已有技能。");
        if (step==LogosStep.Close)
        {
            if (state.Obstacle!=null) { Problem=state.Obstacle; return LogosReply.Wait; }
            if (!closed) { closed=true; window->Close(true); }
            return LogosReply.Wait;
        }
        if (step!=LogosStep.Fuse) return Fail("文理流程步骤错误。");
        var now=Environment.TickCount64;
        if (!started)
        {
            if (state.Phase!=Phase.Ready || state.Updating || state.Blocked) return LogosReply.Wait;
            var list=ActionList();
            if (list!=null) existing=MatchingRows(list);
            fusion.Start(state,Setup.Choice,now,Setup.Attempts);
            started=true;
        }
        if (fusion.Tick(state,now) is { } input)
        {
            if (input.Operation==Operation.Extract && fusion.Current is { } plan)
                log.Information("文理 {Name} 第 {Attempt} 次提取，本次合计 {Count} 枚。",Setup.Name,fusion.Attempts,plan.Total);
            LogosMixer.Send(window,input);
        }
        Problem=fusion.Message;
        return LogosRun.FusionReply(fusion);
    }

    private AtkComponentList* ActionList()
    {
        // The actual addon name uses "Ather", while the resource is EurekaLogosAetherList.uld.
        var window=Visible("EurekaMagiciteItemAtherList");
        if (window==null) return null;
        var list=window->GetComponentListById(2);
        return list!=null && list->GetItemCount() is >=1 and <=6 && list->ItemRendererList!=null ? list : null;
    }

    private int MatchingRows(AtkComponentList* list)
    {
        var mask=0;
        for (int i=0;i<list->GetItemCount() && i<6;i++)
        {
            var row=list->GetItemRenderer(i);
            if (row==null || row->ListItemIndex!=i) continue;
            var left=row->GetNodeById(5);
            var right=row->GetNodeById(6);
            if (left==null || right==null) continue;
            var first=left->GetAsAtkComponentIcon();
            var second=right->GetAsAtkComponentIcon();
            if (first==null || second==null) continue;
            var a=left->IsVisible() ? first->IconId : 0u;
            var b=right->IsVisible() ? second->IconId : 0u;
            if (Setup.MatchesIcons(a,b)) mask|=1<<i;
        }
        return mask;
    }

    private LogosReply Inherit()
    {
        var list=ActionList();
        if (list==null)
        {
            Problem="未找到魔素板的文理技能列表。";
            if (!toggled) toggled=ShowActions();
            return LogosReply.Wait;
        }
        var index=LogosRun.NewSlot(MatchingRows(list),existing);
        Problem=$"未能唯一识别新提取的「{Setup.Name}」技能槽。";
        if (index<0) return LogosReply.Wait;
        if (list->GetItemDisabledState(index)) return LogosReply.Wait;
        selected=true;
        Problem=$"已选择「{Setup.Name}」，未确认任务指令。";
        log.Information("文理技能列表已核对 {Name} 技能槽 {Index}，请求继承。",Setup.Name,index+1);
        list->DispatchItemEvent(index,AtkEventType.ListItemClick);
        return LogosReply.Wait;
    }

    private bool ShowActions()
    {
        // Both 28px buttons belong to the HUD's nested window, not the root node list.
        var hud=Visible("EurekaElementalHud");
        if (hud==null) return false;
        var root=hud->GetNodeById(55);
        if (root==null || !root->IsVisible()) return false;
        var frame=root->GetAsAtkComponentWindow();
        if (frame==null) return false;
        var star=frame->GetNodeById(3);
        if (star==null || star->Width!=28 || star->Height!=28) return false;
        return Click(hud,star->GetAsAtkComponentButton());
    }
}
