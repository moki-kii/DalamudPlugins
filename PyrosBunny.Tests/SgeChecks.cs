using PyrosBunny.Core;

internal static class SgeChecks
{
    public static void Run(Action<bool,string> check)
    {
        static SgeState St(bool area=false,int level=70,float dot=30,bool eukActive=false,
            int adder=0,bool phlegma=false,bool toxikon=false,bool eukReady=true) =>
            new(area,level,dot,eukActive,adder,phlegma,toxikon,eukReady);
        static uint Gcd(SgeState s)=>SgeRotation.Weaponskill(s);

        check(SgeRotation.MaxLevel==70 && SgeRotation.RefreshAt==4.0f &&
            SgeRotation.EukrasianDosisStatus==2614 &&
            SgeRotation.Dosis==24283 && SgeRotation.Phlegma==24289 &&
            SgeRotation.Eukrasia==24290 && SgeRotation.EukrasianDosis==24293 &&
            SgeRotation.Dyskrasia==24297 && SgeRotation.Toxikon==24304,
            "SGE level-70 constants, DoT status and damage action IDs");
        check(Gcd(St(level:0))==0 && Gcd(St(level:-1,phlegma:true,toxikon:true))==0,
            "SGE no action is requested below level one");
        check(Gcd(St(level:1,phlegma:true,adder:3,toxikon:true))==SgeRotation.Dosis,
            "SGE level one fallback is Dosis and ignores future resources");

        check(Gcd(St(dot:30))==SgeRotation.Dosis &&
            Gcd(St(dot:4.01f))==SgeRotation.Dosis &&
            Gcd(St(dot:4.0f))==SgeRotation.Eukrasia &&
            Gcd(St(dot:3.9f))==SgeRotation.Eukrasia &&
            Gcd(St(dot:0))==SgeRotation.Eukrasia,
            "SGE maintains Eukrasian Dosis at four seconds or less");
        check(Gcd(St(dot:0,eukReady:false))==SgeRotation.Dosis &&
            Gcd(St(level:29,dot:0))==SgeRotation.Dosis &&
            Gcd(St(level:29,dot:0,eukActive:true))==SgeRotation.Dosis &&
            Gcd(St(level:30,dot:0))==SgeRotation.Eukrasia,
            "SGE Eukrasia requires level 30 and a ready action; Dosis fills the gap");
        check(Gcd(St(eukActive:true,dot:30,adder:3,phlegma:true,toxikon:true))==SgeRotation.Dosis &&
            Gcd(St(eukActive:true,dot:0,eukReady:false))==SgeRotation.Dosis &&
            Gcd(St(area:true,eukActive:true,dot:0,phlegma:true,adder:3,toxikon:true))==SgeRotation.Dosis &&
            Gcd(St(level:100,eukActive:true,dot:30))==SgeRotation.Dosis,
            "SGE consumes an active Eukrasia by requesting base Dosis for the game's adjusted cast");
        check(Gcd(St(level:30,dot:30))==SgeRotation.Dosis &&
            Gcd(St(level:30,dot:0))==SgeRotation.Eukrasia,
            "SGE level-30 DoT maintenance uses Eukrasia then adjusted Dosis");

        check(Gcd(St(level:25,phlegma:true,dot:0,eukReady:false))==SgeRotation.Dosis &&
            Gcd(St(level:26,phlegma:true,dot:0,eukReady:false))==SgeRotation.Phlegma &&
            Gcd(St(level:26,phlegma:true,dot:30))==SgeRotation.Phlegma &&
            Gcd(St(level:26,phlegma:false,dot:30))==SgeRotation.Dosis,
            "SGE Phlegma unlocks at level 26 and takes priority whenever a charge is ready");
        check(Gcd(St(level:65,adder:3,toxikon:true))==SgeRotation.Dosis &&
            Gcd(St(level:66,adder:0,toxikon:true))==SgeRotation.Dosis &&
            Gcd(St(level:66,adder:1,toxikon:false))==SgeRotation.Dosis &&
            Gcd(St(level:66,adder:1,toxikon:true,dot:30))==SgeRotation.Toxikon &&
            Gcd(St(level:66,adder:3,toxikon:true,dot:0))==SgeRotation.Toxikon,
            "SGE Toxikon requires level 66, at least one Addersting and an available charge");
        check(Gcd(St(level:70,adder:3,toxikon:true,phlegma:true,dot:0))==SgeRotation.Phlegma &&
            Gcd(St(level:100,adder:3,toxikon:true,dot:0))==SgeRotation.Toxikon,
            "SGE spends Phlegma before stocked Toxikon, then refreshes the DoT");

        check(Gcd(St(area:true,level:45,dot:0,eukReady:true))==SgeRotation.Eukrasia &&
            Gcd(St(area:true,level:45,dot:30))==SgeRotation.Dosis &&
            Gcd(St(area:true,level:45,phlegma:true,dot:30))==SgeRotation.Phlegma &&
            Gcd(St(area:true,level:46,dot:0,eukReady:true))==SgeRotation.Dyskrasia &&
            Gcd(St(area:true,level:46,dot:30))==SgeRotation.Dyskrasia,
            "SGE packs use Dyskrasia from level 46 and skip single-target DoT maintenance");
        check(Gcd(St(area:true,level:46,phlegma:true))==SgeRotation.Phlegma &&
            Gcd(St(area:true,level:65,adder:3,toxikon:true))==SgeRotation.Dyskrasia &&
            Gcd(St(area:true,level:66,adder:1,toxikon:true))==SgeRotation.Toxikon &&
            Gcd(St(area:true,level:66,adder:0,toxikon:true,phlegma:false))==SgeRotation.Dyskrasia &&
            Gcd(St(area:true,level:66,adder:3,toxikon:false))==SgeRotation.Dyskrasia &&
            Gcd(St(area:true,level:70,adder:3,toxikon:true,phlegma:true))==SgeRotation.Phlegma,
            "SGE pack order is Phlegma, stocked Toxikon, then Dyskrasia with correct level gates");
        check(Gcd(St(area:false,level:46,dot:30))==SgeRotation.Dosis &&
            Gcd(St(area:false,level:46,dot:0))==SgeRotation.Eukrasia,
            "SGE Dyskrasia never replaces the single-target kit below three enemies");

        var allowed=new HashSet<uint>
        {
            SgeRotation.Dosis,SgeRotation.EukrasianDosis,SgeRotation.Phlegma,
            SgeRotation.Eukrasia,SgeRotation.Dyskrasia,SgeRotation.Toxikon
        };
        var forbidden=new HashSet<uint>
        {
            SgeRotation.EukrasianDosis,
            24284,24285,24286,24287,24288,24291,24292,24294,24295,24296,
            24298,24299,24300,24301,24302,24303,24305,
            24306,24307,24308,24309,24310,24311,24312,24313,24314,24315,24316,
            24317,24318,24319,24320,24321,24322,24323,24324,24325,24326
        };
        foreach(bool area in new[]{false,true})
        foreach(float dot in new[]{0f,4f,4.01f,30f})
        foreach(int level in new[]{1,25,26,29,30,45,46,65,66,69,70,71,80,90,96,100})
        foreach(bool phlegma in new[]{false,true})
        foreach(bool toxikon in new[]{false,true})
        foreach(bool eukReady in new[]{false,true})
        {
            var state=St(area:area,level:level,dot:dot,phlegma:phlegma,toxikon:toxikon,
                eukReady:eukReady,adder:toxikon?1:0);
            var action=Gcd(state);
            check(allowed.Contains(action),
                $"SGE level-70 policy requests only its damage kit (area={area}, dot={dot}, level={level})");
            check(!forbidden.Contains(action),
                $"SGE never requests hidden adjusted, healing, mitigation or post-70 actions (level={level})");
            if(level>=70)
                check(action==Gcd(state with {Level=70}),
                    $"SGE clamps native post-70 levels to identical level-70 decisions (level={level})");
            if(action==SgeRotation.Eukrasia)
                check(eukReady && level>=30 && dot<=4.0f && !area || area && level<46,
                    $"SGE only queues Eukrasia when due, ready and outside a leveled pack (level={level})");
            if(action==SgeRotation.Toxikon)
                check(level>=66 && toxikon && !phlegma,
                    $"SGE only queues Toxikon when unlocked, stocked, ready and not outranked by Phlegma (level={level})");
            if(action==SgeRotation.Dyskrasia)
                check(area && level>=46 && !phlegma && !(level>=66 && toxikon),
                    $"SGE only queues Dyskrasia as the pack filler after stronger resources (level={level})");
        }
        check(SgeRotation.CanUseOnSingleTarget(SgeRotation.Phlegma) &&
            SgeRotation.CanUseOnSingleTarget(SgeRotation.Toxikon) &&
            !SgeRotation.CanUseOnSingleTarget(SgeRotation.Dyskrasia) &&
            !SgeRotation.CanUseOnSingleTarget(SgeRotation.Dosis) &&
            !SgeRotation.CanUseOnSingleTarget(SgeRotation.Eukrasia) &&
            !SgeRotation.CanUseOnSingleTarget(24315),
            "SGE single-target splash exception is limited to Phlegma and Toxikon");

        Console.WriteLine("Sage level-70 Eukrasia, Eukrasian Dosis, Phlegma, Toxikon and Dyskrasia timing passed.");
    }
}
