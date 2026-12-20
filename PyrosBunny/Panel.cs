using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using PyrosBunny.Core;
using static Dalamud.Bindings.ImGui.ImGui;

namespace PyrosBunny;

internal sealed class Panel(Hunt hunt, IGameGui gui, Navigation navigation, Survey survey,
    BunnyTrigger trigger, Action<bool> setTrigger, FateLoop loop, Action<bool> setLoop,
    Configuration config, Action<PlayMode> setMode, Action save, IslandCycle island, Action startRound,
    Action<bool,bool> setRegionMode, DualScheduler dual, YAxisNearbyWatcher nearby,
    Func<YAxisDecision> yAxisDecision, Action<bool>? onVisibilityChanged=null)
{
    private static readonly Vector4 Jade = new(0.42f, 0.92f, 0.78f, 1);
    private static readonly Vector4 Amber = new(1, 0.8f, 0.42f, 1);
    private static readonly string[] Modes=["1  手动胡萝卜 · 仅定位和插旗","2  vnavmesh · 内置输出",
        "3  vnavmesh · BossMod 输出","4  vnavmesh · 其他输出插件"];
    private static readonly string[] Regions=["南兔 · 35 级（单区）","北兔 · 46 级（单区）","南北双兔自动轮转（南优先）"];
    private readonly LogosOptions logosOptions=new();
    private int direction;
    private int band;
    private string? mapError;
    private bool visible;
    private bool confirmClearNearbyWhitelist;
    public bool Visible
    {
        get => visible;
        set
        {
            if (visible==value) return;
            visible=value;
            onVisibilityChanged?.Invoke(value);
        }
    }
    public Vector3 Player;
    public uint Job;

    public void Clear()
    {
        trigger.Cancel();
        survey.End();
        navigation.Clear();
        mapError = null;
        direction = band = 0;
    }

    public void Close()
    {
        Visible = false;
        StopAll();
    }

    public void StopAll()
    {
        island.Cancel();
        loop.Stop();
        trigger.Cancel();
        survey.End();
        navigation.SetAuto(false);
    }

    public void Mark(Location point)
    {
        if (!hunt.Guided) return;
        mapError = gui.OpenMapWithMapLink(Hunt.Pyros, Hunt.MapId, point.World)
            ? null : "地图暂时无法打开，请稍后重试。";
    }

    private static Vector2 Map(Vector3 p) => MapUtil.WorldToMap(new Vector2(p.X, p.Z), 0, 0, 100);

    public void Draw()
    {
        if (!Visible) return;
        var em = GetFontSize();
        SetNextWindowSize(new Vector2(27 * em, 28 * em), ImGuiCond.FirstUseEver);
        SetNextWindowSizeConstraints(new Vector2(24 * em, 12 * em), new Vector2(float.MaxValue));
        var shown = Visible;
        var expanded = Begin(hunt.Display("涌火南兔寻宝###PyrosBunny"), ref shown, ImGuiWindowFlags.None);
        try
        {
            if (!shown) Close();
            else if (expanded) DrawContents();
        }
        finally { End(); }
    }

    private void DrawMode()
    {
        var index=(int)config.Mode-1;
        SetNextItemWidth(-1);
        if (Combo("##mode",ref index,Modes,Modes.Length)) setMode((PlayMode)(index+1));
    }

    private void DrawStats()
    {
        var stats=hunt.North ? config.NorthTotals : config.Totals;
        if (!CollapsingHeader($"累计开箱 {stats.Bronze+stats.Silver+stats.Gold} 次###lootTotals")) return;
        TextWrapped($"青铜 {stats.Bronze}   白银 {stats.Silver}   黄金 {stats.Gold}");
        TextWrapped($"治愈碎晶 {stats.Healing}   守势碎晶 {stats.Protective}");
        TextDisabled("仅统计本插件确认的自动开箱，保存在本地。");
    }

    private void DrawOptions()
    {
        var magia=config.AutoMagia;
        if (Checkbox("自动调魔素板（南雷、北水），以太耗尽时开箱后补充",ref magia))
        { config.AutoMagia=magia; save(); }
        var delay=config.FightDelaySeconds;
        SetNextItemWidth(GetFontSize()*7);
        if (InputInt("FATE 刷新后几秒开打",ref delay))
        {
            config.FightDelaySeconds=Math.Clamp(delay,0,FateLoop.DelayLimit);
            save();
        }
        TextWrapped($"0–{FateLoop.DelayLimit} 秒，下一轮生效。先同步，倒计时结束后再选怪。");
        var renew=config.RenewIsland;
        if (Checkbox("循环开箱后自动换岛",ref renew)) { config.RenewIsland=renew; save(); }
        if (renew)
        {
            var minutes=config.RenewMinutes;
            SetNextItemWidth(GetFontSize()*8);
            if (InputInt("剩余不足几分钟换岛",ref minutes))
            {
                config.RenewMinutes=Math.Clamp(minutes,1,IslandCycle.MaxMinutes);
                save();
            }
            TextDisabled($"1–{IslandCycle.MaxMinutes} 分钟 · 默认 {IslandCycle.DefaultMinutes} 分钟");
        }
        logosOptions.Draw(config,Job,save);
        var spread=config.SpreadInCombat;
        if (Checkbox("在技能射程内分散站位，避开密集人群",ref spread)) { config.SpreadInCombat=spread; save(); }
        if (hunt.North || config.DualRegion)
        {
            var west=config.WestTransit;
            if (Checkbox("北兔/双兔 · 利用岛内以太之光传送（西行/返程/跨区/修理）",ref west))
            { config.WestTransit=west; save(); }
            TextDisabled("N01–N09、N11 经耐热/碳酸岩往返，跨区联动北点与龙星观测站。");
            var yOffset=config.NorthYOffset;
            if (Checkbox("北兔 · 启用 Y 轴偏移，按附近玩家自动调整",ref yOffset))
            { config.NorthYOffset=yOffset; save(); }
            if (yOffset)
            {
                var meters=Core.YAxisOffset.Normalize(config.NorthYOffsetMeters);
                if (ImGui.InputFloat("Y 轴偏移（米）",ref meters,0.5f,1f,"%.1f"))
                { config.NorthYOffsetMeters=Core.YAxisOffset.Normalize(meters); save(); }
                TextDisabled($"默认 {Core.YAxisOffset.DefaultMeters:F1} 米，范围 {Core.YAxisOffset.MinMeters:F1} 至 {Core.YAxisOffset.MaxMeters:F1} 米。");
                TextWrapped("取得北兔并开始自动寻宝后生效；FATE 和拿兔途中保持原样。附近没有其他非白名单玩家、扫描正常时，前往测量点或宝箱途中使用上方偏移，只走普通网格寻路，不再计算北区绕行。出现非白名单玩家、扫描失败或不可用时立即回到地面 0 米并恢复原有北区寻路；对方离开、加入白名单或扫描恢复后自动恢复偏移。");
                TextWrapped($"没有非白名单玩家靠近时，找到宝箱并接近后自动升到 {Core.YAxisOffset.ChestMeters:F1} 米摸箱；确认开箱获得奖励后自动回到地面 0 米。");
                DrawYAxisNearby(yAxisDecision());
            }
            var clear=config.ClearNorthGuard;
            if (Checkbox("北兔 · 等待 30 秒后尝试主动清理单只守箱怪",ref clear))
            { config.ClearNorthGuard=clear; save(); }
            TextWrapped("仅尝试元素等级不高于自己的单只普通怪。风险过高或仍无法挖掘时放弃本箱，返回等下一轮。");
        }
        var repair=config.RepairAfterChest;
        if (Checkbox("穿戴装备耐久低于 20% 时花金币修理",ref repair)) { config.RepairAfterChest=repair; save(); }
        var pause=config.PauseAtChest;
        if (Checkbox(hunt.Display("开箱后按南兔刷新时间安排返程"),ref pause)) { config.PauseAtChest=pause; save(); }
        if (pause) DrawReturnRange();
        var scatter=config.Scatter;
        if (Checkbox(hunt.North ? "围绕北兔 FATE 中心分散落点" : "围绕 X24.4 Y25.9 分散落点",ref scatter)) { config.Scatter=scatter; save(); }
    }

    private void DrawYAxisNearby(YAxisDecision decision)
    {
        switch (decision.Reason)
        {
            case YAxisOffsetReason.Travel:
                TextColored(Jade, $"当前：{decision.Meters:F1} 米 · 直达寻路，已暂停北区绕行");
                break;
            case YAxisOffsetReason.AtChest:
                TextColored(Jade, $"当前：{decision.Meters:F1} 米 · 已接近宝箱，正在摸箱");
                break;
            case YAxisOffsetReason.NearbyPlayer:
                if (!nearby.Available)
                    TextColored(Amber, "当前：0.0 米（地面）· 尚未确认周围无人，保守保持原样");
                else
                {
                    var nearest=nearby.NearestDistance>=0 ? $"，最近 {nearby.NearestDistance:0.0} 米" : "";
                    TextColored(Amber, $"当前：0.0 米（地面）· 附近有非白名单玩家{nearest}，偏移已暂停");
                }
                break;
            case YAxisOffsetReason.Inactive:
                TextDisabled("当前：0.0 米（地面）· 未在自动寻宝，或偏移接口不可用");
                break;
            default:
                TextDisabled("当前：0.0 米（地面）· 已停用");
                break;
        }
        var radius=Core.YAxisNearbyRules.NormalizeRadius(config.YAxisNearbyRadius);
        SetNextItemWidth(GetFontSize()*8);
        if (ImGui.InputFloat("附近玩家检测半径（米）",ref radius,1f,10f,"%.0f"))
        { config.YAxisNearbyRadius=Core.YAxisNearbyRules.NormalizeRadius(radius); save(); }
        TextDisabled($"{Core.YAxisNearbyRules.MinRadiusMeters:0}–{Core.YAxisNearbyRules.MaxRadiusMeters:0} 米 · 默认 {Core.YAxisNearbyRules.DefaultRadiusMeters:0} 米；只扫描其他玩家，白名单玩家不会关闭偏移。");
        if (nearby.Faulted)
        {
            TextColored(Amber,"扫描其他玩家失败，保守保持地面 0 米。");
            return;
        }
        if (!nearby.Available)
        {
            TextDisabled("进入涌火之地后自动开始扫描；扫描不可用时保持地面 0 米。");
            return;
        }
        TextWrapped($"检测范围内其他玩家：{nearby.Nearby.Count} 人");
        if (nearby.Nearby.Count==0) TextDisabled("检测范围内没有其他玩家。");
        for (var i=0;i<nearby.Nearby.Count;i++)
        {
            var player=nearby.Nearby[i];
            var listed=nearby.IsWhitelisted(player);
            TextWrapped($"{player.DisplayName} · {player.Distance:0.0} 米 · {(listed ? "白名单" : "非白名单")}");
            SameLine();
            if (listed)
            {
                if (SmallButton($"移出白名单##nearbyRemove{i}") && nearby.RemoveFromWhitelist(player)) save();
            }
            else if (SmallButton($"加入白名单##nearbyAdd{i}") && nearby.AddToWhitelist(player)) save();
        }
        var whitelist=config.YAxisNearbyWhitelist;
        if (whitelist.Count==0) return;
        Separator();
        TextWrapped($"已保存的白名单：{whitelist.Count} 人（在附近时不关闭 Y 轴偏移）");
        for (var i=whitelist.Count-1;i>=0;i--)
        {
            var entry=whitelist[i];
            if (entry==null) continue;
            TextWrapped(entry.DisplayName);
            SameLine();
            if (SmallButton($"移出白名单##savedNearbyRemove{i}") && nearby.RemoveWhitelistEntry(entry)) save();
        }
        if (!confirmClearNearbyWhitelist)
        {
            if (SmallButton("清空白名单##nearbyClear")) confirmClearNearbyWhitelist=true;
        }
        else
        {
            TextColored(Amber,"确认清空全部白名单？");
            if (SmallButton("确认清空##nearbyClearConfirm"))
            {
                nearby.ClearWhitelist();
                confirmClearNearbyWhitelist=false;
                save();
            }
            SameLine();
            if (SmallButton("取消##nearbyClearCancel")) confirmClearNearbyWhitelist=false;
        }
    }

    private void DrawReturnRange()
    {
        var first=config.ReturnLeadMin;
        var second=config.ReturnLeadMax;
        TextUnformatted("提前抵达");
        SameLine();
        SetNextItemWidth(GetFontSize()*3.5f);
        var changed=InputInt("##leadMin",ref first,0);
        var editing=IsItemActive();
        SameLine();
        TextUnformatted("至");
        SameLine();
        SetNextItemWidth(GetFontSize()*3.5f);
        changed|=InputInt("##leadMax",ref second,0);
        editing|=IsItemActive();
        SameLine();
        TextUnformatted("秒");
        SameLine();
        if (SmallButton("恢复默认##returnLead"))
        {
            first=ReturnLeadRange.DefaultMin;
            second=ReturnLeadRange.DefaultMax;
            changed=true;
        }
        // Avoid swapping the two fields in the middle of typing a multi-digit value.
        var range=new ReturnLeadRange(first,second);
        if (changed || !editing && first>second)
        {
            if (editing)
            {
                config.ReturnLeadMin=Math.Clamp(first,0,ReturnLeadRange.Limit);
                config.ReturnLeadMax=Math.Clamp(second,0,ReturnLeadRange.Limit);
            }
            else config.SetReturnRange(range);
            save();
        }
        TextWrapped(range.Min==range.Max ? $"每轮固定提前 {range.Min} 秒抵达。" :
            $"每轮随机提前 {range.Min}–{range.Max} 秒抵达，含两端。");
        TextDisabled($"可填 0–{ReturnLeadRange.Limit} 秒，两端相同则固定。");
        if (survey.ReturnSchedule is { } plan)
            TextWrapped($"本轮已定为提前 {plan.LeadSeconds} 秒，修改从下一轮生效。");
        else
        {
            var cycle=hunt.North ? SouthTiming.NorthSeconds : SouthTiming.SouthSeconds;
            TextWrapped($"按本轮开场后 {cycle/60} 分 {cycle%60} 秒估算下次刷新，时间不足或未知时立即返回。");
        }
    }

    public void DrawSettings()
    {
        if (island.Active) { TextWrapped(hunt.Display(island.Status)); return; }
        DrawMode();
        DrawStats();
        if (config.Mode==PlayMode.Manual)
        {
            TextWrapped("手动使用胡萝卜，悬浮窗显示候选位置和插旗入口。");
            return;
        }
        var automatic=trigger.Enabled;
        if (Checkbox(hunt.Display("拿到南兔后自动开始寻宝"),ref automatic)) setTrigger(automatic);
        DrawOptions();
    }

    public void DrawContents()
    {
        var em = GetFontSize();
        var regionIdx = config.DualRegion ? 2 : hunt.North ? 1 : 0;
        SetNextItemWidth(-1);
        if (Combo("##region", ref regionIdx, Regions, Regions.Length))
            setRegionMode(regionIdx == 1, regionIdx == 2);
        TextColored(Jade, hunt.North ? "涌火之地    /    46 级 · 困入岩石的幸福兔" : "涌火之地    /    35 级 · 瞄准珊瑚的幸福兔");
        if (config.DualRegion) TextDisabled(dual.Summary(Environment.TickCount64));
        Separator();
        if (island.Status.Length>0) TextWrapped(hunt.Display(island.Status));
        if (island.Active)
        {
            if (Button("停止换岛和循环")) StopAll();
            return;
        }
        DrawMode();
        DrawStats();
        if (config.Mode==PlayMode.Manual)
        {
            if (hunt.Guided) DrawHunt(em);
            else TextWrapped(hunt.Display("进入涌火之地，获得南兔后手动使用幸运胡萝卜。"));
            return;
        }
        if (config.Mode==PlayMode.External) TextWrapped("请自行开启其他插件的输出。本档只同步、选怪和移动。");
        if (config.Mode==PlayMode.BossMod) TextWrapped("沿用 BossMod 当前预设，未选预设时临时使用 VBM Default。");
        if (CollapsingHeader("战斗、开箱与返回设置"))
            DrawOptions();
        var cycle=loop.Enabled;
        if (Checkbox(hunt.Display("南兔循环 · 自动参战、寻宝、返回等下一轮"), ref cycle)) setLoop(cycle);
        if (loop.Status.Length>0) TextWrapped(hunt.Display(loop.Status));
        if (loop.Enabled) TextDisabled("自动同步 · /tz stop 全停");
        var startOnBunny=trigger.Enabled;
        if (Checkbox(hunt.Display("拿到南兔后自动开始寻宝"), ref startOnBunny)) setTrigger(startOnBunny);
        if (trigger.Pending)
        {
            if (Button("跳过本轮")) { setLoop(false); trigger.Cancel(); }
            SameLine();
        }
        if (trigger.Status.Length>0) TextWrapped(hunt.Display(trigger.Status));
        else if (trigger.Enabled) TextDisabled("已开启 · /tz stop 停止并关闭");
        Separator();
        if (hunt.Guided || hunt.State==HuntState.Waiting)
            DrawNavigation();
        switch (hunt.State)
        {
            case HuntState.Outside:
                TextWrapped("请进入优雷卡涌火之地。");
                return;
            case HuntState.Waiting:
                if (survey.Active || loop.Enabled) return;
                TextWrapped(trigger.Enabled ? hunt.Display("拿到南兔后先清理攻击你的普通敌怪，脱战后自动寻宝。") :
                    hunt.Display("等待「指引财宝」。获得南兔后可开始本轮自动寻宝。"));
                return;
            case HuntState.North or HuntState.South when hunt.WrongRegion:
                TextWrapped("持有另一区域的兔子，请切换南北兔。");
                return;
        }
        DrawHunt(em);
    }

    private void DrawNavigation()
    {
        if (survey.Active)
        {
            if (Button("停止本轮")) StopAll();
            SameLine();
            TextDisabled($"胡萝卜 {survey.Uses} 次 · /tz stop");
            TextWrapped(hunt.Display(survey.Status));
            if (survey.ReturnSchedule is { Depart:long depart } plan)
            {
                var now=Environment.TickCount64;
                static string Countdown(long ms)=>TimeSpan.FromMilliseconds(Math.Max(0,ms)).ToString(@"mm\:ss");
                TextColored(Jade,$"预计下轮 {Countdown(plan.Due-now)}    距出发 {Countdown(depart-now)}");
            }
            if (navigation.Active) TextWrapped(hunt.Display(navigation.Status));
            Separator();
            return;
        }
        if (hunt.Guided && !navigation.Active && !trigger.Pending)
        {
            if (Button("开始本轮自动寻宝")) startRound();
            SameLine();
            TextDisabled("复测 · 开箱 · 骑乘返回");
        }
        if (survey.Status.Length > 0) TextWrapped(hunt.Display(survey.Status));
        var automatic = navigation.Auto;
        if (Checkbox("手动测量时，唯一候选自动前往", ref automatic)) navigation.SetAuto(automatic);
        if (navigation.Active)
        {
            if (Button("停止寻路")) StopAll();
            SameLine();
            TextDisabled("/tz stop");
        }
        else if (hunt.Guided && hunt.Locator.Candidates.Count == 1)
        {
            if (Button("前往唯一候选")) navigation.Go(Player, Environment.TickCount64);
            SameLine();
            TextDisabled(navigation.Service);
        }
        else TextDisabled(navigation.Service);
        if (navigation.Status.Length != 0) TextWrapped(hunt.Display(navigation.Status));
        Separator();
    }

    private void DrawHunt(float em)
    {
        var solver = hunt.Locator;
        var count = solver.Candidates.Count;
        var measured = solver.Samples.Count;
        var here = Map(Player);
        TextUnformatted($"测量 {measured} 次     候选 {count} / 30     当前 X {here.X:F1}  Y {here.Y:F1}");
        if (measured > 0)
        {
            var last = solver.Samples[^1];
            var at = Map(last.Origin);
            TextColored(Jade, $"上次   {last.Hint}    X {at.X:F1}  Y {at.Y:F1}");
        }
        if (hunt.Warning is { } warning) TextWrapped(warning);
        if (mapError != null) TextColored(Amber, mapError);
        if (survey.Active)
            TextColored(Jade, "自动寻宝中 · 请勿手动移动或重复使用道具");
        else if (count == 1)
            TextColored(Amber, "仅剩一个候选点，请到附近使用胡萝卜确认。");
        else if (measured == 0)
            TextWrapped("站定使用幸运胡萝卜，插件会自动读取中文提示。");
        else
            TextWrapped("横向移动一段距离后站定，再次使用胡萝卜。");

        if (Button("撤销上次")) { Clear(); hunt.Undo(); }
        SameLine();
        if (Button("重新测量")) { Clear(); hunt.Reset(); }
        if (!survey.Active && CollapsingHeader("手动补录（在原地操作）"))
        {
            SetNextItemWidth(5 * em);
            Combo("##dir", ref direction, Hint.Directions, Hint.Directions.Length);
            SameLine();
            SetNextItemWidth(5 * em);
            Combo("##range", ref band, Hint.Bands, Hint.Bands.Length);
            SameLine();
            if (Button("记录当前位置"))
                navigation.Observe(new(Player, new Hint((Bearing)direction, (RangeBand)band), Environment.TickCount64));
        }
        if (solver.Samples.Count > 0 && CollapsingHeader("测量记录"))
        {
            foreach (var sample in solver.Samples.Reverse())
            {
                var origin = Map(sample.Origin);
                TextUnformatted($"{sample.Hint}    X {origin.X:F1}   Y {origin.Y:F1}");
            }
        }
        Separator();
        TextDisabled("按直线距离排序 · 点击坐标插旗");
        foreach (var candidate in solver.Candidates.OrderBy(c => Locator.Horizontal(c.World - Player)))
        {
            var distance = Locator.Horizontal(candidate.World - Player);
            var p = Map(candidate.World);
            if (config.Mode!=PlayMode.Manual && !survey.Active && !navigation.Active && solver.Samples.Count > 0 && solver.Candidates.Count > 1)
            {
                if (SmallButton($"前往##{candidate.Number}"))
                    navigation.Start(candidate, Player, Environment.TickCount64);
                SameLine();
            }
            if (Selectable($"#{candidate.Number:00}   X {p.X:F1}   Y {p.Y:F1}    {distance:F0} 码"))
                Mark(candidate);
        }
    }
}
