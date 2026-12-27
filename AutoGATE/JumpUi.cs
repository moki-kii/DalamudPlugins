using System.Diagnostics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private readonly JumpRecorder recorder = new();
    private bool capturing, showGroups;
    private uint captureZone;
    private ulong capturePlayer;
    private int level, attempts, accepted;
    private Flight? latest;
    private CalibrationSample? undo;
    private string captureState = "", latestGroup = "", summary = "";
    private double heartbeat;
    private bool previousTrace;
    private string[] groups = [];

    private bool manualPlatform,openPick;
    private void BeginCapture(bool manual=false)
    {
        if(leapRunning) EndLeap(manual ? "切换手动选平台" : "切换手动采集");
        visible = true;
        if (capturing)
        {
            if(TrialBusy){Chat.Print("[AutoGATE] 请先完成或取消本次试跳");return;}
            if(manualPlatform==manual){if(manual)openPick=true;return;}
            EndCapture();
        }
        if (!Client.IsLoggedIn || !PlayerState.IsLoaded || Objects.LocalPlayer == null)
        { status = "请进入游戏后开启跳跃采集"; return; }
        if (session.Running) Stop(manual ? "切换手动选平台" : "切换手动采集");
        ResetMotion();
        trialMessage = predictionResult = learning = "";
        capturePlayer = PlayerState.ContentId;
        captureZone = 0;
        capturing = true;
        manualPlatform=openPick=manual;
        if(manual)drawPrediction=true;
        level = attempts = accepted = 0;
        latest = null;
        undo = null;
        summary = latestGroup = "";
        captureState = "等待地图";
        heartbeat = 0;
        recorder.Reset();
        previousTrace = trace.Enabled;
        trace.Enabled = true;
        trace.Begin();
        InitPaces();
        trace.Event("PACE_IDS", string.Join(" ", paceIds.Select(p => $"{p.Key}={p.Value}")));
        trace.Slot = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 1200 * 1200;
        trace.Event("JUMP_START", $"v={Version} platform={manualPlatform} saved={cfg.JumpSamples.Count}");
        trace.Event("JUMP_FORMAT", "ms,x,y,z,vx,vy,vz,flags,pace(1=Normal 2=Jog 3=Sprint)");
        RefreshGroups();
        Chat.Print(manual ? "[AutoGATE] 左键选平台，静止后点单次助跑起跳或 /agate trial，/agate stop 退出" : "[AutoGATE] 已开始手动跳跃采集，切图后继续。/agate stop 停止并保存。");
    }

    private void EndCapture()
    {
        capturing = false;
        ResetMotion();
        recorder.Reset();
        if(!manualPlatform)SaveSamples();
        trace.Event("JUMP_STOP", $"attempts={attempts} accepted={accepted} saved={cfg.JumpSamples.Count} dropped={trace.Dropped}");
        trace.Enabled = previousTrace;
        status = manualPlatform ? "手动选平台已结束" : $"跳跃采集结束 · 本次 {attempts} 跳，保留 {accepted} 条";
        manualPlatform=openPick=false;
    }

    private void AppendPersonal(CalibrationSample row)
    {
        cfg.JumpSamples.Add(row);
        if(cfg.JumpSamples.Count>1000)cfg.JumpSamples.RemoveAt(0);
    }

    private void SaveSamples()
    {
        try { Pi.SavePluginConfig(cfg); }
        catch (Exception ex) { trace.Failure("SaveSamples", ex); Log.Error(ex, "保存校准失败"); Chat.Print("[AutoGATE] 校准保存失败，详见日志"); }
    }

    private void CaptureFrame()
    {
        if(manualPlatform && !visible){ EndCapture();return; }
        if (!Client.IsLoggedIn && !Loading() && Objects.LocalPlayer == null) { EndCapture(); return; }
        if (Loading() || !PlayerState.IsLoaded || Objects.LocalPlayer is not { } me || Client.TerritoryType == 0)
        {
            ResetMotion();
            recorder.Reset();
            captureZone = 0;
            captureState = "切图中，采集会自动继续";
            return;
        }
        if (capturePlayer != PlayerState.ContentId) { EndCapture(); return; }
        if (captureZone != Client.TerritoryType)
        {
            if(manualPlatform)openPick=true;
            ResetMotion();
            recorder.Reset();
            captureZone = Client.TerritoryType;
            trace.Event("JUMP_ZONE", $"zone={captureZone}");
            heartbeat = 0;
        }
        if(!manualPlatform)ScanCourse(me.Position);
        var t = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var flags = (Conditions[ConditionFlag.Jumping] ? 1 : 0) | (Conditions[ConditionFlag.Jumping61] ? 2 : 0);
        var frame = new JumpFrame(t, me.Position, flags, me.Rotation);
        var airborne = recorder.InAir;
        var sample = recorder.Step(frame, level, IsGrounded(me.Position));
        var row = sample?.Sample();
        RecordMotion(frame, airborne, sample, row);
        if(openPick && visible && motion.Ready && !recorder.InAir && flags==0 && plan==null && !pendingTrial && ledgeGoal==null)
        {
            openPick=false;
            BeginPick(me.Position);
        }
        captureState = recorder.InAir ? "腾空中" : manualPlatform ? "手动选平台" : "采集中，请手动跳跃";
        if (t >= heartbeat)
        {
            trace.Slot = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 1200 * 1200;
            trace.Event("JUMP_READY", $"zone={captureZone} level={level} flags={flags} attempts={attempts} accepted={accepted}");
            heartbeat = t + 30;
        }
        if (recorder.InAir && !airborne)
            trace.Event("JUMP_UP", $"zone={captureZone} flags={flags} level={level}");
        if (recorder.Rejection is { } reason) trace.Event("JUMP_SKIP", reason);
        if (sample is not { } jump) return;
        latest = jump;
        attempts++;
        var s = row!;
        s.Movement = launchPace.Label();
        s.LaunchSpeed = launchSpeed;
        latestGroup = Calibration.Group(s);
        trace.Event("JUMP", FormattableString.Invariant($"n={attempts} zone={captureZone} level={s.Level} flags={jump.Flags} start={jump.Start.Position:F3} end={jump.End.Position:F3} yaw={jump.Start.Facing:F3} approach={s.Speed:F3} distance={s.Distance:F3} dy={s.Height:F3} peak={jump.Peak:F3} flight={s.Seconds:F3} frames={jump.Frames} fps={jump.Fps:F1} worstMs={jump.LongestFrame*1000:F1} path={jump.Travel:F3} quality={jump.Quality}"));
        undo = null;
        summary = "未纳入校准";
        if(manualPlatform)return;
        if (suspectCollision)
        {
            summary = "疑似碰撞或落点异高，仅记录";
            trace.Event("CAL_SKIP",$"n={attempts} {summary}");
            return;
        }
        if (jump.Quality != "有效") return;
        if (jump.Flags == 0 || Math.Abs(jump.Peak - Ballistics.Peak) > .08f ||
            Math.Abs(jump.Seconds - Ballistics.Duration(jump.Height)) > .05f)
        {
            summary = "非标准轨迹，仅记录";
            trace.Event("CAL_SKIP", $"n={attempts} {summary}");
            return;
        }
        undo = s;
        AppendPersonal(s);
        accepted++;
        RefreshGroups();
        summary = Describe(latestGroup, cfg.JumpSamples.Where(x => Calibration.Group(x) == latestGroup));
        trace.Event("CAL", summary);
        if (s.ShortKey != null || accepted % 5 == 0) SaveSamples();
    }

    private static string Describe(string name, IEnumerable<CalibrationSample> rows)
    {
        var s = Calibration.Summary(rows);
        var verdict = s.Count < 3 ? "待复测" : s.Mad <= .12f && s.Range <= .4f ? "较稳定" : "有偏差";
        return $"{name}  {s.Count}跳  中位 {s.Median:F2}  波动 {s.Mad:F2}  {verdict}";
    }

    private void RefreshGroups()
    {
        var own=cfg.JumpSamples.AsEnumerable().Reverse().ToLookup(Calibration.Group);
        groups=own.Select(g=>"个人 "+Describe(g.Key,g))
            .Concat(CalibrationDefaults.Groups.Where(g=>!own.Contains(g.Key))
                .Select(g=>"内置 "+Describe(g.Key,g))).ToArray();
    }

    private void DrawCapture()
    {
        DrawJumpOverlay();
        if (!visible) return;
        if(manualPlatform)
        {
            if(ImGui.Begin("全地图手动选平台###AutoGATEPick",ref visible,ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted($"地图 {captureZone} · 左键选平台，右键取消 · 不写入校准样本");
                DrawTrialPanel();
                if(ImGui.Button("退出手动选点"))visible=false;
                ImGui.SameLine();
                ImGui.TextUnformatted("/agate pick 重新选点  /agate stop 停止");
            }
            ImGui.End();
            if(!visible)EndCapture();
            return;
        }
        if (ImGui.Begin("跳跃采集与校准###AutoGATEJump", ref visible, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted($"{captureState}   地图 {captureZone}   {accepted}/{attempts} 条");
            DrawTrialPanel();
            CoursePanel();
            ImGui.SetNextItemWidth(180);
            if (ImGui.SliderInt("宏档位（0 手跳）", ref level, 0, 10))
                trace.Event("JUMP_LEVEL", $"level={level}");
            if (latest is { } last)
            {
                ImGui.TextUnformatted($"第 {attempts} 跳   水平 {last.Distance:F2}   高差 {last.Height:+0.00;-0.00;0}   {last.Quality}");
                ImGui.TextUnformatted($"腾空 {last.Seconds:F3}s   助跑 {last.Approach:F2}   采样 {last.Fps:F0} FPS");
                ImGui.TextUnformatted(summary);
            }
            if (ImGui.Button("停止并保存")) EndCapture();
            ImGui.SameLine();
            ImGui.BeginDisabled(!capturing || undo == null);
            if (ImGui.Button("撤销上一跳") && undo != null && cfg.JumpSamples.Remove(undo))
            {
                trace.Event("JUMP_UNDO", $"n={attempts}");
                undo = null;
                accepted--;
                summary = "已撤销";
                learning = "";
                RefreshGroups();
                SaveSamples();
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.Checkbox("分组", ref showGroups);
            if (showGroups && ImGui.BeginChild("jumpGroups", new System.Numerics.Vector2(405, 150)))
                foreach (var g in groups) ImGui.TextUnformatted(g);
            if (showGroups) ImGui.EndChild();
            if (trace.Dropped > 0) ImGui.TextUnformatted($"日志丢失 {trace.Dropped} 条 {trace.Error}");
            ImGui.TextUnformatted("关窗继续采集  /agate 重开  /agate stop 结束");
        }
        ImGui.End();
    }
}
