using System.Numerics;
using PyrosBunny.Core;

internal static class SenseChecks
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

    internal static void Run(Action<bool,string> check)
    {
        var c=Hunt.NorthSpawn;
        var x=Vector3.UnitX;
        var z=Vector3.UnitZ;
        var a=new NorthAvoidance();
        var eye=new NorthThreat(100,c,1,Detection:NorthSenses.Classify(7835));
        var bee=new NorthThreat(101,c,1,Detection:NorthSenses.Classify(7833));
        var dragon=bee with { Detection=NorthSenses.Classify(7849) };
        check(eye.Detection==Sense.Sight && bee.Hearing && dragon.Detection==Sense.SleepingDragon &&
              NorthSenses.Classify(7777)==Sense.Unknown,"Regional senses");
        check(NorthSenses.NonAggro(7835,48,50) && !NorthSenses.NonAggro(7836,49,50) &&
              !NorthSenses.NonAggro(7838,50,50) && !NorthSenses.NonAggro(7835,0,50) &&
              !NorthSenses.NonAggro(7835,48,50,1f,true),"Elemental level aggro threshold");
        check(NorthSenses.NonAggro(7771,52,50) && !NorthSenses.NonAggro(7771,52,50,1f,true) &&
              NorthSenses.NonAggro(7777,52,50,0.9f) && !NorthSenses.NonAggro(7777,52,50,0.7f) &&
              NorthSenses.NonAggro(7764,50,50),"Passive sprites, ashkin HP, friendly elemental");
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
        check(!Cross(dragon,3) && Cross(dragon,6),"Dragon collision margin");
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
