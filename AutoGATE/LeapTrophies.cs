using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private sealed class Trophy(TrophyRange range)
    {
        public readonly TrophyRange Range=range;
        public Vector3 Point=range.Point;
        public Vector3? ObjectPoint;
        public bool Active,Named,Seen,Probable,Visited,SideAttempted;
        public int Misses;
        public double Touch=-100,LastObject=-100;
        public bool Present;
        public bool Listed,Defer;
        public byte Tier;
        public double Wait;
        public int Attempts;
        public bool Wanted=>(Listed || Present) && !Visited && !Probable && !Defer && Attempts<3;
        public void ResetPickup()
        {
            Listed=Defer=Visited=Probable=Present=SideAttempted=Named=Seen=false;
            ObjectPoint=null;Tier=0;Wait=Attempts=Misses=0;Touch=LastObject=-100;
        }
        public string Last="";
        public string Label="仙人刺";
    }
    private Trophy[] trophies=[];
    private uint trophyDuty;
    private double nextTrophyScan;
    private readonly Dictionary<ulong,string> trophyObjects=new();
    private readonly List<Vector3> unmatchedTrophies=new();

    private void ScanTrophies()
    {
        if(!Client.IsLoggedIn || LeapLayout.Name(Client.TerritoryType)==null)
        {
            medalInstance=0;confirmedTable=null;clockEnd=0;medalCounts=null;
            if(trophyDuty!=0){trophyDuty=0;trophies=[];trophyObjects.Clear();unmatchedTrophies.Clear();}
            return;
        }
        var now=ClockSeconds();
        if(now<nextTrophyScan || Loading() || Objects.LocalPlayer is not {} me)return;
        nextTrophyScan=now+.15;
        try
        {
            var game=GameMain.Instance();
            if(game==null || game->CurrentTerritoryTypeId!=Client.TerritoryType)return;
            var duty=game->CurrentContentFinderConditionId;
            if(duty==0)return;
            if(trophyDuty!=duty)
            {
                var map=LoadLayouts(Client.TerritoryType).FirstOrDefault(m=>m.Duty==duty);
                if(map==null){trophies=[];trophyDuty=0;unmatchedTrophies.Clear();return;}
                trophies=map.Trophies.Select(r=>new Trophy(r)).ToArray();
                trophyDuty=duty;medalInstance=0;confirmedTable=null;medalCounts=null;clockEnd=0;trophyObjects.Clear();
                trace.Event("TROPHY_MAP",$"duty={duty} ranges={trophies.Length}");
                foreach(var item in trophies)
                    trace.Event("TROPHY_RANGE",$"id={item.Range.Id} pos={item.Point:F3} scale={item.Range.Scale:F2}");
            }
            var world=LayoutWorld.Instance();
            if(world==null || world->ActiveLayout==null || world->ActiveLayout->TerritoryTypeId!=Client.TerritoryType)return;
            var pos=me.Position;
            ReadMedals(now);
            unmatchedTrophies.Clear();
            foreach(var item in trophies)
            {
                item.Named=false;item.Point=item.ObjectPoint??item.Range.Point;
                item.Label=item.Tier switch{1=>"金仙人刺",2=>"银仙人刺",3=>"铜仙人刺",_=>"仙人刺"};
            }
            foreach(var obj in Objects)
            {
                if(obj.Address==0 || obj.ObjectKind is not (ObjectKind.EventObj or ObjectKind.EventNpc or ObjectKind.AreaObject))continue;
                var p=obj.Position;
                if(!float.IsFinite(p.LengthSquared()))continue;
                var name=obj.Name.TextValue;
                bool named=name.Contains("仙人刺") || name.Contains("仙人掌") || name.Contains("Cactuar",StringComparison.OrdinalIgnoreCase) || name.Contains("サボテンダー");
                var match=trophies.Where(h=>LeapPath.MatchCup(obj.BaseId,p,h.Range.Point))
                    .MinBy(h=>Vector3.DistanceSquared(p,h.Range.Point)) ?? trophies.MinBy(h=>Vector3.DistanceSquared(p,h.Range.Point));
                var gap=match==null ? float.PositiveInfinity : Vector3.Distance(p,match.Range.Point);
                if(!named && gap>2.2f)continue;
                var native=(NativeActor*)obj.Address;
                bool visible=native->DrawObject!=null && native->DrawObject->IsVisible;
                var state=$"base={obj.BaseId} kind={obj.ObjectKind} range={match?.Range.Id} named={named} state={native->EventState} draw={visible} target={obj.IsTargetable}";
                if(!trophyObjects.TryGetValue(obj.GameObjectId,out var old) || old!=state)
                {
                    trophyObjects[obj.GameObjectId]=state;
                    trace.Event("TROPHY_OBJECT",$"{state} pos={p:F3} gap={gap:F2}");
                }
                bool known=obj.ObjectKind==ObjectKind.EventObj && match!=null && LeapPath.MatchCup(obj.BaseId,p,match.Range.Point);
                if(!known && (!named || !visible))continue;
                if(match==null || gap>2.2f){unmatchedTrophies.Add(p);continue;}
                match.Named=true;match.LastObject=now;
                if(!match.Listed)match.Tier=obj.BaseId switch{2009588=>1,2009589=>2,2009590=>3,_=>match.Tier};
                match.Label=name.Contains("黄金") || name.Contains("金色") ? "金仙人刺" :
                    name.Contains("银") ? "银仙人刺" : name.Contains("铜") ? "铜仙人刺" : "仙人刺";
                if(known){match.Point=p;match.ObjectPoint=p;}
                else if(JumpRecorder.Horizontal(p,match.Range.Point)<.9f)
                    match.Point=new(p.X,match.Range.Point.Y,p.Z);
            }
            if(confirmedTable==null && medalInstance!=0)
            {
                var found=trophies.Where(p=>p.ObjectPoint.HasValue && now-p.LastObject<2)
                    .ToDictionary(p=>p.Range.Id,p=>p.Tier);
                if(MedalTable.Complete(found))
                {
                    confirmedTable=found;
                    foreach(var p in trophies)p.Listed=found.ContainsKey(p.Range.Id);
                    refreshTargets=true;
                    trace.Event("MEDAL_OBJECT_TABLE",$"duty={duty} count={found.Count} gold=1 silver=3 bronze=6");
                    ReadMedals(now);
                }
            }
            foreach(var item in trophies)
            {
                var instance=world->GetLayoutInstance(InstanceType.EventRange,item.Range.Id);
                var active=instance!=null && instance->Layout==world->ActiveLayout && instance->IsActive;
                if(active)
                {
                    Vector3 live=default;
                    instance->GetTranslation(&live);
                    if(!item.Named && item.ObjectPoint==null && Vector3.DistanceSquared(live,item.Range.Point)<1) item.Point=live;
                }
                var d=JumpRecorder.Horizontal(pos,item.Point);
                bool near=d<.55f && Math.Abs(pos.Y-item.Point.Y)<.8f;
                if(near && (item.Listed || item.Named || item.Present))
                {
                    item.Touch=now;
                    if(!item.Visited)trace.Event("TROPHY_TOUCH",$"id={item.Range.Id} pos={pos:F3} gap={d:F2} active={active} named={item.Named}");
                    if((!item.Listed || medalCounts==null) && LeapPath.ReachedPickup(d,pos.Y-item.Point.Y))
                    {
                        if(!item.Visited){refreshTargets=true;trace.Event("MEDAL_ESTIMATE",$"id={item.Range.Id} source=proximity");}
                        item.Visited=true;
                    }
                }
                bool wasPresent=item.Present;
                item.Present=confirmedTable!=null ? item.Listed : now-item.LastObject<.6;
                if(item.Present!=wasPresent)
                {
                    trace.Event("TROPHY_PRESENT",$"id={item.Range.Id} present={item.Present} pos={item.Point:F3} gap={d:F2}");
                    refreshTargets=true;
                }
                bool liveNow=item.Named;
                item.Active=active;
                if(liveNow){item.Seen=true;item.Misses=0;item.Probable=false;}
                else if(!item.Present && ++item.Misses>=2 && LeapPath.LikelyPickup(item.Seen,false,d<5,now-item.Touch,item.Misses))
                    item.Probable=true;
                var state=$"exists={instance!=null} active={active} named={item.Named} visited={item.Visited} probable={item.Probable}";
                if(state!=item.Last)
                {
                    trace.Event("TROPHY_STATE",$"id={item.Range.Id} {state} at={item.Point:F3} player={pos:F3} gap={d:F2}");
                    item.Last=state;
                }
            }
            trace.State("TROPHY_SCAN",$"duty={duty} active={trophies.Count(x=>x.Active)} named={trophies.Count(x=>x.Named)} touched={trophies.Count(x=>x.Visited)} probable={trophies.Count(x=>x.Probable)}",10);
        }
        catch(Exception ex)
        {
            foreach(var item in trophies){item.Present=false;item.LastObject=-100;}
            refreshTargets=true;nextTrophyScan=now+5;trace.Failure("TROPHY_SCAN",ex);
        }
    }

    private Trophy? TrophyAt(Vector3 p)=>trophyDuty==route?.Duty ?
        trophies.FirstOrDefault(x=>Vector3.DistanceSquared(x.Range.Point,p)<.25f):null;

    private Trophy? sideTrophy;
    private double sideSince;
    private void ClearSideTrip(){sideTrophy=null;sideSince=0;}
    private bool TrophySideTrip(Vector3 pos,double t)
    {
        var path=route!;
        if(!path.Collect || trophyDuty!=path.Duty || path.Steps[step].Action!=LeapAction.Walk || detourGoal!=null)
            return false;
        if(sideTrophy is {} current)
        {
            var remain=JumpRecorder.Horizontal(pos,current.Point);
            if(!current.Wanted || remain<.20f || t-sideSince>1.8 || t-sideSince>.25 && !travel.OnTrialRoute())
            {
                StopWalk();stepSince=t;
                trace.Event("TROPHY_SIDE_END",$"id={current.Range.Id} pos={pos:F3} gap={remain:F2} probable={current.Probable}");
            }
            return true;
        }
        if(walking || !IsGrounded(pos))return false;
        var end=path.Steps[step].Point;
        foreach(var item in trophies)
        {
            if(!item.Wanted || item.SideAttempted)continue;
            var p=item.Point;
            float d=Vector3.Distance(p,pos);
            if(d<.3f || d>3 || d+Vector3.Distance(p,end)>Vector3.Distance(pos,end)+2.2f ||
               !WalkSurface(pos,p,out var floor) || Math.Abs(floor.Y-p.Y)>.42f ||
               !WalkSurface(floor,end,out _))continue;
            if(travel.BeginTrial(floor)!="")return false;
            item.SideAttempted=true;sideSince=t;sideTrophy=item;
            walking=true;walkOrigin=pos;walkEnd=floor;walkSince=t;
            trace.Event("TROPHY_SIDE",$"id={item.Range.Id} step={step} from={pos:F3} to={floor:F3}");
            return true;
        }
        return false;
    }

    private void DrawTrophies()
    {
        if(!cfg.Overlay || trophyDuty==0 || Loading() || Objects.LocalPlayer is not {} me)return;
        var draw=ImGui.GetBackgroundDrawList();
        foreach(var p in unmatchedTrophies)
            if(Gui.WorldToScreen(p,out var screen))
                draw.AddText(screen,0xff63ff67u,"仙人刺 · 未匹配区域");
        foreach(var item in trophies)
        {
            var p=item.Point;var distance=Vector3.Distance(me.Position,p);
            if(!item.Present && !item.Probable || distance>(item.Listed?240:60) || !Gui.WorldToScreen(p,out var pixel))continue;
            var color=item.Probable || item.Visited ? 0xffa0a0a0u : item.Tier switch {1=>0xff36cdffu,2=>0xffeee0c8u,3=>0xff66a2deu,_=>0xff63ff67u};
            var label=item.Probable?"疑似已拾取":item.Label;
            draw.AddCircle(pixel,9,color,20,2);
            draw.AddText(pixel+new Vector2(12,-10),color,$"{label} {distance:F1}m"+(item.Visited&&!item.Probable?" · 已经过":""));
        }
    }
}
