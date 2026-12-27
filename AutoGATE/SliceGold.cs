using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private int sliceCoins,sliceStone;
    private bool seekingGold,cupsSeen;
    private double goldStart,goldPause;
    private ulong goldDestination;
    private readonly HashSet<ulong> triedPiles=new();
    private readonly HashSet<ulong> seenPiles=new();

    private static int Mgp()
    {
        var inventory=InventoryManager.Instance();
        return inventory==null ? -1 : inventory->GetInventoryItemCount(29);
    }

    private void BeginSlice(int count)
    {
        triedPiles.Clear();seenPiles.Clear();seekingGold=cupsSeen=false;
        goldStart=goldPause=0;goldDestination=0;
        sliceCoins=Mgp();sliceStone=count;
        trace.Event("SLICE_START",$"mgp={sliceCoins} stone={count} pickup={cfg.SliceGold}");
    }

    private void SliceBalance(int count)
    {
        var mgp=Mgp();
        trace.State("SLICE_REWARD",$"mgp={mgp} deltaMgp={(mgp<0 || sliceCoins<0 ? "unknown":(mgp-sliceCoins).ToString())} stone={count} deltaStone={count-sliceStone} attempted={triedPiles.Count}",60);
    }

    private void StopGold()
    {
        if(!seekingGold)return;
        travel.Stop();seekingGold=false;goldDestination=0;
    }

    private void SliceLoot(Vector3 pos)
    {
        var piles=new List<IGameObject>();
        IBattleChara? dog=null;
        Vector3? impact=null;
        bool bamboo=false,cup=false;
        uint cast=0;
        foreach(var o in Objects)
        {
            if(o.Address==0 || o.ObjectKind is not (ObjectKind.EventObj or ObjectKind.BattleNpc) ||
                JumpRecorder.Horizontal(o.Position,SliceRules.Center)>20)continue;
            uint id=o.BaseId;
            if(o.ObjectKind==ObjectKind.EventObj && id is not (>=2010777 and <=2010781 or 2010806 or 2010807))
                id=((NativeActor*)o.Address)->GimmickId;
            if(id==2010780)
            {
                if(seenPiles.Add(o.GameObjectId))trace.Event("GOLD_OBJECT",$"pos={o.Position:F2} targetable={o.IsTargetable}");
                if(o.IsTargetable && SliceRules.OnStage(o.Position))piles.Add(o);
            }
            if(id is 2010781 or 2010806 or 2010807)
            {
                trace.State("SLICE_CUP_"+id,$"pos={o.Position:F1} state={((NativeActor*)o.Address)->EventState} targetable={o.IsTargetable}",6);
                if(goldStart>0 && ClockSeconds()-goldStart>25)cup=true;
            }
            if(id is >=2010777 and <=2010779 && ((NativeActor*)o.Address)->DrawObject!=null)bamboo=true;
            if(id==9644 && o is IBattleChara d)dog=d;
            if(o.ObjectKind==ObjectKind.BattleNpc && o is IBattleChara c && c.IsCasting &&
                c.CastActionId is 18335 or 18336 or 18337)
            {
                cast=c.CastActionId;
                Vector3 p=((FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)o.Address)->CastInfo.TargetLocation;
                if(cast==18337)cup=true;
                else if(JumpRecorder.Horizontal(p,SliceRules.Center)<16)impact=p;
                trace.State("GOLD_CAST",$"action={cast} point={p:F2}",1);
            }
        }
        double time=ClockSeconds();
        if(cup)cupsSeen=true;
        if(goldStart==0 && piles.Count>=3 && !cupsSeen)
        {
            goldStart=time;
            trace.Event("GOLD_PHASE",$"piles={piles.Count} dog={dog!=null} bamboo={bamboo}");
        }
        if(goldStart>0 && time-goldStart<=22)
            trace.State("GOLD_GUARD",$"enabled={cfg.SliceGold} dog={dog!=null} bamboo={bamboo} cup={cupsSeen} piles={piles.Count} stage={SliceRules.OnStage(pos)}",3);
        if(goldStart==0 || time-goldStart>22 || cupsSeen || piles.Count==0 || !cfg.SliceGold ||
            bamboo || !SliceRules.OnStage(pos) || Busy() || Conditions[ConditionFlag.Casting] ||
            time<goldPause || triedPiles.Count>=2 || dog==null || cast!=0 && impact==null)
        { StopGold();return; }

        var dogAt=dog.Position;
        if(!SliceRules.OnStage(dogAt)){StopGold();return;}
        var threat=impact ?? dogAt+Ballistics.Forward(dog.Rotation)*22;
        trace.State("GOLD_SCAN",$"piles={piles.Count} cast={cast} dog={dogAt:F1} predicted={threat:F1} tried={triedPiles.Count}",1);
        IGameObject? chosen=null;
        float score=float.PositiveInfinity;
        foreach(var p in piles)
        {
            if(triedPiles.Contains(p.GameObjectId) || !SliceRules.Safe(pos,p.Position,dogAt,threat))continue;
            float cost=JumpRecorder.Horizontal(pos,p.Position)-(p.GameObjectId==goldDestination?2:0);
            if(cost<score){score=cost;chosen=p;}
        }
        if(chosen==null){StopGold();return;}
        var distance=JumpRecorder.Horizontal(pos,chosen.Position);
        if(distance<=2.65f)
        {
            StopGold();
            if(!chosen.IsTargetable || chosen.Address==0)return;
            triedPiles.Add(chosen.GameObjectId);goldPause=time+1.2;
            var rc=TargetSystem.Instance()->InteractWithObject((NativeActor*)chosen.Address,false);
            trace.Event("GOLD_INTERACT",$"attempt={triedPiles.Count} distance={distance:F2} result={rc}");
            return;
        }
        if(seekingGold && goldDestination==chosen.GameObjectId && travel.OnTrialRoute())return;
        StopGold();
        var destination=Vector3.Lerp(pos,chosen.Position,1-1.9f/distance);
        destination.Y=pos.Y;
        if(!SliceRules.OnStage(destination))return;
        var error=travel.BeginTrial(destination);
        trace.State("GOLD_MOVE",$"to={destination:F2} reason={error}",1);
        if(error==""){seekingGold=true;goldDestination=chosen.GameObjectId;}
    }
}
