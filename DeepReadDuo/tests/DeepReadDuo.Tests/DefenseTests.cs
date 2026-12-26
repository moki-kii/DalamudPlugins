using DeepReadDuo.Core;

internal static class DefenseTests
{
    public static void Run(Action<bool,string> check)
    {
        var me=new ObservedPlayer(1,11,11,true,true,true,new(0,0),100,100,0,false,[],Job:19);
        var ally=me with {GameObjectId=22,IsLocal=false,Job=31,Position=new(8,0)};
        var boss=new ObservedTarget(33,33,0,0,true,true,new(1,1),46646,true,100,100,null,11,2,5);
        foreach(uint id in new uint[]{45516,45520,45481,45490,48136,46681,47562,47563,47564,47565,46677,45837,47090,45815,45801})
            check(DuoDefense.Detect(boss with {CastActionId=id},me,ally,null)==Incoming.Group,$"高伤预警 {id}");
        check(DuoDefense.Detect(boss,me,ally,null)==Incoming.Self,"剑士死刑本人");
        check(DuoDefense.Detect(boss with {CastTargetGameObjectId=22},me,ally,null)==Incoming.Partner,"剑士死刑队友");
        check(DuoDefense.Detect(boss with {CastElapsedSeconds=0},me,ally,null)==Incoming.None,"不过早消耗短减伤");
        check(DuoDefense.Detect(boss with {CastActionId=45461,CastTotalSeconds=17,CastElapsedSeconds=4},me,ally,null)==Incoming.Group,"火王连续接线前减伤");
        check(DuoDefense.Detect(boss with {CastActionId=46677},me,ally,null,false,true)==Incoming.None,"同职业延迟第二人");
        var quiet=boss with {IsCasting=false};
        var cannon=new SceneActor(10,10,1,new(),0,45836,new(),22,2);
        check(DuoDefense.Detect(quiet,me,ally,new([cannon],[]))==Incoming.Partner,"海王助手水炮目标");
        check(DuoDefense.Detect(quiet,me,ally,new([cannon with {Cast=45811}],[]))==Incoming.Group,"海王助手分散");
        check(DuoDefense.Detect(quiet,me with {CurrentHp=55},ally,null)==Incoming.SelfLow,"低血量主动保护");
        check(DuoDefense.Detect(quiet,me,ally with {CurrentHp=50},null)==Incoming.PartnerLow,"队友危险");
        check(DuoDefense.Detect(quiet,me with {CurrentHp=75},ally,null,true)==Incoming.DutyOnly,"已带深读铁壁保留原阈值");
        var pld=DuoDefense.Options(Incoming.Group,me,ally,false,true).ToArray();
        check(pld.First().Id==3540 && pld[1].Id==7535 && pld.All(a=>a.Id!=46941),"骑士幕帘、雪仇，无深读铁壁");
        check(!DuoDefense.Options(Incoming.Group,me,ally,false,false).Any(a=>a.Id==7535),"远离首领不空放雪仇");
        check(DuoDefense.Options(Incoming.Partner,me,ally,false,true).First() is {Id:7382,Target:DefenseTarget.Partner},"干预给队友");
        check(!DuoDefense.Options(Incoming.Partner,me,ally with {Position=new(40,0)},true,false).Any(),"搭档超距不自用减伤");
        var mch=DuoDefense.Options(Incoming.Group,ally,me,false,false).ToArray();
        check(mch.First().Id==16889 && mch[1] is {Id:2887,Target:DefenseTarget.Boss},"机工团队减伤和武装解除");
        check(DuoDefense.Options(Incoming.Group,ally with {Statuses=[new(1934,0,10)]},me,false,true).First().Id==2887,"已有远敏减伤不覆盖");
        check(DuoDefense.Options(Incoming.Self,me,ally,true,true).First().Id==46941,"单点先用已装备深读铁壁");
        check(!DuoDefense.Options(Incoming.None,me,ally,true,true).Any(),"平时不消耗防御技能");
        foreach(uint job in new uint[]{19,20,21,22,23,24,25,27,28,30,31,32,33,34,35,37,38,39,40,41,42})
            check(DuoDefense.Options(Incoming.Group,me with {Job=job},ally,false,true).Any(),$"职业 {job} 有减伤候选");
    }
}
