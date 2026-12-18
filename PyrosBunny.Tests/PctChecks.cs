using PyrosBunny.Core;

internal static class PctChecks
{
    public static void Run(Action<bool,string> check)
    {
        static PctState St(bool area=false,int level=70,int gauge=0,bool creature=false,
            bool weapon=false,bool landscape=false,bool portrait=false,bool Aetherhues=false,
            bool AetherhuesII=false,int sub=0,int hammer=0,bool living=false,bool striking=false,
            bool starry=false,bool subReady=false,bool mog=false) =>
            new(area,level,gauge,creature,weapon,landscape,portrait,Aetherhues,AetherhuesII,sub,hammer,
                living,striking,starry,subReady,mog);
        static uint Gcd(PctState s)=>PctRotation.Weaponskill(s);
        static uint[] Off(PctState s)=>PctRotation.OffGlobals(s).ToArray();

        check(Off(St(subReady:true) with {FreePalette=true}).Contains(PctRotation.SubtractivePalette) &&
            PctRotation.Weaponskill(St(starry:true,living:true,striking:true),false)==PctRotation.FireInRed,
            "PCT uses free palette and interleaves damage between motifs");
        check(PctRotation.MaxLevel==70 && PctRotation.FireInRed==34650 &&
            PctRotation.AeroInGreen==34651 && PctRotation.WaterInBlue==34652 &&
            PctRotation.BlizzardInCyan==34653 && PctRotation.StoneInYellow==34654 &&
            PctRotation.ThunderInMagenta==34655 && PctRotation.FireIIinRed==34656 &&
            PctRotation.AeroIIinGreen==34657 && PctRotation.WaterIIinBlue==34658 &&
            PctRotation.BlizzardIIinCyan==34659 && PctRotation.StoneIIinYellow==34660 &&
            PctRotation.ThunderIIinMagenta==34661 && PctRotation.CreatureMotif==34689 &&
            PctRotation.WeaponMotif==34690 && PctRotation.LandscapeMotif==34691 &&
            PctRotation.PomMuse==34670 && PctRotation.WingedMuse==34671 &&
            PctRotation.StrikingMuse==34674 && PctRotation.StarryMuse==34675 &&
            PctRotation.MogOfTheAges==34676 && PctRotation.HammerStamp==34678 &&
            PctRotation.SubtractivePalette==34683 &&
            PctRotation.SubtractivePaletteStatus==3674 &&
            PctRotation.AetherhuesStatus==3675 && PctRotation.AetherhuesIIStatus==3676 &&
            PctRotation.HammerTimeStatus==3680,
            "PCT level-70 action IDs, statuses and cap");

        uint[] gcdKit =
        [
            PctRotation.FireInRed,PctRotation.AeroInGreen,PctRotation.WaterInBlue,
            PctRotation.BlizzardInCyan,PctRotation.StoneInYellow,PctRotation.ThunderInMagenta,
            PctRotation.FireIIinRed,PctRotation.AeroIIinGreen,PctRotation.WaterIIinBlue,
            PctRotation.BlizzardIIinCyan,PctRotation.StoneIIinYellow,PctRotation.ThunderIIinMagenta,
            PctRotation.CreatureMotif,PctRotation.WeaponMotif,PctRotation.LandscapeMotif,
            PctRotation.HammerStamp
        ];
        uint[] ogcdKit =
        [
            PctRotation.StarryMuse,PctRotation.SubtractivePalette,PctRotation.MogOfTheAges,
            PctRotation.LivingMuse,PctRotation.PomMuse,PctRotation.WingedMuse,
            PctRotation.StrikingMuse,PctRotation.SteelMuse,PctRotation.ScenicMuse
        ];
        uint[] forbidden = [34662,34663,34679,34680,34681,34682,34686,34688,34672,34677,34666,34667];
        check(gcdKit.All(PctRotation.IsGcdAction) &&
            ogcdKit.All(PctRotation.IsOffGlobal) &&
            gcdKit.All(a=>!PctRotation.IsOffGlobal(a)) &&
            ogcdKit.All(a=>!PctRotation.IsGcdAction(a)) &&
            forbidden.All(a=>!PctRotation.IsGcdAction(a) && !PctRotation.IsOffGlobal(a)),
            "PCT separates GCDs from oGCDs and excludes utility and post-70 actions");
        check(PctRotation.CanUseOnSingleTarget(PctRotation.PomMuse) &&
            PctRotation.CanUseOnSingleTarget(PctRotation.WingedMuse) &&
            PctRotation.CanUseOnSingleTarget(PctRotation.MogOfTheAges) &&
            PctRotation.CanUseOnSingleTarget(PctRotation.HammerStamp) &&
            !PctRotation.CanUseOnSingleTarget(PctRotation.LivingMuse) &&
            !PctRotation.CanUseOnSingleTarget(PctRotation.FireIIinRed) &&
            !PctRotation.CanUseOnSingleTarget(34677),
            "PCT permits only full-primary splash actions against a lone target");

        check(Gcd(St(level:0,living:true,striking:true,starry:true,portrait:true,mog:true,
                sub:3,subReady:true))==0 &&
            Off(St(level:0,living:true,striking:true,starry:true,portrait:true,mog:true,
                sub:3,subReady:true)).Length==0 &&
            Gcd(St(level:1,living:true,striking:true,starry:true,portrait:true,mog:true,
                sub:3,subReady:true))==PctRotation.FireInRed &&
            Off(St(level:1,living:true,striking:true,starry:true,portrait:true,mog:true,
                sub:3,subReady:true)).Length==0,
            "PCT requests nothing below level one and never relies on level-100 buttons");

        // Opener and steady-state motif/Muse priorities.
        var opener=St(level:70,living:true,striking:true,starry:true);
        check(Gcd(opener)==PctRotation.LandscapeMotif && Off(opener).Length==0,
            "PCT opens by painting Landscape Motif before the Starry Muse buff");
        var starryReady=opener with { LandscapeMotifDrawn=true };
        check(Off(starryReady).SequenceEqual([PctRotation.StarryMuse]),
            "PCT weaves Starry Muse once Landscape Motif is painted and its recast is ready");
        var afterFirst=starryReady with { StarryMuseReady=false, LandscapeMotifDrawn=false,
            Aetherhues=false,AetherhuesII=false };
        check(Gcd(afterFirst)==PctRotation.CreatureMotif,
            "PCT paints a Creature Motif after the buff when a Living Muse charge is ready");
        var liveReady=afterFirst with { CreatureMotifDrawn=true };
        check(Off(liveReady).SequenceEqual([PctRotation.LivingMuse]),
            "PCT converts a drawn Creature Motif into its damaging Living Muse");
        var secondMuse=afterFirst with { MooglePortraitReady=true, MogReady=true };
        check(Off(secondMuse with { CreatureMotifDrawn=true })
                .SequenceEqual([PctRotation.MogOfTheAges,PctRotation.LivingMuse]),
            "PCT uses Moogle of the Ages before consuming the next Living Muse");
        var weaponStart=St(level:70,living:false,striking:true);
        check(Gcd(weaponStart)==PctRotation.WeaponMotif &&
            Off(weaponStart with { WeaponMotifDrawn=false }).Length==0 &&
            Off(weaponStart with { WeaponMotifDrawn=true }).SequenceEqual([PctRotation.SteelMuse]),
            "PCT paints Weapon Motif only when Striking Muse is ready and converts it afterwards");
        check(Gcd(St(level:70,hammer:3,living:true,striking:true))==PctRotation.HammerStamp &&
            Gcd(St(level:70,hammer:1,weapon:false,striking:true))==PctRotation.HammerStamp &&
            Off(St(level:70,hammer:1,weapon:true,striking:true)).Length==0,
            "PCT spends all hammer charges and does not overwrite Hammer Time with a Muse");
        check(Gcd(St(level:70,hammer:2,starry:true))==PctRotation.LandscapeMotif &&
            Gcd(St(level:70,hammer:2))==PctRotation.HammerStamp,
            "PCT prepares the ready Starry Muse first, otherwise uses Hammer Stamp immediately");
        check(Gcd(St(level:70,living:false,creature:false))==PctRotation.FireInRed &&
            Gcd(St(level:70,living:true,creature:false,striking:false))==PctRotation.CreatureMotif &&
            Gcd(St(level:70,striking:true,weapon:false,living:false))==PctRotation.WeaponMotif &&
            Gcd(St(level:70,living:false,striking:false,landscape:false,starry:false))==PctRotation.FireInRed,
            "PCT does not paint motifs while their associated Muse charge is unavailable");

        check(Gcd(St(level:29,living:true))==PctRotation.FireInRed &&
            Gcd(St(level:30,living:true))==PctRotation.CreatureMotif &&
            Gcd(St(level:49,living:false,striking:true))==PctRotation.FireInRed &&
            Gcd(St(level:50,living:false,striking:true))==PctRotation.WeaponMotif &&
            Gcd(St(level:69,starry:true))==PctRotation.FireInRed &&
            Gcd(St(level:70,starry:true))==PctRotation.LandscapeMotif,
            "PCT gates Creature, Weapon and Landscape Motifs at levels 30, 50 and 70");
        var allReady=St(level:70,gauge:60,creature:true,weapon:true,landscape:true,
            portrait:true,living:true,striking:true,starry:true,subReady:true,mog:true);
        check(Off(allReady).SequenceEqual([PctRotation.StarryMuse,PctRotation.SubtractivePalette,
                PctRotation.MogOfTheAges,PctRotation.LivingMuse,PctRotation.SteelMuse]),
            "PCT weave order prioritises burst, gauge, Mog, Living Muse, then Striking Muse");

        // Normal Aetherhues chain and safe low-level fallbacks.
        var noCds=St(level:70);
        check(Gcd(noCds)==PctRotation.FireInRed &&
            Gcd(noCds with { Aetherhues=true })==PctRotation.AeroInGreen &&
            Gcd(noCds with { AetherhuesII=true })==PctRotation.WaterInBlue &&
            Gcd(noCds with { Area=true })==PctRotation.FireIIinRed &&
            Gcd(noCds with { Area=true,Aetherhues=true })==PctRotation.AeroIIinGreen &&
            Gcd(noCds with { Area=true,AetherhuesII=true })==PctRotation.WaterIIinBlue,
            "PCT follows Fire -> Aero -> Water in single target and level-70 packs");
        check(Gcd(St(level:14,AetherhuesII:true))==PctRotation.FireInRed &&
            Gcd(St(level:15,AetherhuesII:true))==PctRotation.WaterInBlue &&
            Gcd(St(level:4,Aetherhues:true))==PctRotation.FireInRed &&
            Gcd(St(level:5,Aetherhues:true))==PctRotation.AeroInGreen &&
            Gcd(St(level:1,Aetherhues:true,AetherhuesII:true))==PctRotation.FireInRed,
            "PCT respects the Fire, Aero and Water unlock boundaries and never loops on an unavailable hue");
        check(Gcd(St(area:true,level:44,Aetherhues:true))==PctRotation.AeroInGreen &&
            Gcd(St(area:true,level:44,AetherhuesII:true))==PctRotation.WaterInBlue &&
            Gcd(St(area:true,level:44))==PctRotation.FireInRed &&
            Gcd(St(area:true,level:45))==PctRotation.FireIIinRed &&
            Gcd(St(area:true,level:25))==PctRotation.FireInRed &&
            Gcd(St(area:true,level:24))==PctRotation.FireInRed,
            "PCT uses the complete AoE hue chain from level 45 and a safe single loop below it");

        // Subtractive Palette and its Blue combo.
        var blue=St(level:60,sub:3);
        check(Gcd(blue)==PctRotation.BlizzardInCyan &&
            Gcd(blue with { Aetherhues=true })==PctRotation.StoneInYellow &&
            Gcd(blue with { AetherhuesII=true })==PctRotation.ThunderInMagenta &&
            Gcd(blue with { Area=true })==PctRotation.BlizzardIIinCyan &&
            Gcd(blue with { Area=true,Aetherhues=true })==PctRotation.StoneIIinYellow &&
            Gcd(blue with { Area=true,AetherhuesII=true })==PctRotation.ThunderIIinMagenta,
            "PCT uses Blizzard -> Stone -> Thunder for Subtractive Palette in both geometries");
        check(Gcd(St(level:59,sub:3,Aetherhues:true))==PctRotation.AeroInGreen &&
            Gcd(St(level:59,sub:3,AetherhuesII:true))==PctRotation.WaterInBlue &&
            Gcd(St(level:60,sub:1))==PctRotation.BlizzardInCyan &&
            Off(St(level:59,gauge:100,subReady:true)).Length==0 &&
            Off(St(level:60,gauge:100,subReady:true)).SequenceEqual([PctRotation.SubtractivePalette]),
            "PCT unlocks and prioritises Subtractive Palette at level 60");
        check(Off(St(level:70,gauge:49,subReady:true)).Length==0 &&
            Off(St(level:70,gauge:50,subReady:false)).Length==0 &&
            Off(St(level:70,gauge:50,sub:1,subReady:true)).Length==0 &&
            Off(St(level:70,gauge:50,subReady:true)).SequenceEqual([PctRotation.SubtractivePalette]),
            "PCT requires 50 Palette gauge, no active Subtractive window and a ready Palette");

        // Remaining oGCD level and condition gates.
        check(Off(St(level:69,landscape:true,starry:true)).Length==0 &&
            Off(St(level:70,landscape:true,starry:true)).SequenceEqual([PctRotation.StarryMuse]) &&
            Off(St(level:70,landscape:false,starry:true)).Length==0,
            "PCT weaves Starry Muse only at level 70 and only after painting Landscape Motif");
        check(Off(St(level:29,portrait:true,mog:true,living:true,creature:true)).Length==0 &&
            Off(St(level:30,portrait:true,mog:true)).SequenceEqual([PctRotation.MogOfTheAges]) &&
            Off(St(level:30,portrait:false,mog:true)).Length==0 &&
            Off(St(level:30,portrait:true,mog:false)).Length==0 &&
            Off(St(level:70,portrait:true,mog:true)).SequenceEqual([PctRotation.MogOfTheAges]),
            "PCT uses Mog of the Ages only at level 30+, with both portrait and action ready");
        check(Off(St(level:30,creature:true,living:true)).SequenceEqual([PctRotation.LivingMuse]) &&
            Off(St(level:30,creature:false,living:true)).Length==0 &&
            Off(St(level:30,creature:true,living:false)).Length==0 &&
            Off(St(level:50,weapon:true,striking:true)).SequenceEqual([PctRotation.SteelMuse]) &&
            Off(St(level:50,weapon:false,striking:true)).Length==0 &&
            Off(St(level:50,weapon:true,striking:false)).Length==0 &&
            Off(St(level:50,weapon:true,striking:true,hammer:1)).Length==0,
            "PCT consumes a drawn motif only while its Muse is ready and Hammer Time is empty");

        // The pure layer caps any higher native level to the level-70 kit.
        check(Gcd(St(level:100,landscape:true,starry:true))==PctRotation.FireInRed &&
            Gcd(St(level:100,gauge:100,subReady:true))==PctRotation.FireInRed &&
            Off(St(level:100,landscape:true,starry:true)).SequenceEqual([PctRotation.StarryMuse]) &&
            Off(St(level:100,gauge:100,subReady:true)).SequenceEqual([PctRotation.SubtractivePalette]),
            "PCT clamps native levels above 70 to the same actions");

        check(PctRotation.CanUseWeaponskill(false,-1)==false &&
            PctRotation.CanUseWeaponskill(false,0.10f)==true &&
            PctRotation.CanUseWeaponskill(true,0.051f)==false &&
            PctRotation.CanUseWeaponskill(true,0.05f)==true &&
            PctRotation.CanUseWeaponskill(true,0)==true,
            "PCT weaponskills wait for the cast/recast tail without blocking an idle GCD");
        check(PctRotation.CanWeave(PctRotation.PomMuse,0.60f,0)==true &&
            PctRotation.CanWeave(PctRotation.PomMuse,0.39f,0)==false &&
            PctRotation.CanWeave(PctRotation.WingedMuse,1.30f,1)==true &&
            PctRotation.CanWeave(PctRotation.StrikingMuse,1.24f,1)==false &&
            PctRotation.CanWeave(PctRotation.MogOfTheAges,1.50f,2)==false &&
            PctRotation.CanWeave(PctRotation.MogOfTheAges,0,0)==false &&
            PctRotation.CanWeave(PctRotation.HammerStamp,1.50f,0)==false &&
            PctRotation.CanWeave(PctRotation.FireInRed,1.50f,0)==false,
            "PCT allows at most two ability weaves with non-overlapping safe windows");
    }
}
