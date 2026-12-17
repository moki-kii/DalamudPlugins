using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using NativeCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using PyrosBunny.Core;
using GameAction = Lumina.Excel.Sheets.Action;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace PyrosBunny;

internal sealed class FateBattle(IFateTable fates, IObjectTable objects, ITargetManager targets, Configuration config,
    BossRotation rotation,IJobGauges gauges,IDataManager data) : IFateBattle
{
    private readonly JobRotation jobs=new(gauges);
    private int weaves;
    private NinjutsuKind ninPlan;
    private int ninMudraStep;
    private int tcjStep;
    // Read game data on first use in combat, not during DR's module initialization.
    private Lumina.Excel.ExcelSheet<GameAction>? actions;
    private Lumina.Excel.ExcelSheet<GameAction> Actions => actions ??= data.GetExcelSheet<GameAction>();
    private ulong selected;
    public int LastHits { get; private set; }
    public bool Delegated => config.Mode is PlayMode.BossMod or PlayMode.External;
    public string? Problem { get; private set; }
    public bool Running => fates.Any(f=>f.FateId==Hunt.SouthFate && f.State==Dalamud.Game.ClientState.Fates.FateState.Running && f.Progress<100);
    public uint Job => objects.LocalPlayer?.ClassJob.RowId ?? 0;
    public AreaShape BasicArea => Shape(Adjust(BasicActions.Area(Job).First));

    private AreaShape Shape(uint id)
    {
        if (id==0 || Actions.GetRowOrDefault(id) is not { } row) return default;
        // Pet orders have a single hostile target but trigger an area attack.
        if (id is 7429 or 25805 or 25806 or 25807) return new(2,25,5);
        return new(row.CastType,row.Range<0 ? 25 : row.Range,row.EffectRange,row.XAxisModifier);
    }

    public unsafe bool TrySprint()
    {
        const uint sprint=4;
        var mgr=ActionManager.Instance();
        return (config.Mode==PlayMode.BuiltIn || Delegated) && Running && Sync==SyncState.Ready &&
            objects.LocalPlayer is { IsDead:false, IsCasting:false } me &&
            !me.StatusList.Any(s=>s.StatusId==50) && mgr!=null && !mgr->ActionQueued && mgr->AnimationLock<=0 &&
            mgr->GetActionStatus(ActionType.GeneralAction,sprint)==0 && mgr->UseAction(ActionType.GeneralAction,sprint);
    }

    public unsafe SyncState Sync
    {
        get
        {
            var mgr=FateManager.Instance();
            if (mgr==null || mgr->CurrentFate==null || mgr->CurrentFate->FateId!=Hunt.SouthFate ||
                objects.LocalPlayer is not { } player || player.Address==0) return SyncState.Outside;
            var pos=player.Position;
            if (!mgr->IsInFateRadius(&pos)) return SyncState.Outside;
            var fate=mgr->CurrentFate;
            if (mgr->SyncedFateId==Hunt.SouthFate || mgr->IsSyncedToFate(fate)) return SyncState.Ready;
            // Eureka uses elemental level here. The duty-wide job sync does not count.
            var info=((NativeCharacter*)player.Address)->GetForayInfo();
            return info!=null && info->Level>0 && info->Level<=fate->MaxLevel
                ? SyncState.Ready : SyncState.Required;
        }
    }

    public unsafe void RequestSync()
    {
        if (Running && Sync==SyncState.Required) FateManager.Instance()->LevelSync();
    }

    private static unsafe FateUnit Read(IBattleNpc npc)
    {
        if (npc.Address==0 || !npc.IsTargetable || npc.IsDead || npc.CurrentHp==0) return default;
        var rabbit=npc.NameId is 7248 or 11309;
        if (!rabbit && npc.BattleNpcKind!=BattleNpcSubKind.Combatant) return default;
        var fate=((NativeObject*)npc.Address)->FateId;
        return new(npc.GameObjectId,fate,npc.NameId,npc.Position,npc.HitboxRadius,
            rabbit ? UnitKind.Rabbit : UnitKind.Enemy,npc.TargetObjectId);
    }

    private static unsafe bool Attackable(IBattleNpc enemy, uint job)
    {
        var action=BasicActions.For(job).First;
        return action!=0 && enemy.Address!=0 && ActionManager.CanUseActionOnTarget(action,(NativeObject*)enemy.Address);
    }

    public IEnumerable<FateUnit> Nearby()
    {
        if (objects.LocalPlayer is not { } player) yield break;
        foreach (var obj in objects)
        {
            if (obj is IBattleNpc npc)
            {
                var unit=Read(npc);
                if (unit.Friend || unit.Enemy && Attackable(npc,player.ClassJob.RowId)) yield return unit;
            }
            else if (obj.ObjectKind==ObjectKind.Pc && obj.GameObjectId!=player.GameObjectId &&
                obj.IsTargetable && !obj.IsDead)
                yield return new(obj.GameObjectId,0,0,obj.Position,obj.HitboxRadius,UnitKind.Player,obj.TargetObjectId);
        }
    }

    public IEnumerable<FateUnit> Attackers()
    {
        if (objects.LocalPlayer is not { IsDead:false } me) yield break;
        foreach (var obj in objects)
        {
            if (obj is not IBattleNpc npc || npc.TargetObjectId!=me.GameObjectId) continue;
            var unit=Read(npc);
            if (unit.Threatens(me.GameObjectId) && Attackable(npc,me.ClassJob.RowId)) yield return unit;
        }
    }

    public void Release()
    {
        rotation.Release();
        ninPlan=NinjutsuKind.None;
        ninMudraStep=0;
        tcjStep=0;
        Problem=null;
        if (selected!=0 && targets.Target?.GameObjectId==selected) targets.Target=null;
        selected=0;
    }

    private static unsafe uint Adjust(uint action) => action==0 || ActionManager.Instance()==null ? 0 : ActionManager.Instance()->GetAdjustedActionId(action);

    private static unsafe bool Use(uint action, IGameObject target) => UseAdjusted(Adjust(action),target);

    private static unsafe bool UseAdjusted(uint id, IGameObject target)
    {
        var mgr=ActionManager.Instance();
        return id!=0 && target.Address!=0 && mgr->GetActionStatus(ActionType.Action,id,target.GameObjectId)==0 &&
            ActionManager.CanUseActionOnTarget(id,(NativeObject*)target.Address) &&
            mgr->UseAction(ActionType.Action,id,target.GameObjectId);
    }

    private static unsafe bool UseGround(uint id, IGameObject target)
    {
        var mgr=ActionManager.Instance();
        if (id==0 || target.Address==0 || mgr==null) return false;
        var position=target.Position;
        return mgr->GetActionStatus(ActionType.Action,id,target.GameObjectId)==0 &&
            mgr->UseActionLocation(ActionType.Action,id,target.GameObjectId,&position);
    }

    private unsafe bool TrySkill(uint action, CombatAim aim, IReadOnlyList<FateUnit> units, IBattleChara me, IBattleNpc enemy,
        bool areaOnly=false)
    {
        // Raw dance steps and finishes are internal actions ActionManager
        // expects verbatim; re-adjusting them can lose the active dance row.
        var id=Job==38 && DncRotation.IsRawDanceAction(action) ? action : Adjust(action);
        // Never detonate Wildfire early or send an untransformed placeholder.
        if (id is 0 or 16766 or 16155 or 25822 or 35920 || Actions.GetRowOrDefault(id) is not { } row) return false;
        // Native 71+ jobs auto-upgrade base actions (for example Dosis to
        // Dosis II at 72). Refuse that >70 replacement instead of requesting
        // a high-level skill.
        if (Job is 23 or 25 or 27 or 31 or 35 or 37 or 33 or 38 or 40 or 41 or 42 && row.ClassJobLevel > GnbRotation.MaxLevel) return false;
        // Earthly Star targets the ground, not the hostile directly. Use the
        // intended enemy as the anchor and let ActionManager place the star.
        if (Job==33 && id==AstRotation.EarthlyStar) return !areaOnly && UseGround(id,enemy);
        // Ley Lines is a self-placed ground effect and is not enemy-targeted.
        if (Job==25 && id==BlmRotation.LeyLines) return !areaOnly && UseGround(id,me);
        // Searing Light is a self-centred party buff whose action row is
        // target-type 2; it must be used on the player, not treated as an AoE.
        if (Job==27 && id==SmnRotation.SearingLight) return !areaOnly && UseAdjusted(id,me);
        // Embolden is likewise a self-centred party buff with target-type 2.
        if (Job==35 && id==RdmRotation.Embolden) return !areaOnly && UseAdjusted(id,me);
        // Starry Muse is a self-centred party buff whose adjusted action row
        // is target-type 2; send it to the player rather than a hostile.
        if (Job==42 && id==PctRotation.StarryMuse) return !areaOnly && UseAdjusted(id,me);
        if (id==16552 || id==3557 || row.CanTargetSelf && row.CastType==1) return !areaOnly && UseAdjusted(id,me);
        IGameObject target=enemy;
        var hits=1;
        var shape=Shape(id);
        if (shape.Cast is 2 or 3 or 4)
        {
            // Recount after combo/proc replacement. A cone, a line and a splash can have
            // different best targets even when they share the same combo button.
            var best=shape.Best(me.Position,aim.Target,units);
            hits=best.Hits;
            // Dragoon's damaging oGCDs and Nastrond/Geirskogul/Wyrmwind lines are valid
            // against a single target. AoE weaponskills still require three enemies.
            var drgSingle=Job==22 && row.CooldownGroup!=58 && hits>=1 &&
                id is 96 or 3555 or 7400 or 16480 or 25773 or 36953 or 36956;
            var whmSingle=Job==24 && hits>=1 && WhmRotation.CanUseOnSingleTarget(id);
            // Dokumori (the level-66 Mug upgrade) is a short cone even in a
            // single-target rotation. Its 15-second cooldown makes it worthwhile
            // without waiting for three targets.
            var ninSingle=Job==30 && id==36957 && hits>=1;
            // Perfect Balance's level-70 payoff, Elixir Field, is a point-blank
            // AoE that deals its full 800 potency to the primary target. Do not
            // discard it just because a bunny FATE pull has fewer than three foes.
            var mnkSingle=Job==20 && id==MnkRotation.ElixirField && hits>=1;
            // Guren is useful in a single-target rotation, unlike Kyuten.
            var samSingle=Job==34 && SamRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Dark Knight's Salted Earth is a self-centred damage patch and
            // Abyssal Drain deals full potency to the primary target even below
            // 60 when Carve and Spit is not learned yet.
            var drkSingle=Job==32 && id is 3639 or 3641 && hits>=1;
            // Gunbreaker's Bow Shock is a self-centred damaging oGCD that is
            // worth using on cooldown even against one target.
            var gnbSingle=Job==37 && id==GnbRotation.BowShock && hits>=1;
            // Minor Arcana's Lord of Crowns is an instant splash with full
            // primary-target potency, so it is also used while soloing a bunny.
            var astSingle=Job==33 && AstRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Sage's Phlegma and Toxikon are splashes with full primary-target
            // potency; Dyskrasia remains limited to real three-target packs.
            var sgeSingle=Job==40 && SgeRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Bard's Pitch Perfect splashes around the target but deals full
            // potency to the primary hit, so it is also used against one foe.
            var brdSingle=Job==23 && BrdRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Dancer's finishes and Fan Dance III likewise hit the primary for
            // full potency; its ordinary Fan Dance II AoE stays pack-only.
            var dncSingle=Job==38 && DncRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Foul has full primary-target potency, so it is also cast on a
            // single rabbit instead of waiting for a three-target pack.
            var blmSingle=Job==25 && BlmRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Deathflare and Ruin IV deal full damage to their primary target,
            // so their splash radius is never a reason to drop them soloing.
            var smnSingle=Job==27 && SmnRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Red Mage's finishers and Contre Sixte deal full primary-target
            // potency; its ordinary enchanted combo splashes stay single-target.
            var rdmSingle=Job==35 && RdmRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Pictomancer's Pom/Winged Muse, Mog of the Ages and Hammer Stamp
            // deal full primary-target damage, so they also fire on one rabbit.
            var pctSingle=Job==42 && PctRotation.CanUseOnSingleTarget(id) && hits>=1;
            if (!best.Area && !drgSingle && !whmSingle && !ninSingle && !mnkSingle && !samSingle && !drkSingle && !gnbSingle && !astSingle && !sgeSingle && !brdSingle && !dncSingle && !blmSingle && !smnSingle && !rdmSingle && !pctSingle) return false;
            if (shape.Centered) target=me;
            else if (best.Target.Id!=aim.Target.Id)
            {
                if (objects.SearchById(best.Target.Id) is not IBattleNpc other || other.NameId!=best.Target.Name ||
                    !Read(other).Enemy || !Attackable(other,Job)) return false;
                target=other;
            }
        }
        // Summon Bahamut starts a phase and transforms both basic spells.
        // Summon Ifrit/Titan/Garuda are single-target-cast summons whose pet
        // action automatically splashes around that target.  They are valid
        // openers in a pack just like Summon Bahamut.
        else if (areaOnly || shape.Cast!=1 || aim.Area && id!=7427 && !(Job==27 && SmnRotation.IsSummonAction(id))) return false;
        // Reserve Reassemble for a ready Drill instead of consuming it on filler.
        if (id==16498 && !me.StatusList.Any(s=>s.StatusId==851) &&
            ActionManager.Instance()->GetActionStatus(ActionType.Action,id,target.GameObjectId)==0 && Use(2876,me))
            return true;
        if (!UseAdjusted(id,target)) return false;
        if (id!=7427) LastHits=hits;
        return true;
    }

    public bool Attack(CombatAim aim,IReadOnlyList<FateUnit> units) =>
        Running && Sync==SyncState.Ready && AttackCore(aim,units,false);

    // Never plan splash attacks against nearby idle mobs during the departure check.
    public bool Defend(FateUnit attacker) => AttackCore(new(attacker,1),[],true);

    private unsafe bool AttackCore(CombatAim aim,IReadOnlyList<FateUnit> units,bool defending)
    {
        LastHits=0;
        var foe=aim.Target;
        var id=foe.Id;
        if (objects.LocalPlayer is not { } me || me.IsDead || me.IsCasting ||
            objects.SearchById(id) is not IBattleNpc enemy || enemy.NameId!=foe.Name) return false;
        var live=Read(enemy);
        if (defending ? !live.Threatens(me.GameObjectId) || !me.StatusList.Any(s=>s.StatusId==Hunt.GuidingStatus)
                      : !live.Enemy) return false;
        if (!Attackable(enemy,me.ClassJob.RowId)) return false;
        var mgr=ActionManager.Instance();
        var job=me.ClassJob.RowId;
        var skills=aim.Area ? BasicActions.Area(job) : BasicActions.For(job);
        if (skills.First==0 || mgr==null || config.Mode==PlayMode.Manual) return false;
        if (targets.Target?.GameObjectId!=id)
        {
            targets.Target=enemy;
            selected=id;
        }
        if (config.Mode!=PlayMode.BuiltIn)
        {
            Problem=config.Mode==PlayMode.BossMod ? rotation.Enable() : null;
            return Problem==null;
        }
        if (mgr->ActionQueued || mgr->AnimationLock>0) return false;
        var timedWeaves=job is 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 30 or 31 or 32 or 33 or 34 or 35 or 37 or 38 or 39 or 41 or 42;
        FFXIVClientStructs.FFXIV.Client.Game.RecastDetail* timedGcd=null;
        if (timedWeaves) timedGcd=mgr->GetRecastGroupDetail(58);
        var timedGcdActive=timedWeaves && timedGcd!=null && timedGcd->IsActive;
        if (timedWeaves && !timedGcdActive) weaves=0;
        var timedGcdRemaining=timedGcdActive ? MathF.Max(0,timedGcd->Total-timedGcd->Elapsed) : 0f;
        var mchFastGcd=job==31 && (gauges.Get<MCHGauge>().IsOverheated ||
            timedGcdActive && timedGcd->Total<=1.6f);
        bool TryCandidate(uint candidate,bool areaOnly)
        {
            if (candidate==0) return false;
            if (!timedWeaves) return TrySkill(candidate,aim,units,me,enemy,areaOnly);
            var adjusted=job==38 && DncRotation.IsRawDanceAction(candidate) ? candidate : Adjust(candidate);
            if (Actions.GetRowOrDefault(adjusted) is not { } timedRow) return false;
            // Hot Shot and Drill use their own recast groups but are still
            // weaponskills; MCH must not classify them as oGCD weaves.
            var isGcd=job==31 ? MchRotation.IsGcdAction(adjusted)
                : job==38 ? DncRotation.IsGcdAction(candidate)
                : job==41 ? VprRotation.IsGcdAction(adjusted)
                : timedRow.CooldownGroup==58;
            var canUse=job switch
            {
                27 => isGcd
                    ? SmnRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : SmnRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                25 => isGcd
                    ? BlmRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : BlmRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                38 => isGcd
                    ? DncRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : DncRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                35 => isGcd
                    ? RdmRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : RdmRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                23 => isGcd
                    ? BrdRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : BrdRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                31 => isGcd
                    ? MchRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : MchRotation.CanWeave(adjusted,timedGcdRemaining,weaves,mchFastGcd),
                19 => isGcd
                    ? PldRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : PldRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                21 => isGcd
                    ? WarRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : WarRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                20 => isGcd
                    ? MnkRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : MnkRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                22 => isGcd
                    ? DrgRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : DrgRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                24 => isGcd
                    ? WhmRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : WhmRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                28 => isGcd
                    ? SchRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : SchRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                33 => isGcd
                    ? AstRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : AstRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                34 => isGcd
                    ? SamRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : SamRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                39 => isGcd
                    ? RprRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : RprRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                32 => isGcd
                    ? DrkRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : DrkRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                37 => isGcd
                    ? GnbRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : GnbRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                42 => isGcd
                    ? PctRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : PctRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                41 => isGcd
                    ? VprRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : VprRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                _ => isGcd
                    ? NinRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : NinRotation.CanWeave(adjusted,timedGcdRemaining,weaves)
            };
            if (!canUse)
                return false;
            if (!TrySkill(candidate,aim,units,me,enemy,areaOnly)) return false;
            if(job==25) jobs.NoteBlackMageCast(adjusted);
            if (isGcd) weaves=0;
            else
            {
                if(job==31) jobs.NoteMachinistWeave(adjusted);
                weaves++;
            }
            return true;
        }
        if (me.MaxHp>0 && me.CurrentHp<me.MaxHp*0.65f)
        {
            uint aid=job switch
            {
                1 or 19=>3541, 3 or 21=>3551, 37=>16151,
                6 or 24=>120, 28=>190, 33=>3594, 40=>24284, 35=>7514,
                2 or 4 or 5 or 20 or 22 or 23 or 29 or 30 or 31 or 34 or 38 or 39 or 41=>7541,
                _=>0
            };
            if (Use(aid,me) || job is 1 or 3 or 19 or 21 or 32 or 37 && Use(7531,me)) return true;
        }
        if (skills.Ranged && me.CurrentMp<4000 && job is not (7 or 25 or 5 or 23 or 31 or 38) && Use(7562,me)) return true;
        var combo=mgr->Combo.Timer>0 ? mgr->Combo.Action : 0;
        if (job==30)
        {
            bool HasStatus(uint statusId) => me.StatusList.Any(s=>s.StatusId==statusId);
            float Cooldown(int group)
            {
                var detail=mgr->GetRecastGroupDetail(group);
                return detail!=null && detail->IsActive ? MathF.Max(0,detail->Total-detail->Elapsed) : 0f;
            }

            var tcjActive=HasStatus(1186)||HasStatus(1317);
            var mudraActive=HasStatus(496);
            if (!tcjActive) tcjStep=0;
            if (tcjActive || ninMudraStep>0 && !mudraActive)
            {
                ninPlan=NinjutsuKind.None;
                ninMudraStep=0;
            }
            var ninGauge=gauges.Get<NINGauge>();
            var shadow=HasStatus(3848)||HasStatus(507)||HasStatus(614)||HasStatus(1316);
            var ninState=new NinState(aim.Area,me.Level,combo,ninGauge.Ninki,ninGauge.Kazematoi,
                Cooldown(9),shadow,HasStatus(497),tcjActive,mudraActive,ninPlan,ninMudraStep,
                Cooldown(22)<=0.05f,Cooldown(12)<=0.05f,Cooldown(10)<=0.05f,
                Cooldown(11)<=0.05f,Cooldown(20)<=0.05f,Cooldown(1)<=0.05f);

            if (tcjActive)
            {
                var tcjAction=NinRotation.TenChiJinMudra(tcjStep);
                if (tcjAction==0 ||
                    !NinRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining) ||
                    !TrySkill(tcjAction,aim,units,me,enemy)) return false;
                tcjStep++;
                weaves=0;
                return true;
            }
            // A Mudra status we did not start belongs to a manual/unknown
            // sequence. Do not mix weaponskills into it and fail our own plan.
            if (mudraActive && ninPlan==NinjutsuKind.None) return false;

            // oGCDs share the weaponskill's weave budget. Mudra gestures do not.
            if (timedGcdActive)
            {
                foreach (var candidate in NinRotation.OffGlobals(ninState))
                    if (TryCandidate(candidate,false)) return true;
            }

            var nextMudra=NinRotation.NextMudra(ninState);
            if (nextMudra!=0)
            {
                if (!TrySkill(nextMudra,aim,units,me,enemy)) return false;
                if (ninPlan==NinjutsuKind.None) ninPlan=NinRotation.ChoosePlan(ninState);
                ninMudraStep++;
                return true;
            }

            var finish=NinRotation.NinjutsuReady(ninState);
            if (finish!=0)
            {
                if (!NinRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)) return false;
                // Kassatsu changes Raiton/Katon into their empowered versions.
                if (NinRotation.WantsKassatsu(ninState) &&
                    TrySkill(NinRotation.Kassatsu,aim,units,me,enemy)) return true;
                if (!TryCandidate(finish,false)) return false;
                ninPlan=NinjutsuKind.None;
                ninMudraStep=0;
                return true;
            }

            if (!timedGcdActive && NinRotation.WantsKassatsu(ninState) &&
                TrySkill(NinRotation.Kassatsu,aim,units,me,enemy)) return true;
            var filler=NinRotation.Weaponskill(ninState);
            return filler!=0 && TryCandidate(filler,false);
        }
        if (aim.CheckOtherAreas(units))
        {
            foreach (var candidate in jobs.Priority(me,true,combo,enemy))
                if (TryCandidate(candidate,true)) return true;
        }
        foreach (var candidate in jobs.Priority(me,aim.Area,combo,enemy))
            if (TryCandidate(candidate,false)) return true;
        // A dance has its own strict step/finish sequence. Never fall through
        // to BasicActions and press Cascade/Windmill while waiting for the
        // next timed dance step.
        if (job==38 && gauges.Get<DNCGauge>().IsDancing) return false;
        // Black Mage deliberately returns no GCD while waiting for a weave or
        // Transpose/Manafont; never let the generic low-level fallback cast a
        // low-potency area spell or break the elemental loop.
        if (job==25) return false;
        // Viper's combo and Twinblade branches are explicit; never let the
        // legacy basic fallback send Serpent's Tail or an off-sequence attack.
        if (job==41) return false;
        // Summoner's concrete attunement rows and held Ruin IV are deliberate;
        // the generic fallback would cast the wrong elemental form.
        if (job==27) return false;
        // Red Mage waits for its next short/long spell or weave window rather
        // than letting the generic fallback cast an unenchanted combo.
        if (job==35) return false;
        // Pictomancer's motif, hammer and subtractive priorities are explicit;
        // the generic Fire-in-Red fallback would ignore its current hue state.
        if (job==42) return false;
        var action=skills.Next(combo,Adjust(skills.First),Adjust(skills.Second));
        return TrySkill(action,aim,units,me,enemy) ||
            action!=skills.First && TrySkill(skills.First,aim,units,me,enemy);
    }
}
