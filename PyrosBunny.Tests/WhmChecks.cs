using PyrosBunny.Core;

internal static class WhmChecks
{
    public static void Run(Action<bool,string> check)
    {
        static WhmState St(bool area=false,int level=70,float dot=30,float assize=0,float presence=0) =>
            new(area,level,dot,assize,presence);
        static uint Gcd(WhmState s)=>WhmRotation.Weaponskill(s);
        static uint[] Ogcds(WhmState s)=>WhmRotation.OffGlobals(s).ToArray();

        check(WhmRotation.MaxLevel==70,"WHM level-70 bunny cap is 70");
        check(WhmRotation.RefreshAt==4.0f && Gcd(St(dot:4.01f))==7431,
            "WHM safe DoT timer keeps level-70 Stone IV");
        check(Gcd(St(dot:4.0f))==132 && Gcd(St(dot:0))==132,
            "WHM refreshes Aero II at the four-second boundary");
        check(Gcd(St(level:100,dot:4.0f))==132 && Gcd(St(level:100,dot:30))==7431,
            "WHM native level above 70 is clamped to Aero II and Stone IV");
        check(Gcd(St(level:4,dot:0))==121 && Gcd(St(level:3,dot:0))==119,
            "WHM low-level Aero respects the level-four gate");
        check(Gcd(St(level:45,dot:0))==121 && Gcd(St(level:46,dot:0))==132 &&
            Gcd(St(level:70,dot:0))==132,"WHM at level 46-70 uses Aero II, never Dia");
        check(Gcd(St(level:1,dot:30))==119 && Gcd(St(level:17,dot:30))==119 &&
            Gcd(St(level:18,dot:30))==127 && Gcd(St(level:53,dot:30))==127,
            "WHM Stone and Stone II level progression");
        check(Gcd(St(level:54,dot:30))==3568 && Gcd(St(level:63,dot:30))==3568 &&
            Gcd(St(level:64,dot:30))==7431 && Gcd(St(level:70,dot:30))==7431,
            "WHM Stone III and Stone IV level progression");

        check(Gcd(St(area:true))==139 && Gcd(St(area:true,level:70))==139 &&
            Gcd(St(area:true,level:100))==139 && Gcd(St(area:true,level:45))==139,
            "WHM level-70 AoE uses Holy, not Holy III");
        check(Gcd(St(area:true,level:44,dot:30))==127 &&
            Gcd(St(area:true,level:17,dot:30))==119,
            "WHM below Holy falls back to single-target filler");
        check(Gcd(St(area:true,dot:30))==139 &&
            Gcd(St(area:true,dot:0))==132 &&
            Gcd(St(area:true,dot:4.01f))==139,
            "WHM pack refreshes an expiring DoT first and otherwise casts Holy");

        var forbidden=new HashSet<uint>{16532,16533,16534,16535,25859,25860,25861,25862,37009};
        foreach(bool area in new[]{false,true})
        foreach(float dot in new[]{0f,4f,4.01f,30f})
        foreach(int level in new[]{1,18,45,46,54,64,70,71,72,74,82,92,100})
            check(!forbidden.Contains(Gcd(St(area:area,level:level,dot:dot))),
                $"WHM level-70 kit excludes post-70 spell IDs (area={area}, dot={dot}, reported level={level})");

        check(Ogcds(St(level:29)).Length==0 && Ogcds(St(level:30)).SequenceEqual(new uint[]{136u}),
            "WHM Presence of Mind unlocks at level 30");
        check(Ogcds(St(level:55)).SequenceEqual(new uint[]{136u}),
            "WHM does not request Assize below level 56");
        check(Ogcds(St()).SequenceEqual(new uint[]{3571u,136u}) &&
            Ogcds(St(level:100)).SequenceEqual(new uint[]{3571u,136u}),
            "WHM ready level-70 oGCDs cast Assize then Presence of Mind, even if native level is higher");
        check(Ogcds(St(assize:10,presence:0)).SequenceEqual(new uint[]{136u}) &&
            Ogcds(St(assize:0,presence:10)).SequenceEqual(new uint[]{3571u}) &&
            Ogcds(St(assize:10,presence:10)).Length==0,
            "WHM suppresses oGCDs that are still on cooldown");
        check(Ogcds(St()).All(id=>id is 3571 or 136),
            "WHM offline rotation contains no healing, mitigation or resurrection actions");

        check(WhmRotation.CanWeave(3571,0.8f,0) && !WhmRotation.CanWeave(3571,0.79f,0) &&
            !WhmRotation.CanWeave(3571,2.0f,2) && !WhmRotation.CanWeave(3571,0,0),
            "WHM first weave window and per-GCD weave budget");
        check(WhmRotation.CanWeave(136,1.3f,1) && !WhmRotation.CanWeave(136,1.29f,1),
            "WHM second weave needs enough GCD tail");
        check(!WhmRotation.CanWeave(7431,2.0f,0) && !WhmRotation.CanWeave(132,2.0f,0) &&
            !WhmRotation.CanWeave(999,2.0f,0),
            "WHM weave gate accepts only its two offensive oGCDs");
        check(WhmRotation.CanUseWeaponskill(false,0) && !WhmRotation.CanUseWeaponskill(true,2.0f) &&
            WhmRotation.CanUseWeaponskill(true,0.04f) && !WhmRotation.CanUseWeaponskill(true,0.06f),
            "WHM GCD ready boundary");
        check(WhmRotation.CanUseOnSingleTarget(3571) && !WhmRotation.CanUseOnSingleTarget(139) &&
            !WhmRotation.CanUseOnSingleTarget(132) && !WhmRotation.CanUseOnSingleTarget(7431) &&
            !WhmRotation.CanUseOnSingleTarget(16535) && !WhmRotation.CanUseOnSingleTarget(37009) &&
            !WhmRotation.CanUseOnSingleTarget(25860),
            "WHM level-70 single-target gate allows only Assize among splash spells");

        Console.WriteLine("White Mage level-70 Aero II, Stone IV, Holy, Assize, Presence of Mind and weave timing passed.");
    }
}
