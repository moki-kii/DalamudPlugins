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
        var care=new HitCare();
        foreach(var (id,hp) in new (uint,uint)[]{(45518,225687),(46646,204224),(45836,208923)})
        {
            var injured=me with {CurrentHp=hp,MaxHp=288841};
            var cast=boss with {CastActionId=id,CastElapsedSeconds=0};
            care.Reset();
            if(id==45836) care.Update(100,quiet,injured,ally,new([cannon with {Target=11}],[]));
            else care.Update(100,cast,injured,ally,null);
            check(care.Buster && care.Patient(injured,ally)==injured,$"实测重击预疗 {id}");
            check(care.Patient(me with {CurrentHp=95},ally)==null,$"重击预疗上限 {id}");
            care.Attempt(200,Incoming.Self,true);
            check(!care.NeedsDefense(1600,Incoming.Self),$"同轮不重复交减伤 {id}");
            care.Update(2000,quiet,me,ally,null);
            check(care.Patient(me with {CurrentHp=84},ally)?.IsLocal==true,$"重击追奶 {id}");
            care.Update(4400,quiet,me,ally,null);
            check(!care.Active && care.Patient(me with {CurrentHp=84},ally)==null,$"重击追奶结束 {id}");
        }
        care.Update(5000,quiet,me,ally,new([cannon],[]));
        check(care.Patient(me,ally with {CurrentHp=94})?.GameObjectId==22,"水炮预疗搭档");
        care.Update(5100,quiet,me,ally,new([cannon with {Target=0}],[]));
        check(care.Patient(me with {CurrentHp=92},ally)!=null,"水炮未知目标保护双方");
        care.Reset();
        foreach(uint id in new uint[]{4615,4616})
        {
            care.Update(6000,quiet,me with {Statuses=[new(id,0,4)]},ally,null);
            check(care.Warning==Incoming.Group && care.Patient(me,ally with {CurrentHp=89})!=null,"火粉预疗 "+id);
        }
        check(DuoBattle.Patient(me with {CurrentHp=75},ally)!=null && DuoBattle.Patient(me with {CurrentHp=76},ally)==null,"常规治疗边界");
        check(DuoDefense.Options(Incoming.Self,ally,me,true,false,true).First().Id==46941,"机工重击铁壁优先");
        check(DuoDefense.Options(Incoming.Partner,ally,me,false,false,true).Any(x=>x.Id==16889),"机工搭档重击策动");
        var wipe=new WipeReturn();
        var partnerReturn=new WipeReturn();
        check(wipe.Poll(100,true) && !partnerReturn.Poll(100,false),"仅本人倒地立即检查返回，搭档不受影响");
        check(!wipe.Poll(1299,true) && wipe.Poll(1300,true),"返回弹窗未就绪时限频重试");
        check(!wipe.Poll(1400,false) && wipe.Recovering,"先复活的角色保留传送门续走");
        check(partnerReturn.Poll(1500,true),"搭档后倒地独立返回");
        partnerReturn.Reset();
        check(partnerReturn.Poll(1600,true),"重载时仍倒地可直接返回");
        check(wipe.Poll(1700,true),"再次倒地不受上一轮限频影响");
        wipe.Reset();
        check(!wipe.Recovering && !wipe.Poll(7200,false),"重置后存活不点击");
        const string returnLine="即将回到“深读商客奇谭”的开始地点。";
        check(WipeReturn.CanInspect(4,true) && WipeReturn.ReturnPrompt(returnLine),"双端状态4允许核对已显示的返回框");
        check(!WipeReturn.CanInspect(4,false),"状态4无确认框时不主动操作");
        check(WipeReturn.CanInspect(2,false) && WipeReturn.CanInspect(2,true),"保留正常复活状态唤窗和确认");
        check(new[]{0,1,3,5}.All(state=>!WipeReturn.CanInspect(state,true)),"存活、死亡过渡、复活中及其他状态不点击");
        check(WipeReturn.ReturnPrompt(returnLine+"\r\n\r\n※开战后进入封锁状态的区域，\r\n　只有在战斗结束后才能解除封锁。"),"国服确定/保留弹窗");
        check(WipeReturn.ReturnPrompt("  "+returnLine+"\n"),"单行返回提示带空白");
        check(WipeReturn.ReturnPrompt("确定要回到“深读商客奇谭”的开始地点吗？\n\n※倒计时"),"兼容返回问句");
        check(!WipeReturn.ReturnPrompt("即将回到“其他副本”的开始地点。") &&
              !WipeReturn.ReturnPrompt("确定要结束挑战？\n"+returnLine) &&
              !WipeReturn.ReturnPrompt("要接受复活吗？"),"拒绝其他副本、退本和复活邀请");
        check(WipeReturn.ReturnPrompt("确定要回到“商客奇谭”的开始地点吗？") &&
              !WipeReturn.ReturnPrompt("确定要结束挑战“商客奇谭”，回到“副本”的开始地点吗？"),"只代点返回开始地点");
        check(WipeReturn.FlowPrompt("要进入到迷宫内部吗？",1,20) && !WipeReturn.FlowPrompt("要进入到迷宫内部吗？",21,20) &&
            !WipeReturn.FlowPrompt("是否离开？",1,20),"仅确认刚交互的流向");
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
