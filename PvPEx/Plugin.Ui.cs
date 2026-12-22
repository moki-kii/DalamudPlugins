using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace PvPEx;

public sealed partial class Plugin
{
    private long lastUiErrorAt;

    private void Draw()
    {
        try
        {
            var local = objects.LocalPlayer;
            var loggedIn = config.Enabled && client.IsLoggedIn && local != null;
            if (loggedIn && config.EspEnabled)
                esp.Draw(config, true, local!.TargetObject);

            if (visible)
                DrawConfigUi();
        }
        catch (Exception ex)
        {
            var now = Environment.TickCount64;
            if (now - lastUiErrorAt > 5000)
            {
                lastUiErrorAt = now;
                log.Error(ex, "PvPEx 界面异常");
            }
        }
    }

    private void Toggle(string label, Func<bool> get, Action<bool> set)
    {
        var value = get();
        if (ImGui.Checkbox(label, ref value))
        {
            set(value);
            Save();
        }
    }

    private void DrawConfigUi()
    {
        ImGui.SetNextWindowSize(new Vector2(560f, 700f), ImGuiCond.FirstUseEver);
        var expanded = ImGui.Begin("PvP 实验室###PvPExConfig", ref visible);
        try
        {
            if (!expanded)
                return;

            if (ImGui.Button("收起面板"))
                visible = false;

            ImGui.Separator();
            ImGui.Text("状态：" + StatusLine());
            if (!config.Enabled)
                ImGui.Text("总开关已关闭：所有功能待机，ESP 隐藏。");
            else if (!client.IsLoggedIn)
                ImGui.Text("尚未登录游戏。");
            else if (!client.IsPvP)
                ImGui.Text("当前不在 PVP 区域：所有功能待机，进入 PVP 后自动生效。");
            else
                ImGui.Text("PVP 区域运行中。");

            foreach (var error in initErrors)
                ImGui.TextWrapped("提示：" + error);

            ImGui.Separator();
            Toggle("总开关（仅在 PVP 区域生效）", () => config.Enabled, v => config.Enabled = v);
            ImGui.SameLine();
            Toggle("启用动作效果探针（写日志用）", () => config.ProbeEnabled, v => config.ProbeEnabled = v);
            ImGui.TextWrapped("绿色/黄色=默认状态，橙色=提示；仅客户端侧修改，服务器仍可能纠正或拒绝。");

            // ---------- 动作效果过滤 ----------
            ImGui.Separator();
            ImGui.Text("【动作效果过滤】拦截命中自己的位移类动作效果");
            Toggle("防击退（移除命中自己的击退效果）", () => config.AntiKnockback, v => config.AntiKnockback = v);
            Toggle("防吸引（移除命中自己的拉拽效果）", () => config.AntiDrawIn, v => config.AntiDrawIn = v);
            Toggle("伤害归零（实验，实测基本无效）", () => config.ZeroDamage, v => config.ZeroDamage = v);
            ImGui.TextWrapped("实测：伤害归零只改写本机收到的效果副本，血量仍由服务器扣除，因此不会真的免伤；保留该开关仅用于配合探针对照日志。");
            ImGui.Text($"已拦截：击退 {Volatile.Read(ref pushes)} 次，吸引 {Volatile.Read(ref pulls)} 次，伤害归零 {Volatile.Read(ref damageZeroed)} 个效果");
            if (receiveHook == null)
                ImGui.Text("动作效果 Hook 未就绪，以上功能暂时无效（见日志）。");

            // ---------- 状态过滤 ----------
            ImGui.Separator();
            ImGui.Text("【状态过滤】禁止以下状态添加到本机角色");
            Toggle("启用状态过滤（默认关闭）", () => config.StatusFilter, v => config.StatusFilter = v);
            ImGui.SetNextItemWidth(420f);
            ImGui.InputText("拦截状态 ID（逗号分隔）###PvPExCcIds", ref statusEditBuffer, 256);
            var deactivated = ImGui.IsItemDeactivatedAfterEdit();
            if (statusEditBuffer != config.CcStatusIds)
            {
                config.CcStatusIds = statusEditBuffer;
                if (deactivated)
                    Save();
            }
            ImGui.Text($"当前拦截列表：{blockedStatuses.Length} 个状态 ID   已拦截添加：{Volatile.Read(ref statusesBlocked)} 次");
            ImGui.TextWrapped("默认列表 2,3,5,13,14,15 只是示例，请按当前版本核对每个 ID 的含义后再启用；重复刷新型状态仍可能再次被拦截。");
            if (addStatusHook == null || setStatusHook == null)
                ImGui.Text("状态 Hook 未就绪，状态过滤暂时无效（见日志）。");

            // ---------- 动作管理 ----------
            ImGui.Separator();
            ImGui.Text("【动作管理】本机 ActionManager 修改（实验）");
            Toggle("无复唱（仅本地冷却显示，实测无效）", () => config.NoCooldown, v => config.NoCooldown = v);
            Toggle("无动画锁（每帧把 AnimationLock 清零）", () => config.NoAnimationLock, v => config.NoAnimationLock = v);
            Toggle("瞬发读条（把正在进行的读条直接推到完成）", () => config.InstantCast, v => config.InstantCast = v);
            ImGui.Text($"跳过冷却写入 {Volatile.Read(ref cdSkipped)} 次，清零动画锁 {Volatile.Read(ref animLocksCleared)} 帧，加速读条 {Volatile.Read(ref castsAccelerated)} 次");
            ImGui.TextWrapped("实测：无复唱只清本地冷却显示，服务器仍按自己的 CD 拒绝施放；无动画锁可用。瞬发读条因职业而异（机工可用、召唤无效），每次加速与结束都会写入日志方便排查。");
            ImGui.TextWrapped("这些改动只影响本机行为；服务器会校验冷却、距离与读条，可能导致技能被拒绝、无效或被打回，请节制测试。");
            if (startCooldownHook == null || setCooldownHook == null)
                ImGui.Text("复唱 Hook 未就绪，无复唱功能暂时无效（见日志）。");

            // ---------- 位移 ----------
            ImGui.Separator();
            ImGui.Text("【位移】");
            Toggle("防坠落（从高处下跌时拉回最近安全落点）", () => config.NoFallDamage, v => config.NoFallDamage = v);
            if (config.NoFallDamage)
            {
                var threshold = config.FallThreshold;
                ImGui.SetNextItemWidth(220f);
                if (ImGui.SliderFloat("坠落高度阈值（米）", ref threshold, 1f, 20f, "%.1f"))
                {
                    config.FallThreshold = threshold;
                }
                if (ImGui.IsItemDeactivatedAfterEdit())
                    Save();
                ImGui.Text($"已拉回 {Volatile.Read(ref fallRescues)} 次");
            }
            Toggle("启用传送命令（/pvpex tp 与 tpx）", () => config.TeleportEnabled, v => config.TeleportEnabled = v);
            if (config.TeleportEnabled)
            {
                if (ImGui.Button("传送到当前目标"))
                    TeleportToTarget();
                ImGui.SameLine();
                ImGui.Text($"已传送 {Volatile.Read(ref teleports)} 次");
                var maxDistance = config.TeleportMaxDistance;
                ImGui.SetNextItemWidth(220f);
                if (ImGui.SliderFloat("传送安全上限（米）", ref maxDistance, 5f, 100f, "%.0f"))
                    config.TeleportMaxDistance = maxDistance;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    Save();
                ImGui.TextWrapped($"实测：近距离传送正常，远距离会被服务器判定异常并掉线。超过上限的传送会被直接取消；防坠落本质也是拉回，只是拉回的是你刚刚站过的近处安全落点。");
            }
            ImGui.TextWrapped("传送只会改动本机角色坐标，服务器可能拉回或判定异常；建议只用于回城、脱战或测试。");

            // ---------- ESP ----------
            ImGui.Separator();
            ImGui.Text("【ESP 透视】只读显示，不影响游戏数据");
            Toggle("启用 ESP", () => config.EspEnabled, v => config.EspEnabled = v);
            if (config.EspEnabled)
            {
                Toggle("雷达（可拖动）", () => config.EspRadar, v => config.EspRadar = v);
                ImGui.SameLine();
                Toggle("隔墙名牌 + 血条", () => config.EspNames, v => config.EspNames = v);
                Toggle("雷达随镜头旋转（上方 = 镜头前方）", () => config.EspRadarRotate, v => config.EspRadarRotate = v);
                ImGui.SameLine();
                Toggle("读条条", () => config.EspCastBars, v => config.EspCastBars = v);
                Toggle("目标连线 / 屏外箭头", () => config.EspTargetLine, v => config.EspTargetLine = v);
                ImGui.SameLine();
                Toggle("仅显示敌对目标", () => config.EspOnlyHostile, v => config.EspOnlyHostile = v);

                var radius = config.RadarRadius;
                ImGui.SetNextItemWidth(220f);
                if (ImGui.SliderFloat("雷达半径（米）", ref radius, 5f, 100f, "%.0f"))
                    config.RadarRadius = radius;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    Save();
                var size = config.RadarSize;
                ImGui.SetNextItemWidth(220f);
                if (ImGui.SliderFloat("雷达尺寸（像素）", ref size, 120f, 360f, "%.0f"))
                    config.RadarSize = size;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    Save();
            }

            // ---------- 探针 ----------
            ImGui.Separator();
            ImGui.Text("【动作效果探针】最近收到的动作效果（供核对类型与参数）");
            var entries = SnapshotProbe(5);
            if (entries.Length == 0)
                ImGui.Text("暂无记录。进入 PVP 区域并有动作结算后会出现在这里。");
            else
            {
                foreach (var entry in entries)
                    ImGui.TextWrapped($"{entry.Time:HH:mm:ss.fff}  {entry.Text}");
            }
            if (logFilePath != null)
                ImGui.TextWrapped($"日志文件（自动写入，本次运行最近 {Volatile.Read(ref logLinesWritten)} 行）：{logFilePath}");
            else
                ImGui.TextWrapped("日志文件未启用，探针只保留在本次运行的设置面板中。");

            ImGui.Separator();
            ImGui.Text("命令：/pvpex 打开面板 ｜ on / off ｜ status ｜ tp ｜ tpx X Y Z");
        }
        finally
        {
            ImGui.End();
        }
    }
}
