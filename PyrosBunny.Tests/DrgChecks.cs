using PyrosBunny.Core;

internal static class DrgChecks
{
    public static void Run(Action<bool,string> check)
    {
        static DrgState St(bool area=false,int level=70,uint combo=0,float surge=0,float dot=0,
            bool lotd=false,bool nastrond=false,bool life=false,float lance=0,float litany=0) =>
            new(area,level,combo,surge,dot,lotd,nastrond,life,lance,litany);
        static uint Gcd(DrgState s)=>DrgRotation.Weaponskill(s);
        static uint[] Ogcds(DrgState s)=>DrgRotation.OffGlobals(s).ToArray();

        check(DrgRotation.MaxLevel==70,"DRG level-70 bunny cap is 70");
        check(Gcd(St())==75,"DRG level-70 opener starts True Thrust");
        check(Gcd(St(combo:75))==87,"DRG missing Power Surge takes Disembowel");
        check(Gcd(St(combo:75,surge:20,dot:0))==87,"DRG missing Chaos Thrust DoT takes Disembowel branch");
        check(Gcd(St(combo:87))==88,"DRG level 70 Disembowel leads to Chaos Thrust");
        check(Gcd(St(combo:88))==3556,"DRG Chaos Thrust leads to Wheeling Thrust");
        check(Gcd(St(combo:3556))==36952,"DRG Wheeling Thrust leads to Drakesbane at level 70");
        check(Gcd(St(combo:36952))==75,"DRG Drakesbane restarts combo");

        check(Gcd(St(combo:75,surge:20,dot:15))==78,"DRG refreshed buffs take Vorpal Thrust");
        check(Gcd(St(combo:78))==84,"DRG level 70 Vorpal leads to Full Thrust");
        check(Gcd(St(combo:84))==3554,"DRG Full Thrust leads to Fang and Claw");
        check(Gcd(St(combo:3554))==36952,"DRG Fang and Claw leads to Drakesbane");
        check(Gcd(St(combo:75,surge:9,dot:9))==78 && Gcd(St(combo:75,surge:8,dot:15))==87 &&
            Gcd(St(combo:75,surge:20,dot:8))==87,"DRG buff refresh thresholds use the <=8 second boundary");

        check(Gcd(St(level:100,combo:75,surge:20,dot:20))==78 &&
            Gcd(St(level:100,combo:78))==84 && Gcd(St(level:100,combo:87))==88 &&
            Gcd(St(level:100,combo:88))==3556 && Gcd(St(level:100,combo:3554))==36952,
            "DRG native level above 70 is clamped to the level-70 combo kit");

        check(Gcd(St(level:60,combo:0))==75 && Gcd(St(level:60,combo:75))==87 &&
            Gcd(St(level:60,combo:87))==88 && Gcd(St(level:60,combo:88))==3556 &&
            Gcd(St(level:60,combo:3556))==75 && Gcd(St(level:60,combo:84))==3554 &&
            Gcd(St(level:60,combo:3554))==75,"DRG below 64 stops before Drakesbane");
        check(Gcd(St(level:50,combo:88))==75 && Gcd(St(level:50,combo:84))==75,
            "DRG level 50 stops after three-step combos");
        check(Gcd(St(level:1))==75 && Gcd(St(level:0))==0,"DRG low-level fallback and invalid level");

        check(Gcd(St(area:true))==86 && Gcd(St(area:true,combo:86))==7397 &&
            Gcd(St(area:true,combo:7397))==86 &&
            Gcd(St(area:true,level:100,combo:7397))==86,
            "DRG level-70 AoE alternates Doom Spike and Sonic Thrust without Coerthan Torment");
        check(Gcd(St(area:true,level:62,combo:86))==7397 &&
            Gcd(St(area:true,level:61,combo:86))==86 &&
            Gcd(St(area:true,level:45,combo:86))==86 && Gcd(St(area:true,level:39))==0,
            "DRG AoE respects level gates below 70");

        var quiet=Ogcds(St(combo:78));
        check(quiet.Take(3).SequenceEqual(new uint[]{85u,3557u,3555u}),
            "DRG level-70 buffs then Geirskogul open burst");
        check(quiet.SequenceEqual(new uint[]{85u,3557u,3555u,83u,92u,96}),
            "DRG level-70 quiet oGCD order uses Jump and Dragonfire Dive, not post-70 upgrades");
        check(Ogcds(St(level:100,combo:78)).SequenceEqual(quiet),
            "DRG post-70 native level does not introduce post-70 oGCDs");
        check(!Ogcds(St(combo:0)).Contains(83u),"DRG does not spend Life Surge on True Thrust");
        check(Ogcds(St(combo:78)).Contains(83u) && Ogcds(St(combo:87)).Contains(83u) &&
            Ogcds(St(combo:3556)).Contains(83u),"DRG Life Surge is spent before Full Thrust, Chaos Thrust and Drakesbane");
        check(!Ogcds(St(combo:84)).Contains(83u),"DRG does not spend Life Surge before a non-boosted Fang and Claw");
        check(!Ogcds(St(combo:78,life:true)).Contains(83u),"DRG does not overwrite an active Life Surge");
        check(!Ogcds(St(combo:78,level:5)).Contains(83u),"DRG Life Surge respects level");
        check(!Ogcds(St(lance:15,litany:18)).Contains(85u) &&
            !Ogcds(St(lance:15,litany:18)).Contains(3557u),"DRG does not recast active buffs");

        var burst=Ogcds(St(lotd:true,nastrond:true));
        check(!burst.Contains(3555u) && burst.Contains(7400u),
            "DRG spends ready Nastrond inside Life of the Dragon and does not reopen it");
        check(Array.IndexOf(burst,7400u)<Array.IndexOf(burst,92u) &&
            Array.IndexOf(burst,92u)<Array.IndexOf(burst,96u),
            "DRG Nastrond is tried before Jump and Dragonfire Dive");
        check(!Ogcds(St(nastrond:true)).Contains(7400u),
            "DRG never spends stale Nastrond outside Life of the Dragon");
        check(!Ogcds(St(lotd:true)).Contains(7400u),
            "DRG gates Nastrond on its ready status");
        var forbidden=new HashSet<uint>{16477,16478,16479,16480,25770,25771,25772,25773,36953,36954,36955,36956,7399};
        check(!Ogcds(St(level:100,combo:78,lotd:true,nastrond:true)).Any(forbidden.Contains),
            "DRG level-70 oGCD list excludes all post-70 action IDs");
        foreach(uint combo in new uint[]{0,75,78,84,87,88,3554,3556,36952})
            check(!forbidden.Contains(Gcd(St(level:100,combo:combo))),
                $"DRG level-70 GCD for combo {combo} excludes post-70 action IDs");

        check(DrgRotation.CanWeave(92,2.2f,0) && !DrgRotation.CanWeave(92,2.2f,2) &&
            !DrgRotation.CanWeave(92,0.5f,0),"DRG first weave timing and budget");
        check(DrgRotation.CanWeave(92,1.3f,1) && !DrgRotation.CanWeave(92,1.29f,1),
            "DRG second weave requires tail of GCD");
        check(DrgRotation.CanUseWeaponskill(false,0) && !DrgRotation.CanUseWeaponskill(true,2.0f) &&
            DrgRotation.CanUseWeaponskill(true,0.04f) && !DrgRotation.CanUseWeaponskill(true,0.06f),
            "DRG GCD ready boundary");

        Console.WriteLine("Dragoon level-70 single-target combos, AoE, buffs, LotD, Life Surge and weave timing passed.");
    }
}
