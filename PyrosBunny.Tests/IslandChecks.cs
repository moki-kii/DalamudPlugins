using System.Numerics;
using PyrosBunny.Core;

internal static class IslandChecks
{
    private sealed class Door : IIslandDoor
    {
        public float? RemainingSeconds {get;set;}=599;
        public List<string> Calls=[];
        public DoorResult Response=DoorResult.Sent;
        private DoorResult Call(string action) { Calls.Add(action); return Response; }
        public int LeaveMinutes;
        public DoorResult Leave(bool requested,int minutes) { LeaveMinutes=minutes; return Call(requested?"renew":"leave"); }
        public DoorResult Greet()=>Call("greet");
        public DoorResult Choose()=>Call("select");
        public DoorResult Confirm()=>Call("confirm");
        public DoorResult Commence()=>Call("enter");
    }

    private sealed class Prep : IIslandPreparation
    {
        public PreparationResult Result=PreparationResult.Ready;
        public bool Confirmed { get; set; }=true;
        public int Calls;
        public string Status=>"文理确认";
        public void Reset() { }
        public PreparationResult Tick(long now) { Calls++; return Result; }
    }

    public static void Run(Action<bool,string> check)
    {
        foreach (int min in new[]{1,7,15,26,180})
        {
            var custom=new Door {RemainingSeconds=min*60};
            var selected=min;
            var test=new IslandCycle(custom,new Prep(),()=>selected);
            check(!test.AfterChest(true,false,11,0),"No renewal at the selected boundary");
            custom.RemainingSeconds-=0.1f;
            check(test.AfterChest(true,false,11,0) && test.Status.Contains($"{min} 分钟"),"Use player threshold");
            selected=12;
            test.Tick(795,11,false,true,1000);
            check(custom.LeaveMinutes==min && custom.Calls.SequenceEqual(["leave"]),"Same threshold at exit recheck");
        }
        check(IslandCycle.ValidMinutes(0)==15 && IslandCycle.ValidMinutes(int.MaxValue)==15,"Invalid saved threshold");
        var d=new Door();
        var prep=new Prep();
        var cycle=new IslandCycle(d,prep);
        foreach(var seconds in new float?[]{null,0,-1,900,900.1f,float.NaN,1000})
        {
            d.RemainingSeconds=seconds;
            check(!cycle.AfterChest(true,false,11,0),"Ignore time "+seconds);
        }
        foreach(var seconds in new[]{1f,599.9f,600f,720f,899f,899.9f})
        {
            d.RemainingSeconds=seconds;
            check(cycle.AfterChest(true,false,11,0) && cycle.Status.Contains("15 分钟"),"Renew below 15 minutes "+seconds);
            cycle.Cancel();
        }
        check(!cycle.AfterChest(false,false,11,0) && !cycle.AfterChest(true,false,0,0),"Disabled and missing identity");
        check(IslandCycle.PyrosMenu("进入“禁地优雷卡 涌火之地”") &&
            !IslandCycle.PyrosMenu("进入“禁地优雷卡 丰水之地”"),"CN content menu");
        check(IslandCycle.PyrosPrompt("确定要进入“禁地优雷卡 涌火之地”吗？\n※元素等级超过50级时") &&
            !IslandCycle.PyrosPrompt("确定要进入“禁地优雷卡 常风之地”吗？") &&
            !IslandCycle.PyrosPrompt("要修理当前所有装备吗？"),"Only Pyros confirmation");
        for (int round=0; round<2;round++)
        {
            d.Calls.Clear();
            check(cycle.AfterChest(true,round==1,11,0) && !cycle.AfterChest(true,false,11,1),"Arm once");
            cycle.Tick(795,11,true,true,1200);
            check(d.Calls.Count==0,"Busy player cannot leave");
            cycle.Tick(795,11,false,true,1500);
            cycle.Tick(795,11,false,true,2500);
            cycle.Tick(0,0,true,false,3000);
            check(d.Calls.SequenceEqual(["leave"]),"Leave once even if transition is delayed");
            cycle.Tick(628,11,false,false,4000);
            cycle.Tick(628,11,false,false,5000);
            cycle.Tick(628,11,false,false,6000);
            cycle.Tick(628,11,false,false,7000);
            cycle.Tick(628,11,false,false,8000);
            cycle.Tick(628,11,false,false,10000);
            check(d.Calls.SequenceEqual(["leave","greet","select","confirm","enter"]),"Ordered and one-shot interaction");
            check(!cycle.Tick(795,11,false,false,13000) && !cycle.Tick(795,11,false,false,18000),"Wait for new mesh");
            check(!cycle.Tick(795,11,false,true,19000) && !cycle.Tick(795,11,true,false,19200),"Transient ready during load does not resume");
            cycle.Tick(795,11,false,true,20000);
            check(!cycle.Tick(795,11,false,true,22999) && !cycle.Preparing,"Stable load required");
            check(!cycle.Tick(795,11,false,true,23000) && cycle.Preparing,"Prepare before resume");
            prep.Result=PreparationResult.Waiting;
            check(!cycle.Tick(795,11,false,false,24000) && cycle.Preparing,"Allow mixer movement");
            prep.Result=PreparationResult.Ready;
            check(!cycle.Tick(795,11,false,true,25000) && !cycle.Preparing,"Do not start on UI acknowledgement alone");
            cycle.Tick(795,11,false,true,26000);
            cycle.Tick(795,11,true,false,26200);
            cycle.Tick(795,11,false,true,27000);
            check(!cycle.Tick(795,11,false,true,28999) && cycle.Tick(795,11,false,true,29000) && cycle.RepairPending==(round==1) &&
                !cycle.Tick(795,11,false,true,30000),"Resume exactly once after stability, keep pending repair");
        }
        foreach (var why in new[]{"zone","owner","cancel","mismatch","timeout"})
        {
            d.Calls.Clear();
            cycle.AfterChest(true,false,11,0);
            if(why=="cancel")cycle.Cancel();
            if(why=="mismatch") d.Response=DoorResult.Mismatch;
            cycle.Tick(why=="zone"?123u:795u,why=="owner"?12UL:11UL,false,true,why=="timeout"?50000:1000);
            check(!cycle.Active && d.Calls.Count==(why=="mismatch"?1:0),"Abort on "+why);
            d.Response=DoorResult.Sent;
        }

        var center=Hunt.ReturnCenter;
        check(MathF.Abs(center.X*41/2048+21.5f-24.4f)<.001f && MathF.Abs(center.Z*41/2048+21.5f-25.9f)<.001f &&
            Vector3.Distance(center,Hunt.SouthSpawn)+20<80,"Map coordinates and bounded scatter");
        var foe=new FateUnit(12,1407,7767,center,1);
        var rabbit=new FateUnit(7,1407,7248,center+Vector3.UnitX*4,1,UnitKind.Rabbit,12);
        var pick=new FateTarget(foe,default);
        var p=center+Vector3.UnitX*40;
        var spacing=new FatePosition(new Random(1407));
        foreach (float range in new[]{3,5,12,25})
        {
            float min=range,max=0;

            for(int i=0;i<300;i++)
            {
                spacing.Reset();
                var point=spacing.Destination(pick,p,range,0,v=>v)!.Value;
                var dist=Vector3.Distance(point,center)-foe.Radius;
                min=MathF.Min(min,dist); max=MathF.Max(max,dist);

                check(dist>=0 && dist<=range,"Reachable attack distance");
                check(spacing.Destination(pick,p,range,600,v=>throw new Exception())==point,"Stable per engagement");
                check(!spacing.Destination(pick,point,range,1800,v=>v).HasValue,"Stop on arrival");
            }
            check(min<range*.2f && max>range*.8f  ,"Variable range without rabbit "+range);
        }
        var guided=new FateTarget(foe,rabbit);
        foreach (var range in new[]{3,5,12,25})
        {
            spacing.Reset();
            var point=spacing.Destination(guided,p,range,0,v=>v)!.Value;
            check(FateMotion.BehindGuide(p,rabbit,point),"Rabbit approach stays on player side");
        }
        Console.WriteLine("Island: 15-minute boundary, NPC, queue, reload, aborts and 1200 combat positions passed.");
    }
}
