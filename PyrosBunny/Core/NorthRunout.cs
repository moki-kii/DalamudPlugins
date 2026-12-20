using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class Navigation
{
    // z3fc ground samples in map order: 34.7/19.3, 12.2/10.3, 36.2/5.6,
    // 24.0/19.1 and 18.1/17.1. The last exit opens west along a curved shelf.
    internal static readonly Vector3[] Runouts=[
        new(659.356f,676.456f,-109.893f), new(-464.546f,675.457f,-559.454f),
        new(734.283f,661.750f,-794.224f), new(124.878f,680.036f,-119.883f),
        new(-169.834f,666.410f,-219.785f)];
    private static readonly Vector3[] WestShelf=[
        new(-220,664.30f,-200),new(-270,662.74f,-200),new(-320,663.69f,-210),
        new(-370,667.43f,-220),new(-420,673.64f,-220)];
    private readonly List<(Vector3 Point,long Until)> rejectedExits=[];
    private readonly List<(Vector3 End,long Until)> truncated=[];
    private Vector3? plannedExit;
    private (Vector3 Goal,string Label,Vector3 Heading)? pausedExit;
    private Vector3 resumeHeading;

    internal void PauseRunout(Vector3 player)
    {
        if (retreat && fixedExit && plannedExit is { } point && !Arrived(player,point))
            pausedExit=(point,EscapeLeg,TravelDirection(player));
    }

    // Ignore short bends around rocks. Require sustained travel back against
    // both the prior heading and the destination before abandoning an exit.
    private bool Reverses(Vector3 player,IReadOnlyList<Vector3> path)
    {
        if (plannedExit is not { } goal) return false;
        var toward=Heading(goal-player);
        var forward=resumeHeading==default ? toward : resumeHeading;
        foreach (var p in path)
        {
            var d=p-player;
            if (Locator.Horizontal(d)<16) continue;
            var dir=Heading(d);
            return Vector3.Dot(dir,forward)<-0.75f && Vector3.Dot(dir,toward)<-0.6f;
        }
        return false;
    }
    private bool localExit,westExit,shortExit;
    private bool fixedExit,forceExit;
    private Vector3? sightFallback;
    private int sightRejections;
    internal bool ExtendingWest=>westExit;
    private Vector3? lastChasePoint;
    private int failures,sideChoice;
    internal string EscapeLeg {get;private set;}="";

    internal void ResetRunout()
    {
        pausedExit=null;
        resumeHeading=default;
        plannedExit=lastChasePoint=sightFallback=null;
        fixedExit=forceExit=false;
        sightRejections=0;
        localExit=westExit=shortExit=false;
        failures=sideChoice=escapeChoice=0;
        EscapeLeg="";
        rejectedExits.Clear();
        truncated.Clear();
        retreatFailed.Clear();
        lastEscapeDir=default;
        lastEscapePlan=-10000;
    }

    private static NorthThreat[] RunoutThreats(IReadOnlyList<NorthThreat> mobs) =>
        mobs.Where(t=>t.Pursuing || !t.Hearing).ToArray();

    private bool RepeatedEnd(Vector3 end,long now)
    {
        truncated.RemoveAll(x=>x.Until<=now);
        bool repeat=truncated.Any(x=>Vector3.DistanceSquared(x.End,end)<4);
        if (!repeat) truncated.Add((end,now+12000));
        return repeat;
    }

    private bool PlanExit(Vector3 player,Vector3 goal,string label,long now,bool shortMove=false)
    {
        if (Arrived(player,goal) || rejectedExits.Any(x=>Vector3.DistanceSquared(x.Point,goal)<16)) return false;
        Begin(new(0,goal),player,now,true,EscapeLabel);
        if (!Active) return false;
        plannedExit=goal;
        fixedExit=!shortMove;
        shortExit=shortMove;
        retreat=true;
        EscapeLeg=label;
        return true;
    }

    // Remember a connected route declined only because of a bystander. Try
    // another exit first, then allow that route instead of standing in combat.
    private bool ResumeRiskyExit(Vector3 player,long now)
    {
        if (sightFallback is not { } goal) return false;
        sightFallback=null;
        sightRejections=0;
        rejectedExits.RemoveAll(x=>Vector3.DistanceSquared(x.Point,goal)<16);
        if (!PlanExit(player,goal,$"{Array.IndexOf(Runouts,goal)+1} 号拉脱点（优先拉脱）",now)) return false;
        forceExit=true;
        return true;
    }

    private bool FixedExitClear(Vector3 player,IReadOnlyList<Vector3> path,IReadOnlyList<NorthThreat> threats,bool moving)
    {
        if (path.Count==0) return false;
        // Once moving, keep the accepted leg. New chasers can be crossed.
        // Ground telegraphs are evaluated separately before this check.
        if (moving) return true;
        if (Reverses(player,path)) return false;
        if (forceExit) return true;
        var others=threats.Where(t=>!t.Pursuing).ToArray();
        if (avoidance.EvacuationClear(player,path,others)) return true;
        if (plannedExit is { } goal && Array.IndexOf(Runouts,goal)>=0)
        {
            sightFallback??=goal;
            sightRejections++;
        }
        return false;
    }

    internal bool PlanRunout(Vector3 player,long now,IReadOnlyList<NorthThreat> mobs,Vector3 origin)
    {
        if (!North || !hunt.Guided || Active || !CanAutoStart) return false;
        var threats=RunoutThreats(mobs);
        var chasing=threats.Where(t=>t.Pursuing).ToArray();
        if (chasing.Length!=0)
            lastChasePoint=chasing.MinBy(t=>Locator.Horizontal(player-t.Position)).Position;
        else
        {
            // Target information can disappear before the player's combat flag clears.
            chasing=[new NorthThreat(0,lastChasePoint ?? origin,0,true)];
            threats=[..threats,..chasing];
        }
        rejectedExits.RemoveAll(x=>x.Until<=now);
        resumeHeading=default;
        if (pausedExit is { } saved)
        {
            pausedExit=null;
            if (!Arrived(player,saved.Goal) && PlanExit(player,saved.Goal,saved.Label,now))
            {
                resumeHeading=saved.Heading;
                forceExit=true;
                return true;
            }
        }
        if (plannedExit is { } prev)
        {
            if (!Arrived(player,prev))
            {
                rejectedExits.Add((prev,now+12000));
                failures++;
            }
            else failures=0;
            plannedExit=null;
        }
        emergencyRetreat=shortExit=false;
        EscapeLeg="";
        for(int i=0;i<Runouts.Length;i++)
        {
            if (Vector3.Distance(player,Runouts[i])>5) continue;
            localExit=true;
            westExit=i==4;
            break;
        }
        // Repeatedly hitting the same edge must not consume the whole chase.
        // Move across or away from the closest pursuer, then retry from new ground.
        if (localExit) sightFallback=null;
        if (sightRejections>=2 && ResumeRiskyExit(player,now)) return true;
        if (failures>=2 && sightFallback==null)
        {
            var away=player-chasing.MinBy(t=>Locator.Horizontal(player-t.Position)).Position;
            away.Y=0;
            if (away.LengthSquared()<0.01f) away=-Vector3.UnitX;
            away=Vector3.Normalize(away);
            var side=new Vector3(-away.Z,0,away.X);
            if (sideChoice++%2!=0) side=-side;
            foreach(var dir in new[]{side,-side,side+away,away-side,away})
            {
                var raw=player+Vector3.Normalize(dir)*9;
                if (mesh.Project(raw) is not { } pt || pt.Z>=0 || !(Vector3.Distance(raw,pt)<3) ||
                    !EscapePath(player,[pt],threats)) continue;
                if (PlanExit(player,pt,"侧向脱困",now,true)) return true;
            }
        }
        if (westExit)
        {
            foreach(var point in WestShelf)
                if (point.X<player.X-8 && player.X-point.X<105 && PlanExit(player,point,"5 号向西续跑",now)) return true;
            foreach(var z in new[]{0f,18f,-18f,32f,-32f})
            {
                var raw=player+new Vector3(-38,0,z);
                if (mesh.Project(raw) is { } pt && pt.Z<0 && Vector3.Distance(raw,pt)<12 &&
                    PlanExit(player,pt,"5 号向西续跑",now)) return true;
            }
        }
        if (!localExit)
        {
            var nearest=Runouts.Min(p=>Locator.Horizontal(player-p));
            // Prefer clear headings. Average over the surviving locations so an
            // isolated outlier cannot steer the chase toward the wrong chest.
            var locator=hunt.Locator;
            var goals=locator.Candidates;
            var options=new List<(int Index,float Cost,bool Reversal)>(Runouts.Length);
            var bunny=Bunny?.Invoke();
            for(int i=0;i<Runouts.Length;i++)
            {
                var point=Runouts[i];
                var distance=Locator.Horizontal(player-point);
                if (distance>nearest+210) continue;
                // A direct line can cut across a chaser even if the mesh bends
                // around it. Test the actual route before ruling that exit out.
                var reversal=!avoidance.EvacuationClear(player,[point],chasing) ||
                    Score(player,point,threats,bunny,origin)<-100;
                var remaining=locator.Samples.Count==0 || goals.Count==0 ? 0f :
                    goals.Average(c=>Locator.Horizontal(point-c.World));
                options.Add((i,distance+remaining,reversal));
            }
            foreach(var option in options.OrderBy(x=>x.Reversal).ThenBy(x=>x.Cost))
            {
                var i=option.Index;
                if (PlanExit(player,Runouts[i],$"{i+1} 号拉脱点",now)) return true;
            }
        }
        if (ResumeRiskyExit(player,now)) return true;
        if (!TryRetreat(player,now,threats,origin)) return false;
        plannedExit=Target?.World;
        EscapeLeg="就近撤离";
        return true;
    }
}
