using System.Numerics;

namespace PyrosBunny.Core;

internal sealed partial class ShardWarper
{
    // Upper and lower ground samples on z3fc. Never project the cliff as a single walkable path.
    internal static readonly Vector3 Rim=new(-108,758.15f,360);
    internal static readonly Vector3 Foot=new(-108,673.25f,347);
    private static bool OnPlateau(Vector3 p) => p.Y is >748 and <790 &&
        p.X is >=-245 and <=65 && p.Z is >=350 and <=630;
    private enum Plateau { Off, Compare, Approach, Drop }
    private Plateau plateau;
    private Vector3 origin;
    private long compareUntil;
    private CancellationTokenSource? previewCancel;
    private Task<List<Vector3>>? preview;
    private int segment;
    private float via,observatory;

    private void CancelPlateau()
    {
        plateau=Plateau.Off;
        if (preview!=null) _=preview.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
        preview=null;
        previewCancel?.Cancel();
        previewCancel?.Dispose();
        previewCancel=null;
        segment=0;
        via=observatory=0;
    }

    private static float Length(Vector3 from,Vector3 to,List<Vector3>? points)
    {
        if (points is not {Count:>0} || !Navigation.Arrived(points[^1],to)) return float.PositiveInfinity;
        float length=0;
        foreach (var p in points) { length+=Vector3.Distance(from,p); from=p; }
        return float.IsFinite(length) ? length+Vector3.Distance(from,to) : float.PositiveInfinity;
    }

    private WarpResult PlateauTick(Vector3 player,Navigation nav,INavmesh mesh,ICoffers game,long now,bool combat)
    {
        WarpResult Go(PyrosShard from)
        {
            CancelPlateau();
            From=from;
            return ApproachShard(player,nav,mesh,now,"高台中转") ? WarpResult.Working : WarpResult.Failed;
        }
        if (plateau==Plateau.Drop)
        {
            if (nav.Active) return WarpResult.Working;
            if (Vector3.Distance(player,Foot)<12 && Math.Abs(player.Y-Foot.Y)<2) return Go(PyrosShard.Camp);
            if (OnPlateau(player)) return Go(PyrosShard.Observatory);
            Reset();
            Status="下跳未确认落地，改用地面路线。";
            return WarpResult.Failed;
        }
        if (plateau==Plateau.Compare)
        {
            if (combat || now>=compareUntil || Vector3.Distance(origin,player)>4)
                return Go(PyrosShard.Observatory);
            // Sequential IPC on the framework thread, no movement until the comparison completes.
            try
            {
                while (segment<3)
                {
                    var (a,b)=segment switch
                    {
                        0=>(origin,NorthRoutePlan.Observatory),
                        1=>(origin,Rim),
                        _=>(Foot,NorthRoutePlan.Camp)
                    };
                    if (segment==1 && Navigation.Arrived(origin,Rim)) {segment++;continue;}
                    previewCancel??=new();
                    preview??=mesh.Find(a,b,previewCancel.Token);
                    if (!preview.IsCompleted) return WarpResult.Working;
                    if (preview.IsFaulted) _=preview.Exception;
                    var length=Length(a,b,preview.IsCompletedSuccessfully ? preview.Result : null);
                    if (segment==0) observatory=length; else via+=length;
                    preview=null;
                    segment++;
                }
            }
            catch (Exception) { return Go(PyrosShard.Observatory); }
            // Compare the horizontal crossing only: the 85y descent is free fall.
            via+=Locator.Horizontal(Rim-Foot);
            if (via>=observatory || mesh.ProjectLanding(Foot) is not { } lower ||
                !(Vector3.Distance(lower,Foot)<1)) return Go(PyrosShard.Observatory);
            var message=$"高台经崖边至北点约 {via:F0} 码，龙星观测站约 {observatory:F0} 码。";
            CancelPlateau();
            From=PyrosShard.Camp;
            plateau=Plateau.Approach;
            Status=message+" 前往 X19.3 Y28.6 下跳点。";
            if (!Navigation.Arrived(player,Rim)) nav.ToShard(Rim,player,now);
        }
        if (combat && nav.HeadingToShard) nav.Stop("进战，避开崖边。");
        if (nav.Active) return WarpResult.Working;
        if (combat || !Navigation.Arrived(player,Rim)) return Go(PyrosShard.Observatory);
        if (game.Occupied) return WarpResult.Working;
        nav.DropToCamp(player,now);
        if (!nav.Active) return Go(PyrosShard.Observatory);
        plateau=Plateau.Drop;
        Status="从 X19.3 Y28.6 下跳，等待落地后前往北点。";
        return WarpResult.Working;
    }
}

internal sealed partial class Navigation
{
    internal void DropToCamp(Vector3 player,long now) =>
        Begin(new(0,ShardWarper.Foot),player,now,true,ShardLabel,campDrop:true);

    private void StartCampDrop(Vector3 player,long now)
    {
        var rim=ShardWarper.Rim;
        var foot=ShardWarper.Foot;
        if (!North || hunt.State!=HuntState.Waiting || !Arrived(player,rim) ||
            mesh.ProjectLanding(rim) is not { } top || !(Vector3.Distance(top,rim)<1) ||
            mesh.ProjectLanding(foot) is not { } floor || !(Vector3.Distance(floor,foot)<1))
        { Stop("高台下跳位置或网格不符。"); return; }
        leg=Leg.CampDrop;
        jumped=false;
        since=now;
        endpoint=floor;
        mesh.Move([floor]);
        Status="从高台向北下跳。";
    }

    private bool TickCampDrop(Vector3 player,long now)
    {
        var path=mesh.Waypoints();
        if (path.Count>0 && !Owns(path))
        { endpoint=null; Stop("下跳路线已被接管。"); return true; }
        var elapsed=now-since;
        if (elapsed>9000) { Stop("高台下跳超时。"); return true; }
        if (path.Count>0 && !jumped && elapsed>=120 && elapsed<=600 &&
            player.Y>755 && player.Z>355 && jump!=null)
            jumped=jump();
        if (Vector3.Distance(player,ShardWarper.Foot)<10 && Math.Abs(player.Y-ShardWarper.Foot.Y)<2 &&
            jumpBlocked?.Invoke()!=true)
            Stop("已落到高台下层。");
        return true;
    }
}
