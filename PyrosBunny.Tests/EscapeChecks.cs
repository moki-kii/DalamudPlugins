using System.Numerics;
using PyrosBunny.Core;

internal static class EscapeChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var p=Hunt.NorthSpawn;
        var hunt=new Hunt();
        hunt.Select(true);
        hunt.Update(795,true,p);
        var game=new RoundChecks.Game();
        var nav=new Navigation(hunt,game);
        var loot=new LootRun(hunt,nav,game,game);
        var s=new Survey(hunt,nav,game,game,loot,game);
        List<NorthThreat> mobs=[];
        nav.Threats=()=>mobs;
        s.Begin(p,0);
        mobs.Add(new(5,p-Vector3.UnitZ*5,2,true, Sense.Sight,0,13921,12,15,6));
        nav.Bunny=()=>p-Vector3.UnitZ*2;
        s.Tick(p,false,100,true);
        check(nav.Escaping && nav.Active,"Escapes before first hint");
        nav.Tick(p,false,200);
        check(game.Busy && Math.Abs(game.Route[^1].X-p.X)>18,"Dodge salt swallow line");
        s.End();
        check(!game.Busy && !s.Active,"Stop cancels escape");
        nav.Bunny=null;
        mobs.Clear();
        hunt.Observe(new(p,new(Bearing.W,RangeBand.Far),1000));
        var samples=hunt.Locator.Samples.Count;
        check(samples==1,"North sample");
        s.Begin(p,1100);
        s.Tick(p,false,1250);
        nav.StartProbe(p+Vector3.UnitX*36,p,1300);
        nav.Tick(p,false,1400);
        var route=game.Route;
        mobs.Add(new(6,p-Vector3.UnitX*6,1,true));
        s.Tick(p,false,1600,true);
        check(nav.Escaping && game.Busy && game.Route==route,"Keep outbound path");
        for (int i=1;i<=6;i++)
        {
            p=game.Route[^1];
            game.Stop();
            mobs[0]=mobs[0] with {Position=p-Vector3.UnitX*6};
            long t=1600+i*4000;
            nav.Tick(p,false,t);
            s.Tick(p,false,t,true);
            nav.Tick(p,false,t+100);
            check(game.Busy && nav.Escaping && game.Uses==0,"Continuous pursuit "+i);
        }
        mobs.Clear();
        s.Tick(p,false,27000,false);
        s.Tick(p,false,28700,true);
        s.Tick(p,false,29000,false);
        s.Tick(p,false,30999,false);
        check(!nav.Active && s.Status.Contains("连续脱战"),"Debounce reset");
        s.Tick(p,false,31000,false);
        check(s.Status.Contains("重新规划") && hunt.Locator.Samples.Count==samples,"Resume with samples");
        s.End();
        mobs.Add(new(7,p+Vector3.UnitX*6,1,true));
        s.Begin(p,33000);
        s.Tick(p,false,33100,true);
        s.Tick(p,false,154000,true);
        check(loot.Skipping && s.Active,"Pursuit timeout returns");
        s.End();
        // Partial retreat that safely moves >=4m away from pursuer is accepted instead of stalling.
        var pm=new NavigationChecks.Mesh();
        var pn=new Navigation(hunt,pm);
        List<NorthThreat> pmobs=[new(8,p-Vector3.UnitX*6,1,true)];
        pn.Threats=()=>pmobs;
        check(pn.TryRetreat(p,160000),"Start partial retreat");
        var goal=pm.Destination;
        var partialEnd=Vector3.Lerp(p,goal,0.85f); // ~30.6m away, >5m short of 36m goal
        pm.Request.SetResult([partialEnd]);
        pn.Tick(p,false,160100);
        check(pn.Active && pn.Escaping && pm.Moves==1 && pm.Waypoints().LastOrDefault()==partialEnd,
            "Accepts safe partial retreat");
        pn.Stop();
        // When all 6 36m goals fail completely, TryRetreat advances to 24m/16m instead of looping 36m forever.
        var tried=new HashSet<Vector3>();
        var sawShorter=false;
        for (int i=0;i<10;i++)
        {
            pm.Request=new();
            check(pn.TryRetreat(p,161000+i*400),"Retreat attempt "+i);
            var g=pm.Destination;
            check(tried.Add(g),"Never repeats failed retreat goal "+i);
            if (Locator.Horizontal(g-p)<30f) { sawShorter=true; break; }
            pm.Request.SetResult([]);
            pn.Tick(p,false,161100+i*400);
            check(!pn.Active,"Failed empty retreat clears active");
        }
        check(sawShorter,"Falls back from 36m to shorter 24m/16m retreat radius");
        pn.Stop();
        Console.WriteLine("North escape: immediate, line dodge, keep route, 6 legs, stable disengage, restore, partial, radius fallback and timeout passed.");
    }
}