using System.Numerics;
using PyrosBunny.Core;

internal sealed class GuardChecks : IGuardBattle
{
    public bool Allowed=true;
    public bool Eligible(ulong id)=>Allowed && id==15;
    public float Reach=>25;
    public int Hits,Releases;
    public void Fight(ulong id)=>Hits++;
    public void Release()=>Releases++;

    public static void Run(Action<bool,string> check,Func<Vector3,Hint> simulate)
    {
        foreach (var test in new[]{"default","turn","safe","clear","pair","unsafe","timeout","stop","lost","blockedReturn","noChest"})
        {
            var h=new Hunt();
            h.Select(true);
            var chest=Location.Load(true)[0].World;
            var p=chest+Vector3.UnitZ*18;
            h.Update(795,true,p);
            long stamp=-10000;
            foreach(var offset in new[]{Vector3.UnitX,-Vector3.UnitX,Vector3.UnitZ,-Vector3.UnitZ})
                h.Observe(new(chest+offset*12,simulate(-offset*12),stamp+=2000));
            check(h.Locator.Candidates.Count==1,"Locked "+test);
            var g=new RoundChecks.Game();
            var n=new Navigation(h,g);
            var battle=new GuardChecks{Allowed=test!="unsafe"};
            var l=new LootRun(h,n,g,g);
            var s=new Survey(h,n,g,g,l,g){GuardBattle=battle};
            var loop=new FateLoop(h,n,g,new FateChecks.World());
            loop.Start(p);
            if(test is "pair" or "clear" or "unsafe" or "timeout") s.ClearGuard=()=>true;
            var mob=new NorthThreat(15,chest-Vector3.UnitZ*(test=="safe"?10:5),1,Detection:Sense.Sight);
            List<NorthThreat> mobs=[mob];
            if(test=="pair") mobs.Add(mob with {Id=16});
            n.Threats=()=>mobs;
            s.Begin(p,0);
            bool skipped=false,interrupted=false;
            for(long t=100;t<110000 && s.Active;t+=100)
            {
                g.Update(t);
                if(test=="turn" && t==5000) mobs[0]=mob with {Yaw=MathF.PI};
                if(test=="clear" && battle.Hits>0) mobs.Clear();
                if(test=="stop" && t==5000){s.End();break;}
                n.Tick(p,false,t);
                s.Tick(p,false,t);
                loop.Tick(p,false,false,s.Active,t);
                if(t<30000) check(battle.Hits==0 && !l.Skipping,"Premature attack/skip");
                if(l.Skipping)
                {
                    skipped=true;
                    if(test=="blockedReturn" && n.Active && !interrupted)
                    {n.Stop(); interrupted=true;}
                    if(h.Guided && (test=="lost" || p==n.Home && !n.Active))
                    {
                        h.Update(795,false,p);
                        check(s.GuidanceEnded(t),"Guide loss in skip");
                    }
                }
                if(g.Uses>0 && test=="noChest" && h.Guided)
                {
                    s.Discovered(true,t);
                    h.Update(795,false,p);
                    s.GuidanceEnded(t);
                }
                else if(g.Uses>0 && test!="noChest") break;
                if(g.Busy){p=g.Route[^1]; g.Stop();}
            }
            if(test=="stop") check(!s.Active && !n.Active && !skipped,"Manual stop");
            else if(test is "safe" or "turn" or "clear")
                check(g.Uses==1 && !skipped && Vector3.Distance(p,chest)<3.7f &&
                    (test!="safe" || Vector3.Distance(p,chest)>2),"Can dig "+test+" "+s.Status);
            else check(skipped && loop.Enabled && s.Returned && !s.Active && !g.Busy && g.Opens==0 &&
                (test!="blockedReturn" || interrupted),"Return after "+test+" "+s.Status);
            check(test is "clear" or "timeout" ? battle.Hits>0 && battle.Releases==1 : battle.Hits==0,"Guard combat "+test);
        }
        Console.WriteLine("North guard: offset, turning, timeout, opt-in, unsafe, stop, buff loss and return retry passed.");
    }
}
