namespace PyrosBunny.Core;

// The live adapter applies level and combo replacements.
internal readonly record struct BasicActions(uint First, uint Second=0, uint Third=0, bool Ranged=false)
{
    public static BasicActions For(uint job) => job switch
    {
        1 or 19 => new(9,15,21),
        3 or 21 => new(31,37,42),
        32 => new(3617,3623,3632),
        37 => new(16137,16139,16145),
        2 or 20 => new(53),
        4 or 22 => new(75,78,84),
        29 or 30 => new(2240,2242,2255),
        34 => new(7477,7478,7481),
        39 => new(24373,24374,24375),
        41 => new(34606),
        5 or 23 => new(97,Ranged:true),
        31 => new(2866,2868,2873,true),
        38 => new(15989,15990,0,true),
        6 or 24 => new(119,Ranged:true),
        28 => new(17869,Ranged:true),
        33 => new(3596,Ranged:true),
        40 => new(24283,Ranged:true),
        7 or 25 => new(141,Ranged:true),
        26 or 27 => new(163,Ranged:true),
        35 => new(7503,Ranged:true),
        36 => new(11385,Ranged:true),
        42 => new(34650,Ranged:true),
        _ => default
    };

    public static BasicActions Area(uint job) => job switch
    {
        1 or 19 => new(7381,16457),
        3 or 21 => new(41,16462),
        32 => new(3621,16468),
        37 => new(16141,16149),
        2 or 20 => new(62),
        4 or 22 => new(86,7397),
        29 or 30 => new(2254,16488),
        34 => new(7483,7484),
        39 => new(24376,24377),
        41 => new(34614),
        5 or 23 => new(106,Ranged:true),
        31 => new(2870,Ranged:true),
        38 => new(15993,15994),
        6 or 24 => new(139,Ranged:true),
        28 => new(16539,Ranged:true),
        33 => new(3615,Ranged:true),
        40 => new(24297,Ranged:true),
        7 or 25 => new(147,Ranged:true),
        26 or 27 => new(16511,Ranged:true),
        35 => new(16524,Ranged:true),
        36 => new(11419,Ranged:true),
        42 => new(34656,Ranged:true),
        _ => default
    };

    public static bool Centered(uint action) => action is 7381 or 16457 or 41 or 16462 or 3621 or 16468
        or 16141 or 16149 or 62 or 70 or 16473 or 2254 or 16488 or 7484 or 24376 or 24377
        or 34614 or 15993 or 15994 or 139 or 16539 or 24297 or 11419;

    public static float Range(uint job, bool singleTarget)
    {
        var skills=singleTarget ? For(job) : Area(job);
        if (skills.First==0) return 0;
        if (singleTarget) return skills.Ranged ? 25 : 3;
        return skills.First switch
        {
            86 => 10, 106 or 2870 => 12, 139 => 8, 11419 => 6,
            7483 => 5,
            _ when Centered(skills.First) => 5,
            _ => 25
        };
    }

    public uint Next(uint combo, uint adjustedFirst, uint adjustedSecond)
    {
        if (combo!=0 && Second!=0)
        {
            if (combo==First || combo==adjustedFirst) return Second;
            if (Third!=0 && (combo==Second || combo==adjustedSecond)) return Third;
        }
        return First;
    }
}
