using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Kind=Dalamud.Game.ClientState.Objects.Enums.ObjectKind;
using Native=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using System.Runtime.InteropServices;

namespace DeepReadDuo.Services;

internal unsafe sealed class ExpeditionDriver(IGameGui gui,ISigScanner scanner,IClientState client,IDataManager data,RunDiagnostics trace)
{
    private readonly WipeReturn wipe=new();
    private readonly HashSet<Room> done=[];
    private readonly VaultRewards rewards=new(scanner,trace);
    public RepairSync RepairSync {get;} = new();
    internal AutoRepairDriver Repair {get;} = new(gui,client,data,trace);
    private Room current;
    private long flowPromptUntil,next,entered,lastVote,vaultDoneAt,nextLeave,leftAt,nextQueue,nextConfirm;
    private bool personal,shared,clicked,wasHere,matchBlocked;
    private uint sharedId;
    private ulong partner, dutyLocal, dutyPartner;
    public bool PartyChanged {get;private set;}
    public string Status {get;private set;}="";
    public void Reset()
    {
        current=Room.Unknown; flowPromptUntil=next=entered=lastVote=vaultDoneAt=nextLeave=leftAt=nextQueue=nextConfirm=0;
        personal=shared=clicked=wasHere=matchBlocked=false;
        PartyChanged=false; partner=dutyLocal=dutyPartner=sharedId=0; done.Clear(); wipe.Reset(); rewards.Reset(); Repair.Stop(); RepairSync.ResetAll(); Status="";
    }
    public void OnPartyChat(string senderName,string messageText)
    {
        if (PartyChanged || partner==0 || (!wasHere && leftAt==0)) return;
        int sig=RepairSync.OnPartyChat(senderName,messageText);
        if(sig!=0) trace.Add(new("repair",$"chat-{sig}",Value:RepairSync.PendingCount));
    }
    private void ResetRun(long now)
    {
        current=Room.Unknown; flowPromptUntil=next=entered=lastVote=vaultDoneAt=nextLeave=0;
        personal=shared=clicked=wasHere=matchBlocked=false;
        sharedId=0; done.Clear(); wipe.Reset(); rewards.Reset();
        dutyLocal=dutyPartner=0; leftAt=now; nextQueue=now+2500;
    }

    private static IGameObject? Find(uint oid,Planar spot,Kind kind)
    {
        IGameObject? found=null;
        foreach(var obj in Plugin.ObjectTable)
        {
            if(obj.ObjectKind!=kind || obj.BaseId!=oid || obj.Address==0 ||
                new Planar(obj.Position.X,obj.Position.Z).DistanceTo(spot)>1.75f) continue;
            if(found!=null) return null;
            found=obj;
        }
        return found;
    }
    private static IGameObject? FindVaultShared(RoomInfo room)
    {
        if(Find(Expedition.Shared,Expedition.BigBox,Kind.Treasure) is {} exact) return exact;
        IGameObject? best=null;
        bool bestUnopened=false;
        float bestDist=float.MaxValue;
        foreach(var obj in Plugin.ObjectTable)
        {
            if(obj.ObjectKind!=Kind.Treasure || obj.Address==0 || obj.BaseId==room.Chest) continue;
            var p=new Planar(obj.Position.X,obj.Position.Z);
            if(p.DistanceTo(room.Gate)>12f) continue;
            bool unopened=!Open(obj);
            float d=p.DistanceTo(Expedition.BigBox);
            if(best==null || unopened && !bestUnopened || unopened==bestUnopened && d<bestDist)
            { best=obj; bestUnopened=unopened; bestDist=d; }
        }
        return best;
    }
    private static bool Open(IGameObject? box)=>box!=null && (((Treasure*)box.Address)->Flags & Treasure.TreasureFlags.Opened)!=0;

    private static bool TryReadDuoParty(IPartyList? partyList,ulong localCid,out ulong otherCid,out bool isLeader,out bool crossRealm)
    {
        otherCid=0; isLeader=false; crossRealm=false;
        if(localCid==0) return false;
        if(partyList!=null && partyList.Length==2)
        {
            var m0=partyList[0]; var m1=partyList[1];
            if(m0!=null && m1!=null && m0.ContentId!=0 && m1.ContentId!=0 && m0.ContentId!=m1.ContentId &&
                (m0.ContentId==localCid || m1.ContentId==localCid))
            {
                otherCid=m0.ContentId==localCid ? m1.ContentId : m0.ContentId;
                int li=(int)partyList.PartyLeaderIndex;
                isLeader=li>=0 && li<partyList.Length && partyList[li]?.ContentId==localCid;
                return true;
            }
        }
        // 本外跨服小队在 IPartyList 中长度为 0，需从 InfoProxyCrossRealm 读取双人小队与队长身份。
        if(InfoProxyCrossRealm.IsCrossRealmParty() && InfoProxyCrossRealm.GetPartyMemberCount()==2)
        {
            var m0=InfoProxyCrossRealm.GetGroupMember(0);
            var m1=InfoProxyCrossRealm.GetGroupMember(1);
            if(m0!=null && m1!=null && m0->ContentId!=0 && m1->ContentId!=0 && m0->ContentId!=m1->ContentId &&
                (m0->ContentId==localCid || m1->ContentId==localCid))
            {
                otherCid=m0->ContentId==localCid ? m1->ContentId : m0->ContentId;
                isLeader=InfoProxyCrossRealm.IsLocalPlayerPartyLeader();
                crossRealm=true;
                return true;
            }
        }
        return false;
    }

    private void ReturnAfterWipe()
    {
        void Wait(string reason)=>trace.Change("wipe-wait",new("wipe",reason),Environment.TickCount64,5000);
        var agent=AgentRevive.Instance();
        if(agent==null) { Wait("no-agent"); return; }
        int state=(int)agent->State;
        var dialog=gui.GetAddonByName<AddonSelectYesno>("SelectYesno",1);
        bool visible=dialog!=null && dialog->IsVisible;
        if(!WipeReturn.CanInspect(state,visible))
        { Wait($"state-{state}/visible-{visible}"); return; }
        if(!visible)
        {
            if(!agent->IsAddonShown()) { Wait("show-dialog"); agent->ShowAddon(); }
            else Wait("dialog-not-visible");
            return;
        }
        if(!dialog->IsReady || dialog->PromptText==null) { Wait("dialog-not-ready"); return; }
        if(!WipeReturn.ReturnPrompt(dialog->PromptText->NodeText.ExtractText()))
        { Wait("prompt-mismatch"); return; }
        if(dialog->YesButton==null || !dialog->YesButton->IsEnabled) { Wait("button-disabled"); return; }
        if(Plugin.ObjectTable.LocalPlayer?.StatusList.Any(st=>st.StatusId==148)==true)
        { Wait("raise-pending"); return; }
        trace.Add(new("wipe","return",Value:state));
        dialog->FireCallbackInt(0);
    }

    public Planar? Step(ObservationSnapshot s,bool combat,bool manual,DuoConfig cfg,IPartyList? partyList=null,ulong localContentId=0)
    {
        var now=Environment.TickCount64;
        var game=FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        if(DuoCombat.Loading || game==null) return null;
        if(game->CurrentContentFinderConditionId!=BossCatalog.AdvancedGroupId)
        {
            if(wasHere) ResetRun(now);
            return StepOverworld(game->CurrentContentFinderConditionId,combat,manual,cfg,partyList,localContentId,now);
        }
        if(!wasHere) { RepairSync.OnEnterDuty(); Repair.Stop(); }
        wasHere=true; leftAt=0; matchBlocked=false;
        var localObj=Plugin.ObjectTable.LocalPlayer;
        var localPos=localObj!=null && float.IsFinite(localObj.Position.X) && float.IsFinite(localObj.Position.Z)
            ? new Planar(localObj.Position.X,localObj.Position.Z) : (Planar?)null;
        var room=localPos is {} lp ? Expedition.Locate(lp) : null;
        bool inVault=room?.Id==Room.Vault;

        // 宝库中允许搭档先行退本（此时搭档对象跨图失效，仅按同服/跨服小队 ContentId 校验双人关系），防止后退本一方卡在宝库。
        ulong partnerCid=0;
        if(s.Party.Valid && s.Party.Partner!=null) partnerCid=s.Party.Partner.ContentId;
        else if((inVault || dutyLocal!=0) && TryReadDuoParty(partyList,localContentId,out var vaultOther,out _,out _))
            partnerCid=vaultOther;
        if(partnerCid!=0 && partner!=0 && partner!=partnerCid) PartyChanged=true;
        if(PartyChanged) {Status="搭档已变更，需重启全自动"; return null;}
        if (localContentId!=0 && partnerCid!=0 && partnerCid!=localContentId && dutyLocal==0)
        { dutyLocal=localContentId; dutyPartner=partnerCid; }
        bool samePair=dutyLocal!=0 && localContentId==dutyLocal && partnerCid!=0 && partnerCid==dutyPartner;
        if (localObj!=null && !inVault)
        {
            bool dead=localObj.IsDead && localObj.CurrentHp==0;
            bool both=s.Party.Valid && s.Players.Count==2 && s.Players.All(p=>p.GameObjectId!=0 &&
                !p.IsAlive && p.MaxHp>0 && p.CurrentHp==0);
            if (wipe.Poll(now,dead,both,samePair) && !manual && now-s.CollectedAtMs<=150)
                ReturnAfterWipe();
            if (dead)
            {
                current=Room.Unknown; flowPromptUntil=lastVote=0;
                Status=both ? "团灭，等待返回复活" : "倒地，等待确认团灭";
                return null;
            }
        }
        if(combat) { if(localObj is {IsDead:false} && s.Party.Ready) wipe.Reset(); Status="战斗中"; return null; }

        Planar pos;
        if(inVault)
        {
            if(!Expedition.VaultRosterReady(localContentId,dutyLocal,dutyPartner,partnerCid,partyList?.Length ?? 0))
            { Status="宝库等待本轮身份确认"; return null; }
            if(manual || localObj==null || localObj.IsDead || !localObj.IsTargetable || localPos==null || localObj.IsCasting)
            { Status="等待本机可操作"; return null; }
            pos=localPos.Value;
        }
        else
        {
            // After a wipe the partner can be out of object range in another room.
            // Keep the original two content IDs bound. Combat still requires both actors.
            bool split=wipe.Recovering && samePair && partyList?.Length==2 &&
                s.Players.Any(p=>p.ContentId==dutyPartner && p.GameObjectId==0);
            if(manual || now-s.CollectedAtMs>150 || !string.IsNullOrEmpty(s.ReadError) ||
                s.Players.Count!=2 || (!split && (!s.Party.Valid || s.Party.Partner==null || !s.Players.All(p=>p.IsAlive))) ||
                s.Players.FirstOrDefault(p=>p.IsLocal) is not { IsVisible:true,IsCasting:false,IsAlive:true } me ||
                localObj?.GameObjectId!=me.GameObjectId)
            { Status="等待双人队与本机可操作"; return null; }
            pos=me.Position;
        }
        if(partner==0 && partnerCid!=0) partner=partnerCid;
        if(room==null) {Status="等待确认位置"; return null;}
        if(current!=room.Id)
        {
            flowPromptUntil=0; current=room.Id; trace.Add(new("arrive",room.Id.ToString())); entered=now; next=now+550; lastVote=0;
            personal=done.Contains(room.Id); shared=clicked=false; vaultDoneAt=0;
        }
        if(now-entered<550) { Status="等待场景稳定"; return null; }
        Planar? WalkOrUse(IGameObject? obj, Planar where,string text)
        {
            Status=text;
            trace.Change("object",new("object",text,obj?.BaseId??0,Value:obj==null?-1:obj.IsTargetable?1:0),now);
            if(pos.DistanceTo(where)>2.1f) return where;
            if(obj==null || !obj.IsTargetable || now<next) return null;
            var target=TargetSystem.Instance();
            if(target==null || now-s.CollectedAtMs>150) return null;
            next=now+1600;
            if(obj.ObjectKind==Kind.Treasure && obj.BaseId==room.Chest) clicked=true;
            trace.Add(new("interact",text,obj.BaseId,Value:(long)(pos.DistanceTo(where)*100)));
            if(obj.ObjectKind==Kind.EventObj && obj.BaseId==room.Flow) flowPromptUntil=now+5000;
            target->InteractWithObject((Native*)obj.Address);
            return null;
        }

        bool live=room.Boss!=null && s.Target is {IsAlive:true} boss && boss.BaseId==room.Boss.Oid;
        if(live && room.Boss!=null && pos.Inside(room.Boss,1) && pos.Z-room.Gate.Z<18)
        { Status="等待双人进场开怪"; return null; }
        if(room.Boss!=null && (live || !personal) && pos.Z-room.Gate.Z>=18)
        { Status="进入首领场地"; return room.Entry; }
        if(live) { Status="等待首领战"; return null; }
        var big=room.Id==Room.Vault ? FindVaultShared(room) : null;
        if(big!=null)
        {
            sharedId=big.EntityId;
            trace.Change("vault-big",new("chest",$"big-found/{big.BaseId:X}",big.BaseId,Value:big.EntityId),now);
        }
        if(inVault)
        {
            rewards.Update(sharedId,cfg,now);
            if(!shared && (Open(big) || rewards.Paired))
            { shared=true; trace.Add(new("chest","opened",big?.BaseId??Expedition.Shared)); }
        }
        var box=room.Chest==0 || personal ? null : Find(room.Chest,room.Box,Kind.Treasure);
        switch(room.PersonalChest(personal,box!=null,Open(box),clicked,now,next))
        {
            case PersonalChestStep.Wait:
                Status="等待首领或个人宝箱";
                trace.Change("object",new("chest","waiting",room.Chest),now,3000);
                return null;
            case PersonalChestStep.Interact:
                return WalkOrUse(box,room.Box,"领取本机个人战利品");
            case PersonalChestStep.Confirm:
                trace.Add(new("chest",box==null?"gone-after-click":"opened",room.Chest));
                personal=true;
                if(room.Boss!=null) done.Add(room.Id);
                next=now+700;
                break;
            case PersonalChestStep.Complete:
                break;
        }
        if(room.Id==Room.Vault)
        {
            // 打完尾王进入宝库时立刻检查耐久：任意已装备槽位 < 30% 即刻在小队频道发 "1"
            if(cfg.AutoRepair && !RepairSync.LocalCheckedVault)
            {
                var minPct=AutoRepairDriver.ReadMinEquippedConditionPercent();
                if(RepairSync.OnVaultDurability(minPct,localObj?.Name.TextValue))
                {
                    AutoRepairDriver.SendPartyChat(RepairSync.Request);
                    trace.Add(new("repair","send-1",Value:minPct ?? -1));
                }
            }
            if(big!=null && !shared) return WalkOrUse(big,new(big.Position.X,big.Position.Z),"开启共享宝箱");
            bool empty=VaultRewards.ConfirmedEmpty();
            if(cfg.AutoRequeue && Expedition.VaultReadyToLeave(personal,shared,rewards.Completed,empty,now,ref vaultDoneAt))
            {
                if(!EventFramework.CanLeaveCurrentContent()) { Status="等待允许退本"; return null; }
                if(now>=nextLeave)
                {
                    nextLeave=now+3500;
                    trace.Add(new("duty","leave-sent"));
                    EventFramework.LeaveCurrentContent(false);
                }
                Status="奖励已领完，自动退本中";
                return null;
            }
            Status=!cfg.AutoRequeue ? "自动循环已关" :
                shared && empty ? (rewards.Completed ? "奖励已领完，准备退本" : "已开箱，复核战利品清空后退本") :
                rewards.Status.Length>0 ? rewards.Status : "等待共享宝箱";
            return null;
        }
        // 起点或已领箱的首领房间才能确认传送、投票和进入奔流。
        if(now<flowPromptUntil && pos.DistanceTo(room.Gate)<4)
        {
            var dialog=gui.GetAddonByName<AddonSelectYesno>("SelectYesno",1);
            if(dialog!=null && dialog->IsVisible)
            {
                Status="等待确认传送";
                if(dialog->IsReady && dialog->YesButton!=null && dialog->YesButton->IsEnabled &&
                    dialog->PromptText!=null && WipeReturn.FlowPrompt(dialog->PromptText->NodeText.ExtractText(),now,flowPromptUntil))
                {
                    flowPromptUntil=0; next=now+1800;
                    trace.Add(new("resume","flow-confirm",room.Flow));
                    dialog->FireCallbackInt(0);
                }
                return null;
            }
        }
        var book=Find(Expedition.Book,room.Gate,Kind.EventObj);
        var flow=room.Flow==0 ? null : Find(room.Flow,room.Gate,Kind.EventObj);
        if(Vote(now,pos.DistanceTo(room.Gate))) return null;
        if(lastVote!=0 && now-lastVote<7000) {Status="等待投票传送";return null;}
        if(wipe.Recovering && flow is {IsTargetable:true} && (room.Id==Room.Start || personal))
            return WalkOrUse(flow,room.Gate,"复活后通过魔力的奔流");
        if(book is {IsTargetable:true}) return WalkOrUse(book,room.Gate,"选择下一目的地");
        if(room.Id==Room.Start || personal)
        {
            if(flow is {IsTargetable:true}) return WalkOrUse(flow,room.Gate,"进入魔力的奔流");
            Status="靠近传送点";
            if(pos.DistanceTo(room.Gate)>.7f) return room.Gate;
        }
        return null;
    }

    private bool Vote(long now,float distance)
    {
        var menu=gui.GetAddonByName<AtkUnitBase>("VVDVoteRoute",1);
        bool vote=menu!=null && menu->IsVisible;
        if(!vote && distance>4) return false;
        if(!vote) menu=gui.GetAddonByName<AtkUnitBase>("SelectString",1);
        if(menu==null || !menu->IsVisible || !menu->IsReady || menu->AtkValues==null || menu->AtkValuesCount<5) return false;
        int count=vote ? menu->AtkValues[2].Int :
            ((FFXIVClientStructs.FFXIV.Client.UI.AddonSelectString*)menu)->PopupMenu.PopupMenu.EntryCount;
        if(count is <1 or >10) {trace.Change("menu",new("menu","invalid-count",Value:count),now);return true;}
        var names=new string[count];
        for(int i=0;i<count;i++)
        {
            int slot=vote?4+i*3:7+i;
            if(slot>=menu->AtkValuesCount) { trace.Change("menu",new("menu","short-layout",Value:slot),now);return true;}
            ref var value=ref menu->AtkValues[slot];
            if(value.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString)
                || !value.String.HasValue) {trace.Change("menu",new("menu","invalid-entry",(uint)value.Type,Value:slot),now);return true;}
            names[i]=Marshal.PtrToStringUTF8((nint)value.String.Value)??"";
        }
        if(trace.Enabled)
        {
            var recognized=names.Select(n=>Expedition.Rooms.FirstOrDefault(r=>r.Labels.Any(n.Contains))?.Id??Room.Unknown);
            trace.Change("destinations",new("destinations",string.Join(",",recognized)),now);
        }
        int index=Expedition.Vote(names,done);
        trace.Change("menu",new("menu",vote?"VVDVoteRoute":"SelectString",(uint)count,Value:index),now);
        Status=index<0?"未匹配目的地，暂停选择":"等待目的地投票";
        if(index<0 || now<next || lastVote!=0 && now-lastVote<7000) return true;
        var args=stackalloc AtkValue[2];
        args[0]=default; args[1]=default;
        args[0].SetInt(vote?1:index); args[1].SetInt(index);
        lastVote=now; next=now+1800;
        trace.Add(new("vote",vote?"VVDVoteRoute":"SelectString",(uint)count,Value:index));
        menu->FireCallback(vote?2u:1u,args,true);
        return true;
    }

    private Planar? StepOverworld(uint cfcId,bool combat,bool manual,DuoConfig cfg,IPartyList? partyList,ulong localCid,long now)
    {
        if(cfcId!=0) { Status="当前在其他副本中，暂停自动循环"; return null; }
        var local=Plugin.ObjectTable.LocalPlayer;
        // 1) 若本机打完尾王后已报 "1" 需修理，出本后优先自动传送海都 -> (6.3, 12.3) 修理 -> 队频发 "2"
        if (!cfg.AutoRepair && Repair.Active) Repair.Stop();
        if(cfg.AutoRepair && RepairSync.NeedLocalRepair)
        {
            if(!Repair.Active) Repair.Start(testMode: false);
            var (walkTarget, completed) = Repair.Tick(manual, now);
            if(completed)
            {
                RepairSync.OnLocalRepairCompleted(local?.Name.TextValue, now);
                AutoRepairDriver.SendPartyChat(RepairSync.Complete);
                Repair.Diagnostics?.Invoke()?.Write("自动修理完成，已请求发送队频 2");
                trace.Add(new("repair","send-2"));
                Status="装备已修好并在小队频道发送 2";
                return null;
            }
            Status=Repair.Status;
            return walkTarget;
        }

        if(!cfg.AutoRequeue) { Status="等待深读商客奇谭（自动循环已关）"; return null; }
        if(combat || manual) { Status="等待脱战与可操作"; return null; }
        if(local==null || local.IsDead || local.IsCasting || localCid==0) { Status="等待本机角色就绪"; return null; }
        if(!TryReadDuoParty(partyList,localCid,out var otherCid,out var isLeader,out var crossRealm))
        { Status="等待双人小队就绪（同服或跨服 2 人）"; return null; }
        if(partner!=0 && partner!=otherCid) { PartyChanged=true; Status="搭档已变更，需重启全自动"; return null; }
        if(partner==0) partner=otherCid;

        var finder=ContentsFinder.Instance();
        var q=finder==null ? null : finder->GetQueueInfo();
        if(q==null) { Status="等待任务搜索器就绪"; return null; }

        // 队员已发 2 但队长仍未排本时，每 20 秒重发一次 2 防止丢包/延迟
        bool inQueue=q->QueueState!=ContentsFinderQueueState.None;
        if(cfg.AutoRepair && RepairSync.ShouldResendTwo(isLeader,inQueue,now))
        {
            AutoRepairDriver.SendPartyChat(RepairSync.Complete);
            trace.Add(new("repair","resend-2"));
        }

        // 队长与队员均自动确认商客奇谭深读（CFC 1084）的进本弹窗
        var confirm=gui.GetAddonByName<AddonContentsFinderConfirm>("ContentsFinderConfirm");
        if(confirm!=null && confirm->IsVisible && confirm->IsReady &&
            confirm->CommenceButton!=null && confirm->CommenceButton->IsEnabled &&
            q->QueueState==ContentsFinderQueueState.Ready &&
            q->PoppedQueueEntry.ContentType==ContentsType.Regular &&
            q->PoppedQueueEntry.Id==BossCatalog.AdvancedGroupId)
        {
            if(now>=nextConfirm)
            {
                nextConfirm=now+2000;
                trace.Add(new("duty",$"confirm-commence/unres={q->PoppedContentIsUnrestrictedParty}/need={q->InfoState.PlayersNeeded}/found={q->InfoState.PlayersFound}",BossCatalog.AdvancedGroupId));
                confirm->FireCallbackInt(8);
            }
            Status="已确认进入深读商客奇谭";
            return null;
        }

        if(q->QueueState==ContentsFinderQueueState.Accepted) { Status="已确认进本，等待搭档与传送"; return null; }
        if(q->QueueState is ContentsFinderQueueState.Pending or ContentsFinderQueueState.Queued or ContentsFinderQueueState.Ready)
        {
            // 防误入 4 人随机匹配：若非预留副本且队列要求 >2 人，立刻自动取消，绝不匹配路人。
            int needRoles=q->InfoState.TanksNeeded+q->InfoState.HealersNeeded+q->InfoState.DPSNeeded;
            if(isLeader && q->QueueState==ContentsFinderQueueState.Queued && !q->InfoState.IsReservingServer &&
                (q->InfoState.PlayersNeeded>2 || needRoles>2))
            {
                trace.Add(new("duty",$"cancel-matched/need={q->InfoState.PlayersNeeded}/roles={needRoles}",BossCatalog.AdvancedGroupId));
                q->CancelQueue();
                matchBlocked=true;
                Status="检测到 4 人匹配已自动取消，请用特殊迷宫探索器手动点进入";
                return null;
            }
            Status=isLeader ? "队长已排深读，等待进本确认" : "等待进本确认弹窗";
            return null;
        }

        if(!isLeader)
        {
            Status=RepairSync.SentTwo ? "已发送 2，等待队长排本（未排则每 20s 重发 2）" : "等待队长申请排本";
            return null;
        }
        if(cfg.AutoRepair && !RepairSync.CanLeaderQueue)
        {
            Status=$"等待修理完成后排本（待确认 {RepairSync.PendingCount} 人）";
            return null;
        }
        if(matchBlocked) { Status="已阻止 4 人匹配，请用特殊迷宫探索器取消勾选后手动进入"; return null; }
        if(leftAt!=0 && now-leftAt<2500) { Status="刚出本，等待重排冷却"; return null; }
        if(now<nextQueue)
        {
            Status=$"等待重排重试（{Math.Max(1,(nextQueue-now+999)/1000)}s）";
            return null;
        }
        uint dutyId=BossCatalog.AdvancedGroupId;
        nextQueue=now+3500;
        bool prevUnrestricted=finder->IsUnrestrictedParty;
        finder->IsUnrestrictedParty=true;
        trace.Add(new("duty",crossRealm?"queue-duties/cross-realm/unrestricted":"queue-duties/local/unrestricted",dutyId,Value:(long)q->QueueState));
        q->QueueDuties(&dutyId,1);
        finder->IsUnrestrictedParty=prevUnrestricted;
        Status="队长已申请深读商客奇谭（双人不匹配）";
        return null;
    }
}
