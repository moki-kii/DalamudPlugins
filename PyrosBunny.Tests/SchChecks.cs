using PyrosBunny.Core;

internal static class SchChecks
{
    public static void Run(Action<bool,string> check)
    {
        static SchState St(bool area=false,int level=70,float dot=30,int aether=0,
            bool aetherReady=true,bool drainReady=true,bool chainReady=true) =>
            new(area,level,dot,aether,aetherReady,drainReady,chainReady);
        static uint Gcd(SchState s)=>SchRotation.Weaponskill(s);
        static uint[] Ogcds(SchState s)=>SchRotation.OffGlobals(s).ToArray();

        check(SchRotation.MaxLevel==70 && SchRotation.RefreshAt==4.0f &&
            SchRotation.BioIIStatus==189,"SCH level-70 cap and Bio II status constants");
        check(Gcd(St(dot:4.01f))==7435 && Gcd(St(dot:30))==7435,
            "SCH safe DoT timer fills with level-70 Broil II");
        check(Gcd(St(dot:4.0f))==17865 && Gcd(St(dot:0))==17865,
            "SCH applies or refreshes Bio II at the four-second boundary");
        check(Gcd(St(level:100,dot:0))==17865 && Gcd(St(level:100,dot:30))==7435,
            "SCH native level above 70 is clamped to Bio II and Broil II");
        check(Gcd(St(level:1,dot:0))==17869 && Gcd(St(level:25,dot:0))==17864 &&
            Gcd(St(level:2,dot:0))==17864 && Gcd(St(level:2,dot:30))==17869,
            "SCH Bio and Ruin level gates");
        check(Gcd(St(level:26,dot:0))==17865 && Gcd(St(level:53,dot:0))==17865 &&
            Gcd(St(level:26,dot:30))==17869 && Gcd(St(level:37,dot:30))==17869 &&
            Gcd(St(level:38,dot:30))==17870 && Gcd(St(level:53,dot:30))==17870,
            "SCH Bio II and lower-level filler progression");
        check(Gcd(St(level:54,dot:30))==3584 && Gcd(St(level:63,dot:30))==3584 &&
            Gcd(St(level:64,dot:30))==7435 && Gcd(St(level:70,dot:30))==7435,
            "SCH Broil and Broil II level progression");

        check(Gcd(St(area:true,level:45,dot:30))==17870 &&
            Gcd(St(area:true,level:46,dot:30))==16539 &&
            Gcd(St(area:true,level:70))==16539 && Gcd(St(area:true,level:100))==16539,
            "SCH level-70 pack uses Art of War, not Art of War II");
        check(Gcd(St(area:true,dot:0))==16539 && Gcd(St(area:true,dot:4))==16539 &&
            Gcd(St(area:true,dot:30))==16539,
            "SCH at three or more targets uses Art of War without spending GCDs on Bio II");
        check(Gcd(St(area:true,level:25,dot:0))==17864 &&
            Gcd(St(area:true,level:25,dot:30))==17869 &&
            Gcd(St(area:true,level:45,dot:0))==17865,
            "SCH below Art of War maintains Bio II then falls back to filler");

        var forbidden=new HashSet<uint>
        {
            16540,16541,16542,16543,16545,25865,37012,7426,3579,16537,16538,16544,
            7437,3587,16536,7434,185,186,190,3585,3586
        };
        foreach(bool area in new[]{false,true})
        foreach(float dot in new[]{0f,4f,4.01f,30f})
        foreach(int level in new[]{1,18,26,38,45,46,54,64,66,70,71,72,74,80,82,90,100})
        {
            var state=St(area:area,level:level,dot:dot);
            var actions=new List<uint>{Gcd(state)};
            actions.AddRange(Ogcds(state));
            check(actions.All(id=>!forbidden.Contains(id)),
                $"SCH level-70 kit excludes post-70 and non-DPS actions (area={area}, dot={dot}, level={level})");
        }

        check(Ogcds(St(level:44)).Length==0 && Ogcds(St(level:45)).SequenceEqual(new uint[]{166u}),
            "SCH Aetherflow unlocks at level 45");
        check(Ogcds(St(level:65,aether:1,chainReady:true)).SequenceEqual(new uint[]{167u}) &&
            Ogcds(St(level:66,aether:1,chainReady:true)).SequenceEqual(new uint[]{7436u,167u}),
            "SCH Chain Stratagem unlocks at level 66 and precedes Energy Drain");
        check(Ogcds(St()).SequenceEqual(new uint[]{7436u,166u}) &&
            Ogcds(St(level:100)).SequenceEqual(new uint[]{7436u,166u}),
            "SCH at level 70 opens with Chain Stratagem and Aetherflow when stacks are empty");
        check(Ogcds(St(chainReady:false)).SequenceEqual(new uint[]{166u}) &&
            Ogcds(St(aetherReady:false)).SequenceEqual(new uint[]{7436u}) &&
            Ogcds(St(aetherReady:false,chainReady:false)).Length==0,
            "SCH suppresses oGCDs that are still on cooldown");
        check(Ogcds(St(aether:1)).SequenceEqual(new uint[]{7436u,167u}) &&
            Ogcds(St(aether:3)).SequenceEqual(new uint[]{7436u,167u}) &&
            Ogcds(St(aether:1,chainReady:false)).SequenceEqual(new uint[]{167u}),
            "SCH spends Aetherflow on Energy Drain instead of overwriting a stack");
        check(Ogcds(St(aether:1,aetherReady:true,drainReady:false,chainReady:false)).Length==0 &&
            Ogcds(St(aether:1,drainReady:false,chainReady:false)).Length==0 &&
            Ogcds(St(aether:0,drainReady:false,chainReady:false)).SequenceEqual(new uint[]{166u}),
            "SCH does not overwrite stacks and still restores Aetherflow after it is empty");
        check(Ogcds(St(area:true,aether:2,chainReady:false)).SequenceEqual(new uint[]{167u}),
            "SCH uses Energy Drain for spare stacks in a pack as well");
        check(Ogcds(St()).All(id=>id is 7436 or 166 or 167) &&
            Ogcds(St(aether:2,level:70)).All(id=>id is 7436 or 166 or 167),
            "SCH oGCD policy contains no healing, mitigation or resurrection actions");

        check(SchRotation.CanWeave(166,0.8f,0) && !SchRotation.CanWeave(166,0.79f,0) &&
            !SchRotation.CanWeave(166,2.0f,2) && !SchRotation.CanWeave(166,0,0),
            "SCH first weave window and per-GCD weave budget");
        check(SchRotation.CanWeave(167,1.3f,1) && !SchRotation.CanWeave(167,1.29f,1) &&
            SchRotation.CanWeave(7436,1.3f,1),
            "SCH second weave needs enough GCD tail");
        check(!SchRotation.CanWeave(7435,2.0f,0) && !SchRotation.CanWeave(17865,2.5f,0) &&
            !SchRotation.CanWeave(16539,2.5f,0) && !SchRotation.CanWeave(999,2.0f,0),
            "SCH weave gate accepts only its three offensive oGCDs");
        check(SchRotation.CanUseWeaponskill(false,0) && !SchRotation.CanUseWeaponskill(true,2.0f) &&
            SchRotation.CanUseWeaponskill(true,0.04f) && !SchRotation.CanUseWeaponskill(true,0.06f),
            "SCH GCD ready boundary");

        Console.WriteLine("Scholar level-70 Bio II, Broil II, Art of War, Chain Stratagem, Aetherflow, Energy Drain and weave timing passed.");
    }
}
