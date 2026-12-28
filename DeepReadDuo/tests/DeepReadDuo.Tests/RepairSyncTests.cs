using DeepReadDuo.Core;

internal static class RepairSyncTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== 自动修理装备：耐久阈值、队频 1/2 同步、20s 重发与海都坐标换算 ==");

        var approach=new RepairApproach();
        check(!approach.CanInteract(4.5f,100) && !approach.CanInteract(3.4f,200) &&
              approach.CanInteract(3.2f,250),"修理首次靠近到 3.2m");
        approach.Sent(300); approach.Sent(1600);
        check(!approach.CanInteract(3.1f,1700) && approach.CanInteract(2.6f,1900),"两次未弹窗继续靠近至 2.6m");
        approach.Reset();
        check(!approach.CanInteract(3.9f,2000) && !approach.CanInteract(3.5f,3100) &&
              !approach.CanInteract(3.5f,4200) && approach.CanInteract(3.5f,4300),"柜台阻挡 1.2 秒才允许就地交互");
        check(!approach.CanInteract(4.1f,8000) && !approach.CanInteract(float.NaN,9000) &&
              approach.Interactions==0,"修理距离兜底有上限且新任务重置");
        var control=new EncounterControl();
        control.SyncRepair(1000,0);
        float l=1,f=1,r=1;
        check(!control.Allows(99,1050) && control.FilterWalk(1050,ref l,ref f,ref r) && l==0 && f==0 && r==0,
            "修理途中独占普通步行和目标");
        control.SyncRepair(1200,123);
        check(control.Allows(123,1210) && !control.Allows(124,1210) && control.Allows(0,1210),
            "修理只放行当前商人或清除目标");
        check(control.Allows(124,1550) && !control.FilterWalk(1550,ref l,ref f,ref r),"修理接管不续期自动释放");
        control.SyncRepair(1800,123);control.Release();
        check(control.Allows(124,1800) && !control.Active(1800),"停止修理立即释放");
        var sync = new RepairSync();
        check(sync.OnPartyChat("测试乙","1")==0 && sync.OnPartyChat("测试乙","2")==0 && sync.CanLeaderQueue,"普通队聊不影响自动修理");
        const string question="要修理当前所有装备吗？费用：123金币";
        check(!RepairSync.CanConfirm(0,1200,123,question) && !RepairSync.CanConfirm(1000,1200,123,"支付123金币？"), "无操作或仅金额的对话不点确认");
        check(!RepairSync.CanConfirm(1000,10000,123,question) && !RepairSync.CanConfirm(1000,1500,12,question) && RepairSync.CanConfirm(1000,1500,123,question), "仅本次修理窗口限时同价确认");
        check(RepairSync.MayRequest(99,0,0,100,false) && !RepairSync.MayRequest(100,0,0,100,false) && !RepairSync.MayRequest(null,0,0,100,false), "99% 可以修，满耐久与未读到耐久不发请求");
        check(!RepairSync.MayRequest(99,1,100,2599,false) && RepairSync.MayRequest(99,1,100,2600,false) && !RepairSync.MayRequest(99,3,100,5000,false) && !RepairSync.MayRequest(99,1,100,5000,true), "无响应限次退避，付款后禁止重试");
        check(!RepairSync.IsRepaired(null) && !RepairSync.IsRepaired(20) && !RepairSync.IsRepaired(99) && RepairSync.IsRepaired(100),"修理后必须读到满耐久");
        var dev=System.Text.Json.JsonSerializer.Deserialize<DuoConfig>("""{"Version":5,"LogEnabled":true,"PreferredSlot":1}""")!;
        check(!new DuoConfig().LogEnabled && !dev.LogEnabled && dev.PreferredSlot==DuoSlot.One, "新角色与开发版升级均默认关闭记录");
        dev.LogEnabled=true;
        check(System.Text.Json.JsonSerializer.Deserialize<DuoConfig>(System.Text.Json.JsonSerializer.Serialize(dev))!.LogEnabled, "正式版手动开启日志可重载");
        check(sync.CanLeaderQueue, "初始状态允许队长排本");
        check(!sync.OnVaultDurability(30, "测试甲"), "耐久刚好 30% 不触发修理");
        check(sync.CanLeaderQueue && !sync.NeedLocalRepair, "30% 不置位修理标记");

        sync.OnEnterDuty();
        check(sync.OnVaultDurability(29, "测试甲"), "耐久 29% (<30%) 在宝库立刻触发发 1");
        check(sync.NeedLocalRepair && !sync.CanLeaderQueue && sync.PendingCount == 1, "触发后标记本机需修理并阻断队长排本");
        check(!sync.OnVaultDurability(10, "测试甲"), "同一轮宝库只触发一次发 1，不重复刷屏");

        // 队员（跨服图标前缀）发 1，队长必须等双方都发 2 才能排本
        check(sync.OnPartyChat("\uE05D测试乙", " [DRD] 1 ") == 1, "识别带私用区图标的跨服小队成员发送 1");
        check(sync.PendingCount == 2 && !sync.CanLeaderQueue, "两人都发 1 时需等两人均发 2");
        check(sync.OnPartyChat("测试乙", "111") == 0 && sync.OnPartyChat("测试乙", "233") == 0, "普通聊天数字不误判为 1/2 信号");

        // 本机先修好发 2，仍需等搭档发 2
        sync.OnLocalRepairCompleted("测试甲", 10_000);
        check(!sync.NeedLocalRepair && sync.PendingCount == 1 && !sync.CanLeaderQueue, "本机修完后搭档未发 2 时队长仍不排本");

        // 搭档发 2（无图标）也能匹配同一归一化发言者并放行排本
        check(sync.OnPartyChat("测试乙", RepairSync.Complete) == 2, "识别搭档发 2");
        check(sync.PendingCount == 0 && sync.CanLeaderQueue, "所有 1 都有对应 2 后队长允许排本");

        // 队员发 2 后若队长未排本，每 20 秒重发一次 2；一旦进队列立刻停止重发
        var member = new RepairSync();
        member.OnVaultDurability(15, "测试乙");
        member.OnLocalRepairCompleted("测试乙", 100_000);
        check(!member.ShouldResendTwo(isLeader: false, inQueueOrDuty: false, now: 119_999), "未满 20 秒不重发 2");
        check(member.ShouldResendTwo(isLeader: false, inQueueOrDuty: false, now: 120_000), "满 20 秒队员重发一次 2");
        check(!member.ShouldResendTwo(isLeader: false, inQueueOrDuty: false, now: 139_999), "重发后重新计时 20 秒");
        check(member.ShouldResendTwo(isLeader: false, inQueueOrDuty: false, now: 140_000), "再满 20 秒继续重发 2");
        check(!member.ShouldResendTwo(isLeader: true, inQueueOrDuty: false, now: 160_000), "队长身份不触发队员重发 2");
        check(!member.ShouldResendTwo(isLeader: false, inQueueOrDuty: true, now: 160_000), "进入排本队列后立即停止重发 2");
        check(!member.SentTwo, "进队列后清除 SentTwo 标志");

        // 进新副本自动清空上一轮残留
        sync.OnPartyChat("测试乙", RepairSync.Request);
        sync.OnEnterDuty();
        check(sync.CanLeaderQueue && !sync.LocalCheckedVault && !sync.NeedLocalRepair, "进入新副本重置全部修理同步状态");

        // 海都下层甲板 (SizeFactor=200, Offset=0,0) 坐标换算核验
        var crystal = RepairSync.MapToWorld(9.5f, 11.2f, 200, 0, 0);
        var mender = RepairSync.MapToWorld(6.3f, 12.3f, 200, 0, 0);
        check(crystal.X is > -95f and < -80f && MathF.Abs(crystal.Z) < 10f, $"海都大水晶坐标换算正确 ({crystal.X:F1},{crystal.Z:F1})");
        check(mender.X is > -255f and < -240f && mender.Z is > 45f and < 60f, $"海都修理工 (6.3, 12.3) 坐标换算正确 ({mender.X:F1},{mender.Z:F1})");
    }
}
