using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using System.Numerics;
using System.Diagnostics;

namespace CarrotHunt;

public sealed unsafe class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly Configuration config;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly ICondition flags;
    private readonly IPluginLog log;
    private readonly IChatGui chat;
    private readonly IToastGui toasts;
    private readonly IGameGui gui;
    private long errorWindow;
    private int errorAttempt;
    private readonly Walk walk;
    private readonly DiveEngine? engine;
    private Hunt? hunt;
    private DiveHunt? dive;
    private bool panel, resetPanelScroll, avoid = true, underground = true, waitingRecovery, hovering;
    private DiveHunt? pausedDive;
    private DiveHunt? loggedDive;
    private DivePhase? loggedDivePhase;
    private DiveAction? loggedDiveAction;
    private float depth = 40f;
    private long next, blocked, settle, nextDismountCall, nextGroundMove, lastFrameTicks;
    private Vector3 blockedGoal, blockedAhead;
    private string status = "未启动";
    private int skipped;
    private readonly MarkerBook book = new();
    private readonly OscillationGuard motionGuard = new();
    private bool watching;
    private bool continuous;
    private int round;
    private CampReturn? returning;
    private long nextReturnConfirm;
    private long nextWatch;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework,
        IClientState client, IObjectTable objects, ICondition flags, IPluginLog log, IChatGui chat,
        IGameInteropProvider interop, ISigScanner signatures, IToastGui toasts, IGameGui gui)
    {
        this.pi = pi;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.objects = objects;
        this.flags = flags;
        this.log = log;
        this.chat = chat;
        this.toasts = toasts;
        this.gui = gui;
        config = pi.GetPluginConfig() as Configuration ?? new Configuration();
        walk = new(pi);
        lastFrameTicks = Stopwatch.GetTimestamp();
        if (!commands.AddHandler("/carrot", new CommandInfo(Command)
            { HelpMessage = "watch 只记点，points 查看，stop 停止并原地悬停，resume 从悬停处继续本次巡查，surface 从当前位置限速上浮返回地面（不会传送）。start 单箱、loop 一轮后亚返回、patrol 持续巡逻会消耗好运胡萝卜。" }))
            throw new InvalidOperationException("/carrot 已占用");
        // Register the command first: if it is already taken, no native hooks have been created yet.
        engine = new DiveEngine(interop, signatures, objects, flags, log);
        framework.Update += Update;
        toasts.ErrorToast += OnError;
        var fileVersion = (System.Reflection.AssemblyFileVersionAttribute?)Attribute.GetCustomAttribute(typeof(Plugin).Assembly, typeof(System.Reflection.AssemblyFileVersionAttribute));
        log.Information($"CarrotHunt {fileVersion?.Version ?? "未知版本"} ready");
        client.TerritoryChanged += Changed;
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenMainUi += Show;
        pi.UiBuilder.OpenConfigUi += Show;
    }

    private void Show()
    {
        panel = true;
        resetPanelScroll = true;
    }

    private OptionalSpot EnabledSpots()
    {
        var enabled = OptionalSpot.None;
        if (config.IncludeNorthFloatingIslandA) enabled |= OptionalSpot.NorthFloatingIslandA;
        if (config.IncludeNorthFloatingIslandB) enabled |= OptionalSpot.NorthFloatingIslandB;
        if (config.IncludeNorthFloatingIslandC) enabled |= OptionalSpot.NorthFloatingIslandC;
        if (config.IncludeNorthTower) enabled |= OptionalSpot.NorthTower;
        return enabled;
    }

    private void SaveConfig()
    {
        try { pi.SavePluginConfig(config); }
        catch (Exception e)
        {
            log.Error(e, "保存候选点开关失败");
            status = "候选点开关已修改，但保存失败，请检查插件日志";
        }
    }

    private bool AddWhitelistName(string? raw)
    {
        var name = PlayerWhitelist.Normalize(raw);
        if (name.Length == 0)
        {
            status = "该玩家名字尚未识别，暂时不能加入白名单";
            return false;
        }
        if (!PlayerWhitelist.Add(config.PlayerWhitelist, name)) return false;
        SaveConfig();
        log.Information($"[Whitelist] 已加入白名单：{name}，实时生效");
        return true;
    }

    private void RemoveWhitelistName(string name)
    {
        if (!PlayerWhitelist.Remove(config.PlayerWhitelist, name)) return;
        SaveConfig();
        log.Information($"[Whitelist] 已移出白名单：{name}，实时生效");
    }

    private void DrawWhitelist()
    {
        if (!ImGui.CollapsingHeader("玩家白名单（按角色名，实时生效）###CarrotWhitelist")) return;
        if (config.PlayerWhitelist.Count == 0)
            ImGui.TextUnformatted("白名单为空");
        else
            // Snapshot because clicking "移出" edits the configured list during this frame.
            foreach (var name in config.PlayerWhitelist.ToArray())
            {
                ImGui.PushID($"whitelist-remove-{name}");
                if (ImGui.Button("移出")) RemoveWhitelistName(name);
                ImGui.PopID();
                ImGui.SameLine();
                ImGui.TextUnformatted(name);
            }

        var local = objects.LocalPlayer;
        var loaded = local == null ? [] : objects.PlayerObjects
            .Where(o => o.IsValid() && o.GameObjectId != local.GameObjectId && o.Address != local.Address)
            .ToArray();
        if (loaded.Length == 0)
        {
            ImGui.TextUnformatted("当前客户端没有加载其他玩家");
            return;
        }
        ImGui.TextUnformatted("当前检测到的其他玩家（不限距离和高度）：");
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < loaded.Length; i++)
        {
            var character = loaded[i];
            var name = character.Name.TextValue.Trim();
            bool allowed = PlayerWhitelist.Allows(config.PlayerWhitelist, name);
            string label = name.Length == 0 ? $"（名字未识别 #{i + 1}）" : name;
            float distance = objects.LocalPlayer is { } me ? Vector3.Distance(me.Position, character.Position) : 0f;
            ImGui.PushID($"whitelist-loaded-{i}");
            if (allowed)
            {
                ImGui.TextDisabled("已忽略");
            }
            else if (name.Length > 0 && shown.Add(name))
            {
                if (ImGui.Button("加入白名单"))
                {
                    if (AddWhitelistName(name)) shown.Add(name);
                }
            }
            else ImGui.TextDisabled("—");
            ImGui.PopID();
            ImGui.SameLine();
            ImGui.TextUnformatted($"{label}  {distance:F0} 米{(allowed ? "（白名单）" : name.Length == 0 ? "（无法识别名字）" : "")}");
        }
    }

    private void Changed(uint zone)
    {
        bool hadUndergroundControl = hovering || waitingRecovery || engine?.Active == true;
        returning = null;
        watching = false;
        hovering = false;
        pausedDive = null;
        book.Reset();
        if (dive != null) StopDive("已切换区域", false);
        else
        {
            // Old surface coordinates belong to the old territory and must never be replayed here.
            if (engine?.Active == true) engine.Release();
            waitingRecovery = false;
            if (hunt != null) Stop("已切换区域");
            else if (hadUndergroundControl)
            {
                status = "已切换区域，已结束地下控制";
                chat.Print("[胡萝卜寻宝] " + status);
            }
        }
    }
    private void Command(string _, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "start": Start(false); break;
            case "loop": Start(true); break;
            case "patrol": Start(true, true); break;
            case "watch":
                if (hunt != null || dive != null || engine?.Active == true)
                {
                    chat.Print("[胡萝卜寻宝] 请先结束当前寻宝并等待角色恢复。");
                    break;
                }
                if (Spots.For(client.TerritoryType).Length == 0)
                {
                    chat.Print("[胡萝卜寻宝] 请先进入新月岛。");
                    break;
                }
                if (!watching) book.Reset();
                watching = true;
                chat.Print("[胡萝卜寻宝] 只记点已开启，/carrot stop 停止。");
                break;
            case "points":
                if (book.Points.Count == 0) chat.Print("[胡萝卜寻宝] 暂无记录。");
                foreach (var point in book.Points.ToArray()) EchoPoint(point, "曾发现");
                break;
            case "stop":
                if (watching) chat.Print("[胡萝卜寻宝] 已停止记点。");
                watching = false;
                Stop("手动停止", true);
                break;
            case "resume":
                ResumeDive();
                break;
            case "surface":
                if (dive != null)
                {
                    if (!RefuseManualSurfaceForPlayers())
                    {
                        StopDive("停止巡查，准备原地返回地面", true, true);
                        if (hovering && engine?.Active == true) ReturnGround();
                    }
                }
                else ReturnGround();
                break;
            default:
                panel = !panel;
                if (panel) resetPanelScroll = true;
                break;
        }
    }

    private void Start(bool repeat, bool patrol = false)
    {
        Show();
        if (hunt != null || dive != null) return;
        if (engine?.Active == true)
        {
            status = hovering
                ? "正在原地地下悬停，请先返回地面并等待恢复成功后再开始"
                : "正在从当前位置限速上浮返回地面，请等待角色抵达并恢复控制后再开始";
            return;
        }
        if (Spots.For(client.TerritoryType).Length == 0) { status = "请先进入新月岛"; return; }
        if (underground)
        {
            if (engine == null || !engine.Available) { status = "地下移动不可用：" + engine?.Error; return; }
            if (flags[ConditionFlag.InCombat]) { status = "战斗中无法开始，请先脱离战斗"; return; }
        }
        var player = objects.LocalPlayer;
        if (player == null || player.Address == 0) { status = "角色不可用"; return; }
        var loadedOthers = LoadedOtherPlayers();
        if (loadedOthers > 0)
        {
            status = $"检测到客户端已加载其他玩家（{loadedOthers} 人），暂不出发。请先找一个安全且没有其他已加载玩家的地方再开始巡查。";
            chat.Print("[胡萝卜寻宝] " + status);
            return;
        }
        continuous = patrol;
        round = 1;
        pausedDive = null;
        var enabledSpots = EnabledSpots();
        if (underground)
        {
            dive = new(client.TerritoryType, repeat, depth, player.Position, enabledSpots: enabledSpots);
            watching = false;
            book.Reset();
            nextDismountCall = nextGroundMove = 0;
            status = dive.Label;
            return;
        }
        hunt = new(client.TerritoryType, repeat, enabledSpots);
        watching = false;
        book.Reset();
        blocked = next = settle = skipped = 0;
        status = "准备寻宝";
    }

    private void Stop(string reason, bool hover = false)
    {
        returning = null;
        if (dive != null) { StopDive(reason, true, hover); return; }
        if (hunt == null) return;
        status = $"{reason}（箱子消失或不可选 {hunt.Done}，跳过 {skipped}）";
        hunt = null;
        try { walk.Stop(); }
        catch (Exception e) { log.Warning(e, "导航停止失败"); status += "，请检查导航"; }
        chat.Print("[胡萝卜寻宝] " + status);
    }

    private void StopDive(string reason, bool recover, bool hover = false)
    {
        motionGuard.Reset();
        returning = null;
        if (dive == null) return;
        hovering = false;
        pausedDive = null;
        var run = dive;
        dive = null;
        status = $"{reason}（已开箱 {run.Done}，无标记候选点 {run.Skipped}）";
        try { walk.Stop(); }
        catch (Exception e) { log.Warning(e, "导航停止失败"); status += "，请检查导航"; }
        bool pendingRecovery = false;
        try
        {
            if (engine?.Active == true)
            {
                if (recover)
                {
                    // Every non-transition stop becomes protective in-place hover. Manual stop
                    // keeps the paused run resumable; safety stops hold the same position without
                    // teleporting the character anywhere. Hover must not depend on a healthy probe:
                    // transient ray failures are handled inside the engine while protection stays on.
                    if (engine.Hover(run.Depth))
                    {
                        hovering = true;
                        waitingRecovery = false;
                        if (hover && run.CanPauseUnderground)
                        {
                            pausedDive = run;
                            status += $"；已暂停巡查，正在原地地下 {run.Depth:F0} 米深度悬停。点“继续巡查”或输入 /carrot resume 从当前位置沿原路线继续；返回地面请点“返回地面”或输入 /carrot surface";
                        }
                        else
                        {
                            pausedDive = null;
                            status += "；角色已停止移动，保持原地地下防坠保护，不会传送。确认周围安全后可点“返回地面”，届时从当前位置限速上浮。";
                        }
                    }
                    else pendingRecovery = true;
                }
                else engine.Release();
            }
        }
        catch (Exception e) { log.Warning(e, "结束地下移动失败"); status += "，请检查角色位置"; }
        if (pendingRecovery)
        {
            waitingRecovery = true;
            log.Warning("进入原地悬停保护暂时失败：" + engine!.Fault);
            status += "；角色仍保留原地防坠保护并继续重试，不会进行任何传送";
        }
        chat.Print("[胡萝卜寻宝] " + status);
    }

    private int LoadedOtherPlayers()
    {
        // The whitelist is intentionally name-based and is applied live on every scan. Whitelisted
        // characters are still loaded, but never count as an obstacle to underground movement.
        var player = objects.LocalPlayer;
        if (player == null) return 0;
        return objects.PlayerObjects.Count(o => o.IsValid() && o.GameObjectId != player.GameObjectId &&
            o.Address != player.Address && !PlayerWhitelist.Allows(config.PlayerWhitelist, o.Name.TextValue));
    }

    // The smooth return to ground must not begin climbing while ANY other player is loaded.
    // Keeping the body shielded in place takes priority over surfacing when someone is nearby.
    private bool RefuseManualSurfaceForPlayers()
    {
        var loaded = LoadedOtherPlayers();
        if (loaded <= 0) return false;
        status = $"检测到客户端已加载其他玩家（{loaded} 人），暂不返回地面，继续保持地下状态。请等待其全部离开后再试。";
        chat.Print("[胡萝卜寻宝] " + status);
        return true;
    }

    private void ReturnGround()
    {
        if (engine?.Active != true)
        {
            hovering = false;
            pausedDive = null;
            status = "当前没有在地下悬停，无需返回地面";
            chat.Print("[胡萝卜寻宝] " + status);
            return;
        }
        if (RefuseManualSurfaceForPlayers()) return;
        hovering = false;
        pausedDive = null;
        bool started;
        try { started = engine.BeginGroundReturn(); }
        catch (Exception e)
        {
            log.Error(e, "准备原地返回地面时出现异常");
            started = false;
        }
        if (!started)
        {
            // No fallback teleport: stay exactly where we are in protective hover and retry later.
            hovering = engine.Active && engine.Hover(depth);
            waitingRecovery = false;
            var detail = engine.Fault.Length > 0 ? engine.Fault : "可信地面高度暂时不可用";
            log.Warning($"未能开始原地返回：{detail}");
            status = $"未能开始原地返回地面：{detail}；角色留在原地继续保持地下保护，不会传送，请稍后再试";
            chat.Print("[胡萝卜寻宝] " + status);
            return;
        }
        waitingRecovery = true;
        status = "已开始从当前位置限速上浮返回地面：不会传送，途中检测到任何其他已加载玩家会立即原地停住等待。";
        chat.Print("[胡萝卜寻宝] " + status);
    }

    // Deliberately separate from Start: this is not a fresh patrol and consumes no extra carrot.
    // It keeps the same DiveHunt (remaining points, current scan/ascend/retreat state) and the same
    // native follower with its trusted-ground history. Refusals leave the safe hover untouched.
    private void ResumeDive()
    {
        if (!hovering || pausedDive == null || engine?.Active != true)
        {
            status = "当前没有已暂停的地下巡查可以继续";
            chat.Print("[胡萝卜寻宝] " + status);
            return;
        }
        var loadedOthers = LoadedOtherPlayers();
        if (loadedOthers > 0)
        {
            status = $"检测到客户端已加载其他玩家（{loadedOthers} 人），继续保持原地地下悬停，暂不恢复巡查。请等待其全部离开后再试。";
            chat.Print("[胡萝卜寻宝] " + status);
            return;
        }
        if (flags[ConditionFlag.InCombat])
        {
            status = "战斗中暂不恢复巡查，继续保持原地地下悬停";
            chat.Print("[胡萝卜寻宝] " + status);
            return;
        }
        var run = pausedDive;
        pausedDive = null;
        hovering = false;
        dive = run;
        motionGuard.Reset();
        nextDismountCall = nextGroundMove = 0;
        run.ResumeAfterPause(Environment.TickCount64);
        status = "从原地地下悬停恢复巡查，继续沿原路线前进";
        chat.Print("[胡萝卜寻宝] " + status);
    }

    private static int Count()
    {
        var inv = InventoryManager.Instance();
        return inv == null ? 0 : inv->GetInventoryItemCount(Hunt.Item, false);
    }

    private void Draw()
    {
        if (!panel) return;
        ImGui.SetNextWindowSize(new Vector2(520, 560), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("新月岛胡萝卜寻宝###CarrotHunt", ref panel))
        {
            // Opening the window or reloading the plugin must not inherit an old bottom scroll offset.
            if (resetPanelScroll)
            {
                ImGui.SetScrollY(0f);
                resetPanelScroll = false;
            }
            bool idle = hunt == null && dive == null;
            bool choosing = idle && !hovering && !waitingRecovery;
            var remaining = idle && (hovering || waitingRecovery)
                ? "—"
                : (dive?.Left ?? hunt?.Left ?? Spots.For(client.TerritoryType, EnabledSpots()).Length).ToString();

            // 1. Actions come first: the three starting modes, or the controls for the current state.
            if (idle && hovering)
            {
                if (ImGui.Button("继续巡查")) ResumeDive();
                ImGui.SameLine();
                if (ImGui.Button("返回地面")) ReturnGround();
                ImGui.SameLine();
                ImGui.TextUnformatted("/carrot resume | /carrot surface");
                ImGui.TextWrapped("巡查已停止，角色仍在原地地下悬停。防坠保护和输入锁定继续生效，关闭窗口不会解除。");
                ImGui.TextWrapped($"保持当前水平位置，以设定深度 {depth:F0} 米实时跟随脚下地面；探测不到地面时留在原地保持防坠保护并自动重试，绝不传送。");
                ImGui.TextWrapped("继续巡查会保留剩余点位和当前进度，从原地继续地下路线；需先等其他已加载玩家（白名单除外）离开。返回地面则结束本次巡查，从当前位置沿垂直方向限速上浮，不再传送回起点，之后不能接着恢复；有非白名单的其他已加载玩家时不会启动上浮。");
            }
            else if (idle && waitingRecovery)
            {
                ImGui.TextWrapped("正在从当前位置原地限速上浮返回地面，不会传送。防坠保护仍然开启；途中检测到任何其他已加载玩家会立即原地停住，待其全部离开后再继续。");
            }
            else if (idle)
            {
                if (ImGui.Button("找一个箱子")) Start(false);
                ImGui.SameLine();
                if (ImGui.Button("巡查一轮")) Start(true);
                ImGui.SameLine();
                if (ImGui.Button("持续巡逻")) Start(true, true);
            }
            else
            {
                if (ImGui.Button("停止寻宝")) Stop("手动停止", true);
                ImGui.TextUnformatted("关窗继续运行；手动停止后原地地下悬停，/carrot stop 停止并悬停");
            }

            ImGui.TextUnformatted($"好运胡萝卜  {Count()}    剩余巡查点  {remaining}");
            ImGui.TextWrapped(status);
            if (continuous && (dive != null || hunt != null)) ImGui.TextUnformatted($"持续巡逻 · 第 {round} 轮");

            if (choosing)
            {
                ImGui.TextUnformatted("需要 vnavmesh（用于地表寻路和靠近兔箱）。");
                ImGui.Separator();
                // 2. Underground settings.
                ImGui.Checkbox("地下潜行（直连候选点）", ref underground);
                if (underground)
                {
                    ImGui.SetNextItemWidth(180);
                    ImGui.SliderFloat("地下扫描深度（米）", ref depth, 20f, 80f, "%.0f");
                    if (engine?.Available != true) ImGui.TextWrapped("地下移动初始化失败：" + engine?.Error);
                }
                else ImGui.Checkbox("前方有敌人时等待", ref avoid);
            }

            ImGui.Separator();
            // 3. Candidate settings, collapsed by default.
            if (ImGui.CollapsingHeader("候选点设置（关闭即跳过，修改立即保存）###CarrotCandidates"))
            {
                foreach (var spot in Spots.Optional)
                {
                    bool include = spot.Flag switch
                    {
                        OptionalSpot.NorthFloatingIslandA => config.IncludeNorthFloatingIslandA,
                        OptionalSpot.NorthFloatingIslandB => config.IncludeNorthFloatingIslandB,
                        OptionalSpot.NorthFloatingIslandC => config.IncludeNorthFloatingIslandC,
                        OptionalSpot.NorthTower => config.IncludeNorthTower,
                        _ => false,
                    };
                    if (ImGui.Checkbox($"{spot.Name}（{spot.MapHint}）###Optional{spot.Flag}", ref include))
                    {
                        switch (spot.Flag)
                        {
                            case OptionalSpot.NorthFloatingIslandA: config.IncludeNorthFloatingIslandA = include; break;
                            case OptionalSpot.NorthFloatingIslandB: config.IncludeNorthFloatingIslandB = include; break;
                            case OptionalSpot.NorthFloatingIslandC: config.IncludeNorthFloatingIslandC = include; break;
                            case OptionalSpot.NorthTower: config.IncludeNorthTower = include; break;
                        }
                        SaveConfig();
                    }
                }
            }

            ImGui.Separator();
            // 4. Player whitelist, collapsed by default.
            DrawWhitelist();
        }
        ImGui.End();
    }

    private void EchoPoint(Vector3 point, string label)
    {
        try
        {
            var map = AgentMap.Instance();
            var ui = UIModule.Instance();
            var zone = client.TerritoryType;
            var mapId = client.MapId;
            if (map != null && ui != null && mapId != 0)
            {
                map->SetFlagMapMarker(zone, mapId, point);
                if (map->FlagMarkerCount == 1)
                {
                    var flag = map->FlagMapMarkers[0];
                    if (flag.TerritoryId == zone && flag.MapId == mapId &&
                        Math.Abs(flag.XFloat - point.X) < 1 && Math.Abs(flag.YFloat - point.Z) < 1)
                    {
                        var line = Utf8String.FromString($"/e [胡萝卜寻宝] {label}好运胡萝卜 <flag>");
                        if (line != null)
                        {
                            try { ui->ProcessChatBoxEntry(line, 0, false); }
                            finally { line->Dtor(true); }
                            return;
                        }
                    }
                }
            }
        }
        catch (Exception e) { log.Warning(e, "胡萝卜地图旗标不可用"); }
        chat.Print($"[胡萝卜寻宝] {label}好运胡萝卜，世界坐标 X {point.X:F1} Y {point.Y:F1} Z {point.Z:F1}");
    }

    private Sight[] Observe()
    {
        var visible = objects.Where(o => o.ObjectKind == ObjectKind.EventObj && o.BaseId is Hunt.Marker or Hunt.Box
                && o.IsValid() && !o.IsDead && o.Position.Y > -400)
            .Select(o => new Sight(o.GameObjectId, o.BaseId, o.Position, o.IsTargetable)).ToArray();
        foreach (var sight in visible)
            if (book.Remember(sight)) EchoPoint(sight.Pos, "发现");
        return visible;
    }

    private void OnError(ref SeString message, ref bool handled)
    {
        if (Environment.TickCount64 > errorWindow || (dive == null && hunt == null)) return;
        var text = message.TextValue.ReplaceLineEndings(" ");
        log.Warning($"[CarrotUse] 第 {errorAttempt} 次请求同期游戏错误提示（相关性未确认） {text[..Math.Min(120, text.Length)]}");
    }

    private void ObserveUse(UseCheck use)
    {
        if (use.Attempts == 0 || use.Consumed || use.BoxSeen || objects.LocalPlayer is not { } player) return;
        var cast = player.IsCasting ? player.CastActionId : 0;
        var inv = InventoryManager.Instance();
        if (inv == null) return;
        var count = inv->GetInventoryItemCount(Hunt.Item, false);
        bool wasCasting = use.Cast;
        use.Observe(cast, count);
        if (use.Cast != wasCasting || use.Consumed)
            log.Information($"[CarrotUse] 第 {use.Attempts} 次请求后 {Environment.TickCount64 - use.Last}ms，读条={use.Cast}，库存={use.InitialStock}->{count}");
    }

    private bool SendUse(UseCheck use, int stock, Vector3 player, Vector3 goal)
    {
        var agent = AgentInventoryContext.Instance();
        var inv = InventoryManager.Instance();
        if (agent == null || inv == null || stock <= 0 || inv->GetInventoryItemCount(Hunt.Item, false) != stock)
        {
            log.Warning($"[CarrotUse] 未发送请求，背包接口可用={agent != null && inv != null}，预期库存={stock}，当前库存={Count()}");
            Stop("背包不可用或库存已变化，取消使用");
            return false;
        }
        if (use.Attempts > 0)
        {
            if (!use.Pending || stock != use.InitialStock || use.Attempts >= UseCheck.MaxAttempts ||
                Environment.TickCount64 - use.Last < UseCheck.Interval) return false;
            log.Warning($"[CarrotUse] {use.Failure}，准备重试");
        }
        var am = ActionManager.Instance();
        var actionStatus = am == null ? "未知" : am->GetActionStatus(ActionType.Item, Hunt.Item).ToString();
        errorAttempt = use.Attempts + 1;
        errorWindow = Environment.TickCount64 + UseCheck.Interval;
        var result = agent->UseItem(Hunt.Item);
        log.Information($"[CarrotUse] 请求 {errorAttempt}/{UseCheck.MaxAttempts}，UseItem返回={result}，使用前动作状态={actionStatus}，库存={stock}，距离={Vector3.Distance(player, goal):F2}米");
        return true;
    }

    private void CompleteRound(Vector3 position, long now)
    {
        walk.Stop();
        engine?.Hold();
        if (!continuous)
        {
            returning = new CampReturn(now, client.TerritoryType);
            nextReturnConfirm = 0;
            status = "巡查完成，准备使用亚返回";
            log.Information("[CampReturn] 本次寻宝正常完成，准备亚返回");
            return;
        }
        if (Count() <= 0) { Stop("胡萝卜已用完，停止持续巡逻"); return; }
        if (dive != null)
            dive = new(client.TerritoryType, true, depth, position, engine?.Active == true, dive.EnabledSpots);
        else
            hunt = new(client.TerritoryType, true, EnabledSpots());
        blocked = settle = skipped = 0;
        book.Reset();
        round++;
        status = $"原地开始第 {round} 轮巡逻";
        log.Information(status);
    }

    private void ReturnTick(CampReturn trip)
    {
        var now = Environment.TickCount64;
        var player = objects.LocalPlayer;
        var loading = flags[ConditionFlag.BetweenAreas] || flags[ConditionFlag.BetweenAreas51];
        var cast = player is { IsCasting: true } ? player.CastActionId : 0;
        var step = trip.Next(now, client.TerritoryType, loading, cast);
        if (step == ReturnStep.Release)
        {
            engine?.Release();
            var reason = trip.CastSeen ? "亚返回已读条，进入切换画面" : "区域切换，亚返回结果未确认";
            if (dive != null) StopDive(reason, false); else Stop(reason);
            return;
        }
        if (step == ReturnStep.Abort || player == null || player.IsDead || flags[ConditionFlag.InCombat])
        {
            Stop($"亚返回未完成，停止巡查并保持原地保护（动作状态 {trip.LastStatus}）");
            return;
        }
        ConfirmCampReturn(trip, now);
        if (step != ReturnStep.Request || player.IsCasting || flags[ConditionFlag.Casting] ||
            flags[ConditionFlag.Occupied] || flags[ConditionFlag.OccupiedInEvent] ||
            flags[ConditionFlag.OccupiedInQuestEvent]) return;
        var am = ActionManager.Instance();
        if (am == null) return;
        var code = am->GetActionStatus(ActionType.GeneralAction, 8);
        bool accepted = code == 0 && am->UseAction(ActionType.GeneralAction, 8);
        trip.Requested(now, code, accepted);
        status = accepted ? "亚返回已请求，等待切换区域" : $"等待亚返回可用（状态 {code}）";
        log.Information($"[CampReturn] 状态={code}，请求受理={accepted}");
    }

    private void ConfirmCampReturn(CampReturn trip, long now)
    {
        if (!trip.AwaitingConfirmation || now < nextReturnConfirm) return;
        var dialog = gui.GetAddonByName<AddonSelectYesno>("SelectYesno", 1);
        if (dialog == null || !dialog->IsVisible || !dialog->IsReady || dialog->PromptText == null ||
            dialog->YesButton == null || !dialog->YesButton->IsEnabled) return;
        var prompt = dialog->PromptText->NodeText.ToString();
        if (!prompt.StartsWith("确定要回到", StringComparison.Ordinal) ||
            !prompt.Contains("开始地点", StringComparison.Ordinal)) return;
        nextReturnConfirm = now + 350;
        bool first = trip.LastConfirmationAt == 0;
        trip.Confirm(now);
        dialog->FireCallbackInt(0);
        if (first)
        {
            status = "亚返回已受理，已自动点击确认，等待读条";
            log.Information($"[CampReturn] 已点击原生确认框“是”：{prompt}");
        }
    }

    private void Update(IFramework _)
    {
        long stamp = Stopwatch.GetTimestamp();
        float dt = (float)((stamp - lastFrameTicks) / (double)Stopwatch.Frequency);
        lastFrameTicks = stamp;
        if (returning is { } trip)
        {
            try
            {
                // CampReturn still owns the character while waiting for the 亚返回 cast. The engine
                // was only put on Hold, so keep placing it at that anchor and countering gravity
                // until the game actually starts changing areas and releases the hooks.
                if (engine?.Active == true && objects.LocalPlayer is { IsDead: false } &&
                    !flags[ConditionFlag.BetweenAreas] && !flags[ConditionFlag.BetweenAreas51])
                {
                    engine.Tick(dt);
                    if (engine.Faulted)
                    {
                        Stop("等待亚返回期间位置同步失败，停止巡查并进入原地悬停保护");
                        return;
                    }
                }
                ReturnTick(trip);
            }
            catch (Exception e) { log.Error(e, "亚返回异常"); Stop("亚返回异常，停止巡查"); }
            return;
        }
        if (watching)
        {
            var tick = Environment.TickCount64;
            if (tick < nextWatch || flags[ConditionFlag.BetweenAreas] || flags[ConditionFlag.BetweenAreas51] ||
                objects.LocalPlayer == null) return;
            nextWatch = tick + 80;
            try { Observe(); }
            catch (Exception e)
            {
                watching = false;
                log.Error(e, "胡萝卜记点失败");
                chat.Print("[胡萝卜寻宝] 记点异常，已停止。");
            }
            return;
        }
        if (dive != null)
        {
            try
            {
                if (engine?.Active != true || flags[ConditionFlag.BetweenAreas] ||
                    flags[ConditionFlag.BetweenAreas51] || objects.LocalPlayer is not { IsDead: false } player)
                    motionGuard.Reset();
                else if (motionGuard.Check(Environment.TickCount64, player.Position) is { } problem)
                {
                    log.Warning($"[MotionGuard] {problem}，阶段={dive.Phase}，终止巡查");
                    StopDive(problem + "，已停止寻宝，请检查角色位置", true);
                    return;
                }
                ObserveUse(dive.Use);
                engine?.Tick(dt);
                if (engine?.Faulted == true)
                {
                    // Never escape a fault by teleporting. Keep the bypass and gravity guard active;
                    // Place clears the fault on its next success and the patrol then resumes itself.
                    status = $"地下位置同步异常：{engine.Fault}。角色保持原地防坠保护并自动重试，不会传送。";
                    return;
                }
                DiveUpdate();
                if (dive != null && engine?.Active == true)
                {
                    if (engine.Coasting)
                        status = $"地面探测暂不可用：保持当前地下高度，向候选点直线续飞 {engine.CoastingDistance:F0} 米；重新探到地面后自动恢复地形跟随。";
                    else if (engine.GroundUnavailable)
                        status = "地面探测暂不可用：已原地停住并保持防坠保护，自动重试中；不会传送。";
                }
            }
            catch (Exception e)
            {
                log.Error(e, "地下寻宝流程异常");
                try { StopDive("地下寻宝异常，已切换为原地悬停保护，请检查日志", true); }
                catch (Exception cleanupError)
                {
                    log.Error(cleanupError, "地下寻宝异常后的清理也失败了");
                    status = "地下寻宝异常，请立即手动检查角色位置";
                }
            }
            return;
        }
        if (engine?.Active == true)
        {
            if (hovering && (flags[ConditionFlag.BetweenAreas] || flags[ConditionFlag.BetweenAreas51]))
            {
                engine.Release();
                hovering = false;
                pausedDive = null;
                waitingRecovery = false;
                status = "区域切换，已结束地下悬停";
                return;
            }
            // Any other-player presence pauses the smooth return at its current altitude. This is
            // evaluated every frame BEFORE Tick, and protective hover is never released here.
            engine.ReturnPaused = engine.ReturningToGround && LoadedOtherPlayers() > 0;
            bool tickFailed = false;
            try { engine.Tick(dt); }
            catch (Exception e)
            {
                tickFailed = true;
                log.Error(e, hovering ? "维持地下悬停时出错" : "继续原地返回地面时出错");
            }
            if (hovering)
            {
                if (engine.Active != true)
                {
                    hovering = false;
                    pausedDive = null;
                    status = "地下悬停已结束，防坠保护已关闭，请检查角色站位";
                    chat.Print("[胡萝卜寻宝] " + status);
                }
                else if (tickFailed || engine.Faulted)
                {
                    var why = engine.Faulted ? engine.Fault : "原地悬停更新暂时异常";
                    log.Warning($"地下原地保护暂时异常，继续重试：{why}");
                    status = $"地下同步暂时异常（{why}）。角色保持原地保护并自动重试，不会传送。";
                }
                else if (engine.GroundUnavailable)
                {
                    status = "原地地下悬停：地面探测暂时不可用，保持当前高度防坠保护并持续重试，不会传送。";
                }
                else
                {
                    status = pausedDive != null
                        ? $"原地地下悬停中（设定深度 {depth:F0} 米）。可点“继续巡查”恢复本次路线，或点“返回地面”从当前位置限速上浮；全程不会传送。"
                        : "角色正在原地地下悬停保护，不会传送。确认周围安全后可点“返回地面”，届时从当前位置限速上浮；有其他已加载玩家时不会启动上浮。";
                }
            }
            else if (engine.Active == true && engine.ReturningToGround)
            {
                if (tickFailed || engine.Faulted)
                {
                    var why = engine.Faulted ? engine.Fault : "上浮同步暂时异常";
                    log.Warning($"原地返回地面暂时受阻，保持保护并重试：{why}");
                    status = $"返回地面途中同步暂时异常（{why}），角色保持当前高度防坠保护并重试；不会传送。";
                }
                else if (engine.ReturnPaused)
                {
                    status = $"返回地面途中检测到客户端已加载其他玩家（{LoadedOtherPlayers()} 人），已原地停住上浮并保持地下保护；待其全部离开后继续限速上浮，绝不冒出地面。";
                }
                else
                {
                    status = "正在从当前位置原地限速上浮返回地面：全程无传送，途中检测到任何其他已加载玩家会立即停住等待。";
                }
            }
            if (waitingRecovery && engine?.Active != true)
            {
                waitingRecovery = false;
                status = "已连续上浮到原地地表并交还移动控制，地下防坠保护已关闭；请检查角色站位";
                chat.Print("[胡萝卜寻宝] " + status);
            }
        }
        long now = Environment.TickCount64;
        if (hunt == null) return;
        try
        {
            ObserveUse(hunt.Use);
            if (now < next) return;
            next = now + 200;
            Tick(now);
        }
        catch (Exception e)
        {
            log.Error(e, "寻宝中断");
            Stop("操作失败，请检查 vnavmesh 及插件日志");
        }
    }

    private void DiveUpdate()
    {
        long now = Environment.TickCount64;
        var run = dive;
        var player = objects.LocalPlayer;
        if (run == null) return;
        if (player == null || player.IsDead)
        {
            StopDive("角色不可用", !flags[ConditionFlag.BetweenAreas] && !flags[ConditionFlag.BetweenAreas51]);
            return;
        }
        if (flags[ConditionFlag.RidingPillion] || flags[ConditionFlag.WatchingCutscene])
        {
            StopDive("角色处于特殊状态，先进入原地悬停保护", true);
            return;
        }
        if (flags[ConditionFlag.BetweenAreas] || flags[ConditionFlag.BetweenAreas51])
        {
            // A real zone transition invalidates the old surface coordinates; let the game reload us.
            StopDive("切图", false);
            return;
        }
        if (player.IsCasting || flags[ConditionFlag.Casting] || flags[ConditionFlag.Occupied] ||
            flags[ConditionFlag.OccupiedInEvent] || flags[ConditionFlag.OccupiedInQuestEvent] ||
            flags[ConditionFlag.MountOrOrnamentTransition] || flags[ConditionFlag.Mounting])
        {
            if (engine?.Active == true) engine.Hold();
            walk.Stop();
            status = "等待角色空闲";
            return;
        }

        var pos = player.Position;
        var visible = Observe();
        var others = objects.PlayerObjects
            .Where(o => o.IsValid() && o.GameObjectId != player.GameObjectId && o.Address != player.Address &&
                        !PlayerWhitelist.Allows(config.PlayerWhitelist, o.Name.TextValue))
            .Select(o => o.Position).ToArray();
        var enemies = objects.OfType<IBattleNpc>()
            .Where(n => n.Address != 0 && n.IsValid() && !n.IsDead && ((BattleChara*)n.Address)->IsHostile)
            .Select(n => n.Position).ToArray();
        var stock = Count();
        var cmd = run.Tick(now, pos, stock, visible, others, enemies, flags[ConditionFlag.Mounted],
            flags[ConditionFlag.InCombat]);
        if (!ReferenceEquals(loggedDive, run) || loggedDivePhase != run.Phase || loggedDiveAction != cmd.Action)
        {
            loggedDive = run;
            loggedDivePhase = run.Phase;
            loggedDiveAction = cmd.Action;
            log.Information($"[DivePhase] phase={run.Phase} action={cmd.Action} label={cmd.Label} pos=({pos.X:F2},{pos.Y:F2},{pos.Z:F2}) goal=({cmd.Goal.X:F2},{cmd.Goal.Y:F2},{cmd.Goal.Z:F2}) followTerrain={cmd.FollowTerrain} stock={stock} visibleMarkers={visible.Length} others={others.Length} enemies={enemies.Length} mounted={flags[ConditionFlag.Mounted]} combat={flags[ConditionFlag.InCombat]} engine={engine?.Active == true}");
        }
        switch (cmd.Action)
        {
            case DiveAction.WaitHidden:
                engine?.Hold();
                status = cmd.Label;
                break;
            case DiveAction.MoveUnderground:
                status = cmd.Label;
                walk.Stop();
                if (engine == null || !engine.MoveTo(cmd.Goal, cmd.FollowTerrain, run.Depth))
                {
                    StopDive("无法启动地下移动", true);
                }
                break;
            case DiveAction.WaitSurface:
                engine?.Release();
                status = cmd.Label;
                break;
            case DiveAction.Dismount:
                status = cmd.Label;
                if (now < nextDismountCall) return;
                nextDismountCall = now + 900;
                var action = ActionManager.Instance();
                if (action != null) action->UseAction(ActionType.GeneralAction, 23);
                break;
            case DiveAction.UseCarrot:
                walk.Stop();
                status = cmd.Label;
                if (SendUse(run.Use, stock, pos, cmd.Goal))
                    run.SentUse(Environment.TickCount64, stock);
                break;
            case DiveAction.MoveGround:
                status = cmd.Label;
                if (now < nextGroundMove) return;
                nextGroundMove = now + 200;
                if (!walk.Advance(pos, cmd.Goal, now)) StopDive("通往兔箱的路径不可达，请手动检查", false);
                break;
            case DiveAction.OpenBox:
                status = cmd.Label;
                var box = objects.FirstOrDefault(o => o.GameObjectId == cmd.Id && o.BaseId == Hunt.Box &&
                    o.IsTargetable && Vector3.Distance(o.Position, pos) <= 2f);
                var target = TargetSystem.Instance();
                if (box == null || target == null) { StopDive("兔箱状态已变化", false); return; }
                target->InteractWithObject((NativeObject*)box.Address, false);
                run.SentOpen(now);
                break;
            case DiveAction.Stop:
                if (run.ReturnReady) { CompleteRound(pos, now); break; }
                if (run.Use.Attempts > 0) log.Information($"[CarrotUse] 已请求 {run.Use.Attempts} 次，{cmd.Label}");
                StopDive(cmd.Label, engine?.Active == true);
                break;
        }
    }

    private void Tick(long now)
    {
        var player = objects.LocalPlayer;
        if (player == null || player.IsDead || flags[ConditionFlag.BetweenAreas] ||
            flags[ConditionFlag.BetweenAreas51] || flags[ConditionFlag.InCombat] || flags[ConditionFlag.RidingPillion])
        {
            Stop("角色不可用、切图或进入战斗");
            return;
        }
        if (player.IsCasting || flags[ConditionFlag.Casting] || flags[ConditionFlag.Occupied] ||
            flags[ConditionFlag.OccupiedInEvent] || flags[ConditionFlag.OccupiedInQuestEvent] ||
            flags[ConditionFlag.MountOrOrnamentTransition] || flags[ConditionFlag.Jumping] ||
            flags[ConditionFlag.Mounting] || flags[ConditionFlag.WatchingCutscene])
        {
            walk.Stop();
            status = "等待角色空闲";
            return;
        }

        var pos = player.Position;
        var visible = Observe();
        var run = hunt!;
        var stock = Count();
        var order = run.Next(now, pos, stock, visible);
        status = order.Label;
        if (order.Action == Act.Stop)
        {
            if (run.ReturnReady) { CompleteRound(pos, now); return; }
            if (run.Use.Attempts > 0) log.Information($"[CarrotUse] 已请求 {run.Use.Attempts} 次，{status}");
            Stop(status);
            return;
        }
        if (order.Action == Act.Wait) { blocked = 0; walk.Stop(); return; }
        if (Vector3.DistanceSquared(blockedGoal, order.Goal) > 0.04f) blocked = 0;
        var ahead = blocked != 0 ? blockedAhead : avoid ? walk.Ahead(order.Goal) : default;
        if (avoid && objects.OfType<IBattleNpc>().Any(n => n.IsTargetable && !n.IsDead && n.Address != 0
            && ((BattleChara*)n.Address)->IsHostile && Danger.Near(pos, ahead, n.Position)))
        {
            walk.Stop();
            if (blocked == 0)
            {
                blocked = now;
                blockedAhead = ahead;
                blockedGoal = order.Goal;
            }
            status = "附近有敌人，等待离开";
            if (now - blocked >= 10000) SkipOrStop(run, order.Goal, "附近持续有敌人");
            return;
        }
        blocked = 0;
        if (order.Action == Act.Move)
        {
            status += $"  {Vector3.Distance(pos, order.Goal):F0} 米";
            settle = now + 650;
            if (!walk.Advance(pos, order.Goal, now)) SkipOrStop(run, order.Goal, "路径不可达或移动受阻");
            return;
        }
        walk.Stop();
        if (flags[ConditionFlag.Mounted])
        {
            var am = ActionManager.Instance();
            if (am == null || !am->UseAction(ActionType.GeneralAction, 23))
            {
                Stop("无法下坐骑，请手动检查");
                return;
            }
            next = now + 1200;
            return;
        }
        if (now < settle) return;
        if (order.Action == Act.Use)
        {
            if (!SendUse(run.Use, stock, pos, order.Goal)) return;
            now = Environment.TickCount64;
        }
        else
        {
            var box = objects.FirstOrDefault(o => o.GameObjectId == order.Id && o.BaseId == Hunt.Box &&
                o.IsTargetable && Vector3.Distance(o.Position, pos) <= 2);
            var system = TargetSystem.Instance();
            if (box == null || system == null) { Stop("兔箱状态已变化"); return; }
            system->InteractWithObject((NativeObject*)box.Address, false);
        }
        run.Sent(order, now, stock);
    }

    private void SkipOrStop(Hunt run, Vector3 goal, string reason)
    {
        walk.Stop();
        if (!run.Skip(goal)) { Stop(reason + "，请手动检查兔箱"); return; }
        skipped++;
        blocked = 0;
        status = reason + "，跳过此点";
    }

    public void Dispose()
    {
        framework.Update -= Update;
        toasts.ErrorToast -= OnError;
        client.TerritoryChanged -= Changed;
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenMainUi -= Show;
        pi.UiBuilder.OpenConfigUi -= Show;
        commands.RemoveHandler("/carrot");
        if (dive != null) StopDive("插件卸载", false);
        else Stop("插件卸载");
        engine?.Dispose();
    }
}
