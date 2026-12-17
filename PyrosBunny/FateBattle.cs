using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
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

    private unsafe bool TrySkill(uint action, CombatAim aim, IReadOnlyList<FateUnit> units, IBattleChara me, IBattleNpc enemy,
        bool areaOnly=false)
    {
        var id=Adjust(action);
        // Never detonate Wildfire early or send an untransformed placeholder.
        if (id is 0 or 16766 or 16155 or 25822 or 35920 || Actions.GetRowOrDefault(id) is not { } row) return false;
        if (id==16552 || row.CanTargetSelf && row.CastType==1) return !areaOnly && UseAdjusted(id,me);
        IGameObject target=enemy;
        var hits=1;
        var shape=Shape(id);
        if (shape.Cast is 2 or 3 or 4)
        {
            // Recount after combo/proc replacement. A cone, a line and a splash can have
            // different best targets even when they share the same combo button.
            var best=shape.Best(me.Position,aim.Target,units);
            if (!best.Area) return false;
            hits=best.Hits;
            if (shape.Centered) target=me;
            else if (best.Target.Id!=aim.Target.Id)
            {
                if (objects.SearchById(best.Target.Id) is not IBattleNpc other || other.NameId!=best.Target.Name ||
                    !Read(other).Enemy || !Attackable(other,Job)) return false;
                target=other;
            }
        }
        // Summon Bahamut starts a phase and transforms both basic spells.
        else if (areaOnly || shape.Cast!=1 || aim.Area && id!=7427) return false;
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
        if (aim.CheckOtherAreas(units))
        {
            foreach (var candidate in jobs.Priority(me,true,combo))
                if (candidate!=0 && TrySkill(candidate,aim,units,me,enemy,areaOnly:true)) return true;
        }
        foreach (var candidate in jobs.Priority(me,aim.Area,combo))
            if (candidate!=0 && TrySkill(candidate,aim,units,me,enemy)) return true;
        var action=skills.Next(combo,Adjust(skills.First),Adjust(skills.Second));
        return TrySkill(action,aim,units,me,enemy) ||
            action!=skills.First && TrySkill(skills.First,aim,units,me,enemy);
    }
}
