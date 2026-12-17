using PyrosBunny.Core;

internal static class MnkChecks
{
    public static void Run(Action<bool,string> check)
    {
        static MnkState St(int level=70,bool area=false,MnkForm form=MnkForm.OpoOpo,int chakra=0,
            int bo=0,int br=0,int bc=0,bool pb=false,bool formless=false,bool rof=false,bool bro=false,
            bool pbReady=false,bool rofReady=false,bool broReady=false) =>
            new(area,level,form,chakra,bo,br,bc,pb,formless,rof,bro,pbReady,rofReady,broReady);
        static uint Gcd(MnkState s)=>MnkRotation.Weaponskill(s);
        static uint[] Ogcds(MnkState s)=>MnkRotation.OffGlobals(s).ToArray();

        check(MnkRotation.MaxLevel==70,"MNK level-70 bunny cap is 70");
        check(Gcd(St())==MnkRotation.Bootshine &&
            Gcd(St(form:MnkForm.Raptor))==MnkRotation.TwinSnakes &&
            Gcd(St(form:MnkForm.Coeurl))==MnkRotation.Demolish &&
            Gcd(St(form:MnkForm.None))==MnkRotation.Bootshine &&
            Gcd(St(form:MnkForm.Coeurl,formless:true))==MnkRotation.TwinSnakes,
            "MNK single-target forms use Bootshine, Twin Snakes, Demolish; Formless Fist opens with Twin Snakes");
        check(Gcd(St(level:1,form:MnkForm.None))==MnkRotation.Bootshine &&
            Gcd(St(level:3,form:MnkForm.Raptor))==MnkRotation.Bootshine &&
            Gcd(St(level:4,form:MnkForm.Raptor))==MnkRotation.TrueStrike &&
            Gcd(St(level:17,form:MnkForm.Raptor))==MnkRotation.TrueStrike &&
            Gcd(St(level:18,form:MnkForm.Raptor))==MnkRotation.TwinSnakes &&
            Gcd(St(level:5,form:MnkForm.Coeurl))==MnkRotation.Bootshine &&
            Gcd(St(level:6,form:MnkForm.Coeurl))==MnkRotation.SnapPunch &&
            Gcd(St(level:29,form:MnkForm.Coeurl))==MnkRotation.SnapPunch &&
            Gcd(St(level:30,form:MnkForm.Coeurl))==MnkRotation.Demolish,
            "MNK single-target weaponskills obey their native learn levels");
        check(Gcd(St(level:25,area:true))==0 &&
            Gcd(St(level:26,area:true))==MnkRotation.ArmOfTheDestroyer &&
            Gcd(St(level:44,area:true,form:MnkForm.Raptor))==MnkRotation.ArmOfTheDestroyer &&
            Gcd(St(level:45,area:true,form:MnkForm.Raptor))==MnkRotation.FourPointFury &&
            Gcd(St(level:29,area:true,form:MnkForm.Coeurl))==MnkRotation.ArmOfTheDestroyer &&
            Gcd(St(level:30,area:true,form:MnkForm.Coeurl))==MnkRotation.Rockbreaker &&
            Gcd(St(area:true,form:MnkForm.OpoOpo))==MnkRotation.ArmOfTheDestroyer &&
            Gcd(St(area:true,form:MnkForm.Raptor))==MnkRotation.FourPointFury &&
            Gcd(St(area:true,form:MnkForm.Coeurl))==MnkRotation.Rockbreaker &&
            Gcd(St(area:true,form:MnkForm.Coeurl,formless:true))==MnkRotation.Rockbreaker,
            "MNK area forms use Arm of the Destroyer, Four-point Fury, Rockbreaker and respect learn levels");

        check(Gcd(St(pb:true,form:MnkForm.Coeurl))==MnkRotation.DragonKick &&
            Gcd(St(pb:true,form:MnkForm.Raptor,bo:1))==MnkRotation.DragonKick &&
            Gcd(St(pb:true,form:MnkForm.None,bo:2))==MnkRotation.DragonKick &&
            Gcd(St(bo:3))==MnkRotation.ElixirField &&
            Gcd(St(br:3))==MnkRotation.ElixirField &&
            Gcd(St(bc:3))==MnkRotation.ElixirField &&
            Gcd(St(bo:1,br:1,bc:1))==MnkRotation.FlintStrike &&
            Gcd(St(bo:2,br:1))==MnkRotation.CelestialRevolution &&
            Gcd(St(bo:1,br:1,bc:1,area:true))==MnkRotation.FlintStrike &&
            Gcd(St(area:true,bo:3))==MnkRotation.ElixirField &&
            Gcd(St(level:59,bo:3))==MnkRotation.Bootshine,
            "MNK Perfect Balance builds Opo-opo chakra with Dragon Kick and Masterful Blitz resolves by level-60 patterns");
        check(Gcd(St(level:70,pb:true,bo:3))==MnkRotation.ElixirField &&
            Gcd(St(level:100,pb:true,form:MnkForm.Coeurl))==MnkRotation.DragonKick &&
            Gcd(St(level:100,bo:3))==MnkRotation.ElixirField &&
            Gcd(St(level:100,form:MnkForm.Raptor))==MnkRotation.TwinSnakes,
            "MNK clamps native post-70 levels and never selects upgraded 71+ weaponskills");

        check(Ogcds(St()).Length==0 &&
            Ogcds(St(rofReady:true)).SequenceEqual(new uint[]{MnkRotation.RiddleOfFire}) &&
            Ogcds(St(level:67,rofReady:true)).Length==0 &&
            Ogcds(St(rof:true,rofReady:true)).Length==0 &&
            Ogcds(St(broReady:true)).SequenceEqual(new uint[]{MnkRotation.Brotherhood}) &&
            Ogcds(St(level:69,broReady:true)).Length==0 &&
            Ogcds(St(bro:true,broReady:true)).Length==0 &&
            Ogcds(St(pbReady:true)).SequenceEqual(new uint[]{MnkRotation.PerfectBalance}) &&
            Ogcds(St(level:49,pbReady:true)).Length==0 &&
            Ogcds(St(pb:true,pbReady:true)).Length==0 &&
            Ogcds(St(bo:1,pbReady:true)).Length==0,
            "MNK Riddle of Fire, Brotherhood and Perfect Balance cooldown/active/Beast Chakra gates");
        check(Ogcds(St(chakra:4)).Length==0 &&
            Ogcds(St(chakra:5)).SequenceEqual(new uint[]{MnkRotation.ForbiddenChakra}) &&
            Ogcds(St(level:53,chakra:5)).SequenceEqual(new uint[]{MnkRotation.SteelPeak}) &&
            Ogcds(St(level:14,chakra:5)).Length==0 &&
            Ogcds(St(level:54,chakra:5)).SequenceEqual(new uint[]{MnkRotation.ForbiddenChakra}) &&
            Ogcds(St(area:true,chakra:5)).SequenceEqual(new uint[]{MnkRotation.HowlingFist}) &&
            Ogcds(St(area:true,level:39,chakra:5)).SequenceEqual(new uint[]{MnkRotation.SteelPeak}) &&
            Ogcds(St(area:true,chakra:5,rofReady:true,broReady:true,pbReady:true))
                .SequenceEqual(new uint[]{MnkRotation.RiddleOfFire,MnkRotation.Brotherhood,
                    MnkRotation.PerfectBalance,MnkRotation.HowlingFist}) &&
            Ogcds(St(chakra:5,rofReady:true,broReady:true,pbReady:true))
                .SequenceEqual(new uint[]{MnkRotation.RiddleOfFire,MnkRotation.Brotherhood,
                    MnkRotation.PerfectBalance,MnkRotation.ForbiddenChakra}),
            "MNK oGCD priority is Riddle of Fire, Brotherhood, Perfect Balance, then the level-appropriate chakra spender");

        var gcdAllowed=new HashSet<uint>{MnkRotation.Bootshine,MnkRotation.TrueStrike,MnkRotation.SnapPunch,
            MnkRotation.TwinSnakes,MnkRotation.Demolish,MnkRotation.Rockbreaker,MnkRotation.DragonKick,
            MnkRotation.ArmOfTheDestroyer,MnkRotation.FourPointFury,MnkRotation.ElixirField,
            MnkRotation.CelestialRevolution,MnkRotation.FlintStrike};
        var ogcdAllowed=new HashSet<uint>{MnkRotation.RiddleOfFire,MnkRotation.Brotherhood,
            MnkRotation.PerfectBalance,MnkRotation.SteelPeak,MnkRotation.HowlingFist,MnkRotation.ForbiddenChakra};
        var upgraded=new HashSet<uint>{36945,36946,36947,36948,25766,16474};
        check(gcdAllowed.Count==12 && ogcdAllowed.Count==6 &&
            !gcdAllowed.Overlaps(upgraded) && !ogcdAllowed.Overlaps(upgraded),
            "MNK action whitelist only contains its level-70 kit, not level-71+ upgrades or extra actions");
        int[] levels=[1,3,4,5,6,14,15,17,18,25,26,29,30,39,40,44,45,49,50,53,54,59,60,67,68,69,70,71,80,90,100];
        foreach(int level in levels)
        foreach(bool area in new[]{false,true})
        foreach(var form in Enum.GetValues<MnkForm>())
        foreach(bool pb in new[]{false,true})
        foreach(bool formless in new[]{false,true})
        {
            foreach(var pattern in new[]{(0,0,0),(3,0,0),(0,3,0),(0,0,3),(1,1,1),(2,1,0)})
            {
                var action=Gcd(St(level:level,area:area,form:form,pb:pb,formless:formless,
                    bo:pattern.Item1,br:pattern.Item2,bc:pattern.Item3));
                check(action==0 || gcdAllowed.Contains(action),
                    $"MNK offline GCD stays in its level-70 kit (level={level}, area={area}, form={form}, action={action})");
            }
            var emitted=Ogcds(St(level:level,area:area,form:form,chakra:5,
                pb:pb,formless:formless,rof:true,bro:true,pbReady:true,rofReady:true,broReady:true));
            check(emitted.All(ogcdAllowed.Contains),
                $"MNK offline oGCDs stay in its level-70 kit (level={level}, area={area}, form={form})");
        }
        check(MnkRotation.IsOffGlobal(MnkRotation.RiddleOfFire) &&
            MnkRotation.IsOffGlobal(MnkRotation.Brotherhood) &&
            MnkRotation.IsOffGlobal(MnkRotation.PerfectBalance) &&
            MnkRotation.IsOffGlobal(MnkRotation.SteelPeak) &&
            MnkRotation.IsOffGlobal(MnkRotation.HowlingFist) &&
            MnkRotation.IsOffGlobal(MnkRotation.ForbiddenChakra) &&
            !MnkRotation.IsOffGlobal(MnkRotation.Bootshine) &&
            !MnkRotation.IsOffGlobal(MnkRotation.DragonKick) &&
            !MnkRotation.IsOffGlobal(MnkRotation.ElixirField) &&
            !MnkRotation.IsOffGlobal(16474) && !MnkRotation.IsOffGlobal(25766),
            "MNK weave gate accepts only its six level-70 offensive oGCDs");
        check(MnkRotation.CanWeave(MnkRotation.RiddleOfFire,0.7f,0) &&
            !MnkRotation.CanWeave(MnkRotation.RiddleOfFire,0.69f,0) &&
            !MnkRotation.CanWeave(MnkRotation.PerfectBalance,2.0f,2) &&
            MnkRotation.CanWeave(MnkRotation.Brotherhood,1.3f,1) &&
            !MnkRotation.CanWeave(MnkRotation.Brotherhood,1.29f,1) &&
            !MnkRotation.CanWeave(MnkRotation.Bootshine,2.0f,0) &&
            MnkRotation.CanUseWeaponskill(false,0) &&
            !MnkRotation.CanUseWeaponskill(true,2.0f) &&
            MnkRotation.CanUseWeaponskill(true,0.04f) &&
            !MnkRotation.CanUseWeaponskill(true,0.06f),
            "MNK weave window and weaponskill readiness boundaries");

        // A clean cooldown pull: buffs and Perfect Balance are available, then
        // three Dragon Kicks fill three identical chakra and unlock Elixir Field.
        var opener=St(form:MnkForm.None,chakra:5,rofReady:true,broReady:true,pbReady:true);
        var plan=Ogcds(opener);
        check(plan.SequenceEqual(new uint[]{MnkRotation.RiddleOfFire,MnkRotation.Brotherhood,
                MnkRotation.PerfectBalance,MnkRotation.ForbiddenChakra}),
            "MNK pull plan spends both buffs, Perfect Balance and five-Chakra spender");
        int opo=0;
        var openerForm=MnkForm.None;
        for(int i=0;i<3;i++)
        {
            var action=Gcd(St(form:openerForm,chakra:0,pb:true,bo:opo));
            check(action==MnkRotation.DragonKick,$"MNK Perfect Balance GCD {i+1} is Dragon Kick");
            openerForm=MnkForm.Raptor;
            opo++;
        }
        check(Gcd(St(form:openerForm,bo:opo))==MnkRotation.ElixirField,
            "MNK three Dragon Kicks under Perfect Balance resolve to Elixir Field");
        check(Gcd(St(form:MnkForm.None,formless:true))==MnkRotation.TwinSnakes &&
            Gcd(St(form:MnkForm.Coeurl))==MnkRotation.Demolish &&
            Gcd(St(form:MnkForm.OpoOpo))==MnkRotation.Bootshine,
            "MNK resumes Twin Snakes, Demolish, Bootshine after Elixir Field and Formless Fist");

        Console.WriteLine("Monk level-70 forms, Perfect Balance/Blitz, chakra/oGCD priority and weave timing passed.");
    }

}
