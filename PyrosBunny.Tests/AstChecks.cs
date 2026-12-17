using PyrosBunny.Core;

internal static class AstChecks
{
    public static void Run(Action<bool,string> check)
    {
        static AstState St(bool area=false,int level=70,float dot=30,bool dpsCard=false,
            bool draw=false,bool play=false,bool lord=false,bool div=false,
            bool star=false,bool detonate=false) =>
            new(area,level,dot,dpsCard,draw,play,lord,div,star,detonate);
        static uint Gcd(AstState s)=>AstRotation.Weaponskill(s);
        static uint[] Ogcds(AstState s)=>AstRotation.OffGlobals(s).ToArray();

        check(AstRotation.MaxLevel==70 && AstRotation.RefreshAt==4.0f &&
            AstRotation.CombustStatus==838 && AstRotation.CombustIIStatus==843 &&
            AstRotation.EarthlyDominanceStatus==1224 && AstRotation.GiantDominanceStatus==1248,
            "AST level-70 constants, DoT statuses and star phase statuses");
        check(Gcd(St(dot:4.01f))==7442 && Gcd(St(dot:30))==7442 && Gcd(St(dot:0))==3608,
            "AST safe DoT timer uses Malefic II until Combust II is due");
        check(Gcd(St(dot:4.0f))==3608 && Gcd(St(dot:3.9f))==3608,
            "AST applies or refreshes Combust II at the four-second boundary");
        check(Gcd(St(level:100,dot:0))==3608 && Gcd(St(level:100,dot:30))==7442 &&
            Gcd(St(level:3,dot:0))==3596 && Gcd(St(level:3,dot:30))==3596,
            "AST native levels above 70 are capped and Combust unlocks at level four");
        check(Gcd(St(level:4,dot:0))==3599 && Gcd(St(level:4,dot:30))==3596 &&
            Gcd(St(level:45,dot:0))==3599 && Gcd(St(level:46,dot:0))==3608 &&
            Gcd(St(level:46,dot:30))==3596,
            "AST Combust and Combust II level progression");
        check(Gcd(St(level:53,dot:30))==3596 && Gcd(St(level:54,dot:30))==3598 &&
            Gcd(St(level:63,dot:30))==3598 && Gcd(St(level:64,dot:30))==7442 &&
            Gcd(St(level:70,dot:30))==7442,
            "AST Malefic, Malefic II and Malefic III level progression");

        check(Gcd(St(area:true,level:44,dot:0))==3599 &&
            Gcd(St(area:true,level:44,dot:30))==3596 &&
            Gcd(St(area:true,level:45,dot:0))==3615 &&
            Gcd(St(area:true,level:45,dot:30))==3615 &&
            Gcd(St(area:true,level:70,dot:0))==3615 &&
            Gcd(St(area:true,level:100,dot:30))==3615,
            "AST at three or more targets uses Gravity without maintaining a single-target DoT");

        check(Ogcds(St()).Length==0 &&
            Ogcds(St(div:true,play:true,dpsCard:true,lord:true,draw:true,star:true,detonate:true))
                .SequenceEqual(new uint[]{16552u,37019u,37022u,37017u,7439u,8324u}),
            "AST ready offensive cooldowns are offered in priority order");
        check(Ogcds(St(level:49,div:true,draw:true,play:true,dpsCard:true))
                .SequenceEqual(new uint[]{37019u,37017u}) &&
            Ogcds(St(level:30,draw:true,star:true,detonate:true)).SequenceEqual(new uint[]{37017u}),
            "AST Divination, star and draw level gates");
        check(Ogcds(St(play:true)).Length==0 &&
            Ogcds(St(play:true,lord:true,dpsCard:true)).SequenceEqual(new uint[]{37019u,37022u}) &&
            Ogcds(St(lord:true,level:69)).Length==0 &&
            Ogcds(St(lord:true,level:100)).SequenceEqual(new uint[]{37022u}),
            "AST Play I needs a damaging card and Minor Arcana needs Lord of Crowns");
        check(Ogcds(St(dpsCard:true,draw:true,play:true,lord:true,div:true,star:true,detonate:true))
                .SequenceEqual(new uint[]{16552u,37019u,37022u,37017u,7439u,8324u}),
            "AST Astral and Umbral damage-card booleans keep the same DPS action policy");
        check(Ogcds(St(area:true,div:true,play:true,dpsCard:true,lord:true,draw:true,star:true,detonate:true))
                .SequenceEqual(new uint[]{16552u,37019u,37022u,37017u,7439u,8324u}),
            "AST offensive oGCD policy is retained in packs");

        var allowed=new HashSet<uint>
        {
            3596,3598,3599,3608,3615,7442,16552,37017,37019,37022,7439,8324
        };
        var utility=new HashSet<uint>
        {
            3594,3595,3600,3601,3603,3606,3610,3612,3613,3614,
            37018,37020,37021,37023,37024,37025,37026,37027,37028,7444,7445
        };
        foreach(bool area in new[]{false,true})
        foreach(float dot in new[]{0f,4f,4.01f,30f})
        foreach(int level in new[]{1,3,4,29,30,45,46,49,50,53,54,62,63,64,69,70,71,80,90,96,100})
        foreach(bool ready in new[]{false,true})
        {
            var state=St(area:area,level:level,dot:dot,dpsCard:ready,draw:ready,play:ready,
                lord:ready,div:ready,star:ready,detonate:ready);
            var actions=new List<uint>{Gcd(state)};
            actions.AddRange(Ogcds(state));
            check(actions.All(id=>allowed.Contains(id)),
                $"AST level-70 policy requests only its DPS kit (area={area}, dot={dot}, level={level}, ready={ready})");
            check(actions.All(id=>!utility.Contains(id)),
                $"AST DPS policy excludes healing, mitigation, resurrection and utility cards (area={area}, dot={dot}, level={level}, ready={ready})");
        }

        check(AstRotation.CanWeave(37017,0.8f,0) && !AstRotation.CanWeave(37017,0.79f,0) &&
            !AstRotation.CanWeave(37017,2.0f,2) && !AstRotation.CanWeave(37017,0,0),
            "AST first weave window and per-GCD weave budget");
        check(AstRotation.CanWeave(37018,1.3f,1) && !AstRotation.CanWeave(37018,1.29f,1) &&
            AstRotation.CanWeave(37023,1.3f,1) && AstRotation.CanWeave(37026,1.3f,1) &&
            AstRotation.CanWeave(7444,1.3f,1) && AstRotation.CanWeave(8324,1.3f,1),
            "AST second weave accepts both DPS cards, Lord and Stellar Detonation with enough tail");
        check(AstRotation.CanWeave(16552,1.3f,1) && AstRotation.CanWeave(7439,1.3f,1) &&
            !AstRotation.CanWeave(37020,2.0f,0) && !AstRotation.CanWeave(37021,2.0f,0) &&
            !AstRotation.CanWeave(37024,2.0f,0) && !AstRotation.CanWeave(7445,2.0f,0) &&
            !AstRotation.CanWeave(7442,2.0f,0) && !AstRotation.CanWeave(3594,2.5f,0) &&
            !AstRotation.CanWeave(999,2.0f,0),
            "AST weave gate accepts only offensive oGCDs and never GCDs or utility actions");
        check(AstRotation.CanUseWeaponskill(false,0) && !AstRotation.CanUseWeaponskill(true,2.0f) &&
            AstRotation.CanUseWeaponskill(true,0.04f) && !AstRotation.CanUseWeaponskill(true,0.06f),
            "AST GCD ready boundary");
        check(AstRotation.CanUseOnSingleTarget(7444) && !AstRotation.CanUseOnSingleTarget(7445) &&
            !AstRotation.CanUseOnSingleTarget(37022) && !AstRotation.CanUseOnSingleTarget(3615),
            "AST splash single-target exception is limited to Lord of Crowns");

        Console.WriteLine("Astrologian level-70 Combust II, Malefic III, Gravity, Draw, Play I, Minor Arcana, Divination, Earthly Star, Stellar Detonation and weave timing passed.");
    }
}
