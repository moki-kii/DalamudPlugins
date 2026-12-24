using EventRoster;

int checks = 0;
void Check(bool ok, string test)
{
    if (!ok) throw new Exception(test);
    checks++;
}

uint sequence = 0;
void Five(Roster r, string caster, string target, long at, Evidence kind = Evidence.Heal)
{
    for (int i = 0; i < 5; i++)
        r.ObserveCast(caster, kind == Evidence.Heal ? 124u : 7557u, ++sequence, at, [target], kind);
}
var roster = new Roster();
Player[] rows = [
    new(1,"南瓜@甲",4,1,5,"",7), new(2,"南瓜@乙",4,0,6,"",8), new(3,"治疗@甲",3,1,2,"",6),
    new(4,"治疗@乙",3,1,1,"",5), new(5,"队员@乙",1,0,7,"",1), new(6,"本队@甲",0,2,8,"本队")
];
Check(roster.Resolve([.. rows,rows[0]],0).Length == 6, "跨服和去重");
Check(roster.Resolve(rows,0).Count(e => e.Team == Roster.Unknown) == 5, "无依据");
Five(roster,rows[2].Key,rows[0].Key,100);
Five(roster,rows[2].Key,rows[1].Key,100);
Five(roster,rows[3].Key,rows[4].Key,200);
Five(roster,rows[3].Key,rows[5].Key,200);
var result = roster.Resolve(rows,300);
string Team(int i) => result.Single(e => e.Player == rows[i]).Team;
Check(Team(0) == Team(1) && Team(0) == Team(2) && Team(0) != Team(3), "独立小队");
Check(Team(5) == "本队" && Team(3) == Team(4), "直读优先");
Check(result.Single(e => e.Matches(4,1,Team(0),"南瓜")).Player == rows[0], "女猫筛选");
Check(result.Single(e => e.Matches(4,1,Team(0),"南瓜",7)).Player == rows[0], "部族筛选");
Check(!result.Any(e => e.Matches(4,1,Team(0),"南瓜",8)), "部族不匹配");
var old = Team(0);
result = roster.Resolve(rows.Reverse(),400);
Check(Team(0) == old, "顺序变化");
Five(roster,rows[3].Key,rows[0].Key,500);
result = roster.Resolve(rows,500);
Check(Team(0) == old && Team(0) != Team(4), "已锁队伍不合并");
result = roster.Resolve(rows,90100);
Check(Team(1) == old && Team(0) == old, "超时仍锁定");
roster.Manual[rows[1].Key] = "第 01 队";
roster.Excluded.Add(rows[0].Key);
result = roster.Resolve(rows,91000);
Check(Team(1) == "第 01 队" && Team(0) == old, "手动");
var tab = Roster.Export(result);
Check(!tab.Contains(rows[0].Key) && tab.Contains("角色@原服\t种族\t部族\t性别\t小队\t依据\t疾跑次数\t距离(m)") && tab.Contains("南瓜@乙\t猫魅族\t护月之民\t男") && tab.Split('\n').Length == 6, "排除与导出");
var gang = Enumerable.Range(1,9).Select(n => new Player((uint)n,$"P{n}",1,1,3)).ToArray();
roster.Clear();
foreach (var p in gang) Five(roster,"P1",p.Key,100000);
Check(roster.Resolve(gang,100010).All(e => e.Team == Roster.Unknown), "超员冲突");
Check(roster.Resolve(gang.Take(8),100020).Length == 9, "超员离开仍保留");
roster.Clear();
Check(roster.Resolve([],100030).Length == 0, "清空");
Check(new uint[]{124,186,3600,24286}.All(Roster.IsPartyHeal) && !Roster.IsPartyHeal(120), "群疗白名单");
Entry[] sample = [
    new(rows[0],"第 10 队","手动",false) { Sprints = 4 },
    new(rows[1],Roster.Unknown,"无依据",false),
    new(rows[2] with {Race=4,Tribe=8},"第 02 队","手动",false),
    new(rows[3],"推测 01","群疗",false) { Sprints = 2 },
    new(rows[4],"本队","直读",true),
    new(rows[5] with {Race=8,Sex=1,Tribe=16},"本队","直读",false)
];
Dictionary<string,string>[] ReadExport(Entry[] input, bool accept)
{
    using var bytes = new MemoryStream();
    ExcelExport.Write(bytes,input,accept);
    bytes.Position = 0;
    using var zip = new System.IO.Compression.ZipArchive(bytes);
    System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    return zip.Entries.Select(part => {
        using var stream = part.Open();
        return System.Xml.Linq.XDocument.Load(stream);
    }).Where(doc => doc.Root?.Name == ns+"worksheet").Select(doc =>
        doc.Descendants(ns+"c").ToDictionary(c => c.Attribute("r")!.Value,c => c.Value)).ToArray();
}
var pages = ReadExport(sample,false);
var detail = pages[0];
var cats = pages[1];
var tribes = pages[2];
Check(pages.Length == 3 && cats.Keys.Count(k => k.EndsWith("1")) == 16 &&
      tribes.Keys.Count(k => int.Parse(new string(k.Where(char.IsDigit).ToArray())) == 1) == 32,"三工作表与16/32列");
Check(detail["A2"] == "第 01 队" && !detail.ContainsKey("A3") && detail["A4"] == "第 02 队" && !detail.ContainsKey("A5") && detail["A6"] == "第 10 队","队号排序与小队空行");
Check(detail["B6"] == "南瓜" && detail["C6"] == "甲" && detail["D6"] == "猫魅族" && detail["E6"] == "逐日之民" && detail["F6"] == "女" && detail["H1"] == "疾跑次数" && detail["H6"] == "4","明细含部族与疾跑次数");
var multiTeam = ReadExport([
    new(new(1,"甲一@甲",3,1,1,"本队",5),"本队","直读",false),
    new(new(2,"甲二@甲",3,0,2,"本队",6),"本队","直读",false),
    new(new(3,"乙一@甲",4,1,3,"友队 1",7),"友队 1","直读",false),
    new(new(4,"乙二@甲",4,0,4,"友队 1",8),"友队 1","直读",false)
], false)[0];
Check(multiTeam["A2"] == "第 01 队" && multiTeam["A3"] == "第 01 队" && !multiTeam.ContainsKey("A4") &&
      multiTeam["A5"] == "第 02 队" && multiTeam["A6"] == "第 02 队" && !multiTeam.ContainsKey("A7"),"同队紧挨不同队空一行且末尾不空");
Check(cats["H2"] == "第 02 队  治疗@甲" && cats["H3"] == "第 10 队  南瓜@甲" && cats["P2"].Contains("本队@甲"),"分列顺序");
Check(tribes["N2"] == "第 10 队  南瓜@甲" && tribes["O2"] == "（未确认）  南瓜@乙" &&
      tribes["P2"] == "第 02 队  治疗@甲" && tribes["AF1"] == "维埃拉族·山林之民 女" &&
      tribes["AF2"] == "第 01 队  本队@甲","部族分列与32列列名");
foreach (var key in new[]{"南瓜@乙","治疗@乙"})
    Check(detail.Single(p => p.Value.Contains(key)).Key.StartsWith("J") && cats.Values.Single(v => v.Contains(key)) == $"（未确认）  {key}","待确认同步分类");
Check(detail.Values.Single(v => v.Contains("治疗@乙")).Contains("拉拉菲尔族·平原之民 女  疾跑 2次"),"待确认含部族与疾跑次数");
Check(!pages.Any(page => page.Values.Any(v => v.Contains("队员@乙") || v == "队员")),"取消入选");
Check(ReadExport(sample,true)[1]["F2"] == "第 03 队  治疗@乙" && ReadExport(sample,true)[2]["J2"] == "第 03 队  治疗@乙","确认推测");
Check(ReadExport([sample[1]],false)[1]["G2"] == "（未确认）  南瓜@乙","全部待确认");
var noTribe = ReadExport([new Entry(new Player(98,"旧档@甲",3,1,5),Roster.Unknown,"无依据",false)],false);
Check(noTribe[0]["J2"].Contains("拉拉菲尔族 女  疾跑 0次") && !noTribe[0]["J2"].Contains("未知") &&
      noTribe[1]["F2"] == "（未确认）  旧档@甲" && !noTribe[2].Values.Any(v => v.Contains("旧档@甲")),"未知部族降级处理");
Check(Roster.TribeName(5) == "平原之民" && Roster.TribeName(6) == "沙漠之民" &&
      Roster.TribeName(0) == "未知" && Roster.TribeName(99) == "未知","部族映射与越界保护");
var mixed = ReadExport([..sample, new Entry(new Player(99,"一号@甲",4,1,5),Roster.Unknown,"无依据",false)],false);
Check(mixed[1]["H4"] == "（未确认）  一号@甲","未确认排在已分队玩家之后");

foreach (var (action,status) in new (uint,ushort)[]{
    (7557,1199),(3540,727),(16471,1894),(65,102),(3557,786),(16889,1951),(7520,1297),
    (34675,3685),(25868,2711),(16552,1878),(24298,2618),(186,297),(33218,1822)})
    Check(Roster.Classify(action,14,0,status) == Evidence.Buff,$"目标增益 {action}");
Check(Roster.Classify(124,4,0,0) == Evidence.Heal,"保留零数值治疗结算");
Check(Roster.Classify(7557,14,128,1199) == Evidence.None &&
      Roster.Classify(7557,15,0,1199) == Evidence.None &&
      Roster.Classify(7557,20,0,1199) == Evidence.None,"忽略施法者效果及无效状态");
Check(Roster.Classify(7557,14,0,297) == Evidence.None &&
      Roster.Classify(185,14,0,297) == Evidence.None &&
      Roster.Classify(0,14,0,0) == Evidence.None,"排除错误状态、单体鼓舞和空值");
var mixedRoster = new Roster();
Five(mixedRoster,rows[0].Key, rows[0].Key, 100, Evidence.Buff);
Five(mixedRoster,rows[0].Key, rows[5].Key, 100, Evidence.Buff);
Check(mixedRoster.Resolve(rows,100).All(e => !e.Inferred),"自身与直读不参与推断");
Five(mixedRoster,rows[0].Key, rows[1].Key, 100, Evidence.Heal);
Five(mixedRoster,rows[2].Key, rows[1].Key, 200, Evidence.Buff);
Five(mixedRoster,rows[3].Key, rows[4].Key, 200, Evidence.Buff);
var inferred = mixedRoster.Resolve(rows,201);
Check(inferred.Count(e => e.Source == "群疗+增益") == 3 && inferred.Count(e => e.Source == "增益") == 2 &&
      inferred.Where(e => e.Inferred).Select(e => e.Team).Distinct().Count() == 2,"混合证据、独立增益队");
var unconfirmed = ReadExport(inferred,false);
Check(unconfirmed[1].Values.Count(s => s.StartsWith("（未确认）")) == 5 &&
      unconfirmed[0].Keys.Count(k => k.StartsWith("J")) == 6,"混合推测待核实");
var confirmed = ReadExport(inferred,true);
Check(confirmed[1].Values.All(s => !s.StartsWith("（未确认）")) &&
      confirmed[0].Values.Contains("群疗+增益") && confirmed[0].Values.Contains("增益"),"确认混合推测导出");
Five(mixedRoster,rows[0].Key, rows[1].Key, 300, Evidence.Buff);
Check(mixedRoster.Resolve(rows,90100).Count(e => e.Source == "增益") == 2,"已锁定的证据持续保留");
Check(mixedRoster.Resolve(rows,90200).Count(e => e.Inferred) == 5,"长时间不拆分");
mixedRoster.Clear();
Check(!mixedRoster.Resolve([],90201).Any(e => e.Inferred),"清除所有推测记录");
foreach (var p in gang) Five(mixedRoster,"P1",p.Key,100000,p.Id % 2 == 0 ? Evidence.Buff : Evidence.Heal);
Check(mixedRoster.Resolve(gang,100010).All(e => e.Team == Roster.Unknown),"混合推测超员保护");

foreach (var (action,status) in new (uint,ushort)[] {
    (13002,1651),(16557,1890),(24311,2613),(24311,2643),(25868,2712),
    (34686,3687),(22355,2443),(41608,4247),(37031,3896),(3613,956),(3585,297),
    (18304,2114),(37035,3899),(3559,2216),(49082,5320)})
    Check(Roster.Classify(action,14,0,status) == Evidence.Buff,$"增益结算 {action}/{status}");
Check(Roster.Classify(12992,4,0,500) == Evidence.Heal, "文理愈疗");
Check(Roster.Classify(13002,14,0,1198) == Evidence.None &&
      Roster.Classify(7556,14,0,1651) == Evidence.None &&
      Roster.Classify(13002,14,128,1651) == Evidence.None &&
      Roster.Classify(12969,14,0,1642) == Evidence.None, "排除旧醒神、错配、自身与文理单体");
var statusRoster = new Roster();
var map = gang.ToDictionary(p => p.Id,p => p.Key);
void RefreshStatuses(long now)
{
    for(uint i=1;i<=7;i++) statusRoster.TrackStatus(1,i,1651);
    statusRoster.TrackStatus(1,9,297);
    statusRoster.TrackStatus(1,9,1642);
    statusRoster.TrackStatus(0,9,1651);
    statusRoster.TrackStatus(999,9,1651);
    statusRoster.CollectStatuses(map,now);
}

RefreshStatuses(100);
Check(statusRoster.Resolve(gang,100).Count(e=>e.Inferred && e.SharedCasts==1)==7,"醒神状态补录1次即成队，忽略单体盾和未知来源");
RefreshStatuses(200);
Check(statusRoster.Resolve(gang,200).Count(e=>e.Inferred && e.SharedCasts==1)==7 && statusRoster.Resolve(gang,200).Count(e=>!e.Inferred && e.SharedCasts==0)==2,"重复扫描只计一次");
statusRoster.Clear();
RefreshStatuses(300);
Check(statusRoster.Resolve(gang,300).All(e=>e.SharedCasts==0),"清空后不重复录入残留状态");
statusRoster.CollectStatuses(map,400);
RefreshStatuses(500);
Check(statusRoster.Resolve(gang,500).Count(e=>e.SharedCasts==1)==7,"消失后重新施加可识别");
RefreshStatuses(90500);
Check(statusRoster.Resolve(gang,90500).Count(e=>e.SharedCasts==1)==7,"持续状态不重复计数");

var car = new Roster();
var eight = gang.Take(8).Select(p=>p.Key).ToArray();
car.ObserveCast("P1",13002,10,1000,eight,Evidence.Buff);
car.ObserveCast("P1",13002,10,1100,eight,Evidence.Buff);
for(uint i=2;i<=8;i++) car.TrackStatus(1,i,1651);
car.CollectStatuses(map,1250);
Check(car.Resolve(gang,1250).Count(e=>e.Inferred && e.SharedCasts==1)==8,"八人醒神结算、重复包和状态补录只算一次并立即成队");
car.ObserveCast("P2",186,11,2000,[..eight,"P3"],Evidence.Heal|Evidence.Buff);
car.ObserveCast("P3",124,12,3000,eight,Evidence.Heal);
car.ObserveCast("P4",7557,13,4000,eight,Evidence.Buff);
var one = car.Resolve(gang,4000);
Check(one.Count(e=>e.Inferred && e.SharedCasts==1)==8 && one.Select(e=>e.Team).Distinct().Count()==2,"单次群疗或小队增益覆盖即成队");
Check(ReadExport(one,true)[1].Values.Count(v=>v.StartsWith("（未确认）"))==1,"单次达标自动导出");


car.ObserveCast("P5",124,14,5000,eight,Evidence.Heal);
var five = car.Resolve(gang,5000);
Check(five.Count(e=>e.Inferred && e.SharedCasts==1)==8 && five.Select(e=>e.Team).Distinct().Count()==2,"后续施法保持同一锁定小队");
Check(ReadExport(five,true)[1].Values.Count(v=>v.StartsWith("（未确认）"))==1,"达标自动导出");
car.ObserveCast("P1",124,15,6000,["P9"],Evidence.Heal);
Check(car.Resolve(gang,6000).Single(e=>e.Player.Key=="P9").Team==Roster.Unknown,"一次交叉不能并入达标小队");
Check(car.Resolve(gang,91000).Count(e=>e.Inferred)==8,"第一次命中仍有效");
var reversed = new Roster();
reversed.TrackStatus(1,2,1651);
reversed.CollectStatuses(map,500);
reversed.ObserveCast("P1",13002,20,550,["P2"],Evidence.Buff);
Check(reversed.Resolve(gang,600).First(e=>e.Player.Key=="P2").SharedCasts==1,"先收到状态再收到结算");
var partial = new Roster();
partial.ObserveCast("P1",124,1,1000,eight[..7],Evidence.Heal);
var partialSeven = partial.Resolve(gang,1000);
Check(partialSeven.Count(e=>e.Inferred)==7 && partialSeven.Single(e=>e.Player.Key=="P8").Team==Roster.Unknown,"漏掉的人暂未入队");
partial.ObserveCast("P1",124,2,2000,["P8"],Evidence.Heal);
Check(partial.Resolve(gang,2000).Count(e=>e.Inferred)==8 && partial.Resolve(gang,2000).Where(e=>e.Inferred).Select(e=>e.Team).Distinct().Count()==1,"补放一次群疗即可并入有空位的锁定小队");


var trip = new Roster();
var path = Path.Combine(Path.GetTempPath(), $"EventRoster-{Guid.NewGuid():N}.json");
try
{
    Check(!trip.TryBeginScan(1), "默认不启动后台采集");
    trip.SetCollecting(true);
    Check(trip.TryBeginScan(10) && !trip.TryBeginScan(759) && trip.TryBeginScan(760),
        "后台扫描不依赖绘制且保持750毫秒间隔");
    trip.Save(path);
    var resumed = Roster.Load(path);
    Check(resumed.Collecting && resumed.TryBeginScan(1), "重载后自动恢复后台采集");
    resumed.SetCollecting(false);
    Check(!resumed.TryBeginScan(9000000), "停止后不再扫描");
    resumed.SetCollecting(true);
    Check(resumed.TryBeginScan(2), "再次启动立即采集");
    resumed.Clear();
    Check(!resumed.Collecting && !resumed.TryBeginScan(3000), "清空后不自动重新采集");
    trip.ObserveCast("P1",124,1,3600000L,eight[..7],Evidence.Heal);
    var first = trip.Resolve(gang,15000000);
    Check(first.Count(e=>e.Inferred && e.SharedCasts==1)==7, "单次跨小时锁队");
    trip.Save(path);
    trip = Roster.Load(path);
    Check(trip.Resolve([],0).Count(e=>!e.Visible && e.Inferred && e.SharedCasts==1)==7,"重载后保留视野外锁队状态");
    var legacy = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    legacy.Remove("Collecting");
    legacy["Frozen"] = false;
    foreach (var node in legacy["Players"]!.AsArray()) node!.AsObject().Remove("Tribe");
    File.WriteAllText(path,legacy.ToJsonString());
    var migrated = Roster.Load(path);
    Check(!migrated.Collecting && migrated.Resolve([],0).Length==9 &&
          migrated.Resolve([],0).All(e=>e.Player.Tribe==0),"旧版名单升级保留数据且不自行开启");
    var enriched = migrated.Resolve([gang[0] with {Race=3,Tribe=6}],10);
    Check(enriched.Single(e=>e.Player.Key=="P1").Player.Tribe==6 && migrated.Dirty,"旧档重扫可补齐部族");
    trip.SetCollecting(true);
    trip.ObserveCast("P2",13002,125,100,eight,Evidence.Buff);
    var complete = trip.Resolve(gang,101);
    string locked = complete.Single(e=>e.Player.Key=="P1").Team;
    Check(complete.Count(e=>e.Inferred && e.Team==locked)==8,"重载后补齐第八人仍归属原锁定队");
    Five(trip,"P1","P9",200);
    var extra = trip.Resolve([gang[8]],201);
    Check(extra.Count(e=>e.Team==locked)==8 && extra.Single(e=>e.Visible).Team==Roster.Unknown,"第九人不能拆队");
    Check(trip.Resolve([gang[0] with {Id=777,Direct="本队"}],99999999).Count(e=>e.Team==locked)==8,"实体编号或队伍变化不解锁");
    trip.Manual["P2"]="第 12 队";
    trip.Excluded.Add("P9");
    trip.SetCollecting(false);
    trip.Save(path);
    trip = Roster.Load(path);
    var offline = trip.Resolve([],0);
    Check(!trip.Collecting && offline.Length==9 && offline.All(e=>!e.Visible) && offline.Count(e=>e.Team==locked)==7 &&
          offline.Single(e=>e.Player.Key=="P2").Team=="第 12 队" && offline.Single(e=>e.Player.Key=="P9").Excluded,"保存冻结名单及手动修改");
    Check(ReadExport(offline,true)[1].Count==24,"视野外玩家仍导出");
    trip.TrackStatus(1,2,1651);
    trip.CollectStatuses(map,500);
    trip.Clear();
    trip.Save(path);
    Check(!File.ReadAllText(path).Contains("P1"), "清空后不保存上车角色名");
    trip=Roster.Load(path);
    Check(!trip.Collecting && trip.Resolve([],100).Length==0 && trip.Manual.Count==0 && trip.Excluded.Count==0,"手动清空持久化");
    Check(trip.Resolve(gang,200).All(e=>e.Team==Roster.Unknown && e.SharedCasts==0),"下车重新累计");

    // 疾跑（冲刺 Action 3 / Status 50）计数、双通道去重、持久化与清空测试
    Check(Roster.IsSprintEffect(14, 50) && Roster.IsSprintEffect(15, 50) &&
          !Roster.IsSprintEffect(14, 4209) && !Roster.IsSprintEffect(14, 1199) && !Roster.IsSprintEffect(4, 50), "仅识别冲刺状态 50，忽略慢跑与群体加速");
    var sprintRoster = new Roster();
    sprintRoster.ObserveSprint("P1", 100, 1000);
    sprintRoster.ObserveSprint("P1", 100, 1100); // 同序列号重复包
    sprintRoster.TrackSprintStatus(1);
    sprintRoster.CollectStatuses(map, 1500); // 结算后状态补录不重复计
    Check(sprintRoster.Resolve(gang, 1500).Single(e => e.Player.Key == "P1").Sprints == 1, "疾跑结算、重复包与紧随状态只计 1 次");
    // 20 秒非战斗疾跑期间进出范围不重复计数
    sprintRoster.CollectStatuses(map, 5000);
    sprintRoster.TrackSprintStatus(1);
    sprintRoster.CollectStatuses(map, 12000);
    Check(sprintRoster.Resolve(gang, 12000).Single(e => e.Player.Key == "P1").Sprints == 1, "同一疾跑期间进出范围不重复计");
    // 60 秒后仅靠状态补录再次计数
    sprintRoster.CollectStatuses(map, 30000);
    sprintRoster.TrackSprintStatus(1);
    sprintRoster.CollectStatuses(map, 70000);
    Check(sprintRoster.Resolve(gang, 70000).Single(e => e.Player.Key == "P1").Sprints == 2, "60 秒后再次疾跑状态补录可计第 2 次");
    // 先收到状态再收到结算包（3 秒内合并为 1 次）
    sprintRoster.TrackSprintStatus(2);
    sprintRoster.CollectStatuses(map, 71000);
    sprintRoster.ObserveSprint("P2", 101, 71500);
    Check(sprintRoster.Resolve(gang, 71500).Single(e => e.Player.Key == "P2").Sprints == 1, "先状态后结算合并为 1 次");
    // 团灭重置后短时间新序列号结算包仍正常计第 2 次
    sprintRoster.ObserveSprint("P2", 102, 82000);
    Check(sprintRoster.Resolve(gang, 82000).Single(e => e.Player.Key == "P2").Sprints == 2, "新序列号疾跑结算可计第 2 次");
    // 持久化与旧档兼容
    sprintRoster.Save(path);
    var loadedSprint = Roster.Load(path);
    Check(loadedSprint.Resolve([], 0).Single(e => e.Player.Key == "P1").Sprints == 2 &&
          loadedSprint.Resolve([], 0).Single(e => e.Player.Key == "P2").Sprints == 2, "重载后保留疾跑次数");
    // 重载时保留活跃疾跑基线（P2 在保存前仍处于疾跑状态），不重复计数
    loadedSprint.TrackSprintStatus(2);
    loadedSprint.CollectStatuses(map, 71000);
    Check(loadedSprint.Resolve(gang, 71000).Single(e => e.Player.Key == "P2").Sprints == 2, "重载后持续中的疾跑不重复计数");
    // 旧档无 Sprints 字段兼容为 0
    var oldSprintNode = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    oldSprintNode.Remove("Sprints");
    oldSprintNode.Remove("ActiveSprintStatuses");
    File.WriteAllText(path, oldSprintNode.ToJsonString());
    Check(Roster.Load(path).Resolve([], 0).All(e => e.Sprints == 0), "旧档缺省疾跑字段默认 0 次");
    // 清空后归零且残留疾跑（P2）不重复记
    sprintRoster.Clear();
    sprintRoster.TrackSprintStatus(2);
    sprintRoster.CollectStatuses(map, 83000);
    Check(sprintRoster.Resolve(gang, 83000).All(e => e.Sprints == 0), "清空本车后疾跑归零且不误记残留状态");
}
finally { File.Delete(path); }
Console.WriteLine($"{checks} checks passed");


