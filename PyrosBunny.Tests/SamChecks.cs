using PyrosBunny.Core;

internal static class SamChecks
{
    public static void Run(Action<bool,string> check)
    {
        static SamState St(int level=70,bool area=false,uint combo=0,int kenki=0,
            bool getsu=false,bool ka=false,bool setsu=false,int meikyoStacks=0,
            float fugetsu=0,float fuka=0,float dot=0,
            bool ik=false,bool guren=false,bool meikyo=false) =>
            new(area,level,combo,kenki,getsu,ka,setsu,meikyoStacks,fugetsu,fuka,dot,ik,guren,meikyo);
        static uint Gcd(SamState s)=>SamRotation.Weaponskill(s);
        static uint[] Ogcds(SamState s)=>SamRotation.OffGlobals(s).ToArray();

        check(SamRotation.MaxLevel==70,"SAM level-70 bunny cap is 70");
        check(Gcd(St())==SamRotation.Hakaze &&
            Gcd(St(combo:SamRotation.Hakaze))==SamRotation.Yukikaze &&
            Gcd(St(combo:SamRotation.Jinpu))==SamRotation.Gekko &&
            Gcd(St(combo:SamRotation.Shifu))==SamRotation.Kasha,
            "SAM single-target combo starts Hakaze and finishes the selected route");
        check(Gcd(St(level:1))==SamRotation.Hakaze &&
            Gcd(St(level:1,combo:SamRotation.Hakaze))==0 &&
            Gcd(St(level:2,combo:SamRotation.Hakaze))==SamRotation.Jinpu &&
            Gcd(St(level:3,combo:SamRotation.Hakaze))==SamRotation.Jinpu,
            "SAM low-level single-target fallback respects Jinpu's learn level");

        check(Gcd(St(meikyoStacks:3))==SamRotation.Gekko &&
            Gcd(St(meikyoStacks:2,getsu:true))==SamRotation.Kasha &&
            Gcd(St(meikyoStacks:1,getsu:true,ka:true))==SamRotation.Yukikaze &&
            Gcd(St(meikyoStacks:3,getsu:true))==SamRotation.Kasha &&
            Gcd(St(meikyoStacks:3,getsu:true,ka:true))==SamRotation.Yukikaze &&
            Gcd(St(meikyoStacks:3,getsu:true,ka:true,setsu:true))==SamRotation.Iaijutsu &&
            Gcd(St(level:49,meikyoStacks:3))==SamRotation.Hakaze,
            "SAM Meikyo fills only missing Sen, refreshes buffs, and respects learn levels");

        check(Gcd(St(getsu:true,ka:true,setsu:true))==SamRotation.Iaijutsu &&
            Gcd(St(level:49,getsu:true,ka:true))==SamRotation.Iaijutsu &&
            Gcd(St(setsu:true,dot:10))==SamRotation.Iaijutsu &&
            Gcd(St(getsu:true,ka:true,dot:10))==SamRotation.Iaijutsu &&
            Gcd(St(setsu:true,dot:20))==SamRotation.Hakaze &&
            Gcd(St(level:29,setsu:true,dot:10))!=SamRotation.Iaijutsu &&
            Gcd(St(getsu:true,setsu:true,meikyoStacks:1,dot:5))==SamRotation.Kasha,
            "SAM Iaijutsu waits for three Sen, refreshes a due/missing Higanbana at one or two Sen, but not mid-Meikyo");

        check(Gcd(St(combo:SamRotation.Hakaze,dot:60,fugetsu:30,fuka:30,getsu:true,ka:true))==SamRotation.Yukikaze &&
            Gcd(St(combo:SamRotation.Hakaze,dot:60,fugetsu:30,fuka:30,getsu:true,setsu:true))==SamRotation.Shifu &&
            Gcd(St(combo:SamRotation.Hakaze,dot:60,fugetsu:30,fuka:30,ka:true,setsu:true,getsu:false))==SamRotation.Jinpu &&
            Gcd(St(combo:SamRotation.Hakaze,dot:60,fugetsu:9,fuka:30,getsu:true,ka:true))==SamRotation.Jinpu &&
            Gcd(St(combo:SamRotation.Hakaze,dot:60,fugetsu:30,fuka:9,getsu:true,ka:true))==SamRotation.Shifu &&
            Gcd(St(combo:SamRotation.Hakaze,dot:60,fugetsu:5,fuka:8,getsu:true,ka:true))==SamRotation.Jinpu &&
            Gcd(St(combo:SamRotation.Hakaze,dot:60,fugetsu:8,fuka:5,getsu:true,ka:true))==SamRotation.Shifu,
            "SAM single-target route maintains Fugetsu/Fuka and completes missing unique Sen");

        check(Gcd(St(level:25,area:true))==0 &&
            Gcd(St(level:26,area:true))==SamRotation.Fuga &&
            Gcd(St(level:34,area:true,combo:SamRotation.Fuga))==SamRotation.Fuga &&
            Gcd(St(level:35,area:true,combo:SamRotation.Fuga))==SamRotation.Mangetsu &&
            Gcd(St(level:35,area:true,combo:SamRotation.Fuga,getsu:true,fugetsu:40,ka:true,fuka:1))==SamRotation.Mangetsu &&
            Gcd(St(level:45,area:true,combo:SamRotation.Fuga,getsu:true,fugetsu:40))==SamRotation.Oka,
            "SAM area Fuga/Mangetsu/Oka obey level boundaries");
        check(Gcd(St(area:true,getsu:true,ka:true,setsu:true))==SamRotation.Iaijutsu &&
            Gcd(St(area:true,getsu:true,ka:true))==SamRotation.Iaijutsu &&
            Gcd(St(area:true,meikyoStacks:3))==SamRotation.Mangetsu &&
            Gcd(St(area:true,combo:SamRotation.Fuga,fugetsu:8,fuka:40,ka:true))==SamRotation.Mangetsu &&
            Gcd(St(area:true,combo:SamRotation.Fuga,fugetsu:40,fuka:8,getsu:true))==SamRotation.Oka &&
            Gcd(St(area:true,combo:SamRotation.Fuga,fugetsu:20,fuka:40))==SamRotation.Mangetsu &&
            Gcd(St(area:true,combo:SamRotation.Fuga,fugetsu:40,fuka:20))==SamRotation.Oka,
            "SAM area finishers maintain both buffs and spend two Sen on Tenka Goken");

        check(Ogcds(St()).Length==0 &&
            Ogcds(St(meikyo:true)).SequenceEqual(new uint[]{SamRotation.MeikyoShisui}) &&
            Ogcds(St(meikyo:true,meikyoStacks:2)).Length==0 &&
            Ogcds(St(meikyo:true,setsu:true,dot:10)).Length==0 &&
            Ogcds(St(meikyo:true,getsu:true,dot:10)).Length==0 &&
            Ogcds(St(meikyo:true,setsu:true,dot:0)).SequenceEqual(new uint[]{SamRotation.MeikyoShisui}) &&
            Ogcds(St(meikyo:true,getsu:true,ka:true,setsu:true,dot:8)).SequenceEqual(new uint[]{SamRotation.MeikyoShisui}) &&
            Ogcds(St(level:49,meikyo:true)).Length==0,
            "SAM Meikyo is held only while a one/two-Sen Higanbana refresh is active and due");
        check(Ogcds(St(ik:true,kenki:50)).SequenceEqual(new uint[]{SamRotation.Ikishoten,SamRotation.Shinten}) &&
            Ogcds(St(ik:true,kenki:51)).SequenceEqual(new uint[]{SamRotation.Shinten}) &&
            Ogcds(St(level:67,ik:true,kenki:50)).SequenceEqual(new uint[]{SamRotation.Shinten}) &&
            Ogcds(St(level:51,ik:true,kenki:50)).Length==0 &&
            Ogcds(St(level:52,kenki:25)).SequenceEqual(new uint[]{SamRotation.Shinten}) &&
            Ogcds(St(level:52,kenki:24)).Length==0,
            "SAM Ikishoten waits for breathing room and Shinten respects level/Kenki gates");
        check(Ogcds(St(guren:true,kenki:25)).SequenceEqual(new uint[]{SamRotation.Guren,SamRotation.Shinten}) &&
            Ogcds(St(guren:true,kenki:24)).Length==0 &&
            Ogcds(St(level:69,guren:true,kenki:50)).SequenceEqual(new uint[]{SamRotation.Shinten}) &&
            Ogcds(St(area:true,guren:true,kenki:25)).SequenceEqual(new uint[]{SamRotation.Guren,SamRotation.Kyuten}) &&
            Ogcds(St(area:true,kenki:25,level:62)).SequenceEqual(new uint[]{SamRotation.Kyuten}) &&
            Ogcds(St(area:true,kenki:25,level:61)).SequenceEqual(new uint[]{SamRotation.Shinten}) &&
            Ogcds(St(meikyo:true,ik:true,guren:true,kenki:50)).SequenceEqual(new uint[]{
                SamRotation.MeikyoShisui,SamRotation.Ikishoten,SamRotation.Guren,SamRotation.Shinten}) &&
            Ogcds(St(meikyo:true,ik:true,guren:true,kenki:50,area:true)).SequenceEqual(new uint[]{
                SamRotation.MeikyoShisui,SamRotation.Ikishoten,SamRotation.Guren,SamRotation.Kyuten}),
            "SAM oGCD buff priority is Meikyo, Ikishoten, Guren, then level-appropriate Kenki spender");

        var allowed=new HashSet<uint>{SamRotation.Hakaze,SamRotation.Jinpu,SamRotation.Shifu,
            SamRotation.Yukikaze,SamRotation.Gekko,SamRotation.Kasha,SamRotation.Fuga,
            SamRotation.Mangetsu,SamRotation.Oka,SamRotation.Iaijutsu,SamRotation.Shinten,
            SamRotation.Kyuten,SamRotation.Guren,SamRotation.MeikyoShisui,SamRotation.Ikishoten};
        check(allowed.Count==15 &&
            !allowed.Contains(16481) && !allowed.Contains(16483) && !allowed.Contains(16484) &&
            !allowed.Contains(16485) && !allowed.Contains(25778) && !allowed.Contains(25779),
            "SAM action whitelist contains only the level-70 kit, never Senei/Tsubame/Ogi/high-level upgrades");

        check(SamRotation.IsOffGlobal(SamRotation.MeikyoShisui) &&
            SamRotation.IsOffGlobal(SamRotation.Ikishoten) &&
            SamRotation.IsOffGlobal(SamRotation.Guren) &&
            SamRotation.IsOffGlobal(SamRotation.Shinten) &&
            SamRotation.IsOffGlobal(SamRotation.Kyuten) &&
            !SamRotation.IsOffGlobal(SamRotation.Iaijutsu) &&
            SamRotation.CanWeave(SamRotation.Shinten,0.7f,0) &&
            !SamRotation.CanWeave(SamRotation.Shinten,0.69f,0) &&
            SamRotation.CanWeave(SamRotation.Shinten,1.3f,1) &&
            !SamRotation.CanWeave(SamRotation.Shinten,1.29f,1) &&
            !SamRotation.CanWeave(SamRotation.Shinten,2f,2) &&
            !SamRotation.CanWeave(SamRotation.Shinten,0f,0) &&
            !SamRotation.CanWeave(SamRotation.Hakaze,2f,0) &&
            SamRotation.CanUseWeaponskill(false,0) &&
            SamRotation.CanUseWeaponskill(true,0.05f) &&
            !SamRotation.CanUseWeaponskill(true,0.06f) &&
            SamRotation.CanUseOnSingleTarget(SamRotation.Guren) &&
            !SamRotation.CanUseOnSingleTarget(SamRotation.Shinten) &&
            !SamRotation.CanUseOnSingleTarget(SamRotation.Kyuten),
            "SAM timed-weave and single-target geometry gates match the level-70 rotation");

        SamState[] boundaryStates={
            St(meikyoStacks:3),
            St(getsu:true,ka:true,setsu:true),
            St(area:true,getsu:true,ka:true),
            St(meikyo:true,ik:true,guren:true,kenki:50)
        };
        check(boundaryStates.All(s =>
                Gcd(s with {Level=100})==Gcd(s with {Level=70}) &&
                Ogcds(s with {Level=100}).SequenceEqual(Ogcds(s with {Level=70}))),
            "SAM clamps native post-70 levels to its level-70 decisions");

        // Deterministic one-GCD-at-a-time check of the single-target opener and
        // the next two minutes, using the pure state machine rather than live
        // game memory. This catches stalls, duplicate-Sen loops and missed DoTs.
        uint comboS=0; int kenki=0; bool getsu=false,ka=false,setsu=false;
        int meikyoStacks=0; float fugetsu=0,fuka=0,dot=0; bool meikyoReady=true;
        var output=new List<uint>();
        var iaiBySen=new Dictionary<int,int>();
        for (int step=0; step<48; step++)
        {
            var state=St(combo:comboS,kenki:kenki,getsu:getsu,ka:ka,setsu:setsu,
                meikyoStacks:meikyoStacks,fugetsu:fugetsu,fuka:fuka,dot:dot,meikyo:meikyoReady);
            // The live adapter only weaves while the GCD is rolling, so the
            // first weaponskill lands before Meikyo becomes available.
            if (step>0 && meikyoReady && meikyoStacks==0)
            {
                var savingDot=dot>0 && dot<=SamRotation.DotRefresh &&
                    ((getsu?1:0)+(ka?1:0)+(setsu?1:0))<3;
                if (!savingDot)
                {
                    meikyoStacks=3; meikyoReady=false;
                }
            }
            var action=SamRotation.Weaponskill(state with { MeikyoStacks=meikyoStacks });
            check(action!=0,"SAM deterministic rotation must never stall");
            output.Add(action);
            var wasMeikyo=meikyoStacks>0;
            switch(action)
            {
                case SamRotation.Hakaze: comboS=SamRotation.Hakaze; kenki=Math.Min(100,kenki+5); break;
                case SamRotation.Jinpu: comboS=SamRotation.Jinpu; kenki=Math.Min(100,kenki+5); break;
                case SamRotation.Shifu: comboS=SamRotation.Shifu; kenki=Math.Min(100,kenki+5); break;
                case SamRotation.Gekko: comboS=0; getsu=true; fugetsu=40; kenki=Math.Min(100,kenki+10); break;
                case SamRotation.Kasha: comboS=0; ka=true; fuka=40; kenki=Math.Min(100,kenki+10); break;
                case SamRotation.Yukikaze: comboS=0; setsu=true; kenki=Math.Min(100,kenki+15); break;
                case SamRotation.Iaijutsu:
                    int sen=(getsu?1:0)+(ka?1:0)+(setsu?1:0);
                    iaiBySen[sen]=iaiBySen.GetValueOrDefault(sen)+1;
                    if (sen==1) dot=60;
                    getsu=ka=setsu=false; comboS=0; break;
                default: throw new InvalidOperationException($"Unexpected SAM simulator action {action}");
            }
            if (wasMeikyo && action is SamRotation.Gekko or SamRotation.Kasha or SamRotation.Yukikaze)
                meikyoStacks--;
            fugetsu=Math.Max(0,fugetsu-2.5f);
            fuka=Math.Max(0,fuka-2.5f);
            dot=Math.Max(0,dot-2.5f);
        }
        uint[] opener={SamRotation.Hakaze,SamRotation.Gekko,SamRotation.Kasha,SamRotation.Yukikaze,
            SamRotation.Iaijutsu,SamRotation.Hakaze,SamRotation.Yukikaze,SamRotation.Iaijutsu};
        check(output.Take(opener.Length).SequenceEqual(opener),
            "SAM level-70 opener: Hakaze, Meikyo Gekko/Kasha/Yukikaze, Midare, Hakaze/Yukikaze, Higanbana");
        check(iaiBySen.GetValueOrDefault(3)>=5 && iaiBySen.GetValueOrDefault(1)>=2 &&
            iaiBySen.GetValueOrDefault(2)==0,
            "SAM single-target minute uses only Midare for three Sen and refreshes Higanbana, never wastes Sen on Tenka");
        check(output.All(a=>allowed.Contains(a)),
            "SAM simulator output stays inside the level-70 action whitelist");
    }
}
