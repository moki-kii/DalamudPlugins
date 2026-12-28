using System.Numerics;
namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private Task<CourseGraph>? graphWork;
    private Task<CourseGraph.Trip>? routeWork;
    private bool plannerOff,needsRoute,offPath,rerun,urgent;
    private Vector3 planOrigin;
    private double nextGraphTry,workStarted;
    private int rebuilds;
    private float gridPace;
    private string routeKey="";
    private readonly CourseFailures failedEdges=new();
    private int stranded,repeatedLegs;
    private Vector3 previousFrom,previousGoal;
    private Vector3 strandedAt;
    private void ClearPlanner()
    {
        graphWork=null;routeWork=null;plannerOff=needsRoute=offPath=rerun=urgent=false;
        failedEdges.Clear();stranded=repeatedLegs=0;routeKey="";nextGraphTry=0;rebuilds=0;gridPace=0;
    }
    private void FlagEdge(Vector3 pos)
    {
        if(route==null || birdSite!=null || step>=route.Steps.Length)return;
        var a=step==0?pos:route.Steps[step-1].Point;
        var b=route.Steps[step].Point;
        var now=ClockSeconds();
        failedEdges.Record(a,b,now);
        if(Vector3.Distance(pos,previousFrom)<.65f && Vector3.Distance(b,previousGoal)<.55f)repeatedLegs++;
        else repeatedLegs=1;
        previousFrom=pos;previousGoal=b;
        if(repeatedLegs>=3)
        {
            trace.Event("GRID_REPEAT",$"from={pos:F2} goal={b:F2} attempts={repeatedLegs}");
            if(TrySkipOrDetour(pos,out int next,out var offset))
            {
                step=next;detourGoal=offset;stepSince=now;
                failedStep=-1;failedStepCount=repeatedLegs=0;
                return;
            }
            if(RefreshPlan(true)){repeatedLegs=0;return;}
            if(repeatedLegs>=4)
            {
                EndLeap("同一段多次无可行路线，请移到下一平台后重试");
                return;
            }
        }
        trace.State("GRID_AVOID",$"step={step} action={route.Steps[step].Action}",2,$" from={a:F2} to={b:F2}");
        needsRoute=true;
    }

    private bool DynamicRoute(Vector3 pos,double t)
    {
        if(route==null || birdSite!=null || plannerOff || paths==null || step>=route.Steps.Length)return false;
        if(graphWork==null)
        {
            uint id=route.Duty;
            gridPace=Math.Max(6,currentPace.Top());
            float speed=gridPace;
            var snapshot=paths;
            graphWork=Task.Run(()=>new CourseGraph(id,speed,snapshot));
            needsRoute=true;workStarted=t;
        }
        if(LeapPath.AtEntrance(captureZone,pos) && step==0)return false;
        if(recorder.InAir || !IsGrounded(pos) || retreat!=null || escapeTo!=null || plan!=null ||
           attempting || walking || bendTarget!=null || sideTrophy!=null || TrialBlock()!="")return false;
        if(route.Steps[step].Action==LeapAction.Pad && !offPath && !needsRoute)return false;
        try
        {
            if(!graphWork.IsCompleted)
            {
                if(t-workStarted<4){leapMessage="正在连接平台";return true;}
                if(offPath){EndLeap("接管地图计算超时");return true;}
                plannerOff=true;trace.Event("GRID_FALLBACK","后台连接超时");return false;
            }
            var graph=graphWork.GetAwaiter().GetResult();
            if(route.Filter!=graph.Filter || graph.Duty!=route.Duty ||
               (trophies.Length==16 && trophyDuty==route.Duty && trophies.Any(x=>!graph.Sites.Any(p=>
                 p.Id==x.Range.Id && Vector3.Distance(p.Point,x.Range.Point)<.25f))))
                throw new InvalidDataException("地图布局已改变");
            if(routeWork!=null)
            {
                if(!routeWork.IsCompleted)
                {
                    if(t-workStarted<3){leapMessage="按奖杯和剩余时间规划";return true;}
                    plannerOff=true;trace.Event("GRID_FALLBACK","路线计算超时");return false;
                }
                var trip=routeWork.GetAwaiter().GetResult();routeWork=null;
                if(Vector3.Distance(pos,planOrigin)>.65f){needsRoute=true;return true;}
                if(trip.Steps.Length==0)
                {
                    trace.Event("GRID_FALLBACK",$"no path duty={route.Duty} pos={pos:F2} blocked={failedEdges.Active(t).Length}");
                    if(offPath){EndLeap("未找到当前位置的安全连接");return true;}
                    if(Vector3.Distance(pos,strandedAt)>.8f)stranded=0;
                    strandedAt=pos;
                    if(++stranded>=2)
                    {
                        plannerOff=true;
                        trace.Event("GRID_STATIC","当前位置多次无连接，改用预设路线");
                        if(!RefreshPlan(true))Recover(pos,"当前位置无连接");
                        return true;
                    }
                    needsRoute=true;nextGraphTry=t+.6;return false;
                }
                stranded=0;
                route=route with {Steps=[new LeapStep(LeapAction.Start,pos),..trip.Steps],Collect=cfg.LeapCollect};
                step=1;stepSince=t;offPath=false;refreshTargets=false;lastStanding=pos;
                detourGoal=retreat=null;leftGround=false;chainLast=-1;stallCount=retries=0;
                retreatStep=-1;retreatCount=0;failedStep=-1;failedStepCount=0;nextLocate=t+.18;
                trace.Event("GRID_ROUTE",$"duty={route.Duty} nodes={graph.Count} jumps={graph.JumpLinks} prizes={trip.Count} mgp={trip.Value} seconds={trip.Seconds:F1} steps={trip.Steps.Length} ms={(t-workStarted)*1000:F0}");
                return true;
            }
            float left=(float)((clockEnd>0?clockEnd:leapSince+570)-t);
            if(!urgent && left<60 && cfg.LeapCollect)
            {
                urgent=needsRoute=true;
                trace.Event("GRID_URGENT",$"remaining={left:F1}");
            }
            if(!needsRoute && !refreshTargets && route.Steps[step].Action!=LeapAction.Finish)return false;
            if(!needsRoute && route.Steps[step].Action==LeapAction.Pickup && TrophyAt(route.Steps[step].Point)?.Wait>0)return false;
            if(t<nextGraphTry)return false;
            if(!urgent && !rerun && route.Steps[step].Action==LeapAction.Finish && left>40 && cfg.LeapCollect)
            {
                rerun=true;
                foreach(var p in trophies.Where(p=>p.Defer && !p.Visited && p.Attempts<3))
                {p.Defer=false;needsRoute=true;}
            }
            var wanted=!urgent && cfg.LeapCollect && trophyDuty==route.Duty
                ? trophies.Where(x=>x.Wanted).Select(x=>new Prize(x.Range.Id,x.Range.Point,x.Tier)).OrderBy(x=>x.Id).ToArray()
                : Array.Empty<Prize>();
            string key=string.Join(',',wanted.Select(x=>$"{x.Id}/{x.Tier}"));
            refreshTargets=false;
            if(!needsRoute && key==routeKey)return false;
            if(!needsRoute && routeKey!="" && wanted.All(w=>routeKey.Split(',').Contains($"{w.Id}/{w.Tier}")))
            {routeKey=key;return false;}
            if(++rebuilds>55){plannerOff=true;trace.Event("GRID_LIMIT","本轮达到重算上限");return false;}
            if(Math.Abs(gridPace-Math.Max(6,currentPace.Top()))>.1f)
            {graphWork=null;return true;}
            routeKey=key;needsRoute=false;planOrigin=pos;
            var blocks=failedEdges.Active(t);
            workStarted=t;nextGraphTry=t+.35;
            routeWork=Task.Run(()=>graph.Plan(pos,wanted,Math.Max(0,(left-12)*.76f),blocks));
            return true;
        }
        catch(Exception ex)
        {
            plannerOff=true;trace.Failure("GRID_FALLBACK",ex);
            if(offPath){EndLeap("动态接管失败，请移近平台");return true;}
            return false;
        }
    }
}
