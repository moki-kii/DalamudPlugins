using System.Numerics;
using PyrosBunny.Core;

internal static class RoundChecks
{
    internal sealed class Game : INavmesh, ICarrot, ICoffers
    {
        public List<Vector3> Route=[];
        public List<Coffer> Chests=[];
        public long Clock, ReadyAt;
        public int Opens,Returns,Uses,OnMove,Dismounts,Routes,MountCalls,Jumps;
        public long MountAt=long.MaxValue;
        public UseResult MountResult=UseResult.Sent;
        public bool SuppressMount, ReturnedMounted;
        public bool Available=>true;
        public bool Ready=>true;
        public bool Busy=>Route.Count>0;
        public bool MovementAllowed=>true;
        public bool Mounted { get; set; } = true;
        public bool Occupied=>false;
        public uint? Gil { get; set; }=100;
        public Vector3? Project(Vector3 p)=>p;
        public Task<List<Vector3>> Find(Vector3 from, Vector3 to,CancellationToken token)
        {
            if (Opens==0 && Clock<MountAt && MountAt!=long.MaxValue) throw new Exception("Left before mount cast finished");
            if (to==Hunt.ReturnCenter || to==Hunt.NorthSpawn)
            {
                if (Clock < MountAt && MountAt!=long.MaxValue) throw new Exception("Moved while summoning");
            }
            return Task.FromResult<List<Vector3>>([to]);
        }
        public void Move(List<Vector3> path)
        {
            // A rejected plan is not a second trip home.
            if (path[^1]==Hunt.ReturnCenter || path[^1]==Hunt.NorthSpawn) { ReturnedMounted=Mounted; Returns++; }
            Routes++;
            Route=path;
        }
        public void Stop()=>Route.Clear();
        public List<Vector3> Waypoints()=>Route;
        public UseResult TryUse(Action beforeUse)
        {
            if (Clock<ReadyAt) return UseResult.Wait;
            beforeUse();
            Uses++;
            if (Busy) OnMove++;
            ReadyAt=Clock+2600;
            return UseResult.Sent;
        }
        public IReadOnlyList<Coffer> Nearby()=>Chests;
        public bool Interact(Coffer c)
        {
            if (!Coffer.Valid(c.Kind) || c.Key!=7 || Mounted) throw new Exception("Invalid object");
            Opens++;
            return true;
        }
        public void Dismount() { Mounted=false; MountAt=long.MaxValue; Dismounts++; }
        public UseResult Mount()
        {
            if (Mounted || Busy || Chests.Count!=0) throw new Exception("Invalid mount request");
            MountCalls++;
            if (MountResult==UseResult.Sent && !SuppressMount) MountAt=Clock+1800;
            return MountResult;
        }
        public void Update(long now)
        {
            Clock=now;
            if (now>=MountAt) Mounted=true;
        }
    }

    public static void Run(Action<bool,string> check, Func<Vector3,Hint> simulate)
    {
        CheckCombatAndLoss(check);
        foreach (var north in new[]{false,true})
        {
            var home=north ? Hunt.NorthSpawn : Hunt.ReturnCenter;
            int moving=0,done=0;
            foreach(var target in Location.Load(north))
            {
                var p=home;
                bool dismount=target.Number%2==0;
                int rolls=0;
                var (hunt,game,nav,survey)=Create(p,()=>{ rolls++; return dismount; },north);
                game.Mounted=false;
                var delayed=new Queue<(long When,Vector3 At)>();
                bool dug=false;
                long appeared=0;
                for(long now=100; now<560000 && survey.Active; now+=100)
                {
                    game.Update(now);
                    var count=game.Uses;
                    nav.Tick(p,false,now);
                    survey.Tick(p,false,now);
                    if(game.Uses>count)
                    {
                        if (hunt.Locator.Candidates.Count==1)
                            check(!nav.Active && Navigation.Arrived(p,hunt.Locator.Candidates[0].World),"No more probes after lock");
                        delayed.Enqueue((now+200,p));
                    }
                    if(delayed.TryPeek(out var msg) && now>=msg.When)
                    {
                        delayed.Dequeue();
                        if(Vector3.Distance(msg.At,target.World)<3.8f)
                        {
                            dug=true;
                            if(target.Number%2==0) survey.Discovered(true,now);
                            hunt.Update(795,false,p);
                            survey.GuidanceEnded(now);
                            appeared=now+500;
                        }
                        else survey.Observe(new(p,simulate(target.World-msg.At),now));
                    }
                    if(appeared==now)
                        game.Chests.Add(new Coffer(7,(uint)(2009530+target.Number%3),target.World,true));
                    if(game.Opens>0 && game.Chests.Count>0)
                    {
                        game.Chests.Clear();
                        if(north || target.Number%2==1) game.Gil+=10000;
                    }
                    if(game.Busy)
                    {
                        var to=game.Route[^1];
                        var delta=to-p;
                        p=delta.Length()<=1.25f ? to : p+Vector3.Normalize(delta)*1.25f;
                        if (p==to) game.Stop();
                    }
                }
                bool success=dug && game.Opens==1 && game.Returns==1 && !survey.Active &&
                    rolls==1 && game.Mounted!=dismount && game.Dismounts==(dismount?2:1) &&
                    game.MountCalls==2 && game.ReturnedMounted && survey.Returned &&
                    !game.Busy && Vector3.Distance(p,home)<6;
                if(!success) Console.WriteLine($"#{target.Number} {survey.Status} {nav.Status} opens={game.Opens},returns={game.Returns}, p={p}");
                else done++;
                moving+=game.OnMove;
            }
            Console.WriteLine($"North={north} Full auto trigger, movement, discovery, open, mounted return: {done}/30, {moving} in-motion uses.");
            check(done==30 && moving>30,"Round trip with cooldown");
        }

        foreach (var outcome in new[]{"wait","reject","noEffect","cancel","busy"})
        {
            var p=Hunt.ReturnCenter;
            var (_,game,nav,survey)=Create(p);
            game.Mounted=false;
            game.SuppressMount=outcome=="noEffect";
            game.MountResult=outcome switch { "reject"=>UseResult.Rejected,"wait"=>UseResult.Wait,_=>UseResult.Sent };
            for (var t=100;t<=20000 && survey.Active && !game.Busy;t+=100)
            {
                game.Update(t);
                if (t==1100) survey.Observe(new(p,new(Bearing.S,RangeBand.Far),t));
                if (outcome=="cancel" && game.MountCalls>0) survey.End();
                bool blocked=outcome=="busy" && game.MountCalls>0;
                nav.Tick(p,blocked,t);
                survey.Tick(p,blocked,t);
            }
            if (outcome is "cancel" or "busy") check(!game.Busy && !survey.Active && game.MountCalls==1,"No movement after interrupting cast");
            else check(game.Busy && !game.Mounted && (outcome=="wait"? game.MountCalls is >0 and <=41 : game.MountCalls==3),"Walk outbound "+outcome);
            survey.End();
        }

        foreach(var scenario in new[]{"noSpawn","old","ambiguous","wrong","tooFar","noReward","cancel",
            "locked","zone","interruptReturn","approach","stuck","newBuff","mountRejected","mountWait",
            "mountNoEffect","mountLocked","mountCancel","alreadyMounted"})
        {
            var p=new Vector3(300,740,450);
            var (hunt,game,nav,survey)=Create(p);
            if (scenario=="mountRejected") game.MountResult=UseResult.Rejected;
            if (scenario=="mountWait") game.MountResult=UseResult.Wait;
            if (scenario=="mountNoEffect") game.SuppressMount=true;
            var chest=new Coffer(7,2009531,p,true);
            if(scenario=="old") game.Chests.Add(chest);
            if(scenario=="tooFar") chest=chest with { Position=p+new Vector3(18,0,0) };
            if(scenario=="wrong") chest=chest with { Kind=2009533 };
            if(scenario=="approach") chest=chest with { Position=p+new Vector3(5,0,0) };
            for (long now=100;now<=35000;now+=100)
            {
                game.Update(now);
                if(now==1200)
                {
                    if (scenario=="stuck") survey.Observe(new(p,new(Bearing.S,RangeBand.Far),now));
                    else
                    {
                        survey.Discovered(true,now);
                        hunt.Update(795,false,p);
                        survey.GuidanceEnded(now);
                        if(scenario is not ("old" or "noSpawn")) game.Chests.Add(chest);
                        if(scenario=="ambiguous") game.Chests.Add(chest with {Key=8});
                    }
                }
                if(scenario=="cancel" && now==1600) survey.End();
                if(scenario=="zone" && now==1600) hunt.Update(827,false,p);
                if(scenario=="newBuff" && now==1800) hunt.Update(795,true,p);
                if (scenario=="mountCancel" && game.MountCalls>0) survey.End();
                bool blocked=(scenario=="locked" && now>=1700) || (scenario=="mountLocked" && game.MountCalls>0);
                nav.Tick(p,blocked,now);
                survey.Tick(p,blocked,now);
                // The first reroute is the one-off jump recovery. Keep the player stuck
                // through that retry to exercise Survey's independent fallback too.
                if(scenario=="stuck" && game.Routes==2 && !nav.Active && game.Uses>1)
                    survey.Observe(new(p,new(Bearing.S,RangeBand.Far),now));
                if(scenario=="stuck" && game.Routes>=3){survey.End();break;}
                if(game.Opens>0 && scenario!="noReward") game.Chests.Clear();
                if(scenario=="alreadyMounted" && game.Opens>0) game.Mounted=true;
                if(game.Busy && scenario=="interruptReturn") survey.End();
                if(game.Busy && scenario is "approach" or "mountRejected" or "mountWait" or "mountNoEffect" or "alreadyMounted")
                { p=game.Route[^1];game.Stop(); }
            }
            check(!game.Busy && !survey.Active,"Stop after "+scenario);
            if (scenario=="stuck") check(game.Jumps==1 && game.Routes==3 && game.OnMove>=2,"Stall, jump once, reroute and remeasure");
            else if(scenario=="noReward") check(game.Opens==3 && game.Returns==0 && game.MountCalls==0,"Interaction unconfirmed");
            else if(scenario is "mountRejected" or "mountNoEffect" or "mountWait")
                check(game.Returns==1 && !game.ReturnedMounted && (scenario=="mountWait" ? game.MountCalls<45 : game.MountCalls==3),"Walk fallback "+scenario);
            else if(scenario is "mountLocked" or "mountCancel") check(game.MountCalls==1 && game.Returns==0,"Stop while mounting "+scenario);
            else if(scenario=="alreadyMounted") check(game.MountCalls==0 && game.ReturnedMounted,"No double mount");
            else if(scenario is "interruptReturn" or "approach") check(game.Returns==1 && game.Opens==1,"Handled "+scenario);
            else check(game.Opens==0 && game.Returns==0,"Prevent incorrect interaction "+scenario);
        }
    }

    private static void CheckCombatAndLoss(Action<bool,string> check)
    {
        foreach (var scenario in new[]{"resume","lostMounted","lostWalking","unanswered","delayedChest","cancelLost","pending"})
        {
            var p=new Vector3(300,740,450);
            var (hunt,game,nav,survey)=Create(p);
            var loop=new FateLoop(hunt,nav,game,new FateChecks.World());
            loop.Start(p);
            if (scenario=="pending") survey.End();
            if (scenario=="lostWalking") game.Mounted=false;
            bool pendingReply=scenario is "unanswered" or "delayedChest";
            for (long now=100;now<=50000;now+=100)
            {
                game.Update(now);
                bool combat=now>=(scenario=="lostMounted" ? 1900 : 1100) && (now<37000 || game.Returns>0);
                if (now==1100 && !pendingReply && scenario!="pending")
                    survey.Observe(new(p,new(Bearing.S,RangeBand.Far),now));
                if (now==2100 && !pendingReply && scenario!="pending")
                    check(nav.Active && game.Busy && game.Uses==1,"Keep outbound route in combat "+scenario);
                if (scenario!="resume" && now==(pendingReply || scenario=="pending" ? 1200 : 2100))
                {
                    hunt.Update(795,false,p);
                    check(survey.GuidanceEnded(now,scenario=="pending") && !nav.Active && !game.Busy,
                        "Switch away from treasure route "+scenario);
                }
                if (scenario=="delayedChest" && now==2300)
                    game.Chests.Add(new Coffer(7,2009531,p+Vector3.UnitX*5,true));
                nav.Tick(p,false,now);
                survey.Tick(p,false,now,combat);
                loop.Tick(p,false,combat,survey.Active,now);
                if (scenario=="cancelLost" && game.Busy && game.Returns>0)
                {
                    survey.End();
                    loop.Stop();
                    check(!survey.GuidanceEnded(now) && !game.Busy && !nav.Active,"Manual stop overrides recovery");
                    break;
                }
                if (game.Busy && (game.Returns>0 || scenario=="delayedChest" || scenario=="resume" && now>=2100))
                {
                    p=game.Route[^1];
                    game.Stop();
                }
                if (now==36000 && scenario is "resume" or "delayedChest")
                    check(survey.Active && game.Uses==1 && game.Opens==0 && game.Dismounts==0 && !nav.Active &&
                        (scenario!="delayedChest" || game.Routes==1),"Wait beyond interaction timeout "+scenario);
                if (game.Opens>0) game.Chests.Clear();
                if (scenario=="resume" && game.Uses==2 || survey.Returned) break;
            }
            if (scenario=="cancelLost") check(!survey.Active && !loop.Enabled && !survey.Returned,"Cancel on return");
            else if (scenario=="resume")
                check(game.Clock>=37000 && game.Uses==2 && game.MountCalls==0 && survey.Active,"Resume probing after combat");
            else
            {
                check(survey.Returned && !survey.Active && loop.Enabled && !nav.Active && !game.Busy &&
                    game.Returns==1 && p==Hunt.ReturnCenter,"Return and keep loop enabled "+scenario);
                if (scenario=="delayedChest")
                    check(game.Opens==1 && game.MountCalls==1 && game.ReturnedMounted,"Delayed coffer survives combat");
                else
                    check(game.Opens==0 && game.MountCalls==0 && game.ReturnedMounted==(scenario!="lostWalking") &&
                        game.Clock<(scenario=="unanswered" ? 12000 : 5000),"Return directly without chest actions "+scenario);
            }
        }
        Console.WriteLine("Combat travel, delayed coffer, guide loss, loop recovery and cancellation passed.");
    }

    private static (Hunt,Game,Navigation,Survey) Create(Vector3 p,Func<bool>? dismount=null,bool north=false)
    {
        var hunt=new Hunt();
        hunt.Select(north);
        var trigger=new BunnyTrigger(true,hunt:hunt);
        hunt.Update(795,false,p);
        trigger.Observe(hunt.State,-4000);
        hunt.Update(795,true,p);
        trigger.Observe(hunt.State,-2000);
        var game=new Game();
        var nav=new Navigation(hunt,game,()=>{ game.Jumps++; return true; });
        nav.Tick(p,false,0);
        var survey=new Survey(hunt,nav,game,game,new LootRun(hunt,nav,game,game,dismountAtHome:dismount),game);
        trigger.Tick(-1200,false,nav.CanAutoStart,false);
        if(trigger.Tick(0,false,nav.CanAutoStart,false)) survey.Begin(p,0);
        return (hunt,game,nav,survey);
    }
}
