using System.Numerics;
using Dalamud.Bindings.ImGui;
using DeepReadDuo.Core;
using DeepReadDuo.Services;

namespace DeepReadDuo.UI;

/// <summary>简洁易用的主控制面板，高级诊断与旧版只读工具默认折叠收纳。</summary>
public sealed class DuoWindow
{
    private readonly Plugin _plugin;
    private bool _visible;
    private bool _hudOpen = true;
    private static readonly Vector4 Good = new(0.45f, 0.90f, 0.56f, 1f);
    private static readonly Vector4 Warn = new(1.00f, 0.78f, 0.35f, 1f);
    private static readonly Vector4 Bad = new(1.00f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 Dim = new(0.68f, 0.72f, 0.78f, 1f);
    private static readonly Vector4 BtnStart = new(0.18f, 0.55f, 0.30f, 1f);
    private static readonly Vector4 BtnStartHover = new(0.22f, 0.65f, 0.36f, 1f);
    private static readonly Vector4 BtnStop = new(0.68f, 0.22f, 0.22f, 1f);
    private static readonly Vector4 BtnStopHover = new(0.78f, 0.28f, 0.28f, 1f);
    private static readonly Vector4 BtnSelected = new(0.20f, 0.48f, 0.75f, 1f);
    private static readonly Vector4 BtnSelectedHover = new(0.26f, 0.56f, 0.85f, 1f);

    public DuoWindow(Plugin plugin) => _plugin = plugin;
    public void Toggle() => _visible = !_visible;

    public void Draw()
    {
        try
        {
            if (_visible) DrawContent();
            if (!_plugin.Ready) return;
            DrawCombatHud();
            if (_plugin.Configuration.DrawLocalArena) FieldOverlay.Draw(_plugin.Coordinator);
        }
        catch (Exception ex)
        {
            _visible = false;
            _plugin.Notice("面板绘制异常，已收起: " + ex.GetType().Name);
        }
    }

    private void DrawContent()
    {
        ImGui.SetNextWindowSize(new Vector2(460, 520), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin($"深读双人 · 商客奇谭全自动###DeepReadDuo", ref _visible, ImGuiWindowFlags.NoCollapse))
        {
            ImGui.End();
            return;
        }
        if (_plugin.ProfileError.Length > 0) ImGui.TextColored(Bad, _plugin.ProfileError);
        if (!_plugin.Ready)
        {
            ImGui.TextWrapped("等待当前角色登录就绪...");
            ImGui.End();
            return;
        }

        DrawStatusBanner();
        ImGui.Spacing();
        DrawMainAction();
        ImGui.Separator();
        DrawSlotSetup();
        ImGui.Separator();
        DrawRewardSetup();
        ImGui.Separator();
        DrawQuickToggles();
        ImGui.Separator();
        DrawAdvancedSection();
        ImGui.End();
    }

    private void DrawStatusBanner()
    {
        var c = _plugin.Coordinator;
        var running = c.IsObserving;
        var full = c.Movement.All && c.Combat.Pull;
        var auto = c.Movement.All && !c.Combat.Pull;
        var (badge, badgeColor) = full ? ("● 全自动运行中", Good)
            : auto ? ("● 进战自动中", Warn)
            : c.Movement.Enabled ? ("● 水线模式运行中", Warn)
            : running ? ("● 只读观察中", Dim)
            : ("○ 待机", Dim);

        ImGui.TextColored(badgeColor, badge);
        ImGui.SameLine();
        ImGui.TextColored(Dim, $"  v{Plugin.VersionLabel}  ·  档案 {_plugin.ProfileLabel}");

        ImGui.TextColored(_plugin.DutyBoost.Active ? Good : Dim, "本内辅助：" + _plugin.DutyBoost.Status);
        if (full)
            ImGui.TextColored(Warn, "当前进度：" + (c.Travel.Status.Length > 0 ? c.Travel.Status : "准备中"));
        if (c.Movement.Enabled)
        {
            if (c.Movement.ControlStatus is {Length:>0} control) ImGui.TextWrapped(control);
            var fight = c.Movement.All ? $"  |  {c.Combat.Status}" : "";
            ImGui.TextColored(Dim, $"走位状态：{c.Movement.Status}{fight}");
        }
        if (!string.IsNullOrEmpty(c.LastError))
            ImGui.TextColored(Bad, "异常：" + c.LastError);
    }

    private void DrawMainAction()
    {
        var c = _plugin.Coordinator;
        var cfg = _plugin.Configuration;
        var width = ImGui.GetContentRegionAvail().X;
        var hasSlot = cfg.PreferredSlot is DuoSlot.One or DuoSlot.Two;

        if (c.IsObserving)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BtnStop);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BtnStopHover);
            if (ImGui.Button("■ 全部停止", new Vector2(width, 40)))
            {
                c.Stop();
                _plugin.Notice("已全部停止");
            }
            ImGui.PopStyleColor(2);
        }
        else
        {
            if (!hasSlot) ImGui.BeginDisabled();
            ImGui.PushStyleColor(ImGuiCol.Button, BtnStart);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BtnStartHover);
            var label = hasSlot ? "▶ 开启全自动刷本（排本 · 战斗 · 开箱 · 退本循环）" : "请先在下方选择「一号位」或「二号位」";
            if (ImGui.Button(label, new Vector2(width, 40)))
            {
                if (!cfg.EnableHints) { cfg.EnableHints = true; _plugin.SaveConfig(); }
                _plugin.Notice(c.BeginWater(true, true) ? "已开启全自动刷本" : c.TrackReason);
            }
            ImGui.PopStyleColor(2);
            if (!hasSlot) ImGui.EndDisabled();
        }
        ImGui.PushStyleColor(ImGuiCol.Text, Warn);
        ImGui.TextWrapped("建议关闭其他插件的自动输出和自动走位功能，以免与深读冲突。");
        ImGui.PopStyleColor();
        ImGui.TextColored(Dim, "无需 BossMod / RSR / vnavmesh；双开各选 1/2 号位并点开启即可。命令：/duodr full | stop");
    }

    private void DrawSlotSetup()
    {
        var cfg = _plugin.Configuration;
        ImGui.TextColored(Good, "① 固定站位（两台机分别选不同槽位，自动记住）");
        var half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) * 0.5f;
        DrawSlotButton("一号位（甲）", DuoSlot.One, cfg.PreferredSlot == DuoSlot.One, half);
        ImGui.SameLine();
        DrawSlotButton("二号位（乙）", DuoSlot.Two, cfg.PreferredSlot == DuoSlot.Two, half);
    }

    private void DrawSlotButton(string label, DuoSlot slot, bool selected, float width)
    {
        if (selected)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BtnSelected);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BtnSelectedHover);
        }
        if (ImGui.Button(selected ? "✓ " + label : label, new Vector2(width, 30)))
            _plugin.SetSlot(slot);
        if (selected) ImGui.PopStyleColor(2);
    }

    private void DrawRewardSetup()
    {
        var cfg = _plugin.Configuration;
        ImGui.TextColored(Good, "② 终点共享大箱 · 自动投点");
        string[] labels = ["手动", "需求", "贪婪", "放弃"];
        void Pick(string title, RewardChoice value, Action<RewardChoice> save)
        {
            int selected = Enum.IsDefined(value) ? (int)value : 0;
            ImGui.SetNextItemWidth(110);
            if (ImGui.Combo(title, ref selected, labels, labels.Length))
            {
                save((RewardChoice)selected);
                _plugin.SaveConfig();
            }
        }
        Pick("第一份", cfg.FirstReward, x => cfg.FirstReward = x);
        ImGui.SameLine();
        Pick("第二份", cfg.SecondReward, x => cfg.SecondReward = x);
        ImGui.SameLine();
        if (ImGui.SmallButton("需/放"))
        {
            cfg.FirstReward = RewardChoice.Need;
            cfg.SecondReward = RewardChoice.Pass;
            _plugin.SaveConfig();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("放/需"))
        {
            cfg.FirstReward = RewardChoice.Pass;
            cfg.SecondReward = RewardChoice.Need;
            _plugin.SaveConfig();
        }
    }

    private void DrawQuickToggles()
    {
        var cfg = _plugin.Configuration;
        ImGui.TextColored(Good, "③ 常用开关");

        bool autoRequeue = cfg.AutoRequeue;
        if (ImGui.Checkbox("自动退本并循环重排（领完奖励退本，队长重排 / 队员确认）", ref autoRequeue))
        { cfg.AutoRequeue = autoRequeue; _plugin.SaveConfig(); }

        bool pauseExternal=cfg.PauseExternalAutomation;
        if (ImGui.Checkbox("接管时暂停外部寻路和自动战斗",ref pauseExternal))
        {
            cfg.PauseExternalAutomation=pauseExternal;
            _plugin.SaveConfig();
            _plugin.SyncExternal();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("本内暂停 BossMod 和 vnavmesh，修理期间可独占步行和目标。关闭独占或独占失败时会尝试关闭外置 RSR，需手动恢复。");
        if (cfg.PauseExternalAutomation)
        {
            bool encounter=cfg.ExclusiveEncounter;
            if (ImGui.Checkbox("开怪准备、首领战和修理时独占步行与目标",ref encounter))
            {
                cfg.ExclusiveEncounter=encounter;
                _plugin.SaveConfig();
                _plugin.SyncExternal();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("全自动进本即停止 AE 的移动指令。开怪准备、首领战及海都修理期间，手动步行和切目标也会受限，输入 /duodr stop 解除。");
            bool exclusive=cfg.ExclusiveSkills;
            if (ImGui.Checkbox("独占出招（同时拦截手动战斗技能）",ref exclusive))
            {
                cfg.ExclusiveSkills=exclusive;
                _plugin.SaveConfig();
                _plugin.SyncExternal();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("全自动进本即暂停 AE 1.6 的运行中循环与自动选敌，结束后交还。禁读条请求最多 0.6 秒到期。");
            if (_plugin.External.AeControl.Status is {Length:>0} aeStatus) ImGui.TextWrapped(aeStatus);
            if (_plugin.External.Ae.Status.Length>0 && _plugin.External.AeControl.Status.Length==0) ImGui.TextWrapped(_plugin.External.Ae.Status);
            if (_plugin.Exclusive.Status.Length>0) ImGui.TextWrapped(_plugin.Exclusive.Status);
        }
        if (_plugin.External.Status.Length>0) ImGui.TextWrapped(_plugin.External.Status);

        bool autoRepair = cfg.AutoRepair;
        if (ImGui.Checkbox("自动修理装备（打完尾王耐久 <30% 发 [DRD] 1，出本传海都修完发 [DRD] 2）", ref autoRepair))
        { cfg.AutoRepair = autoRepair; _plugin.SaveConfig(); }

        var c = _plugin.Coordinator;
        bool repairLog=cfg.RepairLogEnabled;
        if (ImGui.Checkbox("单独记录修理日志（含测试）",ref repairLog))
        { cfg.RepairLogEnabled=repairLog; _plugin.SaveConfig(); }
        if (cfg.LogEnabled || cfg.RepairLogEnabled)
        {
            ImGui.TextColored(Dim,"修理日志保存在角色目录 repair.log，保留一份旧日志。");
            if (_plugin.RepairDiagnostics?.Error is {Length:>0} err)
                ImGui.TextColored(Bad,"修理日志写入失败 "+err);
        }
        var minPct = AutoRepairDriver.ReadMinEquippedConditionPercent();
        var pctColor = minPct == null ? Dim : minPct < RepairSync.DurabilityThresholdPercent ? Bad : minPct < 50 ? Warn : Good;
        ImGui.TextColored(pctColor, minPct is { } mp ? $"当前已装备最低耐久：{mp}%" : "当前已装备最低耐久：未读取");
        if (c.Travel.RepairSync.PendingCount > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Warn, $"  · 待修完毕：{string.Join("、", c.Travel.RepairSync.PendingSenders)}");
        }
        if (c.IsTestingRepair)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BtnStop);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BtnStopHover);
            if (ImGui.Button("■ 停止海都自动修理测试", new Vector2(ImGui.GetContentRegionAvail().X, 28)))
            {
                c.StopRepairTest();
                _plugin.Notice("已停止海都自动修理测试");
            }
            ImGui.PopStyleColor(2);
            ImGui.TextColored(Warn, "测试进度：" + c.RepairTestStatus);
            if (c.Movement.ControlStatus is {Length:>0} repairControl) ImGui.TextWrapped(repairControl);
        }
        else
        {
            if (ImGui.Button("测试：传送海都并自动修理（内置寻路，不用 vnavmesh）", new Vector2(ImGui.GetContentRegionAvail().X, 28)))
                _plugin.Notice(c.StartRepairTest() ? "已启动海都自动修理测试（可用 /duodr stop 停止）" : c.TrackReason);
        }

        bool autoBoost = cfg.AutoDutyBoost;
        if (ImGui.Checkbox("进深读自动开 2.5x 移速 + 防击退/防吸引/防强制移动（出本自动关）", ref autoBoost))
        { cfg.AutoDutyBoost = autoBoost; _plugin.SaveConfig(); }

        bool draw = cfg.DrawLocalArena;
        if (ImGui.Checkbox("显示内置危险区轮廓（红先躲 · 黄晚炸 · 青目标）", ref draw))
        { cfg.DrawLocalArena = draw; _plugin.SaveConfig(); }

        bool showHud = cfg.EnableCombatHud;
        if (ImGui.Checkbox("显示屏幕战斗短句提示 HUD", ref showHud))
        { cfg.EnableCombatHud = showHud; _plugin.SaveConfig(); }
    }

    private void DrawAdvancedSection()
    {
        if (!ImGui.CollapsingHeader("高级模式与诊断日志（日常无需展开）###adv")) return;

        var c = _plugin.Coordinator;
        var cfg = _plugin.Configuration;

        ImGui.TextColored(Warn, "其他模式（调试/半自动）");
        if (!c.Movement.All)
        {
            if (ImGui.Button("仅进战自动走位战斗 (/duodr auto)"))
            {
                if (!cfg.EnableHints) { cfg.EnableHints = true; _plugin.SaveConfig(); }
                _plugin.Notice(c.BeginWater(true) ? "三首领进战自动已开启" : c.TrackReason);
            }
            ImGui.SameLine();
            if (ImGui.Button("仅拉水线"))
            {
                if (!cfg.EnableHints) { cfg.EnableHints = true; _plugin.SaveConfig(); }
                _plugin.Notice(c.BeginWater() ? "水线模式已开启" : c.TrackReason);
            }
            if (ImGui.Button(c.IsObserving ? "停止观察" : "仅只读观察 (/duodr observe)")) ToggleObservation();
            ImGui.SameLine();
        }
        if (ImGui.Button("清除槽位偏好")) _plugin.SetSlot(DuoSlot.Unassigned);

        ImGui.Separator();
        var logs = cfg.LogEnabled;
        if (ImGui.Checkbox("记录本机 JSONL 日志（默认关闭，排查完请关闭）", ref logs))
        { cfg.LogEnabled = logs; _plugin.SaveConfig(); }
        ImGui.TextColored(Dim, c.LogStatus);

        var hints = cfg.EnableHints;
        if (ImGui.Checkbox("启用本地提示与观察管线（关闭会立即停止运行）", ref hints))
        {
            cfg.EnableHints = hints;
            if (!hints) c.Stop("提示开关已关闭");
            _plugin.SaveConfig();
        }

        if (c.Movement.All && !c.Movement.EventsActive)
            ImGui.TextColored(Bad, "事件采集不可用，依赖图标/动画/瞬时命中的机制将缺少信息");
        if (c.IsObserving)
        {
            ImGui.TextColored(Dim, c.Guard.ToString());
            ImGui.TextWrapped(c.Movement.Summary + "  ·  " + c.Movement.Coverage);
            if (c.Movement.All)
                ImGui.TextWrapped($"内置战斗：{c.Combat.Status} | {c.Combat.Slots} | 提交 {c.Combat.Accepted} | {c.Combat.Last}");
            if (c.TrackedBoss is { } b) ImGui.TextColored(Good, "跟踪首领：" + b.DisplayName);
            ImGui.TextWrapped("状态说明：" + c.TrackReason);
            if (c.Snapshot is { } s)
            {
                ImGui.TextColored(Dim, $"帧 {s.Frame} | 识别 {s.Match.Profile?.Key} | 机制 {c.Movement.Decision.Code} | 步行输入 {c.Movement.Applied}");
                if (s.Target is { } t)
                    ImGui.TextColored(Dim, $"目标 0x{t.BaseId:X}  HP {t.CurrentHp}/{t.MaxHp}");
                ImGui.TextWrapped($"队伍：{(s.Party.Valid ? "2人有效" : "不合格")} | 就绪：{(s.Party.Ready ? "是" : "否")} | 职责：{s.Party.LocalSlot?.Label() ?? "无"}/{s.Party.PartnerSlot?.Label() ?? "无"}");
                if (!string.IsNullOrEmpty(s.ReadError)) ImGui.TextColored(Warn, "读取提示：" + s.ReadError);
            }
        }

        if (ImGui.TreeNode("旧版只读核心探测与 BossMod IPC 诊断###legacy-diag"))
        {
            DrawLegacyDiagnostics();
            ImGui.TreePop();
        }
        if (ImGui.TreeNode("机制速查说明###ref-doc"))
        {
            DrawReference();
            ImGui.TreePop();
        }
    }

    private void DrawLegacyDiagnostics()
    {
        var rot = _plugin.Rotation;
        var c = _plugin.Coordinator;
        var cfg = _plugin.Configuration;
        var probe = cfg.EnableReadOnlyCoreProbe;
        if (ImGui.Checkbox("实验性：只读核心探测（仅 observe 模式有效）", ref probe))
        {
            cfg.EnableReadOnlyCoreProbe = probe;
            if (!probe) rot.DisableProbe();
            _plugin.SaveConfig();
        }
        if (cfg.EnableReadOnlyCoreProbe)
        {
            if (!rot.Available && ImGui.Button("初始化只读核心")) _plugin.Notice(rot.InitializeProbe() ? "已创建只读核心" : rot.ProbeStatus);
            else if (rot.Available && ImGui.Button("释放只读核心")) rot.ReleaseProbe();
        }
        ImGui.TextWrapped($"探测状态：{rot.ProbeState} · {rot.ProbeStatus}");
        var pref = _plugin.BossModPreference.Inspect();
        ImGui.TextWrapped($"BossMod 元数据：{pref.Verdict} · {pref.Summary}");
        var lease = _plugin.BossModControl.InspectReadOnly();
        ImGui.TextWrapped($"BossMod IPC：移动端点 {(lease.MovementEndpointsAvailable ? "可用" : "不可用")} | 配置端点 {(lease.ConfigurationAvailable ? "可用" : "不可用")}");
        if (c.IsObserving)
            ImGui.TextWrapped($"原生预检：{c.NativeOutput.Verdict} · {c.NativeOutput.Reason}");
    }

    /// <summary>
    /// 独立可关的只读战斗 HUD。没有可执行提示时不画窗口，避免遮挡游戏。
    /// </summary>
    private void DrawCombatHud()
    {
        var c = _plugin.Coordinator;
        var cfg = _plugin.Configuration;
        if (!cfg.EnableCombatHud || !cfg.EnableHints || !c.IsObserving || c.Snapshot is not { } s) return;
        var lines = CombatHudPolicy.Build(c.CurrentHints, s.Party.LocalSlot ?? cfg.PreferredSlot);
        if (lines.Count == 0) return;
        var io = ImGui.GetIO();
        const float width = 720f;
        var x = MathF.Max(12f, (io.DisplaySize.X - width) * 0.5f);
        var y = io.DisplaySize.Y * 0.16f;
        ImGui.SetNextWindowPos(new Vector2(x, y), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, 0f), ImGuiCond.Always);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.025f, 0.03f, 0.04f, 0.78f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.35f, 0.38f, 0.42f, 0.85f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16f, 10f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 6f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize;
        if (ImGui.Begin("深读双人 · 战斗短句###DeepReadDuoCombatHud", ref _hudOpen, flags))
        {
            ImGui.SetWindowFontScale(1.65f);
            foreach (var line in lines)
                ImGui.TextColored(line.Primary ? new Vector4(1f, 0.86f, 0.38f, 1f) : new Vector4(0.94f, 0.96f, 0.98f, 1f), line.Text);
            ImGui.End();
        }
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(2);
    }

    private void ToggleObservation()
    {
        var c = _plugin.Coordinator;
        if (c.IsObserving) { c.Stop(); _plugin.Notice("已停止观察"); }
        else _plugin.Notice(c.BeginObservation() ? "已开始只读观察，不移动、不输出" : c.TrackReason);
    }

    private static void DrawReference()
    {
        ImGui.TextWrapped(
            "· 槽位：一号（甲）与二号（乙）分别保存在各自角色档案下，无需联网同步。\n" +
            "· 路线：入口→睡火之间（火仙女）→刚剑试炼场（剑士）→人鱼的石舞台（人鱼）→宝物库领奖→自动退本重排。\n" +
            "· 技能：两个角色请装备多变治疗，另一槽可选多变铁壁/持续伤害/鹰眼击。");
    }
}
