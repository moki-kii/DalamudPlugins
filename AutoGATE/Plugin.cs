using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using System.Numerics;

namespace AutoGATE;

[Serializable]
public sealed class Config : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Air = true, Wind = true, Slice = true, SessionGoal, LeapSignup;
    public bool AutoLeap, LeapCollect=true;
    public bool RescueBird;
    public bool SliceGold;
    public int Goal = 100;
    public bool Overlay = true;
    public bool DiagnosticsEnabled = true;
    public string Preset = "Movement Only";
    public uint Stone;
    public List<CalibrationSample> JumpSamples = new();
}

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    [PluginService] private static IDalamudPluginInterface Pi { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static IClientState Client { get; set; } = null!;
    [PluginService] private static IPlayerState PlayerState { get; set; } = null!;
    [PluginService] private static IObjectTable Objects { get; set; } = null!;
    [PluginService] private static ITargetManager Targets { get; set; } = null!;
    [PluginService] private static ICommandManager Commands { get; set; } = null!;
    [PluginService] private static IDataManager Data { get; set; } = null!;
    [PluginService] private static ICondition Conditions { get; set; } = null!;
    [PluginService] private static ISigScanner Scanner { get; set; } = null!;
    [PluginService] private static IGameGui Gui { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;
    [PluginService] private static IChatGui Chat { get; set; } = null!;

    private readonly Config cfg;
    private readonly Travel travel;
    private readonly Reborn boss;
    private readonly Air air;
    private readonly Diagnostics trace;
    private string? reportedError;
    private static string Version => typeof(Plugin).Assembly.GetName().Version!.ToString();
    private Session session = new();
    private readonly Dictionary<uint,string> stones = new();
    private bool visible;
    private string status = "未启动";
    private long nextTick;
    private int? count;
    private ulong player;
    private long now;
    private int played;

    public Plugin()
    {
        cfg = Pi.GetPluginConfig() as Config ?? new();
        trace = new(Pi.ConfigDirectory.FullName) { Enabled = cfg.DiagnosticsEnabled };
        travel = new(Pi, trace);
        boss = new(Pi, trace);
        air = new(trace);
        foreach (var row in Data.GetExcelSheet<Item>())
        {
            var name = row.Name.ToString();
            if (name.StartsWith("稀少") && name.Contains("神典石")) stones[row.RowId] = name;
        }
        if (!stones.ContainsKey(cfg.Stone))
            cfg.Stone = stones.FirstOrDefault(x => x.Value.Replace("：", ":") == "稀少神典石:天文2章").Key;
        try { air.Init(Scanner); } catch (Exception ex) { trace.Failure("Air.Init", ex); Log.Warning(ex, "空军扫描失败"); }
        trace.Event("LOAD", $"v={Version} airSignature={air.Ready} items={stones.Count} stone={cfg.Stone}");
        Log.Information($"AutoGATE v{Version} diagnostics={trace.Enabled} file={trace.FilePath}");
        Commands.AddHandler("/agate", new CommandInfo(Command) { HelpMessage = "金碟机遇助手，pick 全图选平台，trial 单次起跳，leap 自动跳，jump 手动采集，stop 停止" });
        Framework.Update += Update;
        Pi.UiBuilder.Draw += Draw;
        Pi.UiBuilder.OpenMainUi += Open;
        Pi.UiBuilder.OpenConfigUi += Open;
    }

    private void Open() => visible = true;
    private void Command(string _, string args)
    {
        if (args.Trim().Equals("jump", StringComparison.OrdinalIgnoreCase)) BeginCapture();
        else if (args.Trim().Equals("pick", StringComparison.OrdinalIgnoreCase)) BeginCapture(true);
        else if (args.Trim().Equals("leap", StringComparison.OrdinalIgnoreCase)) StartLeap();
        else if (args.Trim().Equals("bird", StringComparison.OrdinalIgnoreCase))
        {
            var mgr=FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer.GoldSaucerManager.Instance();
            var director=mgr==null?null:mgr->CurrentGFateDirector;
            if(playing==Gate.Bird && session.Running && director!=null && (Gate)director->GateType==Gate.Bird && !leapRunning)
                StartBird(director->MapMarkerLevelId,(int)director->GatePositionType);
            else Chat.Print("[AutoGATE] 请在循环已参加小雏鸟且路线已停止时重试");
        }
        else if (args.Trim().Equals("maps", StringComparison.OrdinalIgnoreCase)) IndexCourses();
        else if (args.Trim().Equals("trial", StringComparison.OrdinalIgnoreCase)) RequestTrial("command");
        else if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) Stop("手动停止");
        else visible = !visible;
    }

    private int? Inventory()
    {
        if (!stones.ContainsKey(cfg.Stone) || Objects.LocalPlayer == null) return null;
        var inv = InventoryManager.Instance();
        if (inv == null) return null;
        for (var i = 0; i < 4; i++)
        {
            var bag = inv->GetInventoryContainer((InventoryType)i);
            if (bag == null || !bag->IsLoaded) return null;
        }
        return inv->GetInventoryItemCount(cfg.Stone);
    }

    private void Start()
    {
        if (capturing || leapRunning) { status = "请先停止跳跃"; return; }
        trace.Begin();
        trace.Slot = now / 1200 * 1200;
        try
        {
            trace.Event("START", $"v={Version} zone={Client.TerritoryType} item={cfg.Stone} goal={cfg.Goal} mode={(cfg.SessionGoal ? "earned" : "held")} air={cfg.Air} wind={cfg.Wind} slice={cfg.Slice} overlay={cfg.Overlay}");
            trace.Event("IPC", $"vnavmesh={travel.Available} BossMod.Presets={boss.Available} airSignature={air.Ready} loaded=" +
                string.Join(",", Pi.InstalledPlugins.Where(p => p.IsLoaded && p.InternalName is "BossModReborn" or "BossMod" or "vnavmesh").Select(p => $"{p.InternalName}@{p.Version}")));
            StartSession();
            trace.Event(session.Running ? "RUN" : "BLOCK", $"{status} held={Inventory()} busy={Busy()} queued={Queued()}");
        }
        catch (Exception ex) { trace.Failure("Start", ex); Log.Error(ex, "启动失败"); Stop("启动失败"); }
    }

    private void StartSession()
    {
        if (!PlayerState.IsLoaded || Objects.LocalPlayer == null || Client.TerritoryType != 144 || Busy() || Queued())
        { status = "请在金碟游乐场空闲且未排队时启动"; return; }
        if (Inventory() is not int held) { status = "请检查背包和神典石选择"; return; }
        if (!travel.Available) { status = "请先启用 vnavmesh"; return; }
        if (!Enabled(Gate.Air) && !Enabled(Gate.Wind) && !Enabled(Gate.Slice) && !Enabled(Gate.Leap) && !Enabled(Gate.Bird))
        { status = "未选择可用机遇，请检查依赖"; return; }
        if (!session.Start(held, cfg.Goal, cfg.SessionGoal)) { status = "持有数量已达标"; return; }
        if(player!=PlayerState.ContentId){handled=-1;birdSlot=-1;}
        player = PlayerState.ContentId;
        played = 0;
        ResetJoin();
        status = "正在检查机遇";
        Pi.SavePluginConfig(cfg);
    }

    private void Stop(string reason)
    {
        if(leapRunning) EndLeap(reason);
        if (capturing) EndCapture();
        session.Stop();
        seekingGold=false;goldDestination=0;
        try { travel.Stop(); } catch (Exception ex) { trace.Failure("Travel.Stop", ex); Log.Error(ex, "导航停止失败"); reason += "，请检查导航"; }
        try { boss.Restore(); } catch (Exception ex) { trace.Failure("Reborn.Restore", ex); Log.Error(ex, "预设恢复失败"); reason += "，请检查 BossMod 预设"; }
        status = reason;
        trace.Event("STOP", $"{reason.Split('：')[0]} joining={joining} playing={playing} held={session.Held} earned={session.Earned} played={played} dropped={trace.Dropped}");
        ResetJoin();
        if (reason.Contains("达标") || reason.Contains("失败") || reason.Contains("异常")) Chat.Print("[AutoGATE] " + reason);
    }

    private void Update(IFramework _)
    {
        if(walkMemoryZone!=Client.TerritoryType || !Client.IsLoggedIn)
        {
            walkMemoryZone=Client.TerritoryType;
            walkFailures.Clear();
        }
        ScanTrophies();
        if(leapRunning)
        {
            try { LeapFrame(); }
            catch(Exception ex) { trace.Failure("LEAP_ERROR",ex); Stop("自动跳跃异常，已停止"); }
        }
        if (capturing)
        {
            try { CaptureFrame(); }
            catch (Exception ex)
            {
                trace.Failure("Jump", ex);
                Log.Error(ex, "跳跃采集异常");
                EndCapture();
                status = "跳跃采集异常，请检查日志";
            }
            return;
        }
        var ticks = Environment.TickCount64;
        if (ticks < nextTick || (!session.Running && !visible)) return;
        nextTick = ticks + (session.Running ? 150 : 800);
        try
        {
            if (trace.Error != reportedError)
            {
                reportedError = trace.Error;
                if (reportedError != null) Log.Warning($"AutoGATE 日志写入失败 {reportedError}");
            }
            now = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime();
            if (now <= 0) now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            trace.Slot = now / 1200 * 1200;
            if (session.Running && !Client.IsLoggedIn) { Stop("已登出"); return; }
            if (Loading()) { if (session.Running) { trace.State("STATE", "读图中"); travel.Stop(); } return; }
            if (session.Running && (!PlayerState.IsLoaded || Objects.LocalPlayer==null)) { trace.State("STATE", "等待角色数据"); travel.Stop(); return; }
            if (session.Running && PlayerState.ContentId != player)
            { Stop("角色变化"); return; }
            if(session.Running && Objects.LocalPlayer is { IsDead:true }){Stop("角色已倒下");return;}
            count = Inventory();
            if (!session.Running) return;
            if (count == null) { travel.Stop(); status = "等待背包就绪"; trace.State("STATE", status); return; }
            var previous = session.Held;
            var reached = session.Observe(count);
            if(playing==Gate.Slice && count is int current) SliceBalance(current);
            if (previous != count)
                trace.Event("STONE", $"item={cfg.Stone} before={previous} after={count} delta={count-previous} earned={session.Earned} goal={session.Goal} reached={reached}");
            if (reached) { Stop($"已达标，持有 {count}，本次获得 {session.Earned}"); return; }
            Run();
            if (session.Running)
                trace.State("STATE", $"{status} zone={Client.TerritoryType} join={joining} play={playing}", 30,
                    $" held={count} earned={session.Earned} played={played}");
        }
        catch (Exception ex) { trace.Failure("Update", ex); Log.Error(ex, "AutoGATE"); Stop("运行异常，已停止：" + ex.Message); }
    }

    private void Draw()
    {
        DrawTrophies();
        if (capturing) { DrawCapture(); return; }
        DrawStage();
        DrawRouteOverlay();
        if (!visible) return;
        ImGui.SetNextWindowSize(new Vector2(500, 520), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("金碟机遇助手###AutoGATE", ref visible))
        {
            ImGui.TextWrapped(status);
            if(LeapLayout.Name(Client.TerritoryType)!=null)
            {
                if(leapRunning) { if(ImGui.Button("停止自动跳跃")) EndLeap("手动停止"); }
                else if(ImGui.Button("从当前位置自动跳")) StartLeap();
            }
            if (ImGui.Button("手动选平台起跳")) BeginCapture(true);
            ImGui.SameLine();
            ImGui.TextUnformatted("全地图  /agate pick");
            if (ImGui.Button("开始跳跃采集")) BeginCapture();
            ImGui.SameLine();
            ImGui.TextUnformatted($"跳跃校准 · 内置 {CalibrationDefaults.Count} 条 · 个人 {cfg.JumpSamples.Count} 条");
            var slot = now / 1200 * 1200;
            ImGui.TextUnformatted($"下场预测  {Schedule.Predict(slot + 1200).Label()}  {TimeSpan.FromSeconds(slot + 1200 - now):mm\\:ss}");
            ImGui.Separator();
            ImGui.TextUnformatted($"背包持有 {count?.ToString() ?? "—"}    本次获得 {session.Earned}    已参与 {played} 场");
            ImGui.BeginDisabled(session.Running);
            bool changed = false;
            if (ImGui.BeginCombo("统计物品", stones.GetValueOrDefault(cfg.Stone, "请选择稀少神典石")))
            {
                foreach (var (id, name) in stones)
                    if (ImGui.Selectable(name + "##" + id, id == cfg.Stone))
                    { cfg.Stone = id; count = null; session = new(); played = 0; changed = true; }
                ImGui.EndCombo();
            }
            changed |= ImGui.Checkbox("按本次累计获得停止（不勾选按背包总数）", ref cfg.SessionGoal);
            changed |= ImGui.InputInt("停止数量", ref cfg.Goal);
            cfg.Goal = Math.Clamp(cfg.Goal, 1, 999999);
            ImGui.Separator();
            changed |= ImGui.Checkbox("空军装甲驾驶员" + (air.Ready ? "" : "（签名不匹配，跳过）"), ref cfg.Air);
            if(ImGui.Checkbox("跳跳乐报名", ref cfg.LeapSignup))
            {
                if(!cfg.LeapSignup) cfg.AutoLeap=false;
                changed=true;
            }
            if(ImGui.Checkbox("进本自动跳到终点（实验）",ref cfg.AutoLeap))
            {
                if(cfg.AutoLeap) cfg.LeapSignup=true;
                changed=true;
            }
            changed |= ImGui.Checkbox("优先收集仙人刺奖杯", ref cfg.LeapCollect);
            if(trophyDuty!=0 && cfg.LeapCollect)
                ImGui.TextUnformatted($"奖杯 {(confirmedTable==null?"附近扫描":"本局清单")} · 待收集 {trophies.Count(p=>p.Wanted)} · 任务计数 {medalCounts?.Sum().ToString()??"未同步"}");
            changed |= ImGui.Checkbox("小雏鸟的营救者（两处场地、避炸弹，实验）",ref cfg.RescueBird);
            changed |= ImGui.Checkbox("喷风中的幸存者", ref cfg.Wind);
            changed |= ImGui.Checkbox("必中一闪快刀斩魔" + (boss.Available ? "" : "（等待 BossModReborn）"), ref cfg.Slice);
            changed |= ImGui.Checkbox("斩魔自动捡金币堆（有淘汰风险）", ref cfg.SliceGold);
            changed |= ImGui.InputText("移动预设", ref cfg.Preset, 96);
            changed |= ImGui.Checkbox("显示舞台站位、路线、奖杯和炸弹危险区", ref cfg.Overlay);
            if (changed) Pi.SavePluginConfig(cfg);
            ImGui.EndDisabled();
            ImGui.TextUnformatted(travel.Available ? "vnavmesh 接口就绪" : "缺少 vnavmesh 接口");
            if (session.Running) { if (ImGui.Button("停止运行")) Stop("手动停止"); }
            else if (ImGui.Button("启动循环")) Start();
            ImGui.TextWrapped("关闭窗口后继续运行。使用 /agate stop 停止。");
            ImGui.Separator();
            if (ImGui.Checkbox("详细调试日志", ref cfg.DiagnosticsEnabled))
            {
                trace.Enabled = cfg.DiagnosticsEnabled;
                trace.Event("LOG", $"enabled v={Version} running={session.Running}");
                Pi.SavePluginConfig(cfg);
            }
            ImGui.SameLine();
            if (ImGui.Button("复制日志路径")) ImGui.SetClipboardText(trace.FilePath);
            if (trace.Enabled)
            {
                ImGui.SameLine();
                if (ImGui.Button("标记问题")) trace.Event("MARK", $"用户标记 {status.Split('：')[0]} held={count} earned={session.Earned}");
            }
            if (trace.Dropped > 0) ImGui.TextWrapped($"日志丢失 {trace.Dropped} 条 {trace.Error}");
        }
        ImGui.End();
    }

    public void Dispose()
    {
        Framework.Update -= Update;
        Pi.UiBuilder.Draw -= Draw;
        Pi.UiBuilder.OpenMainUi -= Open;
        Pi.UiBuilder.OpenConfigUi -= Open;
        Commands.RemoveHandler("/agate");
        Stop("插件卸载");
        trace.Dispose();
    }
}
