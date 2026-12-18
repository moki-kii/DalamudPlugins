using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using PyrosBunny.Core;
using static PyrosBunny.Core.SmnRotation;

namespace PyrosBunny;

internal sealed partial class FateBattle
{
    private readonly SmnExecution smnFlow=new();
    private long nextPetProbe;
    private string smnState="还没有召唤师战斗记录。";
    private string smnFailure="无";
    private string smnSpell="无",smnAbility="无";
    public string SummonerReport=>$"[南兔·召唤] {smnState} 上次法术 {smnSpell}，能力技 {smnAbility}，最近未成功请求 {smnFailure}。";

    private bool HasPet(IBattleChara me)
    {
        if (buddies?.PetBuddy is { EntityId: not (0 or 0xE0000000) }) return true;
        foreach (var obj in objects)
            if (obj is IBattleNpc {BattleNpcKind:BattleNpcSubKind.Pet,IsDead:false} pet &&
                pet.OwnerId==me.EntityId) return true;
        return false;
    }

    public unsafe bool PreparePet(long now)
    {
        if (config.Mode!=PlayMode.BuiltIn || Job!=27 || now<nextPetProbe ||
            objects.LocalPlayer is not {IsDead:false,IsCasting:false} me) return false;
        nextPetProbe=now+1000;
        var mgr=ActionManager.Instance();
        if (mgr==null || mgr->ActionQueued || mgr->AnimationLock>0) return false;
        var gauge=gauges.Get<SMNGauge>();
        return smnFlow.TryPet(HasPet(me),gauge.SummonTimerRemaining>0 || gauge.AttunementCount>0,
            now,id=>SendSummoner(id,me,me));
    }

    // Resolve the same buttons as the hotbar, retaining a concrete synced action
    // when the client has not yet transformed its button.
    private static uint SummonerAction(uint id)
    {
        var button=id switch
        {
            Deathflare=>25822u,
            AstralImpulse=>RuinIII,
            AstralFlare=>Outburst,
            >=RubyOutburst and <=EmeraldOutburst=>25884u,
            >=RubyRuin and <=EmeraldRuinIII=>25883u,
            _=>id
        };
        var adjusted=Adjust(button);
        return adjusted==id || button==id && adjusted!=0 ? adjusted : id;
    }

    private unsafe bool SendSummoner(uint requested,IBattleChara me,IBattleChara enemy)
    {
        var id=SummonerAction(requested);
        var self=SmnExecution.SelfTarget(requested);
        var target=self ? me : enemy;
        var mgr=ActionManager.Instance();
        if (mgr==null || target.Address==0 || target.IsDead || mgr->ActionQueued ||
            mgr->AnimationLock>0 || me.IsCasting || id==25822) return false;
        // Always check the exact recipient. A pet command need not itself be
        // an ordinary attack, so do not gate it on CanUseActionOnTarget.
        var status=mgr->GetActionStatus(ActionType.Action,id,target.GameObjectId);
        if (status==0 && CastAllowed(id) && mgr->UseAction(ActionType.Action,id,target.GameObjectId))
        {
            if (IsOffGlobal(requested) || requested==7562) smnAbility=id.ToString();
            else smnSpell=id.ToString();
            return true;
        }
        smnFailure=$"{id} / {(status==0 ? "未受理" : status.ToString())}";
        return false;
    }

    private unsafe bool SummonerAttack(IBattleChara me,IBattleNpc enemy,CombatAim aim)
    {
        var mgr=ActionManager.Instance();
        if (mgr==null) return false;
        var gauge=gauges.Get<SMNGauge>();
        var hasPet=HasPet(me);
        var ruin=Adjust(RuinIII);
        var demi=SmnExecution.DemiActive(ruin,Adjust(25822),Adjust(Outburst));
        var transition=gauge.SummonTimerRemaining>0;
        var now=Environment.TickCount64;
        // Read the actual spell timer, including GCDs initiated manually.
        var remaining=mgr->IsRecastTimerActive(ActionType.Action,ruin)
            ? Math.Max(0f,mgr->GetRecastTime(ActionType.Action,ruin)-mgr->GetRecastTimeElapsed(ActionType.Action,ruin)) : 0f;
        var group=mgr->GetRecastGroup((int)ActionType.Action,ruin);
        if (remaining<=0 && group==CombatGate.Index(CombatGate.GcdGroup))
        {
            var timer=mgr->GetRecastGroupDetail(group);
            if (timer!=null && timer->IsActive) remaining=Math.Max(0f,timer->Total-timer->Elapsed);
        }
        uint Status(uint action)
        {
            var target=SmnExecution.SelfTarget(action) ? me.GameObjectId : enemy.GameObjectId;
            return mgr->GetActionStatus(ActionType.Action,SummonerAction(action),target);
        }
        bool Ready(uint action)=>Status(action)==0;
        var bahamutStatus=Status(SummonBahamut);
        var level=me.Level;
        var checkGems=!demi && remaining<=0.05f && gauge.AttunementCount==0;
        var energy=aim.Area && level>=52 ? EnergySiphon : EnergyDrain;
        var s=new SmnState(aim.Area,level,demi,gauge.AttunementCount,
            gauge.IsIfritAttuned,gauge.IsTitanAttuned,gauge.IsGarudaAttuned,
            gauge.IsIfritReady || checkGems && Ready(SummonIfrit),
            gauge.IsTitanReady || checkGems && Ready(SummonTitan),
            gauge.IsGarudaReady || checkGems && Ready(SummonGaruda),gauge.AetherflowStacks,
            me.StatusList.Any(x=>x.StatusId==2701),level>=70 && checkGems && bahamutStatus==0,
            demi && Ready(EnkindleBahamut),demi && Ready(SearingLight),
            Ready(energy),Ready(Fester),Ready(Painflare));
        smnState=$"等级 {level}，宠物 {(hasPet?"在场":"不在场")}，龙神 {(demi?"是":"否")}，龙神状态码 {bahamutStatus}，土火风 {(s.TitanReady?1:0)}{(s.IfritReady?1:0)}{(s.GarudaReady?1:0)}，属性 {s.Attunement}，以太 {s.Aetherflow}，GCD {remaining:F1} 秒。";
        var sent=smnFlow.Execute(s,hasPet,transition,remaining,now,id=>SendSummoner(id,me,enemy));
        if (sent==0 && me.CurrentMp<4000 && remaining>0.7f) return SendSummoner(7562,me,enemy);
        if (sent!=0 && sent is not (SmnExecution.Carbuncle or SearingLight))
            LastHits=sent is SummonBahamut or Fester or EnergyDrain or RuinIII or AstralImpulse
                ? 1 : Math.Max(1,aim.Hits);
        return sent!=0;
    }
}
