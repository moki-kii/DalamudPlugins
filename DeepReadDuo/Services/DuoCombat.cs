using Dalamud.Game.ClientState.Objects.Types;
using DeepReadDuo.Core;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace DeepReadDuo.Services;

internal unsafe class DuoCombat(RotationHost host,RunDiagnostics trace,Func<Timer?> watch,ExclusiveActions exclusive)
{
    public bool Pull;
    public static bool Loading => Plugin.Conditions[ConditionFlag.BetweenAreas] || Plugin.Conditions[ConditionFlag.BetweenAreas51] ||
        Plugin.Conditions[ConditionFlag.WatchingCutscene] || Plugin.Conditions[ConditionFlag.WatchingCutscene78];
    public bool CanApproach(ObservationSnapshot s) =>
        Pull && readySince!=0 && Environment.TickCount64-readySince>=3000 && context.boss==s.Target?.GameObjectId &&
        s.Players.Any(p=>p.IsLocal && p.GameObjectId==context.me) &&
        s.Players.Any(p=>!p.IsLocal && p.GameObjectId==context.ally) && DuoBattle.Ready(s,Environment.TickCount64,true);
    public string Status { get; private set; }="关闭";
    public string Slots { get; private set; }="";
    public string Last { get; private set; }="";
    public int Accepted { get; private set; }
    private long next, heal, dart, shield, shot, readySince;
    private (ulong boss,ulong me,ulong ally,uint job) context;
    private bool tried;
    private long idle,b2Cure;
    private readonly HitCare care=new();
    private long urgentHeal,waitCureSince;
    private readonly SwordRescue rescue=new();

    public void Stop()
    {
        if (tried) host.ReleaseProbe();
        tried=Pull=false;
        context=default;
        rescue.Reset(); care.Reset(); waitCureSince=urgentHeal=shield=b2Cure=0;
        idle=next=heal=dart=shield=shot=readySince=Accepted=0;
        Status="关闭"; Last=Slots="";
    }

    public void Tick(ObservationSnapshot s,IBattleNpc? boss,bool fighting,WaterLinkMovement movement)
    {
        var now=Environment.TickCount64;
        var player=Plugin.ObjectTable.LocalPlayer;
        if (Loading || boss==null || player==null || !player.IsTargetable || player.IsDead ||
            boss.GameObjectId!=s.Target?.GameObjectId || !DuoBattle.Ready(s,now,!fighting) || (!fighting && !Pull))
        {
            idle=readySince=0;
            if(context!=default) { host.Adapter.Reset(); context=default; }
            if(trace.Enabled)
            {
                string reason=Loading?"loading":boss==null?"boss":player==null || player.IsDead || !player.IsTargetable?"player":
                    !s.Party.Ready?"party":!fighting && !Pull?"manual-pull":!fighting?"pull-readiness":"snapshot";
                trace.Change("ready",new("combat-gate",reason),now);
            }
            Status=Pull?"等待双人进场就绪":"等待双人战斗";
            return;
        }
        if(trace.Enabled) trace.Change("ready",new("combat-gate",fighting?"fighting":"pull"),now);
        var me=s.Players.First(p=>p.IsLocal);
        var ally=s.Players.First(p=>!p.IsLocal);
        if (player.GameObjectId!=me.GameObjectId) return;
        var key=(boss.GameObjectId,me.GameObjectId,ally.GameObjectId,player.ClassJob.RowId);
        if (context!=key)
        {
            if(host.Adapter.Attached) host.Adapter.Reset();
            rescue.Reset(); care.Reset(); waitCureSince=urgentHeal=shield=b2Cure=0;
            context=key; idle=0; readySince=now; heal=dart=shot=0;
        }
        if (fighting) readySince=0;
        else if (readySince==0) readySince=now;
        if (!fighting) { rescue.Reset(); care.Reset(); }
        else care.Update(now,s.Target!,me,ally,movement.Scene);
        var danger=fighting ? rescue.Update(s,movement.Scene,me,ally) : null;
        if (now<next) return;
        next=now+50;
        uint first=0,second=0;
        if (DutyActionManager.GetInstanceIfReady()!=null)
        {
            first=DutyActionManager.GetDutyActionId(0);
            second=DutyActionManager.GetDutyActionId(1);
        }
        bool Has(uint id)=>first==id || second==id;
        Slots=$"本机 {first} / {second} · "+(Has(DuoBattle.Cure)?"治疗已装备":"未检测到治疗");
        trace.Change("equipped",new("duty","slots",first,Value:second),now);
        if (!tried)
        {
            tried=true;
            var attached=host.AttachBattle();
            trace.Add(new("rsr",attached?"attached":"attach-failed"));
            return;
        }
        if (!fighting && now-readySince<3000) { Status="双人进场，3 秒后开怪"; return; }
        var mgr=ActionManager.Instance();
        string gate=mgr==null?"manager":player.IsCasting?"casting":mgr->ActionQueued?"queued":mgr->AnimationLock>0?"lock":"ready";
        trace.Change("gate",new("action-gate",gate,mgr!=null && mgr->ActionQueued?mgr->QueuedActionId:0),now,3000);
        if (!fighting || !boss.IsTargetable || player.IsCasting || movement.IsWalking) idle=0;
        else if (idle==0) idle=now;
        else if (now-idle>=8000)
            trace.Change("quiet",new("rsr","no-submit-8s/"+gate),now,5000);
        if(gate!="ready") return;
        var t=s.Target!;
        bool Use(uint id,IGameObject target,string label)
        {
            string role=target.GameObjectId==me.GameObjectId?"L":target.GameObjectId==ally.GameObjectId?"P":"B";
            bool Block(string reason,long value=0)
            {
                trace.Change("block/"+label,new("reject",label+"/"+reason,id,"L",role,value),now,1500);
                return false;
            }
            if(Environment.TickCount64-s.CollectedAtMs>200) return Block("stale");
            if(target.Address==0 || target.IsDead || !target.IsTargetable) return Block("target");
            var castMs=ActionManager.GetAdjustedCastTime(ActionType.Action,id);
            if(movement.IsWalking && castMs>0) return Block("moving");
            var decision=movement.Decision;
            if(decision.KeepPosition || float.IsFinite(decision.CastWindow))
            {
                var adjusted=mgr->GetAdjustedActionId(id);
                var seconds=Math.Max(castMs,ActionManager.GetAdjustedCastTime(ActionType.Action,adjusted))/1000f;
                if(!decision.AllowsAction(id,seconds) || !decision.AllowsAction(adjusted,seconds))
                    return Block("position");
            }
            var code=mgr->GetActionStatus(ActionType.Action,id,target.GameObjectId);
            if(code!=0) return Block("status",code);
            if(!ActionManager.CanUseActionOnTarget(id,(NativeObject*)target.Address)) return Block("invalid");

            var ok=exclusive.Submit(mgr,id,target.GameObjectId);
            Last=$"{label} {id} "+(ok?"已提交":"被拒绝");
            trace.Add(new("submit",label,id,"L",role,ok?1:0));
            if(ok) { next=now+120; Accepted++; idle=0; }
            Status=Last;
            return ok;
        }
        if (danger!=null)
        {
            // Do not let the routine nine-second shield throttle suppress a lethal B2.
            if (rescue.Protect)
            {
                bool inRange=boss.IsTargetable && me.Position.DistanceTo(t.Position)<=boss.HitboxRadius+4.5f;
                foreach (var action in SwordRescue.Defenses(me,ally,danger.IsLocal,Has(DuoBattle.Rampart),inRange))
                {
                    IGameObject? recipient=action.Target switch
                    {
                        DefenseTarget.Self=>player,
                        DefenseTarget.Partner=>Plugin.ObjectTable.SearchById(ally.GameObjectId),
                        _=>boss
                    };
                    if (recipient!=null && Use(action.Id,recipient,action.Label))
                    {
                        rescue.Shielded(); shield=now+9000;
                        return;
                    }
                }
            }
            // Recheck real action availability after impact, even if a pre-heal was just used.
            if (Has(DuoBattle.Cure) && rescue.NeedCure(danger) && (rescue.AfterHit || now>=b2Cure) &&
                (danger.IsLocal || me.Position.DistanceTo(ally.Position)<=29.5f))
            {
                var recipient=Plugin.ObjectTable.SearchById(danger.GameObjectId);
                if (recipient!=null && Use(DuoBattle.Cure,recipient,rescue.AfterHit?"B2 命中急救":"B2 提前补血"))
                {
                    rescue.Healed(); b2Cure=now+1100; heal=now+1500;
                    return;
                }
            }
            if (rescue.Reserve) { Status="B2 等待折线剑结算与急救"; return; }
        }
        var patient=fighting ? care.Patient(me,ally) : null;
        if (patient==null) waitCureSince=0;
        else if (waitCureSince==0) waitCureSince=now;
        if (patient!=null && Has(DuoBattle.Cure) && now>=(care.Active ? urgentHeal : heal))
        {
            var reason=care.Buster ? "重击预疗" : care.Warning!=Incoming.None ? "高伤预疗" : care.Active ? "重击急救" : "priority";
            trace.Change("patient",new("heal",reason,DuoBattle.Cure,"L",patient.IsLocal?"L":"P"),now,1500);
            if (!patient.IsLocal && me.Position.DistanceTo(ally.Position)>29.5f)
            {
                trace.Change("block/治疗搭档",new("reject","治疗搭档/range",DuoBattle.Cure,"L","P",(long)(me.Position.DistanceTo(ally.Position)*10)),now,1500);
                urgentHeal=heal=now+600;
            }
            else
            {
                var recipient=Plugin.ObjectTable.SearchById(patient.GameObjectId);
                if (recipient!=null && Use(DuoBattle.Cure,recipient,patient.IsLocal?"自疗":"治疗搭档"))
                { urgentHeal=now+750; heal=now+1500; return; }
                if (!patient.IsLocal) { urgentHeal=now+200; heal=now+800; }
            }
            if (!patient.IsLocal && DuoBattle.Hp(me)<=.75 && Use(DuoBattle.Cure,player,"自疗"))
            { urgentHeal=now+750; heal=now+1500; return; }
        }
        if (fighting && (care.Warning!=Incoming.None || now>=shield))
        {
            bool dutyRampart=Has(DuoBattle.Rampart);
            bool stagger=s.Party.LocalSlot==DuoSlot.Two &&
                (me.Job==ally.Job || (me.Job is 23 or 31 or 38 && ally.Job is 23 or 31 or 38));
            // Reserve personal mitigation during the early healing window.
            bool critical=care.Warning!=Incoming.None;
            var hit=critical ? DuoDefense.Forecast(t,me,ally,movement.Scene,stagger ? 2.1f : 3.5f)
                             : DuoDefense.Detect(t,me,ally,movement.Scene,false,stagger);
            if (critical && !care.NeedsDefense(now,hit)) hit=Incoming.None;
            if (hit!=Incoming.None)
            {
                bool near=boss.IsTargetable && me.Position.DistanceTo(t.Position)<=boss.HitboxRadius+4.5f;
                if (critical) care.Attempt(now,hit,false); else shield=now+300;
                foreach (var action in DuoDefense.Options(hit,me,ally,dutyRampart,near,critical))
                {
                    uint debuff=DuoDefense.Debuff(action.Id);
                    if (debuff!=0 && boss.StatusList.Any(st=>st.StatusId==debuff && st.RemainingTime>4)) continue;
                    IGameObject? recipient=action.Target switch
                    {
                        DefenseTarget.Self=>player,
                        DefenseTarget.Partner=>Plugin.ObjectTable.SearchById(ally.GameObjectId),
                        _=>boss
                    };
                    if (recipient==null || !Use(action.Id,recipient,action.Label)) continue;
                    if (critical) care.Attempt(now,hit,true);
                    shield=now+9000;
                    trace.Add(new("defense",hit.ToString(),action.Id,"L",action.Target.ToString()));
                    return;
                }
            }
        }
        // Avoid starting a new offensive cast across the hit or while an emergency cure is pending.
        if (fighting && (care.Buster && DuoDefense.Forecast(t,me,ally,movement.Scene,1.1f)!=Incoming.None ||
            patient!=null && now-waitCureSince<1200 && Has(DuoBattle.Cure) && (care.Active || DuoBattle.Hp(patient)<=.4) &&
            (patient.IsLocal || me.Position.DistanceTo(ally.Position)<=29.5f)))
        { Status="等待高伤结算或急救"; return; }
        if (movement.Decision.HoldOffense) { Status="放圈避险，暂停输出"; return; }
        if (!boss.IsTargetable || !t.IsTargetable) { Status="首领不可选，保留治疗"; return; }
        if (Plugin.TargetManager.Target?.GameObjectId!=boss.GameObjectId)
        { Plugin.TargetManager.Target=boss; Status="选中首领"; return; }
        if (!fighting)
        {
            // Do not depend on a pre-combat rotation candidate. Retry only after all normal gates pass again.
            next=now+400;
            var basic=DuoBattle.Opener(player.ClassJob.RowId);
            if (basic!=0)
            {
                var opener=mgr->GetAdjustedActionId(basic);
                if (opener!=0 && Use(opener,boss,"开怪")) { next=now+800; return; }
                Status="等待开怪技能可用";
            }
        }
        if (Has(DuoBattle.Dart) && now>=dart && Use(DuoBattle.Dart,boss,"持续伤害")) { dart=now+27500; return; }
        if (Has(DuoBattle.Shot) && now>=shot && Use(DuoBattle.Shot,boss,"鹰眼击")) { shot=now+1500; return; }
        CoreEvaluation? e;
        using(trace.Enabled?watch():null)
            e=host.Adapter.EvaluateOnce(t.GameObjectId,me.GameObjectId);
        if(e==null) trace.Change("rsr",new("rsr","no-reading"),now,5000);
        if(host.Adapter.Sample is {} sample)
        {
            if(sample.CallMs>=100) trace.Add(new("rsr","slow-ms",sample.Candidate,Value:sample.CallMs));
            trace.Change("rsr",new("rsr",sample.Reason,sample.Candidate,"L",sample.Target,sample.Corrected?1:0),now,2000);
        }
        if (e==null) { Status=fighting?"内置核心不可用，请停止后重启自动模式":"内置核心不可用，重试职业开怪"; return; }
        Status="等待可用技能 "+e.Reading.Reason;
        if (DuoBattle.Allowed(e.Action,e.TargetKind,e.TargetObjectId,t.GameObjectId,me.GameObjectId))
            Use(e.Action,e.TargetKind==CoreCandidateTarget.CurrentBoss?boss:player,"内置战斗");
    }
}