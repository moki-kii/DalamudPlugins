using System.Numerics;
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

internal sealed partial class FateBattle(Hunt hunt,IFateTable fates, IObjectTable objects, ITargetManager targets, Configuration config,
    BossRotation rotation,IJobGauges gauges,IDataManager data, IBuddyList? buddies=null) : IFateBattle, IGuardBattle
{
    private readonly JobRotation jobs=new(gauges);
    private int weaves;
    private readonly NinSequence ninja=new();
    public string NinjaReport {get;private set;}="还没有忍者内置输出记录。";
    public bool HoldingTenChiJin=>config.Mode==PlayMode.BuiltIn && Job==30 &&
        (ninja.HoldingTenChiJin(Environment.TickCount64) ||
         objects.LocalPlayer?.StatusList.Any(x=>x.StatusId is 1186 or 1317)==true);
    // Read game data on first use in combat, not during DR's module initialization.
    private Lumina.Excel.ExcelSheet<GameAction>? actions;
    private Lumina.Excel.ExcelSheet<GameAction> Actions => actions ??= data.GetExcelSheet<GameAction>();
    private ulong selected;
    public int LastHits { get; private set; }
    public bool Casting=>objects.LocalPlayer?.IsCasting==true;
    public bool Delegated => config.Mode is PlayMode.BossMod or PlayMode.External;
    public string? Problem { get; private set; }
    public bool Running => fates.Any(f=>f.FateId==hunt.EventId && f.State==Dalamud.Game.ClientState.Fates.FateState.Running && f.Progress<100);
    public uint Job => objects.LocalPlayer?.ClassJob.RowId ?? 0;
    public float PreferredRange => objects.LocalPlayer is { } me ? jobs.PreferredRange(Job,me.Level) : float.MaxValue;
    public AreaShape BasicArea => Shape(Adjust(BasicActions.Area(Job).First));

    private AreaShape Shape(uint id)
    {
        if (id==0 || Actions.GetRowOrDefault(id) is not { } row) return default;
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
            if (mgr==null || mgr->CurrentFate==null || mgr->CurrentFate->FateId!=hunt.EventId ||
                objects.LocalPlayer is not { } player || player.Address==0) return SyncState.Outside;
            var pos=player.Position;
            if (!mgr->IsInFateRadius(&pos)) return SyncState.Outside;
            var fate=mgr->CurrentFate;
            if (mgr->SyncedFateId==hunt.EventId || mgr->IsSyncedToFate(fate)) return SyncState.Ready;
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

    private unsafe FateUnit Read(IBattleNpc npc)
    {
        if (npc.Address==0 || !npc.IsTargetable || npc.IsDead || npc.CurrentHp==0) return default;
        var rabbit=npc.NameId is 7248 or 11309;
        if (!rabbit && npc.BattleNpcKind!=BattleNpcSubKind.Combatant) return default;
        var fate=((NativeObject*)npc.Address)->FateId;
        return new(npc.GameObjectId,fate,npc.NameId,npc.Position,npc.HitboxRadius,
            rabbit ? UnitKind.Rabbit : UnitKind.Enemy,npc.TargetObjectId,hunt.North);
    }

    public unsafe NorthCasts ReadNorthCasts()
    {
        Vector3? danger=null,boost=null;
        float seconds=0;
        foreach (var obj in objects)
        {
            if (obj is not IBattleNpc npc || npc.Address==0 || npc.IsDead || !npc.IsCasting ||
                npc.CastActionId is not (13497 or 13491 or 14733) ||
                !FateBoundary.Inside(npc.Position,FateBoundary.Event,true)) continue;
            var fate=((NativeObject*)npc.Address)->FateId;
            if (fate!=0 && fate!=Hunt.NorthFate) continue;
            if (npc.CastActionId==13497)
            {
                // TargetArea is set: the boss's position is not the AoE centre.
                var cast=((NativeCharacter*)npc.Address)->GetCastInfo();
                if (cast==null) continue;
                Vector3 point=cast->TargetLocation;
                if (FateBoundary.Inside(point,100,true)) danger=point;
            }
            else if (npc.NameId is 7248 or 11309 && objects.LocalPlayer is { } me &&
                (boost==null || Vector3.DistanceSquared(npc.Position,me.Position)<Vector3.DistanceSquared(boost.Value,me.Position)))
            {
                boost=npc.Position;
                seconds=Math.Max(0,npc.TotalCastTime-npc.CurrentCastTime);
            }
        }
        return new(danger,boost,seconds);
    }

    public Vector3? GuidedBunny()
    {
        if (objects.LocalPlayer is not { } me) return null;
        foreach (var obj in objects)
            if (obj is IBattleNpc npc && npc.NameId is 7248 or 11309 && !npc.IsDead &&
                (npc.OwnerId==me.EntityId || npc.TargetObjectId==me.GameObjectId))
                return npc.Position;
        return null;
    }

    private readonly NorthTraffic traffic=new();
    private readonly Dictionary<ulong,(NorthZone Zone,long Until)> casts=[];
    private List<NorthThreat> lastThreats=[];
    private NorthZone[] zones=[];
    private long nextScan;
    public IReadOnlyList<NorthZone> GroundZones()
    {
        OpenWorldThreats();
        return zones;
    }

    public unsafe List<NorthThreat> OpenWorldThreats()
    {
        var now=Environment.TickCount64;
        if (now<nextScan) return lastThreats;
        var threats = new List<NorthThreat>();
        var local = objects.LocalPlayer;
        var myLevel = 0;
        var hpRatio = 1f;
        uint job = 0;
        if (local != null && local.Address != 0)
        {
            var mine = ((NativeCharacter*)local.Address)->GetForayInfo();
            if (mine != null) myLevel = mine->Level;
            if (local.MaxHp > 0) hpRatio = (float)local.CurrentHp / local.MaxHp;
            job = local.ClassJob.RowId;
        }
        foreach (var obj in objects)
        {
            if (obj is not IBattleNpc npc || npc.Address == 0) continue;
            if (npc.IsDead || npc.CurrentHp == 0) continue;
            if (npc.BattleNpcKind != BattleNpcSubKind.Combatant) continue;
            var native=(NativeCharacter*)npc.Address;
            if (((NativeObject*)npc.Address)->FateId != 0) continue;
            var position = npc.Position;
            var radius = npc.HitboxRadius;
            if (!float.IsFinite(position.X + position.Y + position.Z) || !float.IsFinite(radius)) continue;
            var targetId=npc.TargetObjectId;
            var pursuing=local!=null && local.GameObjectId!=0 && targetId==local.GameObjectId;
            uint cast=npc.IsCasting ? npc.CastActionId : 0;
            int shape=0,length=0,width=0;
            if (cast!=0 && Actions.GetRowOrDefault(cast) is { } row)
            {
                shape=row.CastType;
                length=row.EffectRange;
                width=row.XAxisModifier;
                if (length>0 && shape is 2 or 3 or 4 or 5 or 12)
                {
                    Vector3 center=position;
                    var info=native->GetCastInfo();
                    if (row.TargetArea) center=info!=null ? (Vector3)info->TargetLocation : default;
                    else if (shape==2 && objects.SearchById(npc.CastTargetObjectId) is { } target)
                        center=target.Position;
                    if (center!=default && float.IsFinite(center.LengthSquared()) && Vector3.Distance(center,position)<100)
                    {
                        var reach=length+(shape is 3 or 4 or 5 ? radius : 0);
                        casts[npc.GameObjectId]=(new(center,shape,reach,width,npc.Rotation,npc.NameId,cast,npc.GameObjectId,npc.CastTargetObjectId),now+450);
                    }
                }
            }
            var mob=new NorthThreat(npc.GameObjectId,position,radius,pursuing,
                NorthSenses.Classify(npc.NameId),npc.Rotation,cast,shape,length,width,npc.NameId,
                TargetId:targetId,InCombat:native->InCombat);
            var visible=traffic.Observe(mob,native->DefaultPosition,now);
            // A leashing mob can be untargetable until the instant it starts hearing again.
            if (visible==null || !visible.Value.Returning && !npc.IsTargetable) continue;
            if (!visible.Value.Pursuing)
            {
                if (!visible.Value.Returning && job != 0 && !Attackable(npc, job)) continue;
                var info = ((NativeCharacter*)npc.Address)->GetForayInfo();
                var mobLevel = info != null ? info->Level : 0;
                if (NorthSenses.NonAggro(npc.NameId, mobLevel, myLevel, hpRatio, false)) continue;
            }
            threats.Add(visible.Value);
        }
        foreach (var id in casts.Where(p=>p.Value.Until<=now).Select(p=>p.Key).ToArray()) casts.Remove(id);
        zones=casts.Values.Select(c=>c.Zone).ToArray();
        nextScan=now+60;
        return lastThreats=threats;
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
                if (unit.Enemy && Attackable(npc,player.ClassJob.RowId)) yield return unit;
            }
            else if (obj.ObjectKind==ObjectKind.Pc && obj.GameObjectId!=player.GameObjectId &&
                obj.IsTargetable && !obj.IsDead)
                yield return new(obj.GameObjectId,0,0,obj.Position,obj.HitboxRadius,UnitKind.Player,North:hunt.North);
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
        Problem=null;
        if (selected!=0 && targets.Target?.GameObjectId==selected) targets.Target=null;
        selected=0;
    }

    private static unsafe uint Adjust(uint action) => action==0 || ActionManager.Instance()==null ? 0 : ActionManager.Instance()->GetAdjustedActionId(action);

    private unsafe bool Use(uint action, IGameObject target) => UseAdjusted(Adjust(action),target);

    private unsafe bool UseAdjusted(uint id, IGameObject target)
    {
        var mgr=ActionManager.Instance();
        return id!=0 && CastAllowed(id) && target.Address!=0 && mgr->GetActionStatus(ActionType.Action,id,target.GameObjectId)==0 &&
            ActionManager.CanUseActionOnTarget(id,(NativeObject*)target.Address) &&
            mgr->UseAction(ActionType.Action,id,target.GameObjectId);
    }

    private unsafe bool UseGround(uint id, IGameObject target)
    {
        var mgr=ActionManager.Instance();
        if (id==0 || !CastAllowed(id) || target.Address==0 || mgr==null) return false;
        var position=target.Position;
        return mgr->GetActionStatus(ActionType.Action,id,target.GameObjectId)==0 &&
            mgr->UseActionLocation(ActionType.Action,id,target.GameObjectId,&position);
    }

    private static uint Resolve(uint job,uint action)
    {
        if (job==38)
        {
            if (DncRotation.IsRawDanceAction(action)) return action;
            if (action is DncRotation.StandardFinish or DncRotation.TechnicalFinish)
                return DncRotation.FullFinish(action,Adjust(action==DncRotation.StandardFinish
                    ? DncRotation.StandardStep : DncRotation.TechnicalStep));
        }
        if (job==20 && action is MnkRotation.ElixirField or MnkRotation.FlintStrike or MnkRotation.CelestialRevolution)
        {
            var blitz=Adjust(25764);
            return blitz==25764 ? 0 : blitz;
        }
        return Adjust(action);
    }

    private unsafe bool TrySkill(uint action, CombatAim aim, IReadOnlyList<FateUnit> units, IBattleChara me, IBattleNpc enemy,
        bool areaOnly=false,bool defending=false)
    {
        var id=Resolve(Job,action);
        if (id is 7386 or 7506 or 96 && (movingAttack || !FateBoundary.Inside(enemy.Position,FateBoundary.Normal,hunt.North) ||
            Math.Abs(enemy.Position.Y-me.Position.Y)>3))
            return false;
        // Never detonate Wildfire early or send an untransformed placeholder.
        if (action==NinRotation.Ninjutsu && id==action) return false;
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
        // Embolden is likewise a self-centred party buff with target-type 2.
        if (Job==35 && id==RdmRotation.Embolden) return !areaOnly && UseAdjusted(id,me);
        if (Job==42 && id==PctRotation.StarryMuse) return !areaOnly && UseGround(id,me);
        if (Job==38 && id is 16192 or 16196) return !areaOnly && UseAdjusted(id,me);
        if (id is 16552 or 3557 or 7396 or 118 || row.CanTargetSelf && row.CastType==1) return !areaOnly && UseAdjusted(id,me);
        IGameObject target=enemy;
        var hits=1;
        var shape=Shape(id);
        if (shape.Cast is 2 or 3 or 4)
        {
            // Recount after combo/proc replacement. A cone, a line and a splash can have
            // different best targets even when they share the same combo button.
            var best=defending ? shape.Defense(me.Position,aim.Target) : shape.Best(me.Position,aim.Target,units);
            hits=best.Hits;
            // Dragoon's damaging oGCDs and Nastrond/Geirskogul/Wyrmwind lines are valid
            // against a single target. AoE weaponskills still require three enemies.
            var drgSingle=Job==22 && !CombatGate.IsGcd(row.CooldownGroup,row.AdditionalCooldownGroup) && hits>=1 &&
                id is 96 or 3555 or 7400 or 16480 or 25773 or 36953 or 36956;
            var whmSingle=Job==24 && hits>=1 && WhmRotation.CanUseOnSingleTarget(id);
            // Dokumori (the level-66 Mug upgrade) is a short cone even in a
            // single-target rotation. Its 15-second cooldown makes it worthwhile
            // without waiting for three targets.
            var ninSingle=Job==30 && (id==36957 && hits>=1 || action==NinRotation.Ninjutsu && !areaOnly);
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
            // Red Mage's finishers and Contre Sixte deal full primary-target
            // potency; its ordinary enchanted combo splashes stay single-target.
            var rdmSingle=Job==35 && RdmRotation.CanUseOnSingleTarget(id) && hits>=1;
            // Pictomancer's Pom/Winged Muse, Mog of the Ages and Hammer Stamp
            // deal full primary-target damage, so they also fire on one rabbit.
            var pctSingle=Job==42 && PctRotation.CanUseOnSingleTarget(id) && hits>=1;
            if (!best.Area && !(hits>0 && CombatGate.AllowSplashOnOne(Job,id)) && !drgSingle && !whmSingle && !ninSingle && !mnkSingle && !samSingle && !drkSingle && !gnbSingle && !astSingle && !sgeSingle && !brdSingle && !dncSingle && !blmSingle && !rdmSingle && !pctSingle) return false;
            if (shape.Centered) target=me;
            else if (best.Target.Id!=aim.Target.Id)
            {
                if (objects.SearchById(best.Target.Id) is not IBattleNpc other || other.NameId!=best.Target.Name ||
                    !Read(other).Enemy || !Attackable(other,Job)) return false;
                target=other;
            }
        }
        else if (areaOnly || shape.Cast!=1 || aim.Area && !CombatGate.AllowSingleInPack(Job,id)) return false;
        // Reserve Reassemble for a ready Drill instead of consuming it on filler.
        if (Job==31 && id==MchRotation.Drill && !me.StatusList.Any(s=>s.StatusId==851) &&
            ActionManager.Instance()->GetActionStatus(ActionType.Action,id,target.GameObjectId)==0 && Use(2876,me))
            return true;
        if (!UseAdjusted(id,target)) return false;
        LastHits=hits;
        return true;
    }

    public bool Attack(CombatAim aim,IReadOnlyList<FateUnit> units) =>
        Running && Sync==SyncState.Ready && AttackCore(aim,units,false);

    // Never plan splash attacks against nearby idle mobs during the departure check.
    public bool Defend(FateUnit attacker) => AttackCore(new(attacker,1),[],true);

    float IGuardBattle.Reach=>BasicActions.Range(Job,true);

    public unsafe bool Eligible(ulong id)
    {
        if (!hunt.North || !hunt.Guided || !config.ClearNorthGuard || config.Mode==PlayMode.Manual ||
            objects.LocalPlayer is not {IsDead:false} me || me.Address==0 || me.MaxHp==0 ||
            me.CurrentHp<me.MaxHp*0.75f || BasicActions.Range(Job,true)<=0 ||
            objects.SearchById(id) is not IBattleNpc npc || npc.Address==0 ||
            npc.TargetObjectId is not (0 or 0xE0000000) && npc.TargetObjectId!=me.GameObjectId) return false;
        var unit=Read(npc);
        if (unit.Id==0 || unit.Kind!=UnitKind.Enemy || unit.Fate!=0 || !Attackable(npc,Job)) return false;
        var mine=((NativeCharacter*)me.Address)->GetForayInfo();
        var enemy=((NativeCharacter*)npc.Address)->GetForayInfo();
        return mine!=null && enemy!=null && mine->Level>0 && enemy->Level>0 && enemy->Level<=mine->Level;
    }

    void IGuardBattle.Fight(ulong id)
    {
        if (objects.SearchById(id) is IBattleNpc npc) AttackCore(new(Read(npc),1),[],true,true);
    }

    private unsafe bool AttackCore(CombatAim aim,IReadOnlyList<FateUnit> units,bool defending,bool guard=false)
    {
        LastHits=0;
        var foe=aim.Target;
        var id=foe.Id;
        if (objects.LocalPlayer is not { } me || me.IsDead || me.IsCasting ||
            objects.SearchById(id) is not IBattleNpc enemy || enemy.NameId!=foe.Name) return false;
        var live=Read(enemy);
        if (defending)
        {
            if (guard ? !Eligible(id) : !live.Threatens(me.GameObjectId)) return false;
            var northHawk=!guard && hunt.North && hunt.State==HuntState.Waiting && live.Name==7833 &&
                FateLoop.NearEvent(me.Position,true);
            if (!northHawk && !me.StatusList.Any(s=>s.StatusId==Hunt.GuidingStatus)) return false;
        }
        else if (!live.Enemy) return false;
        if (defending) aim=new(live,1);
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
        if (movingAttack && !skills.Ranged && !aim.Area &&
            Vector3.Distance(me.Position,enemy.Position)>3+enemy.HitboxRadius)
        {
            if (job==30 && (ninja.Step>0 || HoldingTenChiJin || me.StatusList.Any(s=>s.StatusId==496))) return false;
            return Use(FateMotion.Throw(job),enemy);
        }
        if (job==27) return SummonerAttack(me,enemy,aim);
        var timedWeaves=job is 19 or 20 or 21 or 22 or 23 or 24 or 25 or 28 or 30 or 31 or 32 or 33 or 34 or 35 or 37 or 38 or 39 or 40 or 41 or 42;
        FFXIVClientStructs.FFXIV.Client.Game.RecastDetail* timedGcd=null;
        if (timedWeaves) timedGcd=mgr->GetRecastGroupDetail(CombatGate.Index(CombatGate.GcdGroup));
        var timedGcdActive=timedWeaves && timedGcd!=null && timedGcd->IsActive;
        if (timedWeaves && !timedGcdActive) weaves=0;
        var timedGcdRemaining=timedGcdActive ? MathF.Max(0,timedGcd->Total-timedGcd->Elapsed) : 0f;
        var mchFastGcd=job==31 && (gauges.Get<MCHGauge>().IsOverheated ||
            timedGcdActive && timedGcd->Total<=1.6f);
        bool TryCandidate(uint candidate,bool areaOnly)
        {
            if (candidate==0) return false;
            if (!timedWeaves) return TrySkill(candidate,aim,units,me,enemy,areaOnly,defending);
            var adjusted=Resolve(job,candidate);
            if (Actions.GetRowOrDefault(adjusted) is not { } timedRow) return false;
            var isGcd=CombatGate.IsGcd(timedRow.CooldownGroup,timedRow.AdditionalCooldownGroup) ||
                (job==38 && DncRotation.IsGcdAction(candidate)) ||
                (job==41 && VprRotation.IsGcdAction(adjusted)) ||
                (job==31 && MchRotation.IsGcdAction(adjusted));
            var canUse=job switch
            {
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
                40 => isGcd && (!timedGcdActive || timedGcdRemaining<=0.05f),
                41 => isGcd
                    ? VprRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : VprRotation.CanWeave(adjusted,timedGcdRemaining,weaves),
                _ => isGcd
                    ? NinRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)
                    : NinRotation.CanWeave(adjusted,timedGcdRemaining,weaves)
            };
            if (!canUse && !(job==25 && adjusted==BlmRotation.Manafont && !timedGcdActive) && !CombatGate.NeedsTranspose(job,adjusted,timedGcdActive,jobs.WaitingForStance))
                return false;
            if (!TrySkill(candidate,aim,units,me,enemy,areaOnly,defending)) return false;
            if(job==42 && isGcd) jobs.NotePainting(candidate);
            if(job==25) jobs.NoteBlackMageCast(adjusted);
            if (isGcd) weaves=0;
            else
            {
                if(job==31) jobs.NoteMachinistWeave(adjusted);
                weaves++;
            }
            return true;
        }
        if (me.MaxHp>0 && me.CurrentHp<me.MaxHp*0.65f &&
            (job!=30 || ninja.Step==0 && !me.StatusList.Any(s=>s.StatusId is 496 or 1186 or 1317)))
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
            bool Ready(uint action,bool self=false)
            {
                var adjusted=Adjust(action);
                return adjusted!=0 && mgr->GetActionStatus(ActionType.Action,adjusted,
                    self ? me.GameObjectId : enemy.GameObjectId)==0;
            }
            var now=Environment.TickCount64;
            var tcjActive=HasStatus(1186)||HasStatus(1317);
            var mudraActive=HasStatus(496);
            if (ninja.Waiting(me.GameObjectId,now,mudraActive,tcjActive)) return false;
            var ninGauge=gauges.Get<NINGauge>();
            var shadow=HasStatus(3848)||HasStatus(507)||HasStatus(614)||HasStatus(1316);
            var trick=Adjust(NinRotation.TrickAttack);
            var cooldown=mgr->IsRecastTimerActive(ActionType.Action,trick)
                ? Math.Max(0f,mgr->GetRecastTime(ActionType.Action,trick)-mgr->GetRecastTimeElapsed(ActionType.Action,trick))
                : 0f;
            var ready=HasStatus(497) || mgr->GetCurrentCharges(NinRotation.Ten)>0;
            var ninState=new NinState(aim.Area,me.Level,combo,ninGauge.Ninki,ninGauge.Kazematoi,
                cooldown,shadow,HasStatus(497),tcjActive,mudraActive,ninja.Plan,ninja.Step,
                Ready(NinRotation.Mug),Ready(NinRotation.DreamWithinADream),Ready(NinRotation.Assassinate),
                Ready(NinRotation.Kassatsu,true),Ready(NinRotation.TenChiJin,true),
                Ready(aim.Area || me.Level<68 ? NinRotation.HellfrogMedium : NinRotation.Bhavacakra));

            NinjaReport=$"[南兔·忍者] 等级 {me.Level}，忍隐 {shadow}，攻其不备 CD {cooldown:F1} 秒，"+
                $"背刺状态码 {mgr->GetActionStatus(ActionType.Action,trick,enemy.GameObjectId)}，"+
                $"天地人状态码 {mgr->GetActionStatus(ActionType.Action,Adjust(NinRotation.TenChiJin),me.GameObjectId)}，"+
                $"天地人 {tcjActive} 第 {ninja.TenChiJinStep}/3 步，生杀 {ninState.KassatsuActive}，结印 {ninja.Plan} {ninja.Step}。";
            var sealAim=new CombatAim(aim.Target,1);
            if (tcjActive)
            {
                var tcjAction=NinRotation.TenChiJinMudra(ninja.TenChiJinStep);
                if (tcjAction==0 || Adjust(tcjAction)==tcjAction ||
                    !NinRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining) ||
                    !TrySkill(tcjAction,sealAim,units,me,enemy,defending:defending)) return false;
                ninja.AdvanceTenChiJin(now);
                weaves=0;
                return true;
            }
            // A Mudra status we did not start belongs to a manual/unknown
            // sequence. Do not mix weaponskills into it and fail our own plan.
            if (mudraActive && ninja.Plan==NinjutsuKind.None) return false;

            if (!mudraActive && ninja.Plan==NinjutsuKind.None)
            {
                // Do not let a second charge steal the short post-Suiton window.
                var pending=ninja.AwaitShadow(now,shadow);
                var trickDue=shadow && cooldown<=0.05f;
                var reserve=ninja.ReserveTrick(now,trickDue);
                if (trickDue && Ready(NinRotation.TrickAttack) &&
                    TrySkill(NinRotation.TrickAttack,aim,units,me,enemy,defending:defending))
                {
                    weaves++;
                    return true;
                }
                // If out of range, keep the normal weaponskill available instead of waiting forever.
                if (pending || reserve)
                {
                    var normal=NinRotation.Weaponskill(ninState);
                    if (normal!=0 && TryCandidate(normal,false)) return true;
                    return false;
                }
                if (!movingAttack && NinRotation.CanStartTenChiJin(ninState,ready) &&
                    mgr->UseAction(ActionType.Action,Adjust(NinRotation.TenChiJin),me.GameObjectId))
                {
                    ninja.StartTenChiJin(now);
                    weaves++;
                    return true;
                }
                if (timedGcdActive)
                    foreach (var candidate in NinRotation.OffGlobals(ninState))
                        if (candidate is not (NinRotation.TenChiJin or NinRotation.TrickAttack) &&
                            TryCandidate(candidate,false)) return true;
            }

            var nextMudra=NinRotation.NextMudra(ninState,ready);
            if (nextMudra!=0)
            {
                if (TrySkill(nextMudra,aim,units,me,enemy,defending:defending))
                {
                    ninja.Seal(NinRotation.ChoosePlan(ninState),now);
                    return true;
                }
                if (ninja.Plan!=NinjutsuKind.None || mudraActive) return false;
                // First seal unavailable: leave the ordinary combo eligible.
            }

            var finish=NinRotation.NinjutsuReady(ninState);
            if (finish!=0)
            {
                if (!NinRotation.CanUseWeaponskill(timedGcdActive,timedGcdRemaining)) return false;
                // Finish the committed sequence even if the pack size changed.
                if (!TrySkill(finish,sealAim,units,me,enemy,defending:defending)) return false;
                weaves=0;
                ninja.Finish(now);
                return true;
            }

            if (!timedGcdActive && NinRotation.WantsKassatsu(ninState) &&
                TrySkill(NinRotation.Kassatsu,aim,units,me,enemy,defending:defending)) return true;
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
        // Fill a blocked hard cast with an instant when it is safe to do so.
        if (movingAttack && !timedGcdActive)
        {
            if (job==28 && me.Level>=38 && Use(17870,enemy)) return true;
            if (job==25 && me.Level>=15 && !jobs.WaitingForStance && me.CurrentMp>=1600 && Use(156,enemy))
                return true;
        }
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
        // Red Mage waits for its next short/long spell or weave window rather
        // than letting the generic fallback cast an unenchanted combo.
        if (job==35) return TryCandidate(aim.Area ? RdmRotation.Scatter : RdmRotation.Jolt,false);
        // Pictomancer's motif, hammer and subtractive priorities are explicit;
        // the generic Fire-in-Red fallback would ignore its current hue state.
        if (job==42) return false;
        var action=skills.Next(combo,Adjust(skills.First),Adjust(skills.Second));
        return TrySkill(action,aim,units,me,enemy,defending:defending) ||
            action!=skills.First && TrySkill(skills.First,aim,units,me,enemy,defending:defending);
    }
}
