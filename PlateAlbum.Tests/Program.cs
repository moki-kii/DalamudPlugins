using Lumina;
using Lumina.Excel.Sheets;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
#pragma warning disable CS8618
    private Plugin(GameData game) => data = game.Excel;
#pragma warning restore CS8618

    static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
        Console.WriteLine("PASS  " + test);
    }

    static void Main(string[] args)
    {
        Check(Positions(false,false) == (754,145) && Positions(true,false) == (270,879),"标准人物靠右、反转靠左，装饰物在对侧");
        Check(Positions(false,true)==Positions(true,false) && Positions(true,true)==Positions(false,false),"手动互换只影响预览");
        Check(DisplayMode(true,Mode.PlateOnly)==Mode.PlateOnly && DisplayMode(false,Mode.PlateOnly)==Mode.Original
            && DisplayMode(true,Mode.Self)==Mode.Self && DisplayMode(true,Mode.Original)==Mode.Original,"三种预览模式与无铭牌回退");
        Check(UniqueOption(["黑色","白色","紫色"],0,"黑色","紫色")==2 &&
            UniqueOption(["黑色","白色","紫色"],0,"白色","紫色")==-1,"铭牌菜单按当前值和目标名称核对");
        Check(UniqueOption(["黑色","紫色","紫色"],0,"黑色","紫色")==-1 &&
            UniqueOption(["黑色","白色"],0,"黑色","紫色")==-1,"重名和缺失选项不点击");
        Check(SkipReason(false)!=null && SkipReason(null)!=null && SkipReason(true)==null,"未解锁和未知条件自动跳过");
        Check(SameField(369,395,25) && SameField(424,450,25) &&
            !SameField(369,450,25) && !SameField(424,395,25),"上下排标题与选项不串行");
        Check(SameField(369*1.5f,395*1.5f,25*1.5f) && !SameField(369,float.NaN,25),"界面缩放与异常坐标");
        var errors = CharaViewPortrait.PortraitError.CameraTooClose | CharaViewPortrait.PortraitError.Obstructed;
        Check(EditorResult(errors,true)==0 && EditorResult(errors,false)==errors,"构图选项仅在指定编辑器内生效");
        Check(EditorResult((CharaViewPortrait.PortraitError)63,true)==(CharaViewPortrait.PortraitError)63,"未知构图状态保持原判定");
        var a = new ExportedPortraitData { CameraZoom=160, BannerTimeline=51 };
        var b=a;
        Check(ComparePose(a,b).Contains("参数一致"),"重开参数一致");
        b.CameraPosition.X=(Half)0.75f;
        b.CameraZoom=161;
        b.Expression=18;
        var diff=ComparePose(a,b);
        Check(diff.Contains("镜头位置") && diff.Contains("缩放") && diff.Contains("表情") && !diff.Contains("灯光"),"重开核对列出参数变化");
        if (args.Length == 0) return;
        using var game = new GameData(args[0],new LuminaOptions{DefaultExcelLanguage=Lumina.Data.Language.ChineseSimplified});
        var p = new Plugin(game);
        Check(!p.Settled(0,"甲",1,0) && !p.Settled(0,"甲",1,200) &&
            p.Settled(0,"甲",1,300) && !p.Settled(0,"甲",1,600), "等待加载与单次采集");
        Check(!p.Settled(0,"乙",1,700) && p.Settled(0,"乙",1,1000), "同槽换人");
        CharaViewCharacterData gear = default;
        gear.ClassJobId = 19;
        gear.ItemIds[0] = 1601;
        gear.ItemStain0Ids[0] = 2;
        ExportedPortraitData pose = new() { BannerTimeline=10,Expression=2,BannerBg=1 };
        Check(p.Motion(129) == "绅士风度", "特殊动作与图标核对");
        var d = new Plate(2,1,2,[1],true);
        var e = p.Describe("甲",0,"铭牌",gear,pose,2,2,d);
        var party = p.Describe("乙",0,"小队",gear,pose,null,null,null);
        Check(p.Describe("丙",0,"铭牌",gear,pose,2,2,d with {Base=1}).Details.Contains("未解析 #1"),"空名称保留编号");
        Check(e.Details.Contains("微笑") && e.Details.Contains("灰色") && e.Details.Contains("月桂叶")
            && e.Details.Contains("行礼") && e.Details.Contains("风化短剑") && e.Details.Contains("苍白灰") && !e.Details.Contains("未解析") && e.Items.Length == 1, "国服铭牌、肖像、装备和染剂名称");
        Check(!party.Details.Contains("铭牌底色") && party.Details.Contains("未读取"),"缺失边框不推测");
        FFXIVClientStructs.FFXIV.Component.GUI.AtkImageNode layer = default;
        var none = ReadLayer(&layer,[]);
        var empty = p.Describe("甲",0,"最优队员",gear,pose,none,none,null);
        Check(none==1 && empty.Details.Contains("相框　无  #1") && empty.Details.Contains("贴饰　无  #1")
            && p.Condition("相框",1)==1 && p.Condition("贴饰",1)==1,"隐藏图层对应国服无需解锁的无选项");
        layer.AtkResNode.NodeFlags |= FFXIVClientStructs.FFXIV.Component.GUI.NodeFlags.Visible;
        Check(ReadLayer(null,[])==null && ReadLayer(&layer,[])==null,"缺少节点和可见但未加载的图层仍为未知");
        var mixed = p.Describe("乙",0,"小队",gear,pose,none,2,null);
        Check(mixed.Details.Contains("相框　无  #1") && mixed.Details.Contains("贴饰　月桂叶"),"小队相框与贴饰分别判断");
        var sample = p.Describe("示例",0,"铭牌",gear,new ExportedPortraitData { BannerTimeline=92,Expression=19,BannerBg=160 },
            73,69,new Plate(77,0,0,[354,336,337,338],false));
        Check(sample.Rows.Count(x=>x.Title!=null)==13 && sample.Rows.Single(x=>x.Title=="肖像外框").Id==336 &&
            sample.Rows.Single(x=>x.Title=="相框").Id==73 && sample.Rows.Single(x=>x.Title=="动作").Id==92,
            "示例的八项铭牌与五项肖像独立标记");
        Check(p.Condition("铭牌底色",77)==527 && p.Condition("肖像外框",336)==527 &&
            p.Condition("铭牌装饰物",338)==527 && p.Condition("背景",160)==466 &&
            p.Condition("相框",73)==1 && p.Condition("贴饰",69)==344 &&
            p.Condition("表情",19)==1 && p.Condition("动作",92)==1,"核对国服解锁条件");
        Check(party.Rows.Single(x=>x.Title=="相框").Id==null && p.Condition("相框",999999)==null,
            "未知相框无解锁结论");
        var pixels = Picture.Resize([1,2,3,0,9,9,9,9,11,12,13,30,9,9,9,9],1,2,8,87);
        Check(pixels.Length==192*315*4 && pixels[0]==3 && pixels[2]==1 && pixels[3]==255 &&
            pixels[^4]==13 && pixels[^1]==255,"BGRA 行填充与透明度处理");
        var rgba = Picture.Resize([1,2,3,0,4,5,6,0],2,1,8,28);
        Check(rgba[0]==1 && rgba[^4]==4 && rgba[^2]==6 && rgba[^1]==255,"RGBA 缩放与不透明输出");
        bool rejected = false;
        try { Picture.Resize([0],1,1,4,28); } catch (InvalidDataException) { rejected=true; }
        Check(rejected,"拒绝截断的纹理数据");
        var expressionZero = p.Describe("示例",0,"铭牌",gear,new ExportedPortraitData { BannerTimeline=51,Expression=0,BannerBg=162 },
            1,42,new Plate(6,0,0,[185,527,769,538],true));
        Check(expressionZero.Details.Contains("未单独指定  #0") && p.ExpressionName(1).Contains("平常")
            && p.ExpressionName(18).Contains("右飞眼") && p.ExpressionName(255).Contains("未解析"),"区分无单独表情、平常、右飞眼和未知表情");
        Check(p.Condition("表情",0)==1 && p.Condition("表情",18)==1 && p.Condition("表情",14)==2,
            "表情解锁条件保留独立编号");
        uint Kit(uint id) {
            var key = p.Condition("铭牌外框",id)!.Value;
            var c = p.data.GetSheet<BannerCondition>().GetRow(key);
            return c.UnlockType1==9 ? c.UnlockCriteria1[0].RowId : 0;
        }
        Check(Kit(527)==196 && Kit(769)==341 && Kit(538)==199,"游末邦、瓦纳迪尔、旧萨雷安教材编号");
        p.ResetUnlocks(1); p.confirmed[778]=true; p.unlocks[778]=true;
        p.ResetUnlocks(2);
        Check(p.checkedCharacter==2 && p.confirmed.Count==0 && p.unlocks.Count==0,"切换角色清空两层解锁缓存");
        p.entries.AddRange([e,party]);
        p.query = "微笑";
        Check(p.Matches(e) && !p.Matches(party), "分类检索");
        p.plates = false;
        p.starred = true;
        Check(!p.Matches(party), "隐藏未收藏");
        party.Star = true;
        Check(p.Matches(party), "收藏");
        var row = new AgentBannerEditorState.DatasetEntry {RowId = 7};
        var ptr = &row;
        var set = new AgentBannerEditorState.Dataset { UnlockedEntries = &ptr, UnlockedEntriesCount=1,MaxUnlockedEntriesCount=1 };
        Check(Available(set,7) && !Available(set,8) && !Available(default,7), "编辑器可用列表校验");
        pose.CameraPosition.X = Half.NaN;
        Check(!Finite(pose), "拒绝非法镜头");
        Check(Unique(p.data.GetSheet<BannerFrame>().Select(r=>(r.RowId,r.Image)),191002) == 2 &&
            Unique(p.data.GetSheet<BannerDecoration>().Select(r=>(r.RowId,r.Image)),192002) == 2,"相框和贴饰图标反查");
        Check(Unique([(1u,12),(2u,12)],12)==null && Unique([(1u,12)],0)==null &&
            Unique([(1u,12)],11)==null,"重复、空和未知图标均不猜测");
        var preset = p.data.GetSheet<CharaCardDesignPreset>().GetRow(1);
        var known = new Plate((ushort)preset.BasePlate.RowId,(byte)preset.TopBorder.RowId,(byte)preset.BottomBorder.RowId,
            [(ushort)preset.Accent.RowId,(ushort)preset.Backing.RowId,(ushort)preset.PatternOverlay.RowId,
             (ushort)preset.PlateFrame.RowId,(ushort)preset.PortraitFrame.RowId],false);
        Check(p.Design(known).Preset == preset.Name.ExtractText() && p.Design(known).Parts.Length == 9,"完整预设与布局核对");
        Check(p.Design(d).Parts[1].Id == 1 && !p.Design(d with {Decorations=[1,2]}).Complete,"按游戏花纹槽归类并拒绝冲突");
        var original = p.Design(d);
        var wanted = p.Design(d with { Base=3 });
        var job = new Application(e,wanted,original,1,2);
        Check(Evaluate(job,original,1)==Step.Select,"只选择有差异的项目");
        job.WaitUntil = 500;
        Check(Evaluate(job,original,2)==Step.Wait && Evaluate(job,wanted,3)==Step.Done &&
            Evaluate(job,original,501)==Step.Stop,"等待实际读回与超时停止");
        Check(Evaluate(job,p.Design(d with { Base=4 }),4)==Step.Stop &&
            Evaluate(job,p.Design(d with { Flip=false }),4)==Step.Stop,"意外结果或其他项改变时停止");
        job.Cycling=true;
        Check(Evaluate(job,p.Design(d with { Base=4 }),4)==Step.Advance &&
            Evaluate(job,wanted,4)==Step.Done,"箭头切换允许中间值并在目标编号停下");
        Check(Evaluate(job,p.Design(d with { Flip=false }),4)==Step.Stop &&
            Evaluate(job,original,501)==Step.Stop,"切换时其他行变化或超时停止");
        List<ButtonBox> buttons=[new(1873,375,36,36,1),new(1922,375,36,36,2),
            new(2002,375,52,52,3),new(1873,465,36,36,4),new(1922,465,36,36,5),
            new(1920,1190,250,50,6)];
        Check(FindNext(buttons,333,422)==2 && FindNext(buttons,422,512)==5,
            "选中本行右箭头，排除详细列表和保存");
        Check(FindNext(buttons,333,512)==0 && FindNext(buttons,1100,1250)==0,
            "拒绝歧义按钮和单独保存按钮");
        List<ButtonBox> narrow=[new(1956,282,24,24,1),new(2005,282,24,24,2),
            new(2085,280,52,52,3),new(1668,280,510,40,4),new(1956,372,24,24,5),new(2005,372,24,24,6)];
        Check(FindNext(narrow,239,329)==2 && FindNext(narrow,329,419)==6,"间距超过按钮宽两倍也能匹配");
        Check(FindNext(narrow.Select(x=>new ButtonBox(x.X/2,x.Y/2,x.Width/2,x.Height/2,x.Node)).ToList(),119.5f,164.5f)==2,
            "缩放后仍按行距识别");
        narrow.RemoveAt(0);
        Check(FindNext(narrow,239,329)==0,"左箭头缺失不误触详情按钮");
        List<ButtonBox> captured=[new(1795,588,356,32,87),new(2341,588,24,32,86),
            new(2309,566,32,32,33),new(2233,572,24,24,32),new(2185,572,24,24,31),new(1779,572,260,24,2)];
        Check(FindNext(captured,533,623)==32,"实测底色行选中 32，排除 33、86 和嵌套复选框");
        Check(FindNext(captured,533,623,true)==31,"识别实测底色左箭头");
        Check(ShorterLeft(0,97,98) && !ShorterLeft(0,1,98) && !ShorterLeft(0,-1,98),"顶部装饰索引 0 到 97 优先向左");
        var fishing=p.Design(new Plate(79,101,0,[1,343],false));
        var partialPlate=p.Design(new Plate(3,101,0,[11],false));
        Check(Differences(fishing,partialPlate).SequenceEqual(["铭牌底色","铭牌花纹","铭牌背衬"]),"顶部和布局已改时仍报告三项差异");
        Check(Differences(fishing,fishing).Length==0,"全部九项一致");
        var reportJob=new Application(e,fishing,partialPlate,1,1);
        reportJob.Skips.Add("铭牌底色（未解锁）");
        for(int k=0;k<9;k++) p.NextField(reportJob,0);
        Check(reportJob.Reports.All(x=>!string.IsNullOrEmpty(x)) && reportJob.Reports[0].Contains("未解锁") &&
            reportJob.Reports[3].Contains("原本一致"),"完整保留九项结果和跳过原因");
        captured.RemoveAll(b=>b.Node==32);
        Check(FindNext(captured,533,623)==0,"缺少右箭头时不误点详细列表");
        Check(Retryable(job,original,501) && !Retryable(job,wanted,501),"无响应时可重试，意外改动不重试");
        job.Retries=2;
        Check(!Retryable(job,original,501),"箭头重试有上限");
        Check(!ReturnedToStart([3,4,5,6],5) && ReturnedToStart([3,4,5,6],3),"中间重复不算遍历完成");
        Check(!Stable(job,5,100) && !Stable(job,6,120) && Stable(job,6,175),"确认连续稳定读数");
        var raw = new ExportedPortraitData();
        Check(!ValidCamera(raw),"相机和目标重合时拒绝");
        raw.CameraPosition.X = (Half)1.5f;
        Check(ValidCamera(raw),"有限原始镜头可用于试演");
        raw.CameraTarget.Y = Half.PositiveInfinity;
        Check(!ValidCamera(raw),"拒绝非有限镜头");
        p.preview = e;
        p.selfPicture = new Picture();
        p.trial = new Trial(1,2,3,4,5);
        p.swapSides = true;
        p.preview = party;
        Check(p.trial == null && p.selfPicture == null && !p.swapSides,"切换记录时释放自己的试演并重置方向");
        p.preview = e;
        var shot = new Picture();
        p.Remember(e,shot,"保留自己的背景");
        p.preview = party;
        Check(p.selfPicture == null,"其他记录不串用试演图");
        p.preview = null;
        p.preview = e;
        Check(ReferenceEquals(p.selfPicture,shot) && p.selfMessage=="保留自己的背景","回看时复用对应试演图和提示");
        p.selected = p.preview = p.pendingDelete = e;
        p.Remove(e);
        Check(p.snapshots.Count == 0 && p.selfPicture == null,"删除记录同步释放试演缓存");
        Check(p.entries.Single() == party && p.selected == null && p.preview == null && p.pendingDelete == null,"单条删除与解除引用");
        for (int i=1;i<Capacity;i++) p.Store(p.Describe(i.ToString(),0,"小队",gear,pose,null,null,null));
        foreach(var item in p.entries.Take(TrialCapacity)) p.Remember(item,new Picture(),"");
        p.preview = party;
        p.Remember(p.entries[TrialCapacity],new Picture(),"");
        Check(p.snapshots.Count == TrialCapacity && p.snapshots.Any(s=>s.Owner==party) &&
            !p.snapshots.Any(s=>s.Owner==p.entries[1]),"试演图按最近使用保留32份");
        p.ClearTrials();
        Check(p.selfPicture==null && p.snapshots.Count==0,"退出登录释放全部试演图");
        p.preview = null;
        var first = p.entries[1];
        Check(p.Store(e) && p.entries.Count == Capacity && !p.entries.Contains(first) && p.entries.Contains(party),"满额淘汰最早未收藏记录");
        foreach(var item in p.entries) item.Star=true;
        Check(!p.Store(first) && p.entries.Count == Capacity,"全部收藏时拒绝新增");
        p.selected = e;
        p.Clear();
        Check(p.entries.Count == 0 && p.selected == null && p.query == "", "清除会话");
    }
}
