using PyrosBunny.Core;

internal static class WarChecks
{
    public static void Run(Action<bool,string> check)
    {
        static WarState St(bool area=false,int level=70,uint combo=0,byte beast=0,float surging=0,
            bool innerRelease=false,bool infuriate=false,bool upheaval=false,bool onslaught=false,
            bool innerReleaseReady=false) =>
            new(area,level,combo,beast,surging,innerRelease,infuriate,upheaval,onslaught,innerReleaseReady);
        static uint Gcd(WarState s)=>WarRotation.Weaponskill(s);
        static uint[] Ogcds(WarState s)=>WarRotation.OffGlobals(s).ToArray();

        check(WarRotation.MaxLevel==70,"WAR level-70 bunny cap is 70");
        check(Gcd(St())==WarRotation.HeavySwing &&
            Gcd(St(combo:WarRotation.HeavySwing))==WarRotation.Maim &&
            Gcd(St(combo:WarRotation.Maim,surging:0))==WarRotation.StormEye &&
            Gcd(St(combo:WarRotation.Maim,surging:30))==WarRotation.StormEye &&
            Gcd(St(combo:WarRotation.Maim,surging:30.01f))==WarRotation.StormPath &&
            Gcd(St(combo:WarRotation.Maim,surging:60))==WarRotation.StormPath,
            "WAR single-target combo uses Storm's Eye only to establish or extend Surging Tempest to the 30-second threshold");
        check(Gcd(St(level:49,combo:WarRotation.Maim))==WarRotation.StormPath &&
            Gcd(St(level:25,combo:WarRotation.Maim))==WarRotation.HeavySwing &&
            Gcd(St(level:3,combo:WarRotation.HeavySwing))==WarRotation.HeavySwing &&
            Gcd(St(level:100,combo:WarRotation.Maim,surging:31))==WarRotation.StormPath,
            "WAR combo level gates and level-100 clamp to the level-70 kit");

        check(Gcd(St(beast:49))==WarRotation.HeavySwing &&
            Gcd(St(beast:50))==WarRotation.FellCleave &&
            Gcd(St(beast:100))==WarRotation.FellCleave &&
            Gcd(St(level:53,beast:50))==WarRotation.InnerBeast &&
            Gcd(St(level:34,beast:50))==WarRotation.HeavySwing,
            "WAR spends fifty Beast on Fell Cleave at 54+, falling back to Inner Beast before it and never wasting gauge below 35");
        check(Gcd(St(area:true,level:10))==WarRotation.Overpower &&
            Gcd(St(area:true,level:10,combo:WarRotation.Overpower))==WarRotation.Overpower &&
            Gcd(St(area:true,level:40,combo:WarRotation.Overpower))==WarRotation.MythrilTempest &&
            Gcd(St(area:true,level:70,combo:WarRotation.MythrilTempest))==WarRotation.Overpower,
            "WAR area combo gates Overpower and Mythril Tempest at level 40");
        check(Gcd(St(area:true,beast:49))==WarRotation.Overpower &&
            Gcd(St(area:true,beast:50))==WarRotation.Decimate &&
            Gcd(St(area:true,level:59,beast:50))==WarRotation.SteelCyclone &&
            Gcd(St(area:true,level:44,beast:50))==WarRotation.Overpower &&
            Gcd(St(area:true,level:100,beast:50))==WarRotation.Decimate,
            "WAR area spends Beast on Decimate from 60 or Steel Cyclone from 45");
        check(Gcd(St(innerRelease:true,beast:0))==WarRotation.FellCleave &&
            Gcd(St(area:true,innerRelease:true,beast:0))==WarRotation.Decimate &&
            Gcd(St(level:59,innerRelease:true,area:true,beast:0))==WarRotation.SteelCyclone,
            "WAR Inner Release spends free Fell Cleave/Decimate without requiring Beast Gauge");

        check(Ogcds(St(level:50,infuriate:true,beast:0)).SequenceEqual(new uint[]{WarRotation.Infuriate}) &&
            Ogcds(St(infuriate:true,beast:50)).SequenceEqual(new uint[]{WarRotation.Infuriate}) &&
            Ogcds(St(infuriate:true,beast:51)).Length==0 &&
            Ogcds(St(level:49,infuriate:true,beast:0)).Length==0,
            "WAR Infuriate only at level 50+ when fifty gauge can be added without overcapping");
        check(Ogcds(St(innerReleaseReady:true,surging:20)).SequenceEqual(new uint[]{WarRotation.InnerRelease}) &&
            Ogcds(St(innerReleaseReady:true,surging:0)).Length==0 &&
            Ogcds(St(innerReleaseReady:true,innerRelease:true,surging:20)).Length==0 &&
            Ogcds(St(level:69,innerReleaseReady:true,surging:20)).Length==0,
            "WAR holds Inner Release for active Surging Tempest and never reopens it while active");
        check(Ogcds(St(upheaval:true)).SequenceEqual(new uint[]{WarRotation.Upheaval}) &&
            Ogcds(St(level:63,upheaval:true)).Length==0 &&
            Ogcds(St(onslaught:true)).SequenceEqual(new uint[]{WarRotation.Onslaught}) &&
            Ogcds(St(level:61,onslaught:true)).Length==0,
            "WAR Upheaval and Onslaught unlock at 64 and 62 and respect readiness");
        check(Ogcds(St(infuriate:true,innerReleaseReady:true,upheaval:true,onslaught:true,surging:30,beast:50))
                .SequenceEqual(new uint[]{WarRotation.Infuriate,WarRotation.InnerRelease,WarRotation.Upheaval,WarRotation.Onslaught}),
            "WAR oGCD priority spends Infuriate into Inner Release, then Upheaval and Onslaught");
        check(Ogcds(St(infuriate:true,innerRelease:true,surging:30,beast:50)).Contains(WarRotation.Infuriate),
            "WAR may add fifty gauge during Inner Release when doing so cannot overcap");

        var allowed=new HashSet<uint>{WarRotation.Infuriate,WarRotation.InnerRelease,WarRotation.Upheaval,WarRotation.Onslaught};
        foreach(int level in new[]{1,34,35,45,50,53,54,59,60,62,64,69,70,71,80,90,100})
        foreach(bool area in new[]{false,true})
            check(Ogcds(St(area:area,level:level,beast:50,surging:30,infuriate:true,upheaval:true,onslaught:true,innerReleaseReady:true))
                .All(allowed.Contains),
                $"WAR offline rotation excludes defensive and post-70 actions (area={area}, level={level})");
        check(WarRotation.IsOffGlobal(WarRotation.Infuriate) && WarRotation.IsOffGlobal(WarRotation.InnerRelease) &&
            WarRotation.IsOffGlobal(WarRotation.Upheaval) && WarRotation.IsOffGlobal(WarRotation.Onslaught) &&
            !WarRotation.IsOffGlobal(WarRotation.FellCleave) && !WarRotation.IsOffGlobal(WarRotation.Overpower) &&
            !WarRotation.IsOffGlobal(25753) && !WarRotation.IsOffGlobal(25754),
            "WAR weave gate accepts only its four level-70 offensive oGCDs");
        check(WarRotation.CanWeave(WarRotation.Infuriate,0.7f,0) &&
            !WarRotation.CanWeave(WarRotation.Infuriate,0.69f,0) &&
            !WarRotation.CanWeave(WarRotation.Infuriate,2.0f,2) &&
            WarRotation.CanWeave(WarRotation.Upheaval,1.3f,1) &&
            !WarRotation.CanWeave(WarRotation.Upheaval,1.29f,1) &&
            !WarRotation.CanWeave(WarRotation.FellCleave,2.0f,0) &&
            WarRotation.CanUseWeaponskill(false,0) &&
            !WarRotation.CanUseWeaponskill(true,2.0f) &&
            WarRotation.CanUseWeaponskill(true,0.04f) &&
            !WarRotation.CanUseWeaponskill(true,0.06f),
            "WAR weave window and weaponskill readiness boundaries");

        Console.WriteLine("Warrior level-70 Surging Tempest, Eye/Path choice, Beast spend, Inner Release, Infuriate and weave timing passed.");
    }
}
