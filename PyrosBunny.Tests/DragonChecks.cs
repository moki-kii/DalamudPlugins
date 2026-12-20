using System.Numerics;
using PyrosBunny.Core;

internal static partial class SenseChecks
{
    // Captured z3fc paths from the three 2026-12-20 log origins, with the
    // same static 7849 position and hitbox from the prior island recording.
    private static void DragonChecks(Action<bool,string> check)
    {
        Vector3[] starts=[new(447.72403f,674.7932f,-371.10614f),
            new(448.35138f,674.95807f,-370.74677f),new(448.53833f,675.00885f,-370.6276f)];
        Vector3[] oldSteps=[new(451.55072f,674.9785f,-376.9676f),
            new(452.207f,675.17145f,-376.5892f),new(452.39642f,675.2295f,-376.4684f)];
        Vector3[] projected=[new(447.72f,675.13f,-371.11f),new(448.35f,675.33f,-370.75f),new(448.54f,675.39f,-370.63f)];
        Vector3 west=new(447.38f,675.46f,-367.21f), south=new(448.43f,675.25f,-361.89f);
        Vector3[] tail=[new(454.77f,674.94f,-354.43f),new(450.09f,666.90f,-349.08f),new(447.61f,666.34f,-341.59f)];
        var dragon=new NorthThreat(550,new(455.4437f,675.803f,-366.0663f),5,
            Detection:Sense.SleepingDragon,NameId:7849);
        var avoidance=new NorthAvoidance();
        check(avoidance.DangerRadius(dragon)==16,"N25 running distance");
        avoidance.CanWalk=true;
        check(avoidance.DangerRadius(dragon)==6.75f,"N25 walk distance");
        var target=Location.Load(true)[24];
        var blocked=avoidance.FirstBlocked(starts[0],tail,[dragon])!.Value;
        var bypasses=avoidance.BypassPoints(starts[0],target.World,blocked,[dragon]);
        check(bypasses.Count>0 && bypasses.All(v=>Math.Abs(Locator.Horizontal(v-dragon.Position)-7.05f)<0.001f),"Dragon margin");
        foreach (var scenario in new[]{"clear","noWalk","partial","newMob","cancel"})
        for(int i=0;i<starts.Length;i++)
        {
            var p=starts[i];
            var h=new Hunt();h.Select(true);h.Update(795,true,p);
            h.Observe(new(p,new(Bearing.S,RangeBand.VeryNear),0));
            var mesh=new NavigationChecks.Mesh();
            var mode=new Mode{Refuse=scenario=="noWalk"};
            List<NorthThreat> mobs=[dragon];
            var nav=new Navigation(h,mesh){Threats=()=>mobs};
            nav.Quiet.Mode=mode;
            long now=0;
            void Reply(params Vector3[] points)
            {
                var req=mesh.Request;mesh.Request=new();req.SetResult([..points]);
                nav.Tick(p,false,now+=100);
            }
            nav.Start(target,p,0);
            check(nav.Active && !avoidance.IsClear(oldSteps[i],tail,mobs),"Old N25 step re-enters dragon");
            Reply(projected[i],tail[0],tail[1],tail[2]);
            if(scenario=="noWalk")
            {
                check(!nav.Quiet.Active && mesh.Moves==0 && mesh.Destination!=west,"No narrow pass without walk");
                nav.Stop();continue;
            }
            check(mesh.Destination==west && nav.Quiet.Active && mesh.Moves==0,"Select west shelf");
            Reply(projected[i],west);
            check(mesh.Destination==south && mesh.Moves==0,"Preview second bend");
            if(scenario=="cancel")
            {
                var token=mesh.Token;nav.Stop();
                check(token.IsCancellationRequested && mode.Walking==false,"Stop pending preview");
                continue;
            }
            if(scenario=="partial")
            {
                Reply(west);
                check(mesh.Moves==0 && mesh.Destination!=south,"Discard disconnected shelf");
                nav.Stop();continue;
            }
            Reply(west,new(448,675.25f,-364.50f),south);
            check(mesh.Destination==target.World && mesh.Moves==0,"Preview N25 continuation");
            if(scenario=="newMob") mobs.Add(new(10,tail[0],2,false,Sense.Sight));
            Reply(south,tail[0],tail[1],tail[2]);
            if(scenario=="newMob")
            {
                check(mesh.Moves==0,"New sight mob invalidates pass");nav.Stop();continue;
            }
            check(mesh.Moves==1 && mesh.Path.Contains(west) && mesh.Path.Contains(south) &&
                Navigation.Arrived(mesh.Path[^1],target.World),"Follow checked bends as one route");
            var nearest=float.MaxValue;
            float length=0,flat=0;
            while(mesh.Path.Count!=0)
            {
                var v=mesh.Path[0];
                nearest=Math.Min(nearest,NorthAvoidance.Distance(p,v,dragon.Position).Distance);
                length+=Vector3.Distance(p,v);flat+=Locator.Horizontal(v-p);
                p=v;mesh.Path.RemoveAt(0);
                nav.Tick(p,false,now+=500);
            }
            check(nearest>7.6f && flat is >33 and <35 && length is >37 and <39 && !nav.Active && Navigation.Arrived(p,target.World) &&
                mode.Walking==false && mesh.Starts==4,"N25 complete without repeated step");
            Console.WriteLine($"Dragon N25 #{i+1}: z3fc replay, minimum {nearest:F3}y, flat {flat:F2}y, 3D length {length:F2}y, requests {mesh.Starts}, moves {mesh.Moves}");
        }
    }
}
