using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using PyrosBunny.Core;
using static Dalamud.Bindings.ImGui.ImGui;

namespace PyrosBunny;

internal sealed class Panel(Hunt hunt, IGameGui gui, Navigation navigation, Survey survey,
    BunnyTrigger trigger, Action<bool> setTrigger, FateLoop loop, Action<bool> setLoop,
    Configuration config, Action<PlayMode> setMode, Action save, IslandCycle island, Action startRound, Action<bool>? onVisibilityChanged=null)
{
    private static readonly Vector4 Jade = new(0.42f, 0.92f, 0.78f, 1);
    private static readonly Vector4 Amber = new(1, 0.8f, 0.42f, 1);
    private static readonly string[] Modes=["1  手动胡萝卜 · 仅定位和插旗","2  vnavmesh · 内置输出",
        "3  vnavmesh · BossMod 输出","4  vnavmesh · 其他输出插件"];
    private readonly LogosOptions logosOptions=new();
    private int direction;
    private int band;
    private string? mapError;
    private bool visible;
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
        if (hunt.State != HuntState.South) return;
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
        var expanded = Begin("涌火南兔寻宝###PyrosBunny", ref shown, ImGuiWindowFlags.None);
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
        var stats=config.Totals;
        if (!CollapsingHeader($"累计开箱 {stats.Bronze+stats.Silver+stats.Gold} 次###lootTotals")) return;
        TextWrapped($"青铜 {stats.Bronze}   白银 {stats.Silver}   黄金 {stats.Gold}");
        TextWrapped($"治愈碎晶 {stats.Healing}   守势碎晶 {stats.Protective}");
        TextDisabled("仅统计本插件确认的自动开箱，保存在本地。");
    }

    private void DrawOptions()
    {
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
        var repair=config.RepairAfterChest;
        if (Checkbox("穿戴装备耐久低于 20% 时花金币修理",ref repair)) { config.RepairAfterChest=repair; save(); }
        var pause=config.PauseAtChest;
        if (Checkbox("开箱后按南兔刷新时间安排返程",ref pause)) { config.PauseAtChest=pause; save(); }
        if (pause) DrawReturnRange();
        var scatter=config.Scatter;
        if (Checkbox("围绕 X24.4 Y25.9 分散落点",ref scatter)) { config.Scatter=scatter; save(); }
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
        else TextWrapped("按本轮开场后 10 分钟估算下次刷新，时间不足或未知时立即返回。");
    }

    public void DrawSettings()
    {
        if (island.Active) { TextWrapped(island.Status); return; }
        DrawMode();
        DrawStats();
        if (config.Mode==PlayMode.Manual)
        {
            TextWrapped("手动使用胡萝卜，悬浮窗显示候选位置和插旗入口。");
            return;
        }
        var automatic=trigger.Enabled;
        if (Checkbox("拿到南兔后自动开始寻宝",ref automatic)) setTrigger(automatic);
        DrawOptions();
    }

    public void DrawContents()
    {
        var em = GetFontSize();
        TextColored(Jade, "涌火之地    /    35 级 · 瞄准珊瑚的幸福兔");
        Separator();
        if (island.Status.Length>0) TextWrapped(island.Status);
        if (island.Active)
        {
            if (Button("停止换岛和循环")) StopAll();
            return;
        }
        DrawMode();
        DrawStats();
        if (config.Mode==PlayMode.Manual)
        {
            if (hunt.State==HuntState.South) DrawHunt(em);
            else TextWrapped("进入涌火之地，获得南兔后手动使用幸运胡萝卜。");
            return;
        }
        if (config.Mode==PlayMode.External) TextWrapped("请自行开启其他插件的输出。本档只同步、选怪和移动。");
        if (config.Mode==PlayMode.BossMod) TextWrapped("沿用 BossMod 当前预设，未选预设时临时使用 VBM Default。");
        if (CollapsingHeader("战斗、开箱与返回设置"))
            DrawOptions();
        var cycle=loop.Enabled;
        if (Checkbox("南兔循环 · 自动参战、寻宝、返回等下一轮", ref cycle)) setLoop(cycle);
        if (loop.Status.Length>0) TextWrapped(loop.Status);
        if (loop.Enabled) TextDisabled("自动同步 · /tz stop 全停");
        var startOnBunny=trigger.Enabled;
        if (Checkbox("拿到南兔后自动开始寻宝", ref startOnBunny)) setTrigger(startOnBunny);
        if (trigger.Pending)
        {
            if (Button("跳过本轮")) { setLoop(false); trigger.Cancel(); }
            SameLine();
        }
        if (trigger.Status.Length>0) TextWrapped(trigger.Status);
        else if (trigger.Enabled) TextDisabled("已开启 · /tz stop 停止并关闭");
        Separator();
        if (hunt.State is HuntState.South or HuntState.Waiting)
            DrawNavigation();
        switch (hunt.State)
        {
            case HuntState.Outside:
                TextWrapped("请进入优雷卡涌火之地。南兔事件位于地图 X 24.2，Y 26.3 附近。");
                return;
            case HuntState.Waiting:
                if (survey.Active || loop.Enabled) return;
                TextWrapped(trigger.Enabled ? "拿到南兔后先清理攻击你的普通敌怪，脱战后自动寻宝。" :
                    "等待「指引财宝」。获得南兔后可开始本轮自动寻宝。");
                return;
            case HuntState.North:
                TextWrapped("首次检测到「指引财宝」时位于北半岛。本轮暂停定位，仅支持南兔。");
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
            TextWrapped(survey.Status);
            if (survey.ReturnSchedule is { Depart:long depart } plan)
            {
                var now=Environment.TickCount64;
                static string Countdown(long ms)=>TimeSpan.FromMilliseconds(Math.Max(0,ms)).ToString(@"mm\:ss");
                TextColored(Jade,$"预计下轮 {Countdown(plan.Due-now)}    距出发 {Countdown(depart-now)}");
            }
            if (navigation.Active) TextWrapped(navigation.Status);
            Separator();
            return;
        }
        if (hunt.State == HuntState.South && !navigation.Active && !trigger.Pending)
        {
            if (Button("开始本轮自动寻宝")) startRound();
            SameLine();
            TextDisabled("复测 · 开箱 · 骑乘返回");
        }
        if (survey.Status.Length > 0) TextWrapped(survey.Status);
        var automatic = navigation.Auto;
        if (Checkbox("手动测量时，唯一候选自动前往", ref automatic)) navigation.SetAuto(automatic);
        if (navigation.Active)
        {
            if (Button("停止寻路")) StopAll();
            SameLine();
            TextDisabled("/tz stop");
        }
        else if (hunt.State == HuntState.South && hunt.Locator.Candidates.Count == 1)
        {
            if (Button("前往唯一候选")) navigation.Go(Player, Environment.TickCount64);
            SameLine();
            TextDisabled(navigation.Service);
        }
        else TextDisabled(navigation.Service);
        if (navigation.Status.Length != 0) TextWrapped(navigation.Status);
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
