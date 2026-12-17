using System.Numerics;
using System.Text.Json;
using PyrosBunny.Core;

internal static class StatsChecks
{
    public static void Run(Action<bool,string> check)
    {
        var totals=new LootStats();
        var p=Hunt.SouthSpawn;
        check(totals.Record(new(1,2009532,p,true),new(1,2)).Contains("青铜"),"Bronze chat");
        check(totals.Record(new(2,2009531,p,true),null).Contains("白银"),"Silver without inventory");
        totals=JsonSerializer.Deserialize<LootStats>(JsonSerializer.Serialize(totals))!;
        check(totals.Record(new(3,2009530,p,true),new Shards(3,8).GainFrom(new(4,5))).Contains("黄金"),"Gold chat");
        check(totals is {Gold:1, Silver:1,Bronze:1,Healing:1,Protective:5},"Saved totals and positive changes only");
        foreach(var delegated in new[]{true,false})
        foreach(var age in new[]{-1,0,3,10,700})
        {
            var h=new Hunt();
            h.Update(Hunt.Pyros,false,p);
            var w=new FateChecks.World {Running=true,Delegated=delegated,Mounted=false,Sync=SyncState.Required};
            w.Mobs=[new(1,Hunt.SouthFate,7765,p+Vector3.UnitX,1)];
            var nav=new Navigation(h,w);
            var timer=new SouthTiming();
            if(age>=0) timer.Observe(10000,1000,1000-age,900,900-age);
            var loop=new FateLoop(h,nav,w,w,delaySeconds:()=>10,clock:timer);
            loop.Start(p);
            void Tick(long t)=>loop.Tick(p,false,false,false,t);
            Tick(10000);
            check(w.SyncCalls==1 && w.Hits.Count==0,"Sync immediately");
            w.Sync=SyncState.Ready;
            var due=10000+Math.Max(0,10-Math.Max(age,0))*1000;
            if(due>10000)
            {
                Tick(due-1);
                check(!nav.Active && w.Hits.Count==0 && w.Sprints==0,"No early engagement");
            }
            Tick(due);
            check(w.Hits.Count==1,"Engage on time, including late joins");
            w.Running=false;
            Tick(due+500);
            w.Running=true;
            Tick(due+5000);
            check(w.Hits.Count==1,"New FATE resets timer");
        }
    }
}
