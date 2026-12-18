using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Game.ClientState.JobGauge.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using PyrosBunny.Core;

namespace PyrosBunny;

internal sealed class JobRotation(IJobGauges gauges)
{
    private long lastPaintingDamage=long.MinValue;
    internal void NotePainting(uint action) =>
        lastPaintingDamage=PctRotation.IsMotif(action) ? long.MinValue : Environment.TickCount64;

    internal float PreferredRange(uint job,int level) => job switch
    {
        24 when level>=56 && RecastRemaining(8)<=0.05f => 19.5f,
        33 when level>=70 && gauges.Get<ASTGauge>().DrawnCrownCard==CardType.Lord => 19.5f,
        38 when level>=15 && (gauges.Get<DNCGauge>().IsDancing || RecastRemaining(7)<=0.05f ||
            level>=70 && RecastRemaining(20)<=0.05f) => 14.5f,
        40 when level>=26 && CurrentCharges(SgeRotation.Phlegma)>0 => 5.8f,
        _ => float.MaxValue
    };

    private bool mchPreferGauss = true;
    private int blmFlares;
    internal bool WaitingForStance {get;private set;}

    internal void NoteMachinistWeave(uint action)
    {
        if (action == MchRotation.GaussRound) mchPreferGauss = false;
        else if (action == MchRotation.Ricochet) mchPreferGauss = true;
    }

    internal void NoteBlackMageCast(uint action)
    {
        switch (action)
        {
            case BlmRotation.Flare:
                blmFlares++;
                break;
            case BlmRotation.Transpose:
            case BlmRotation.BlizzardIII:
            case BlmRotation.FireIII:
            case BlmRotation.Manafont:
                blmFlares=0;
                break;
        }
    }

    private static unsafe float RecastRemaining(int group)
    {
        var mgr=ActionManager.Instance();
        if (mgr==null) return 0;
        var detail=mgr->GetRecastGroupDetail(CombatGate.Index(group));
        return detail!=null && detail->IsActive ? MathF.Max(0,detail->Total-detail->Elapsed) : 0f;
    }

    private static unsafe bool ActionReady(uint id)
    {
        var mgr=ActionManager.Instance();
        return mgr!=null && mgr->GetActionStatus(ActionType.Action,id)==0;
    }

    private static unsafe bool ReadyOn(uint action,ulong target)
    {
        var mgr=ActionManager.Instance();
        if (mgr==null) return false;
        var id=mgr->GetAdjustedActionId(action);
        return id!=0 && mgr->GetActionStatus(ActionType.Action,id,target)==0;
    }

    private static unsafe int CurrentCharges(uint id)
    {
        var mgr=ActionManager.Instance();
        return mgr==null ? 0 : (int)mgr->GetCurrentCharges(id);
    }

    private static float TargetStatusRemaining(uint owner,IBattleChara? target, params uint[] ids)
    {
        if (target == null) return 0f;
        var remaining = 0f;
        foreach (var id in ids)
            foreach (var status in target.StatusList)
                if (status.StatusId == id && CombatGate.OwnEffect(status.SourceId,owner)) remaining = MathF.Max(remaining, status.RemainingTime);
        return remaining;
    }

    // Called only by the built-in mode. Resource checks prevent waste even when the
    // client would allow the action (e.g. refresh a full stack of Aetherflow).
    public IEnumerable<uint> Priority(IBattleChara me,bool area,uint combo,IBattleChara? target=null)
    {
        bool Has(uint id)=>me.StatusList.Any(s=>s.StatusId==id);
        float Remaining(IBattleChara actor,uint id)=>actor.EntityId==me.EntityId
            ? actor.StatusList.FirstOrDefault(s=>s.StatusId==id)?.RemainingTime??0f
            : TargetStatusRemaining(me.EntityId,actor,id);
        int Stacks(uint id)
        {
            var count=0;
            foreach(var status in me.StatusList)
                if(status.StatusId==id) count=Math.Max(count,(int)status.Param);
            return count;
        }
        float RemainingSamDot()=>target==null?0:Remaining(target,1228);
        float DotRemaining()
        {
            if (target==null) return 0;
            return MathF.Max(Remaining(target,2719),Remaining(target,118));
        }
        float WhmDotRemaining()
        {
            if (target==null) return 0;
            return MathF.Max(Remaining(target,143),Remaining(target,144));
        }
        float SchDotRemaining()
        {
            if (target==null) return 0;
            return Remaining(target,SchRotation.BioIIStatus);
        }
        switch (me.ClassJob.RowId)
        {
            case 31:
                var mch=gauges.Get<MCHGauge>();
                var mchState=new MchState(area,me.Level,combo,mch.Heat,mch.Battery,
                    mch.IsOverheated,Has(MchRotation.HyperchargedStatus),
                    ActionReady(MchRotation.Drill),ActionReady(MchRotation.HotShot),
                    ActionReady(MchRotation.BarrelStabilizer),ActionReady(MchRotation.Hypercharge),
                    ActionReady(MchRotation.Wildfire),ActionReady(MchRotation.RookAutoturret),
                    mch.IsRobotActive,ActionReady(MchRotation.GaussRound),ActionReady(MchRotation.Ricochet),
                    mchPreferGauss);
                var mchCandidates=MchRotation.OffGlobals(mchState).ToList();
                var mchAction=MchRotation.Weaponskill(mchState);
                if(mchAction!=0) mchCandidates.Add(mchAction);
                return mchCandidates;
            case 34:
                var sam=gauges.Get<SAMGauge>();
                var samMeikyoStacks=0;
                foreach(var samStatus in me.StatusList)
                    if(samStatus.StatusId==SamRotation.MeikyoStatus) samMeikyoStacks=samStatus.Param;
                var samState=new SamState(area,me.Level,combo,sam.Kenki,sam.HasGetsu,sam.HasKa,sam.HasSetsu,
                    samMeikyoStacks,Remaining(me,1298),Remaining(me,1299),RemainingSamDot(),
                    ActionReady(SamRotation.Ikishoten),ActionReady(SamRotation.Guren),ActionReady(SamRotation.MeikyoShisui));
                var samCandidates=SamRotation.OffGlobals(samState).ToList();
                var samAction=SamRotation.Weaponskill(samState);
                if(samAction!=0) samCandidates.Add(samAction);
                return samCandidates;
            case 21:
                var warState=new WarState(area,me.Level,combo,gauges.Get<WARGauge>().BeastGauge,
                    Remaining(me,2677),Has(1177),ActionReady(52),ActionReady(7387),ActionReady(7386),ActionReady(7389));
                var warCandidates=WarRotation.OffGlobals(warState).ToList();
                var warAction=WarRotation.Weaponskill(warState);
                if (warAction!=0) warCandidates.Add(warAction);
                return warCandidates;
            case 39:
                var rpr=gauges.Get<RPRGauge>();
                var rprReaverStacks=0;
                foreach(var rprStatus in me.StatusList)
                    if(rprStatus.StatusId==RprRotation.SoulReaverStatus) rprReaverStacks=rprStatus.Param;
                var rprSoulReady=area && me.Level>=65
                    ? ActionReady(RprRotation.SoulScythe)
                    : ActionReady(RprRotation.SoulSlice);
                var rprAvatarReady=ActionReady(RprRotation.BloodStalk) ||
                    ActionReady(RprRotation.UnveiledGibbet) || ActionReady(RprRotation.UnveiledGallows) ||
                    ActionReady(RprRotation.GrimSwathe);
                var rprState=new RprState(area,me.Level,combo,rpr.Soul,rprReaverStacks,
                    Has(RprRotation.EnhancedGibbetStatus),Has(RprRotation.EnhancedGallowsStatus),
                    target==null?0:Remaining(target,RprRotation.DeathsDesignStatus),rprSoulReady,rprAvatarReady);
                var rprCandidates=RprRotation.OffGlobals(rprState).ToList();
                var rprAction=RprRotation.Weaponskill(rprState);
                if(rprAction!=0) rprCandidates.Add(rprAction);
                return rprCandidates;
            case 25:
                var blm=gauges.Get<BLMGauge>();
                var blmState=new BlmState(area,me.Level,me.CurrentMp,blm.InAstralFire,blm.InUmbralIce,
                    blm.UmbralHearts,blm.PolyglotStacks,Has(BlmRotation.FirestarterStatus),
                    Has(BlmRotation.ThunderheadStatus),
                    TargetStatusRemaining(me.EntityId,target,BlmRotation.ThunderStatus,BlmRotation.ThunderIIStatus,
                        BlmRotation.ThunderIIIStatus,BlmRotation.ThunderIVStatus),
                    blmFlares,
                    me.Level>=52 && !Has(BlmRotation.LeyLinesStatus) && ActionReady(BlmRotation.LeyLines),
                    me.Level>=30 && ActionReady(BlmRotation.Manafont),
                    me.Level>=4 && ActionReady(BlmRotation.Transpose));
                var blmCandidates=BlmRotation.OffGlobals(blmState).ToList();
                var blmAction=BlmRotation.Weaponskill(blmState);
                WaitingForStance=blmAction==0;
                if(blmAction!=0) blmCandidates.Add(blmAction);
                return blmCandidates;
            case 19:
                var pldReqStacks=0;
                foreach(var pldStatus in me.StatusList)
                    if(pldStatus.StatusId==1368) pldReqStacks=pldStatus.Param;
                var pldState=new PldState(area,me.Level,combo,(int)me.CurrentMp,pldReqStacks,Has(2673),
                    ActionReady(3538),ActionReady(20),ActionReady(7383),ActionReady(23),ActionReady(29));
                var pldCandidates=PldRotation.OffGlobals(pldState).ToList();
                var pldAction=PldRotation.Weaponskill(pldState);
                if(pldAction!=0) pldCandidates.Add(pldAction);
                return pldCandidates;
            case 32:
                var drk=gauges.Get<DRKGauge>();
                var drkDeliriumStacks=0;
                foreach(var drkStatus in me.StatusList)
                    if(drkStatus.StatusId==DrkRotation.DeliriumStatus || drkStatus.StatusId==DrkRotation.HighDeliriumStatus)
                        drkDeliriumStacks=drkStatus.Param;
                var drkBuffReady=me.Level>=68 ? ActionReady(DrkRotation.Delirium) : ActionReady(DrkRotation.BloodWeapon);
                var drkSharedReady=area || me.Level<60 ? ActionReady(DrkRotation.AbyssalDrain) : ActionReady(DrkRotation.CarveAndSpit);
                var drkState=new DrkState(area,me.Level,combo,(int)drk.Blood,(int)me.CurrentMp,
                    drk.DarksideTimeRemaining/1000f,drk.HasDarkArts,drkDeliriumStacks,
                    Has(DrkRotation.BloodWeaponStatus),drkBuffReady,ActionReady(DrkRotation.SaltedEarth),drkSharedReady);
                var drkCandidates=DrkRotation.OffGlobals(drkState).ToList();
                var drkAction=DrkRotation.Weaponskill(drkState);
                if(drkAction!=0) drkCandidates.Add(drkAction);
                return drkCandidates;
            case 37:
                var gnb=gauges.Get<GNBGauge>();
                var gnbState=new GnbState(area,me.Level,combo,(int)gnb.Ammo,(int)gnb.AmmoComboStep,
                    Remaining(me,GnbRotation.NoMercyStatus),
                    ActionReady(GnbRotation.NoMercy),
                    Has(GnbRotation.ReadyToBreakStatus),
                    ActionReady(GnbRotation.GnashingFang),
                    Has(GnbRotation.ReadyToRipStatus)||Has(GnbRotation.ReadyToTearStatus)||Has(GnbRotation.ReadyToGougeStatus),
                    ActionReady(GnbRotation.BowShock),ActionReady(GnbRotation.DangerZone));
                var gnbCandidates=GnbRotation.OffGlobals(gnbState).ToList();
                var gnbAction=GnbRotation.Weaponskill(gnbState);
                if(gnbAction!=0) gnbCandidates.Add(gnbAction);
                return gnbCandidates;
            case 20:
                var mnk=gauges.Get<MNKGauge>();
                var form=Has(108)?MnkForm.Raptor:Has(109)?MnkForm.Coeurl:
                    Has(107)?MnkForm.OpoOpo:MnkForm.None;
                int Count(int kind)=>MnkRotation.CountBeasts(kind,
                    (int)mnk.BeastChakra1,(int)mnk.BeastChakra2,(int)mnk.BeastChakra3);
                var mnkState=new MnkState(area,me.Level,form,mnk.Chakra,
                    Count(1),Count(2),Count(3),
                    Has(110),Has(2513),Has(1181),Has(1185),
                    ActionReady(69),ActionReady(7395),ActionReady(7396));
                var mnkCandidates=MnkRotation.OffGlobals(mnkState).ToList();
                var mnkAction=MnkRotation.Weaponskill(mnkState);
                if(mnkAction!=0) mnkCandidates.Add(mnkAction);
                return mnkCandidates;
            case 2:
                return area ? [70,16473] : [56,54];
            case 22:
                var drg=gauges.Get<DRGGauge>();
                var state=new DrgState(area,me.Level,combo,Remaining(me,2720),DotRemaining(),
                    drg.IsLOTDActive,Has(3844)||Has(4404),Has(116),Remaining(me,1864),Remaining(me,786));
                var drgCandidates=DrgRotation.OffGlobals(state).ToList();
                if (me.Level>=68 && Has(1243)) drgCandidates.Insert(0,7399);
                var weaponskill=DrgRotation.Weaponskill(state);
                if (weaponskill!=0) drgCandidates.Add(weaponskill);
                return drgCandidates;
            case 41:
                var vpr=gauges.Get<VPRGauge>();
                var vprState=new VprState(area,me.Level,combo,
                    Remaining(me,VprRotation.HuntersInstinctStatus),
                    Remaining(me,VprRotation.SwiftscaledStatus),
                    Has(VprRotation.HonedSteelStatus),Has(VprRotation.HonedReaversStatus),
                    Has(VprRotation.FlankstungStatus),Has(VprRotation.FlanksbaneStatus),
                    Has(VprRotation.HindstungStatus),Has(VprRotation.HindsbaneStatus),
                    Has(VprRotation.GrimhunterStatus),Has(VprRotation.GrimskinStatus),
                    (int)vpr.DreadCombo,(int)vpr.SerpentCombo,
                    Math.Max(CurrentCharges(VprRotation.Vicewinder),CurrentCharges(VprRotation.Vicepit))>0);
                var vprCandidates=VprRotation.OffGlobals(vprState).ToList();
                var vprAction=VprRotation.Weaponskill(vprState);
                if (vprAction!=0) vprCandidates.Add(vprAction);
                return vprCandidates;
            case 5:
                return area ? [] : [98];
            case 23:
                var brd=gauges.Get<BRDGauge>();
                var brdState=new BrdState(area,me.Level,
                    TargetStatusRemaining(me.EntityId,target,BrdRotation.CausticBiteStatus,
                        BrdRotation.AlternateCausticBiteStatus,BrdRotation.VenomousBiteStatus),
                    TargetStatusRemaining(me.EntityId,target,BrdRotation.StormbiteStatus,
                        BrdRotation.AlternateStormbiteStatus,BrdRotation.WindbiteStatus),
                    brd.Repertoire,(uint)brd.SongTimer,brd.Song==Song.WanderersMinuet,
                    ActionReady(me.Level>=BrdRotation.MaxLevel ? BrdRotation.RefulgentArrow : BrdRotation.StraightShot),
                    ActionReady(BrdRotation.WideVolley),
                    ActionReady(BrdRotation.PitchPerfect),
                    ActionReady(BrdRotation.RagingStrikes),ActionReady(BrdRotation.BattleVoice),
                    ActionReady(BrdRotation.Barrage),ActionReady(BrdRotation.EmpyrealArrow),
                    ActionReady(BrdRotation.Sidewinder),
                    ActionReady(area&&me.Level>=45 ? BrdRotation.RainOfDeath : BrdRotation.Bloodletter),
                    ActionReady(BrdRotation.WanderersMinuet),ActionReady(BrdRotation.MagesBallad),
                    ActionReady(BrdRotation.ArmysPaeon));
                var brdCandidates=BrdRotation.OffGlobals(brdState).ToList();
                var brdAction=BrdRotation.Weaponskill(brdState);
                if(brdAction!=0) brdCandidates.Add(brdAction);
                return brdCandidates;
            case 38:
                var dnc=gauges.Get<DNCGauge>();
                var dncDancing=dnc.IsDancing;
                var dncTechnicalDance=Has(1819) || (dncDancing && dnc.CompletedSteps>=3);
                var dncRequiredSteps=dncTechnicalDance ? 4 : 2;
                var dncNext=dnc.NextStep;
                var danceRange=target!=null && System.Numerics.Vector3.Distance(me.Position,target.Position)<=15+target.HitboxRadius;
                var dncStepReady=dncDancing && dnc.CompletedSteps<dncRequiredSteps && dncNext!=0;
                var dncFinishReady=dncDancing && dnc.CompletedSteps>=dncRequiredSteps;
                // Fan Dance on the hotbar is adjusted to Fan Dance III while
                // Threefold Fan Dance is active, so readiness of the base
                // action is the reliable gate for both free and feather procs.
                var dncFanReady=ActionReady(area ? DncRotation.FanDanceII : DncRotation.FanDance);
                var dncState=new DncState(area,me.Level,combo,dncDancing,dncTechnicalDance,
                    (int)dnc.CompletedSteps,dncNext,dncStepReady,dncFinishReady,(int)dnc.Feathers,
                    Has(DncRotation.SilkenSymmetryStatus),Has(DncRotation.SilkenFlowStatus),
                    Has(DncRotation.ThreefoldFanDanceStatus),
                    danceRange && ActionReady(DncRotation.StandardStep),danceRange && ActionReady(DncRotation.TechnicalStep),
                    ActionReady(DncRotation.Devilment),dncFanReady,dncFanReady,
                    Has(DncRotation.TechnicalFinishStatus));
                var dncCandidates=DncRotation.OffGlobals(dncState).ToList();
                var dncAction=DncRotation.Weaponskill(dncState);
                if(dncAction!=0) dncCandidates.Add(dncAction);
                return dncCandidates;
            case 7:
                return me.CurrentMp<2500 ? [area ? 25793u : 142u] : [];
            case 35:
                var rdm=gauges.Get<RDMGauge>();
                var rdmDistance=target==null ? float.MaxValue :
                    System.Numerics.Vector3.Distance(me.Position,target.Position)-target.HitboxRadius;
                var rdmState=new RdmState(area,me.Level,combo,rdm.BlackMana,rdm.WhiteMana,
                    rdm.ManaStacks,Has(RdmRotation.DualcastStatus),
                    Has(RdmRotation.AccelerationStatus),ActionReady(RdmRotation.Acceleration),
                    Has(RdmRotation.VerfireReadyStatus),Has(RdmRotation.VerstoneReadyStatus),
                    Has(RdmRotation.MagickedSwordplayStatus),rdmDistance<=3,
                    ActionReady(RdmRotation.Embolden),ActionReady(RdmRotation.Manafication),
                    ActionReady(RdmRotation.Fleche),ActionReady(RdmRotation.ContreSixte),
                    ActionReady(RdmRotation.Engagement),ActionReady(RdmRotation.CorpsACorps),rdmDistance<=8);
                var rdmCandidates=RdmRotation.OffGlobals(rdmState).ToList();
                var rdmAction=RdmRotation.Weaponskill(rdmState);
                if(rdmAction!=0) rdmCandidates.Add(rdmAction);
                return rdmCandidates;
            case 42:
                var pct=gauges.Get<PCTGauge>();
                var pctLivingReady=CurrentCharges(PctRotation.PomMuse)>0 ||
                    CurrentCharges(PctRotation.WingedMuse)>0;
                var pctState=new PctState(area,me.Level,pct.PalleteGauge,
                    pct.CreatureMotifDrawn,pct.WeaponMotifDrawn,pct.LandscapeMotifDrawn,
                    pct.MooglePortraitReady,Has(PctRotation.AetherhuesStatus),
                    Has(PctRotation.AetherhuesIIStatus),
                    Stacks(PctRotation.SubtractivePaletteStatus),Stacks(PctRotation.HammerTimeStatus),
                    pctLivingReady,CurrentCharges(PctRotation.StrikingMuse)>0,
                    RecastRemaining(21)<=0.05f,ActionReady(PctRotation.SubtractivePalette),
                    ActionReady(PctRotation.MogOfTheAges),Has(3690));
                var pctCandidates=PctRotation.OffGlobals(pctState).ToList();
                var pctAction=PctRotation.Weaponskill(pctState,lastPaintingDamage>=Environment.TickCount64-15000);
                if (PctRotation.IsMotif(pctAction))
                {
                    pctCandidates.Add(pctAction);
                    pctAction=PctRotation.Weaponskill(pctState,false);
                }
                if(pctAction!=0) pctCandidates.Add(pctAction);
                return pctCandidates;
            case 24:
                var whmState=new WhmState(area,me.Level,WhmDotRemaining(),
                    RecastRemaining(8),RecastRemaining(21));
                var whmCandidates=WhmRotation.OffGlobals(whmState).ToList();
                var spell=WhmRotation.Weaponskill(whmState);
                if (spell!=0) whmCandidates.Add(spell);
                return whmCandidates;
            case 28:
                var sch=new SchState(area,me.Level,SchDotRemaining(),gauges.Get<SCHGauge>().Aetherflow,
                    ActionReady(SchRotation.Aetherflow),ActionReady(SchRotation.EnergyDrain),
                    ActionReady(SchRotation.ChainStratagem));
                var schCandidates=SchRotation.OffGlobals(sch).ToList();
                var schAction=SchRotation.Weaponskill(sch);
                if(schAction!=0) schCandidates.Add(schAction);
                return schCandidates;
            case 33:
                var ast=gauges.Get<ASTGauge>();
                static bool Offensive(CardType card)=>card is CardType.Balance or CardType.Spear;
                var astDpsCard=Offensive(ast.Card1)||Offensive(ast.Card2)||Offensive(ast.Card3);
                var astLord=ast.DrawnCrownCard==CardType.Lord;
                var astDot=target==null ? 0 : MathF.Max(Remaining(target,AstRotation.CombustStatus),
                    Remaining(target,AstRotation.CombustIIStatus));
                var astState=new AstState(area,me.Level,astDot,astDpsCard,RecastRemaining(17)<=0.05f,
                    ReadyOn(AstRotation.PlayOne,me.GameObjectId),astLord && ReadyOn(AstRotation.MinorArcana,me.GameObjectId),
                    ActionReady(AstRotation.Divination),ActionReady(AstRotation.EarthlyStar),
                    Has(AstRotation.GiantDominanceStatus)&&ActionReady(AstRotation.StellarDetonation));
                var astCandidates=AstRotation.OffGlobals(astState).ToList();
                var astAction=AstRotation.Weaponskill(astState);
                if(astAction!=0) astCandidates.Add(astAction);
                return astCandidates;
            case 40:
                var sge=gauges.Get<SGEGauge>();
                var sgeDot=target==null ? 0 : Remaining(target,SgeRotation.EukrasianDosisStatus);
                var sgeAction=SgeRotation.Weaponskill(new SgeState(area,me.Level,sgeDot,sge.Eukrasia,
                    sge.Addersting,target!=null && ReadyOn(SgeRotation.Phlegma,target.GameObjectId),ActionReady(SgeRotation.Toxikon),
                    ActionReady(SgeRotation.Eukrasia)));
                return sgeAction!=0 ? [sgeAction] : [];
            default:
                return [];
        }
    }
}
