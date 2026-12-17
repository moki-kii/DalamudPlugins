using PyrosBunny.Core;

internal static class PldChecks
{
    public static void Run(Action<bool,string> check)
    {
        static PldState St(int level=70,uint combo=0,int mana=10000,int req=0,bool divine=false,
            bool goring=false,bool fof=false,bool requiescat=false,bool circle=false,bool spirits=false,
            bool area=false) =>
            new(area,level,combo,mana,req,divine,goring,fof,requiescat,circle,spirits);
        static uint Gcd(PldState s)=>PldRotation.Weaponskill(s);
        static uint[] Ogcds(PldState s)=>PldRotation.OffGlobals(s).ToArray();

        check(PldRotation.MaxLevel==70,"PLD level-70 bunny cap is 70");
        check(Gcd(St())==PldRotation.FastBlade &&
            Gcd(St(combo:PldRotation.FastBlade))==PldRotation.RiotBlade &&
            Gcd(St(combo:PldRotation.RiotBlade))==PldRotation.RoyalAuthority &&
            Gcd(St(level:59,combo:PldRotation.RiotBlade))==PldRotation.RageOfHalone &&
            Gcd(St(level:25,combo:PldRotation.RiotBlade))==PldRotation.FastBlade &&
            Gcd(St(level:3,combo:PldRotation.FastBlade))==PldRotation.FastBlade,
            "PLD combo advances Fast Blade to Riot Blade to Royal Authority/Rage of Halone by level");
        check(Gcd(St(goring:true))==PldRotation.GoringBlade &&
            Gcd(St(goring:true,combo:PldRotation.RiotBlade))==PldRotation.GoringBlade &&
            Gcd(St(goring:true,level:53))==PldRotation.FastBlade &&
            Gcd(St(level:100,goring:true))==PldRotation.GoringBlade,
            "PLD uses Fight-or-Flight's Goring Blade Ready at 700 potency without losing the combo timer");
        check(Gcd(St(req:4))==PldRotation.HolySpirit &&
            Gcd(St(divine:true))==PldRotation.HolySpirit &&
            Gcd(St(req:1,mana:10000))==PldRotation.HolySpirit &&
            Gcd(St(req:4,mana:1999))==PldRotation.FastBlade &&
            Gcd(St(divine:true,mana:1999))==PldRotation.FastBlade &&
            Gcd(St(level:63,divine:true))==PldRotation.FastBlade &&
            Gcd(St(divine:false,req:0))==PldRotation.FastBlade,
            "PLD only spends instant Holy Spirit while Requiescat/Divine Might is active and enough MP is available");

        check(Ogcds(St()).Length==0 &&
            Ogcds(St(fof:true)).SequenceEqual(new uint[]{PldRotation.FightOrFlight}) &&
            Ogcds(St(level:1,fof:true)).Length==0 &&
            Ogcds(St(requiescat:true)).SequenceEqual(new uint[]{PldRotation.Requiescat}) &&
            Ogcds(St(requiescat:true,level:67)).Length==0,
            "PLD Fight or Flight and Requiescat oGCD gates");
        check(Ogcds(St(requiescat:true,req:1)).Length==0 &&
            Ogcds(St(requiescat:true,divine:true)).Length==0 &&
            Ogcds(St(circle:true)).SequenceEqual(new uint[]{PldRotation.CircleOfScorn}) &&
            Ogcds(St(circle:true,level:49)).Length==0 &&
            Ogcds(St(spirits:true)).SequenceEqual(new uint[]{PldRotation.SpiritsWithin}) &&
            Ogcds(St(spirits:true,level:59)).Length==0,
            "PLD holds Requiescat until prior stacks are spent and gates Circle of Scorn/Spirits Within");
        check(Ogcds(St(fof:true,requiescat:true,circle:true,spirits:true))
                .SequenceEqual(new uint[]{PldRotation.FightOrFlight,PldRotation.Requiescat,
                    PldRotation.CircleOfScorn,PldRotation.SpiritsWithin}) &&
            Ogcds(St(area:true,circle:true,spirits:true,requiescat:true))
                .SequenceEqual(new uint[]{PldRotation.Requiescat,PldRotation.CircleOfScorn,PldRotation.SpiritsWithin}),
            "PLD oGCD priority opens Fight or Flight, spends Requiescat, then Circle of Scorn and Spirits Within");
        check(Gcd(St(area:true,combo:PldRotation.FastBlade))==PldRotation.RiotBlade &&
            Gcd(St(area:true,goring:true))==PldRotation.GoringBlade,
            "PLD has no damaging area weaponskill at 70 so uses the strongest single-target weaponskills even in groups");

        var allowed=new HashSet<uint>{PldRotation.FightOrFlight,PldRotation.Requiescat,
            PldRotation.CircleOfScorn,PldRotation.SpiritsWithin};
        foreach(int level in new[]{1,4,25,26,49,50,53,54,59,60,63,64,67,68,69,70,71,80,90,100})
        foreach(bool area in new[]{false,true})
            check(Ogcds(St(level:level,area:area,fof:true,requiescat:true,circle:true,spirits:true))
                .All(allowed.Contains),
                $"PLD offline rotation excludes post-70 oGCD actions (area={area}, level={level})");
        foreach(int level in new[]{1,3,4,25,26,53,54,59,60,63,64,67,68,70,80,100})
        foreach(bool area in new[]{false,true})
            check(new[]{PldRotation.FastBlade,PldRotation.RiotBlade,PldRotation.RageOfHalone,
                PldRotation.RoyalAuthority,PldRotation.GoringBlade,PldRotation.HolySpirit}
                .Contains(Gcd(St(level:level,area:area,goring:true,req:4,divine:true))),
                $"PLD offline rotation stays inside its level-70 weaponskill/spell kit (area={area}, level={level})");
        check(PldRotation.IsOffGlobal(PldRotation.FightOrFlight) &&
            PldRotation.IsOffGlobal(PldRotation.Requiescat) &&
            PldRotation.IsOffGlobal(PldRotation.CircleOfScorn) &&
            PldRotation.IsOffGlobal(PldRotation.SpiritsWithin) &&
            !PldRotation.IsOffGlobal(PldRotation.HolySpirit) &&
            !PldRotation.IsOffGlobal(PldRotation.GoringBlade) &&
            !PldRotation.IsOffGlobal(16460) && !PldRotation.IsOffGlobal(25747),
            "PLD weave gate accepts only its four 70-level offensive oGCDs");
        check(PldRotation.CanWeave(PldRotation.FightOrFlight,0.7f,0) &&
            !PldRotation.CanWeave(PldRotation.FightOrFlight,0.69f,0) &&
            !PldRotation.CanWeave(PldRotation.CircleOfScorn,2.0f,2) &&
            PldRotation.CanWeave(PldRotation.SpiritsWithin,1.3f,1) &&
            !PldRotation.CanWeave(PldRotation.SpiritsWithin,1.29f,1) &&
            !PldRotation.CanWeave(PldRotation.HolySpirit,2.0f,0) &&
            PldRotation.CanUseWeaponskill(false,0) &&
            !PldRotation.CanUseWeaponskill(true,2.0f) &&
            PldRotation.CanUseWeaponskill(true,0.04f) &&
            !PldRotation.CanUseWeaponskill(true,0.06f),
            "PLD weave window and weaponskill readiness boundaries");

        Console.WriteLine("Paladin level-70 combo, Goring Blade Ready, Divine Might, Requiescat, oGCD priority and weave timing passed.");
    }
}
