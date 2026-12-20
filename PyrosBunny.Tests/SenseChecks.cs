using System.Numerics;
using PyrosBunny.Core;

internal static partial class SenseChecks
{
    private sealed class Mode : IWalkMode
    {
        public bool? Walking {get;set;}=false;
        public int Changes;
        public bool Refuse;
        public bool Set(bool walk)
        {
            if (Refuse) return false;
            Changes++;
            Walking=walk;
            return true;
        }
    }

    // 22:29 N16. Cached z3fc paths with two observed tree positions held fixed.
    private static void CheckTreeGap(Action<bool,string> check)
    {
        Vector3 p=new(187.36632f,686.63477f,-597.65137f);
        Vector3 back=new(183.47f,687.31f,-593.91f), gap=new(200.36f,685.25f,-597.98f);
        NorthThreat[] trees=[
            new(1,new(191.30237f,686.224f,-601.4344f),1.9f,false,Sense.Sound,NameId:7834),
            new(2,new(193.86584f,686.0044f,-590.78357f),1.9f,false,Sense.Sound,NameId:7834)];
        var h=new Hunt();h.Select(true);h.Update(795,true,p);
        h.Observe(new(p,new(Bearing.NW,RangeBand.Near),0));
        var mesh=new NavigationChecks.Mesh();
        var nav=new Navigation(h,mesh){Threats=()=>trees};
        nav.Quiet.Mode=new Mode();
        var target=Location.Load(true)[15];
        long now=0;
        void Reply(params Vector3[] points)
        {
            var req=mesh.Request;mesh.Request=new();req.SetResult([..points]);
            nav.Tick(p,false,now+=200);
        }
        void Arrive(Vector3 at)
        {
            p=at;mesh.Path.Clear();nav.Tick(p,false,now+=2000);
            check(mesh.Origin==at && mesh.Destination==target.World,"N16 replan after arrival");
        }
        Vector3[] tail=[new(199.25f,682.75f,-619.25f),new(198.75f,682.75f,-624.75f),
            new(157.50f,677.25f,-673.50f),new(-13.58f,676.68f,-706.91f)];
        nav.Start(target,p,0);
        Reply([new(187.37f,686.70f,-597.65f),new(192,686.25f,-598.50f),..tail]);
        check(Locator.Horizontal(mesh.Destination-back)<0.05f,"Tree retreat "+mesh.Destination+" "+nav.Status);
        Reply(new Vector3(187.37f,686.70f,-597.65f),back);
        check(mesh.Moves==1 && mesh.Starts==2 && nav.Quiet.Active,"Step before N16 query");
        Arrive(back);
        Reply([back,new(192,686.25f,-598.50f),..tail]);
        check(mesh.Moves==1 && Locator.Horizontal(mesh.Destination-gap)<0.05f,"Tree gap "+mesh.Destination+" "+nav.Status);
        Reply(back,gap);
        check(mesh.Moves==2 && nav.Quiet.Active,"Walk through tree gap");
        Arrive(gap);
        Reply([gap,..tail]);
        check(mesh.Moves==3 && mesh.Path[^1]==tail[^1],"Resume N16");
        Console.WriteLine("Tree N16 z3fc: retreat, replan, quiet gap, resume");
        nav.Stop();
    }

    private static void CheckSpaceSteps(Action<bool,string> check)
    {
        CheckTreeGap(check);
        foreach (var test in new[]{"left","right","repeat","preview","reverse","back","moving","corner","stalled","allBlocked","cross","probe"})
        {
            var h=new Hunt();
            h.Select(test!="cross");
            var p=new Vector3(310.464f,669.648f,-483.221f); // logged at 00:15:26
            var probe=test is "probe" or "preview";
            h.Update(795,probe,p);
            if (probe) h.Observe(new(p,new(Bearing.E,RangeBand.Near),0));
            var goal=probe ? p+Vector3.UnitX*40 : h.Home;
            var mesh=new NavigationChecks.Mesh();
            var mode=new Mode();
            var nav=new Navigation(h,mesh);
            nav.Quiet.Mode=mode;
            var f=goal-p;
            f.Y=0;
            f=Vector3.Normalize(f);
            var side=new Vector3(-f.Z,0,f.X);
            var mob=new NorthThreat(51,p+f*2,1,false,Sense.Sound);
            List<NorthThreat> mobs=[mob];
            if(test is "corner" or "allBlocked")
            {
                mobs.Add(mob with {Id=52,Position=p+side*3});
                mobs.Add(mob with {Id=53,Position=p-side*3});
                if(test=="allBlocked") mobs.Add(mob with {Id=54,Position=p-f*2});
            }
            nav.Threats=()=>mobs;
            long now=0;
            void Reply(params Vector3[] path)
            {
                var request=mesh.Request;
                mesh.Request=new();
                request.SetResult([..path]);
                nav.Tick(p,false,now+=200);
            }
            if (probe) nav.StartProbe(goal,p,0); else nav.ReturnHome(p,0);
            Reply(goal);
            check(nav.Active && mesh.Moves==0 && nav.Quiet.Active,"Block direct route while walking "+test);
            if(test=="allBlocked")
            {
                check(nav.WaitingOnThreat,"No movement into a surrounding ring");
                nav.Stop();
                continue;
            }
            var original=p;
            var first=mesh.Destination;
            if(test=="right") Reply(p+f,first); // path goes through monster despite a safe endpoint
            if(test=="left") for(int i=0;i<3;i++) Reply(); // rear and diagonals unreachable
            if(test is "moving" or "stalled")
            {
                Reply(first);
                check(mesh.Moves==1 && mesh.Path.Count>0,"First sidestep issued "+test);
                if(test=="moving") mobs.Add(mob with {Id=55,Position=first});
                nav.Tick(p,false,now+=test=="moving"?200:3100);
                check(mesh.Stops==1 && mesh.Destination!=first,"Recheck step and switch sides "+test);
            }
            var step=mesh.Destination;
            var along=Vector3.Dot(step-p,f);
            check(test=="left" ? Math.Abs(along)<0.1f : along < -3,"Step direction "+test);
            if(test=="right") check(step!=first,"Unsafe first polyline rejected");
            Reply(step);
            check(mesh.Origin==p && mesh.Destination==step,"No onward request before movement "+test);
            check(nav.Active && mesh.Path.Count>0 && mesh.Path[^1]==step && mode.Walking==true,
                "Actually execute quiet step "+test);
            p=step+side*0.3f;
            mesh.Path.Clear();
            nav.Tick(p,false,now+=200);
            check(nav.Active && mesh.Destination==goal && mesh.Origin==p,"Replan to original target "+test);
            if(test is "back" or "corner" or "preview" or "reverse")
            {
                Reply(test=="reverse" ? original : mob.Position,goal);
                check(mesh.Path.Count==0 && mesh.Destination!=first,"No immediate step back into the blocker "+test);
                if (test=="preview")
                    check(Locator.Horizontal(mesh.Destination-mob.Position)>=mob.Contact+3.9f &&
                        mesh.Destination!=goal,"Repeated blocked section expands flank");
            }
            else
            {
                var flank=Vector3.Dot(step-original,side)<0 ? -side : side;
                Reply(p+flank*10,original+flank*10+f*10,goal);
                check(mesh.Path.Count>0 && mesh.Path[^1]==goal,"Resume while original mob remains still "+test);
            }
            if (test=="repeat")
            {
                // The character has been steered back into the same obstruction
                // after the old twelve-second cooldown. Do not choose that side again.
                p=original+0.4f*side;
                mesh.Path=[goal];
                nav.Tick(p,false,now+=13800);
                check(mesh.Stops==1 && nav.Active && Vector3.Dot(Vector3.Normalize(first-original),Vector3.Normalize(mesh.Destination-p))<0.9f,
                    "Repeated blocker after 13.8s switches side");
            }
            nav.Stop();
            check(!nav.Active && mode.Walking==false && mesh.Path.Count==0,"Clean up quiet step "+test);
            Console.WriteLine($"Space step {test}: forward component {along:F1}, moves={mesh.Moves}, requests={mesh.Starts}");
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        DragonChecks(check);
        CheckSpaceSteps(check);
        var c=Hunt.NorthSpawn;
        var x=Vector3.UnitX;
        var z=Vector3.UnitZ;
        var a=new NorthAvoidance();
        var eye=new NorthThreat(100,c,1,Detection:NorthSenses.Classify(7835));
        var bee=new NorthThreat(101,c,1,Detection:NorthSenses.Classify(7833));
        var dragon=bee with { Detection=NorthSenses.Classify(7849) };
        check(eye.Detection==Sense.Sight && bee.Hearing && dragon.Detection==Sense.SleepingDragon &&
              NorthSenses.Classify(7777)==Sense.Unknown,"Regional senses");
        foreach (var id in new uint[]{7845,7848})
            check(NorthSenses.NonAggro(id,55,50) && NorthSenses.NonAggro(id,0,0) &&
                !NorthSenses.NonAggro(id,55,50,pursuing:true),"Ignore route-only exclusions unless pursued");
        check(!NorthSenses.NonAggro(7841,55,50) && NorthSenses.Classify(7841)==Sense.Sight &&
              !NorthSenses.NonAggro(7834,55,50) && NorthSenses.Classify(7834)==Sense.Sound,
              "Skarnite uses normal sight and wood golem uses normal sound");
        Console.WriteLine("Sense exclusions: 7845/7848 passive and pursuing, 7841 sight, 7834 sound passed.");
        check(NorthSenses.NonAggro(7835,48,50) && !NorthSenses.NonAggro(7836,49,50) &&
              !NorthSenses.NonAggro(7838,50,50) && !NorthSenses.NonAggro(7835,0,50) &&
              !NorthSenses.NonAggro(7835,48,50,1f,true),"Elemental level aggro threshold");
        check(NorthSenses.NonAggro(7771,52,50) && !NorthSenses.NonAggro(7771,52,50,1f,true) &&
              NorthSenses.NonAggro(7777,52,50,0.9f) && !NorthSenses.NonAggro(7777,52,50,0.7f) &&
              NorthSenses.NonAggro(7764,50,50),"Passive sprites, ashkin HP, friendly elemental");
        var skarnite=eye with {Detection=NorthSenses.Classify(7841)};
        var wood=bee with {Detection=NorthSenses.Classify(7834)};
        Vector3 Ray(float degrees,float length=7) =>
            c+length*(MathF.Sin(degrees*MathF.PI/180)*x+MathF.Cos(degrees*MathF.PI/180)*z);
        foreach (var sign in new[]{-1,1})
        {
            check(!a.IsClear(Ray(sign*47.4f,15),[Ray(sign*47.4f)],[skarnite]) &&
                   a.IsClear(Ray(sign*47.6f,15),[Ray(sign*47.6f)],[skarnite]),"95 degree sight boundary");
        }
        check(a.DangerRadius(skarnite)==10.5f && a.DetourMargin==0.5f &&
              a.DangerRadius(wood)==10 && a.DangerRadius(bee)==9.5f &&
              a.DangerRadius(dragon)==12,"Hitbox + sight, sound, hawk, sleeping dragon ranges");
        check(a.IsClear(c-8*z,[c-1.35f*z],[eye]) && !a.IsClear(c-8*z,[c-1.25f*z],[eye]),
              "Rear clearance includes hitbox + 0.3");
        check(a.IsClear(c+15*z,[c+10.55f*z],[eye]) && !a.IsClear(c+15*z,[c+10.45f*z],[eye]),
              "Sight range includes hitbox + 9.5");
        var sightBlock=a.FirstBlocked(c-20*x+5*z,[c+20*x+5*z],[eye]);
        check(sightBlock is { } sb && a.BypassPoints(c-20*x+5*z,c+20*x+5*z,sb,[eye])
              .Any(pt=>pt.Z<c.Z && Locator.Horizontal(pt-c)<6f),"Sight rear tight bypass");
        bool Cross(NorthThreat t,float shift)=>a.IsClear(c-24*x+shift*z,[c+24*x+shift*z],[t]);
        check(!Cross(eye,6) && Cross(eye,-6),"Facing cone versus rear");
        check(!Cross(eye with {Yaw=MathF.PI},-6),"Rotation reversal");
        check(!Cross(eye,-1),"Rear contact not safe");
        check(!Cross(eye with {Yaw=float.NaN},-6),"Missing facing");
        check(!a.IsClear(c+5*x,[c+5*x+9*z],[eye]),"Entering vision from flank inside radius");
        check(a.IsClear(c+5*z,[c+25*z],[eye]),"Can leave a covered origin");
        check(!Cross(bee,6),"No walking support");
        a.CanWalk=true;
        check(Cross(bee,6) && !Cross(bee,1),"Footsteps versus contact");
        check(!Cross(dragon,2.7f) && Cross(dragon,2.8f),"Dragon collision margin");
        check(!a.IsClear(c-24*x+6*z,[c+24*x+6*z],[bee,eye]),"Walk never overrides sight");
        check(!Cross(bee with {Pursuing=true},6),"Pursuit cannot be cleared by walking");
        var h=new Hunt();
        h.Select(true);
        h.Update(795,false,c);
        var w=new FateChecks.World();
        var nav=new Navigation(h,w);
        var mode=new Mode();
        nav.Quiet.Mode=mode;
        nav.Threats=()=>[bee with {Position=c-30*x+6*z}];
        var start=c-60*x;
        nav.ReturnHome(start,1);
        nav.Tick(start,false,100);
        check(w.Busy && mode.Walking==false,"Do not walk entire trip");
        nav.Tick(c-45*x,false,500);
        check(nav.Quiet.Active && mode.Walking==true && w.Busy,"Walk before sound radius");
        nav.Tick(c-30*x,false,800);
        check(mode.Changes==1,"No repeated toggles");
        nav.Tick(c-7*x,false,1300);
        check(mode.Walking==false && mode.Changes==2,"Resume running after clearance");
        nav.Stop();
        start=c-45*x;
        nav.ReturnHome(start,2000);
        nav.Tick(start,false,2100);
        check(mode.Walking==true,"Start in hearing buffer");
        nav.Stop();
        check(mode.Walking==false && !w.Busy,"Stop restores running");
        mode.Walking=true;
        var before=mode.Changes;
        nav.ReturnHome(start,3000);
        nav.Tick(start,false,3100);
        nav.Stop();
        check(mode.Walking==true && mode.Changes==before,"Preserve manual walking");
        mode.Walking=false;
        mode.Refuse=true;
        nav.ReturnHome(start,4000);
        nav.Tick(start,false,4100);
        check(!w.Busy && !nav.Quiet.Active,"Walk rejected, no direct move");
        nav.Stop();
        Console.WriteLine("North senses: cone, turn, contact, mixed threats, quiet walking, ownership and fallback passed.");
    }
}
