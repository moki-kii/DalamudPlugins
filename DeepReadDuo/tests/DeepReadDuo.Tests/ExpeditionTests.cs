using DeepReadDuo.Core;

internal static class ExpeditionTests
{
    public static void Run(Action<bool,string> check)
    {
        var claimedRooms=new HashSet<Room>();
        foreach(var room in Expedition.Rooms.Where(r=>r.Boss!=null))
        {
            PersonalChestStep Step(long now,bool present=false,bool opened=false,bool clicked=false)
                =>room.PersonalChest(claimedRooms.Contains(room.Id),present,opened,clicked,now,301600);
            check(room.Flow!=0 && Step(300000)==PersonalChestStep.Wait &&
                Step(360000)==PersonalChestStep.Wait,"门已可用但未交互，进房数分钟后仍等个人箱 "+room.Id);
            check(Step(300000,true)==PersonalChestStep.Interact,"迟到的个人箱先开 "+room.Id);
            check(Step(302000,true,clicked:true)==PersonalChestStep.Interact,"交互后仍未开启则重试 "+room.Id);
            check(Step(301599,clicked:true)==PersonalChestStep.Wait &&
                Step(301600,clicked:true)==PersonalChestStep.Confirm,"点击后消失需等交互窗口 "+room.Id);
            check(Step(300001,true,true)==PersonalChestStep.Confirm,"确认已开箱 "+room.Id);
            claimedRooms.Add(room.Id);
            check(Step(600)==PersonalChestStep.Complete,"本轮团灭返回已领场地可直接找门 "+room.Id);
        }
        claimedRooms.Clear();
        check(Expedition.Rooms.Where(r=>r.Boss!=null).All(r=>
            r.PersonalChest(claimedRooms.Contains(r.Id),false,false,false,360000,0)==PersonalChestStep.Wait),
            "新副本不继承三个场地的已领状态");
        check(Expedition.Rooms.Single(r=>r.Id==Room.Start).PersonalChest(false,false,false,false,600,0)
            ==PersonalChestStep.Complete,"起点不等待个人箱");
        check(Expedition.Rooms.Single(r=>r.Id==Room.Vault).PersonalChest(false,true,false,false,600,0)
            ==PersonalChestStep.Interact,"宝库仍需领取个人箱");
        var repair=new RepairSync();
        repair.OnVaultDurability(29,"local");
        check(repair.NeedLocalRepair && !repair.CanLeaderQueue && Expedition.VaultRosterReady(1,1,2,0,1),
            "队友先退且已发修理信号，本端仍可完成宝库");
        check(Expedition.VaultRosterReady(1,1,2,0,0) && Expedition.VaultRosterReady(1,1,2,2,2),"本轮已确认，跨服列表消失允许收尾");
        check(!Expedition.VaultRosterReady(1,0,0,0,1) && !Expedition.VaultRosterReady(1,1,2,3,2) &&
            !Expedition.VaultRosterReady(1,1,2,0,4) && !Expedition.VaultRosterReady(3,1,2,0,1),"无本轮记录、换搭档、多人或换号均拦截");
        long since=0;
        bool Ready(long t,bool empty=true,bool paired=false,bool shared=true,bool personal=true)
            =>Expedition.VaultReadyToLeave(personal,shared,paired,empty,t,ref since);
        check(!Ready(100) && !Ready(9900) && !Ready(10000,false) && !Ready(11000) && Ready(21000),
            "错过双件列表需连续空十秒，期间有战利品则重新计时");
        check(!Ready(22000,shared:false) && !Ready(33000,personal:false) && !Ready(34000,paired:true) &&
              Ready(36500,paired:true),"两个箱都开，正常结算空列表两秒半才能退本");
        check(repair.NeedLocalRepair && !repair.CanLeaderQueue,"退本后仍应修理并阻止抢排");
        check(Expedition.Locate(new(-596.6f,773))?.Id==Room.Start,"入口");
        check(Expedition.Locate(new(0,0))==null,"拒绝未知位置");
        check(Expedition.Locate(new(-515,880))?.Id==Room.Vault,"宝库");
        foreach(var r in Expedition.Rooms.Where(r=>r.Boss!=null))
        {
            check(Expedition.Locate(new(r.Gate.X,r.Gate.Z+32))==r,"落地");
            check(Expedition.Locate(r.Entry)==r && r.Entry.Inside(r.Boss!,1),"进场点");
            check(Expedition.Locate(r.Box)==r && r.Box.Inside(r.Boss!),"个人箱");
        }
        var labels=new[]{"人鱼的石舞台","火仙女佩莉","刚剑试炼场","领取报酬"};
        HashSet<Room> done=[];
        check(Expedition.Vote(labels,done)==1,"按名称投票");
        done.Add(Room.Pari);
        check(Expedition.Vote(labels,done)==2,"剑士第二");
        done.Add(Room.Sword);
        check(Expedition.Vote(labels,done)==0,"海女第三");
        check(Expedition.Vote(["领取报酬"],done)<0,"不提前去宝库");
        done.Add(Room.Sea);
        check(Expedition.Vote(labels,done)==3,"最后领取");
        check(Expedition.Vote(["取消","退出副本"],done)<0,"不自动退出");
        check(Expedition.Vote(["剑术大师","刚剑试炼场"],[])<0,"拒绝歧义");
        check(Expedition.Pair(100,[(100,4,99),(500,1,11),(100,2,99)],out var a,out var b) &&
            a==2 && b==4,"顺序颠倒和相同物品按箱内序号识别");
        check(!Expedition.Pair(100,[(100,1,99)],out _,out _),"等待两件奖励");
        check(!Expedition.Pair(100,[(100,1,99),(100,1,44)],out _,out _),"拒绝重复序号");
        check(!Expedition.Pair(100,[(100,1,99),(110,2,44)],out _,out _),"拒绝混箱");
        foreach(var choice in Enum.GetValues<RewardChoice>())
        {
            check(Expedition.Resolve(choice,true,true,true)==choice,"尊重投点设置");
            check(Expedition.Resolve(choice,false,false,false)==RewardChoice.Manual,"不可投时保留手动");
        }
        check(Expedition.Resolve(RewardChoice.Need,false,true,true)==RewardChoice.Manual,"不可需求不降级");
        var cfg=new DuoConfig {FirstReward=RewardChoice.Pass,SecondReward=RewardChoice.Greed,AutoRequeue=false,AutoDutyBoost=false};
        var round=System.Text.Json.JsonSerializer.Deserialize<DuoConfig>(System.Text.Json.JsonSerializer.Serialize(cfg))!;
        check(round.FirstReward==RewardChoice.Pass && round.SecondReward==RewardChoice.Greed && !round.AutoRequeue && !round.AutoDutyBoost,"独立持久化");
        var legacy=System.Text.Json.JsonSerializer.Deserialize<DuoConfig>("{\"Version\":5,\"PreferredSlot\":1,\"FirstReward\":1,\"SecondReward\":3}")!;
        check(legacy.AutoRequeue && legacy.AutoDutyBoost,"旧配置默认启用自动循环与本内辅助");
        var sea=BossCatalog.Darya;
        var center=Planar.From(sea.Center);
        SceneActor Dot(uint id,float delay,Planar pos)=>new(10,10,0x233C,pos,0,id,pos,0,delay);
        var grid=new ArenaRoute(sea,new([Dot(45835,1,center),Dot(45835,4,center.Moved(Cardinal.East,12))],[])).Sample();
        check(grid[20,20]==2 && grid[32,20]==1 && grid[1,1]==0,"轮廓区分先炸晚炸和空地");
    }
}