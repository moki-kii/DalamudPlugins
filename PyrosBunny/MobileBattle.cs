using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using PyrosBunny.Core;

namespace PyrosBunny;

internal sealed partial class FateBattle
{
    private bool movingAttack;

    private unsafe bool CastAllowed(uint id)=>!movingAttack ||
        id!=0 && id!=NinRotation.TenChiJin && ActionManager.GetAdjustedCastTime(ActionType.Action,id,true,null)==0;

    public bool AttackMoving(CombatAim aim,IReadOnlyList<FateUnit> units)
    {
        if (config.Mode!=PlayMode.BuiltIn) return false;
        movingAttack=true;
        try { return Attack(aim,units); }
        finally { movingAttack=false; }
    }

    public unsafe bool TryDash(FateUnit foe,IReadOnlyList<FateUnit> units,Vector3 destination,Func<Vector3,Vector3?> ground)
    {
        var id=FateMotion.Dash(Job);
        if (id==0 || config.Mode!=PlayMode.BuiltIn || !Running || Sync!=SyncState.Ready ||
            objects.LocalPlayer is not { IsDead:false, IsCasting:false } me ||
            objects.SearchById(foe.Id) is not IBattleNpc enemy || enemy.NameId!=foe.Name ||
            !Read(enemy).Enemy || !Attackable(enemy,Job) ||
            Actions.GetRowOrDefault(id) is not { } row || row.ClassJobLevel>me.Level ||
            Job==30 && (ninja.Step!=0 || HoldingTenChiJin || me.StatusList.Any(s=>s.StatusId==496))) return false;
        var mgr=ActionManager.Instance();
        if (mgr==null || mgr->AnimationLock>0 || mgr->ActionQueued) return false;
        var from=me.Position;
        var to=enemy.Position;
        var distance=Vector3.Distance(from,to);
        var forward=FateMotion.Forward(id);
        IGameObject target=enemy;
        var end=to;
        if (forward>0)
        {
            if (distance<forward+foe.Radius || distance>forward+20) return false;
            var facing=new Vector3(MathF.Sin(me.Rotation),0,MathF.Cos(me.Rotation));
            if (Vector3.Dot(facing,Vector3.Normalize(to-from))<0.96f) return false;
            end=from+facing*forward;
            target=me;
        }
        else if (id==155)
        {
            // Aetherial Manipulation can only target an eligible party member.
            var ally=units.Where(u=>u.Kind==UnitKind.Player && u.Friend &&
                FateMotion.CanLand(from,u.Position,to,destination))
                .OrderBy(u=>Vector3.DistanceSquared(u.Position,to))
                .Select(u=>objects.SearchById(u.Id))
                .FirstOrDefault(o=>o!=null && mgr->GetActionStatus(ActionType.Action,id,o.GameObjectId)==0);
            if (ally==null) return false;
            target=ally;
            end=ally.Position;
        }
        else if (id==2262)
        {
            if (distance<9 || distance>24) return false;
            end=Vector3.Lerp(from,to,Math.Min(19,distance-foe.Radius-1)/distance);
        }
        else if (distance>row.Range+enemy.HitboxRadius) return false;
        if (!FateMotion.CanLand(from,end,to,destination) || ground(end) is not { } floor ||
            Vector3.Distance(floor,end)>1.5f || !FateMotion.CanLand(from,floor,to,destination)) return false;
        if (forward>0 || id==2262)
        {
            // Avoid blind forward leaps over unwalkable ground or a drop.
            for (var i=1;i<=4;i++)
            {
                var p=Vector3.Lerp(from,floor,i/5f);
                if (ground(p) is not { } projected || Vector3.Distance(projected,p)>1.5f) return false;
            }
        }
        if (id==2262)
            return mgr->GetActionStatus(ActionType.Action,id,me.GameObjectId)==0 &&
                mgr->UseActionLocation(ActionType.Action,id,me.GameObjectId,&floor);
        return UseAdjusted(id,target);
    }
}
