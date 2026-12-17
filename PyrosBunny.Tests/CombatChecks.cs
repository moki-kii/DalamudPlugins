using System.Numerics;
using PyrosBunny.Core;

internal static class CombatChecks
{
    public static void Run(Action<bool,string> check)
    {
        var p=Hunt.ReturnCenter;
        FateUnit Mob(ulong id,float x,float z,float size=.5f) =>
            new(id,Hunt.SouthFate,7765,p+new Vector3(x,0,z),size);
        var one=Mob(1,7,0) with { Name=7767 };
        var two=Mob(2,8,5);
        var three=Mob(3,8,-5);
        var rabbit=one with { Id=4,Name=7248,Kind=UnitKind.Rabbit };
        var friend=rabbit with { Id=5,Kind=UnitKind.Player };
        var unrelated=one with { Id=6,Fate=1408 };
        var cone=new AreaShape(3,12,12);
        var splash=new AreaShape(2,25,5);
        var circle=new AreaShape(2,0,5);
        var line=new AreaShape(4,10,10,4);
        FateUnit[] units=[one,two,three,rabbit,friend,unrelated];
        check(cone.Best(p,one,units)==new CombatAim(one,3),"MCH cone hits three, including lobster, not allies or other FATE");
        check(cone.Best(p,two,units).Target==one,"Aim between two side enemies using a real target");
        check(!line.Best(p,one,units).Area,"Narrow line cannot inherit cone hits");
        check(!circle.Best(p,one,units).Area,"Self AOE cannot use a distant enemy as center");
        check(splash.Best(p,one,units).Hits==3,"Splash clips both enemy hitboxes");
        units=[one,Mob(2,8,6),Mob(3,8,-6)];
        check(cone.Best(p,one,units).Area && !splash.Best(p,one,units).Area,"Skip Ricochet if only Scattergun can hit three");
        check(!cone.Best(p,one,[one,two,Mob(3,-3,0)]).Area,"Enemy behind is outside the cone");
        check(!cone.Best(p,one,[one,two,Mob(3,13,0)]).Area,"Cone has finite length");
        check(line.Best(p,one,[one,Mob(2,9,2.4f),Mob(3,9,-2.4f)]).Area,"Line width plus hitboxes");
        check(!line.Best(p,one,[one,Mob(2,9,2.6f),Mob(3,9,-2.6f)]).Area,"Separate targets outside full line width");
        var far=Mob(7,26,0);
        check(!splash.Best(p,far,[far,Mob(8,27,0),Mob(9,28,0)]).Area,"Do not aim beyond cast range");
        var edge=Mob(8,24,0);
        check(splash.Best(p,edge,[edge,far,Mob(9,28,0)]).Area,"Splash extends beyond cast range");
        FateUnit[] outsideCone=[edge,far,Mob(9,28,0)];
        var distant=cone.Best(p,edge,outsideCone);
        check(!distant.Area && distant.CheckOtherAreas(outsideCone) && splash.Best(p,edge,outsideCone).Area &&
            CombatPriority.Machinist(true,0,0,false,false,false).Contains(2890u),"Consider Ricochet outside Spread Shot range");
        check(!distant.CheckOtherAreas([edge,far,friend,rabbit]),"Skip alternate AoEs at two enemies");
        var cluster=Mob(7,18,0);
        var best=splash.Best(p,one,[one,cluster,Mob(8,18,5),Mob(9,18,-5)]);
        check(best.Area && best.Target==cluster,"Switch away from isolated preferred enemy to a cluster");
        check(splash.Best(p,one,[two,one,Mob(10,8,1)]).Target==one,"Keep preferred target on tie");
        check(circle.Best(p,one,[one,Mob(2,5.5f,0),Mob(3,-4,0),Mob(4,0,4)]).Hits==3,"Circle counts all sides and touches the boundary");
        check(!circle.Best(p,one,[one,Mob(2,5.6f,0),Mob(3,-4,0),Mob(4,0,4)]).Area,"Outside edge drops to two");
        check(!cone.Best(p,one,[one,two,rabbit,friend,unrelated]).Area,"Two or fewer switch to single");
        for (var i=0;i<360;i++)
        {
            var angle=i*MathF.PI/180;
            FateUnit Turn(FateUnit u)=>u with {Position=p+Vector3.Transform(u.Position-p,Matrix4x4.CreateRotationY(angle))};
            var set=units.Select(Turn).ToArray();
            check(cone.Best(p,set[1],set).Hits==3 && !splash.Best(p,set[0],set).Area,"Cone rotation "+i);
        }
        var cold=CombatPriority.Machinist(false,0,0,false,false,false).ToList();
        check(cold.Take(2).SequenceEqual([16498u,2872u]) && cold.Contains(7414u) && !cold.Contains(17209u),"Drill and Hot Shot before filler, heat generator");
        check(CombatPriority.Machinist(false,50,50,false,false,false).Contains(17209u),"Hypercharge at 50");
        check(CombatPriority.Machinist(false,0,0,false,true,false).Contains(17209u),"Hypercharge Ready overrides heat");
        check(CombatPriority.Machinist(false,49,90,false,false,false).First()==2864,"Avoid battery overflow");
        check(!CombatPriority.Machinist(false,50,90,false,false,true).Contains(2864u),"Do not replace active turret");
        check(CombatPriority.Machinist(true,60,100,true,false,false).First()==16497,"Auto Crossbow during AoE overheat");
        check(CombatPriority.Machinist(false,60,100,true,false,false).First()==7410,"Heat Blast during single overheat");
        check(!CombatPriority.Machinist(true,80,70,false,false,false).Intersect([16498u,2872u,2864u,2874u]).Any(),"No single target attacks in AoE");
        check(CombatPriority.Summoner(false,1,false,0,false,false,false,false).First()==181,"Spend flow before generating");
        check(CombatPriority.Summoner(true,0,false,0,false,false,false,false).First()==16510,"AOE generator at zero");
        check(CombatPriority.Summoner(true,2,false,1,true,false,false,false).SequenceEqual([25884u,3578u]),"Don't overwrite attunement");
        check(CombatPriority.Samurai(false,0,50,true,true,true).First()==7867,"Spend three Sen single");
        check(CombatPriority.Samurai(true,0,0,true,true,false).First()==7867,"Spend two Sen area");
        check(CombatPriority.Samurai(false,7477,0,true,false,false).Contains(7479u),"Build missing flower");
        check(CombatPriority.Warrior(false,51,false).First()==3549 && !CombatPriority.Warrior(false,51,false).Contains(52u),"Spend Beast before refill");
        check(CombatPriority.Warrior(true,0,true).First()==3550,"Free Decimate");
        check(CombatPriority.Reaper(true,0,false,false).First()==24381 && CombatPriority.Reaper(false,80,false,false).First()==24389,"Reaper generation and spending");
        check(CombatPriority.BlackMage(false,8000,true,false,3,0).First()==3577 &&
            CombatPriority.BlackMage(false,0,true,false,0,0).First()==154,"Fire IV and low MP recovery");
        Console.WriteLine("Combat geometry, 360 facings, action priorities and gauge boundaries passed.");
    }
}
