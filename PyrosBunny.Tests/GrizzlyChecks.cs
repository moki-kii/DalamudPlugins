using System.Numerics;
using PyrosBunny.Core;

internal static partial class SenseChecks
{
    public static void Grizzly(Action<bool,string> check)
    {
        var avoid=new NorthAvoidance();
        var bear=new NorthThreat(1,default,1.7f,Detection:Sense.Sight,NameId:7829);
        Vector3 Polar(float r,float deg)=>new(r*MathF.Sin(deg*MathF.PI/180),0,r*MathF.Cos(deg*MathF.PI/180));
        // PyrosAtlas/events.csv, all recorded target_on events for 7829.
        foreach(var (r,angle) in new (float,float)[]{(9.632f,0.5f),(9.289f,9),(9.989f,24.8f),
            (6.726f,0.3f),(6.93f,34.2f),(7.344f,6.2f),(10.222f,42.1f),(8.374f,39.6f),(6.518f,4.9f)})
            check(!avoid.IsClear(Polar(15,angle),[Polar(r,angle)],[bear]),"Recorded grizzly aggro "+r);
        var other=bear with {NameId=7836};
        check(avoid.IsClear(Polar(15,46),[Polar(8,46)],[bear]) &&
            !avoid.IsClear(Polar(15,46),[Polar(8,46)],[other]),"Only change grizzly angle");
        check(!avoid.IsClear(Polar(15,180),[Polar(1,180)],[bear]),"Rear contact retained");
        // N08 z3fc paths from logged positions. The old log did not contain yaw.
        Vector3[] tail=[new(-266.75f,660,-513),new(-274.5f,660.25f,-514),new(-276.25f,660.5f,-513.25f),
            new(-316.5f,665.25f,-490.75f),new(-339.91f,670.44f,-476.64f)];
        foreach(int second in new[]{38,41})
        {
            Vector3 p=second==38 ? new(-260.1228f,659.6961f,-509.1342f) : new(-259.48688f,659.5597f,-507.78937f);
            Vector3 pos=second==38 ? new(-253.53738f,659.59546f,-517.95215f) : new(-253.52869f,659.6039f,-517.32666f);
            List<Vector3> path=second==38 ? [..tail] : [new(-265.25f,660,-512),..tail];
            var old=0;
            for(int degree=0;degree<360;degree++)
            {
                var mob=bear with {Position=pos,Yaw=degree*MathF.PI/180};
                if (!avoid.IsClear(p,path,[mob with {NameId=7836}])) old++;
                check(avoid.IsClear(p,path,[mob]),"N08 bear clearance "+second+" "+degree);
            }
            Console.WriteLine($"Grizzly 15:01:{second} N08 z3fc: blocked headings {old}/360 -> 0/360");
        }

        var start=new Vector3(-260,660,-508);
        var goal=start+Vector3.UnitX*40;
        var blocker=bear with {Position=start+Vector3.UnitX*18,Yaw=-MathF.PI/2};
        var h=new Hunt();
        h.Select(true);
        h.Update(795,true,start);
        h.Observe(new(start,new(Bearing.E,RangeBand.Near),0));
        var m=new NavigationChecks.Mesh();
        var nav=new Navigation(h,m){Threats=()=>[blocker]};
        nav.StartProbe(goal,start,0);
        var first=m.Request;
        m.Request=new();
        first.SetResult([goal]);
        nav.Tick(start,false,100);
        var via=m.Destination;
        check(via!=goal && nav.Active,"Grizzly bypass selected");
        m.Request.SetResult([via]);
        nav.Tick(start,false,200);
        var dir=Vector3.Normalize(start-via);
        nav.Tick(via+2*dir,false,300);
        check(nav.IsMoving && m.Stops==0,"Do not cut grizzly bend 2y early");
        nav.Tick(via+0.8f*dir,false,400);
        check(m.Stops==1 && m.Destination==goal,"Resume near bend");
        nav.Stop();
    }
}
