using System.Numerics;
namespace PyrosBunny.Core;

// Inject the requested bypass exactly as recorded by vnavmesh. The failure was
// downstream of monster detection, and the live monster positions were not logged.
internal sealed partial class Navigation
{
    private static void CheckDecemberReturn(Action<bool,string> check)
    {
        foreach (var (p,goal,end) in new (Vector3,Vector3,Vector3)[]{
            (new(500.635f,668.123f,-418.378f),new(498.888f,668.250f,-411.724f),new(502.750f,668.250f,-409)),
            (new(454.570f,666.893f,-235.508f),new(452.250f,666.690f,-230.349f),new(455.250f,666.750f,-229))})
        {
            var h=new Hunt();h.Update(795,false,p);
            var m=new NavigationChecks.Mesh();
            int scans=0;
            var n=new Navigation(h,m){Threats=()=>{scans++;return [];}};
            n.ReturnHome(p,0,true);
            // Feed the previous attempt to the same detector before the second IPC response.
            n.bypass=goal;
            check(!n.RecoverPartial(p,goal,[end],n.Target!.Value,100),"First incomplete path");
            var request=m.Request;m.Request=new();
            request.SetResult([end]);
            n.Tick(p,false,17200);
            check(n.MakingSpace && m.Moves==0 && m.Destination!=goal && !n.WaitingOnThreat,"Immediate turn on duplicate");
            check(n.FailedArea(goal+Vector3.UnitX*3,17200) && !n.FailedArea(goal,63000),"Local cooldown expires");
            var side=m.Destination;
            request=m.Request;m.Request=new();request.SetResult([side]);
            n.Tick(p,false,17300);
            check(m.Moves==1 && m.Path[^1]==side && scans==0,"Rush ignores threats on lateral move");
            m.Path.Clear();n.Tick(side,false,18000);
            check(m.Destination==n.NorthGoal(n.Target!.Value) && n.FailedArea(goal,18000),"Remember failed area after changing position");
            m.Request.SetResult([m.Destination]);n.Tick(side,false,18100);
            check(m.Moves==2 && scans==0 && !n.Quiet.Active,"Resume original goal without quiet walk");
            if (n.routeVia is { } via)
            {
                m.Path.Clear();m.Request=new();
                n.Tick(via,false,18500);
                check(m.Destination==Hunt.ReturnCenter,"Resume south after east waypoint");
                m.Request.SetResult([Hunt.ReturnCenter]);n.Tick(via,false,18600);
            }
            n.Tick(Hunt.ReturnCenter,false,19000);
            check(!n.Active && !n.ignoreReturnThreats && !n.FailedArea(goal,19000),"Reset on arrival");
        }
        {
            var p=new Vector3(255.182f,670.451f,-188.383f);
            var previous=p-Vector3.UnitZ*10;
            var h=new Hunt();h.Update(795,false,previous);
            var m=new NavigationChecks.Mesh();
            var n=new Navigation(h,m);n.ReturnHome(previous,0,true);
            n.RememberPosition(p);
            var target=n.Target!.Value;
            check(!n.RecoverPartial(p,new(257.935f,671.556f,-181.008f),[new(256,670.750f,-188.250f)],target,100),"First 00:29:16");
            check(!n.RecoverPartial(p,new(242.500f,671.750f,-182.250f),[new(248.250f,670.250f,-192.500f)],target,200),"Second 00:29:16");
            m.Request=new();
            check(n.RecoverPartial(p,new(261.534f,670.308f,-182.473f),[new(262.921f,670.750f,-188.020f)],target,300)
                && m.Destination==previous,"Third partial returns to known position");
            m.Request.SetResult([previous]);n.Tick(p,false,400);
            check(m.Moves==1 && m.Path[^1]==previous,"Execute backtrack");
            n.Stop("");
        }
        Console.WriteLine("Recovery: 00:26:40/57 and 00:27:28/45 side steps, 00:29:16 cluster with synthetic 10y breadcrumb, failed area expiry, south rush passed.");
    }

    internal static void CheckCrossReturn(Action<bool,string> check)
    {
        CheckDecemberReturn(check);
        var p=new Vector3(20.853f,686.361f,-449.785f);
        var via=new Vector3(24.642f,686.452f,-446.388f);
        var end=new Vector3(22.500f,686.250f,-450.250f);
        var alternative=p+new Vector3(-9,0,12);
        foreach (var queued in new[]{false,true})
        {
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,p);
            var m=new NavigationChecks.Mesh();
            var n=new Navigation(h,m);
            n.ReturnHome(p,0);
            n.bypass=via;
            if (queued) n.bypassQueue.Enqueue(alternative);
            var failed=m.Request;
            m.Request=new();
            failed.SetResult([end]);
            n.Tick(p,false,100);
            check(n.Active && m.Moves==0 && n.badPolys.Contains(via) && !n.NoRoute,
                "23:54:41 rejected 1.71y partial toward wrong polygon");
            if (queued)
            {
                check(m.Destination==alternative && m.Starts==2,"Next safe bypass without delay");
                m.Request.SetResult([alternative]);
                n.Tick(p,false,200);
                check(m.Moves==1 && m.Path[^1]==alternative,"Execute alternate bypass");
                m.Request=new();
                m.Path.Clear();
                n.Tick(alternative,false,300);
            }
            else
            {
                n.Tick(p,false,400);
                check(n.Active && n.WaitingOnThreat && m.Starts==1,"No premature crossing cancellation");
                n.Tick(p,false,2100);
            }
            check(m.Destination==Hunt.ReturnCenter,"Retain original southern destination");
            m.Request.SetResult([Hunt.ReturnCenter]);
            n.Tick(queued ? alternative : p,false,2200);
            check(m.Path.Count>0 && m.Path[^1]==Hunt.ReturnCenter,"Resume southern return");
            n.Tick(Hunt.ReturnCenter,false,2300);
            check(!n.Active && !n.Stalled && !n.NoRoute,"Arrive south");
        }

        // The next logged attempt moved just 0.016y. Simulate a long closure,
        // including the previous retry limit, then let the route open.
        var start=new Vector3(22.485f,686.210f,-450.246f);
        var hunt=new Hunt();
        hunt.Update(Hunt.Pyros,false,start);
        var mesh=new NavigationChecks.Mesh();
        var nav=new Navigation(hunt,mesh);
        var game=new FateChecks.World { Mounted=true };
        var loop=new FateLoop(hunt,nav,game,game);
        loop.Start(start);
        loop.Tick(start,false,false,false,0);
        nav.bypass=new(24.376f,686.490f,-446.486f);
        var clock=100L;
        for (int round=0;round<33;round++)
        {
            do
            {
                var request=mesh.Request;
                mesh.Request=new();
                request.SetResult([end]);
                nav.Tick(start,false,clock);
                loop.Tick(start,false,false,false,clock);
                clock+=100;
                check(loop.Enabled && nav.Active && mesh.Moves==0,"23:54:44 crossing stays alive");
                check(clock<250000,"Retries throttle rather than spin");
            } while(!nav.WaitingOnThreat);
            clock=nav.retryNorthAt;
            nav.Tick(start,false,clock);
            clock+=100;
        }
        mesh.Request.SetResult([Hunt.ReturnCenter]);
        nav.Tick(start,false,clock);
        check(mesh.Moves==1 && mesh.Path[^1]==Hunt.ReturnCenter,"Safe route reopens after repeated failures");
        nav.Tick(Hunt.ReturnCenter,false,clock+100);
        loop.Tick(Hunt.ReturnCenter,false,false,false,clock+100);
        check(loop.Enabled && loop.Idle(clock+100),"Loop waits at South after recovery");
        loop.Stop();

        {
            var m=new NavigationChecks.Mesh();
            var n=new Navigation(hunt,m);
            n.ReturnHome(p,0);
            var late=m.Request;
            var token=m.Token;
            m.Request=new();
            n.Tick(p,false,20100);
            late.SetResult([Hunt.ReturnCenter]);
            n.Tick(p,false,20200);
            check(token.IsCancellationRequested && n.Active && m.Moves==0 && m.Starts==2,
                "Timed-out cross-region query cannot start stale movement");
            n.Stop();
        }
        foreach (var state in new[]{"ended","stalled","takeover","cancel"})
        {
            var m=new NavigationChecks.Mesh();
            var n=new Navigation(hunt,m);
            n.ReturnHome(p,0);
            m.Request.SetResult([Hunt.ReturnCenter]);
            n.Tick(p,false,100);
            m.Request=new();
            if (state=="takeover") m.Path=[alternative];
            if (state=="ended") m.Path.Clear();
            if (state=="cancel") n.Stop();
            n.Tick(p,false,10200);
            if (state is "ended" or "stalled")
                check(n.Active && m.Starts==2 && n.bypass!=null && m.Destination!=Hunt.ReturnCenter,
                    "Crossing replans via local ground after "+state);
            else
                check(!n.Active && m.Starts==1 && (state!="takeover" || m.Path.SequenceEqual(new[]{alternative})),
                    "Do not resume crossing after "+state);
            n.Stop();
        }
        Console.WriteLine("Cross-return: 23:54:41 + 23:54:44 partial paths rejected, alternate waypoint, 33 blocked rounds, recovery, query timeout, stall, takeover and cancellation passed.");
    }
}
