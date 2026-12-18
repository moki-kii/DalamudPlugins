using System.Numerics;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Toast;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using PyrosBunny.Core;

namespace PyrosBunny;

internal sealed class BunnyRuntime : IDisposable
{
    private const string Command = "/tz";
    private readonly Action<Configuration> persist;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IToastGui toasts;
    private readonly IChatGui chat;
    private readonly Hunt hunt = new();
    private readonly IFateTable fates;
    private readonly SouthTiming timing;
    private long nextFateRead;
    private readonly Navigation navigation;
    private readonly Survey survey;
    private readonly Configuration config;
    private readonly BunnyTrigger trigger;
    private readonly Coffers game;
    private readonly FateLoop loop;
    private readonly FateBattle battle;
    private readonly IslandCycle island;
    private readonly LootRun loot;
    private readonly IPlayerState playerState;
    private string lastIsland="";
    private string lastLoop = "";
    private readonly ICondition conditions;
    private readonly IPluginLog log;
    private string lastStage = "";
    private string lastLeg = "";
    private readonly Panel panel;
    private long nextUpdate, resumeGraceUntil;
    private ulong resumedCharacter;
    private bool disposed;

    public BunnyRuntime(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IClientState client, IObjectTable objects, IToastGui toasts, IChatGui chat, IGameGui gui,
        ICondition conditions, IPluginLog log, IFateTable fates, ITargetManager targets, IPlayerState playerState,
        IJobGauges gauges, IDataManager data, Configuration config, Action<Configuration> persist,
        INavmesh mesh, Action<bool>? onVisibilityChanged=null, IBuddyList? buddies=null)
    {
        this.persist = persist;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.objects = objects;
        this.toasts = toasts;
        this.chat = chat;
        this.conditions = conditions;
        this.log = log;
        this.playerState=playerState;
        this.config = config;
        this.fates=fates;
        if (!Enum.IsDefined(config.Mode)) config.Mode=PlayMode.BuiltIn;
        config.Totals??=new();
        config.FightDelaySeconds=Math.Clamp(config.FightDelaySeconds,0,FateLoop.DelayLimit);
        config.RenewMinutes=IslandCycle.ValidMinutes(config.RenewMinutes);
        config.SetReturnRange(config.ReadReturnRange());
        timing=new SouthTiming(returnRange:config.ReadReturnRange);
        config.LogosAttempts=Math.Clamp(config.LogosAttempts,1,10);
        game = new Coffers(objects,conditions);
        navigation = new Navigation(hunt, mesh, game.TryJump, ()=>game.JumpBlocked);
        var repair=new RepairTrip(new NpcRepair(objects,gui),game);
        var door=new IslandDoor(objects,gui,game);
        island=new IslandCycle(door,
            new LogosRun(navigation,game,new LogosUi(objects,gui,game,log),config.ReadLogos),()=>config.RenewMinutes);
        battle=new FateBattle(fates,objects,targets,config,new BossRotation(plugin),gauges,data,buddies);
        trigger=new BunnyTrigger(config.Mode!=PlayMode.Manual && config.StartOnSouthBunny,
            new BunnyDefense(navigation,game,battle));
        loop = new FateLoop(hunt,navigation,game,battle,
            ()=>config.Scatter, ()=>config.SpreadInCombat,delaySeconds:()=>config.FightDelaySeconds,clock:timing);
        loot = new LootRun(hunt, navigation, mesh, game, repair, ()=>config.PauseAtChest,
            ()=>config.Scatter, ()=>config.RepairAfterChest, AfterChest, timing:timing, islandLeft:()=>door.RemainingSeconds, opened:RecordLoot);
        survey = new Survey(hunt, navigation, mesh, new Carrot(conditions), loot, game);
        panel = new Panel(hunt, gui, navigation, survey, trigger, SetTrigger, loop, SetLoop, config, SetMode, Save, island, StartRound, onVisibilityChanged);
        if (!commands.AddHandler(Command, new CommandInfo(OnCommand)
            { HelpMessage = "南兔寻宝。mode 1-4 切换模式，loop 本次自动参战寻宝，renew 立即退岛重进并准备文理，on 拿兔自动寻宝，off 关闭自动开始和循环，auto 仅启动本轮，stop 全部停止。go 前往，reset 清空，undo 撤销，map 插旗。" }))
            throw new InvalidOperationException("命令 /tz 已被占用。");
        try
        {
            framework.Update += Update;
            client.TerritoryChanged += TerritoryChanged;
            toasts.Toast += OnToast;
            toasts.QuestToast += OnQuest;
            toasts.ErrorToast += OnError;
            chat.ChatMessage += OnChat;
        }
        catch { Dispose(); throw; }
    }

    public bool Visible => panel.Visible;
    public void Open() => panel.Visible = true;
    public void Close() => panel.Close();
    public void DrawWindow() => panel.Draw();
    public void DrawOverlay() => panel.DrawContents();
    public void DrawSettings() => panel.DrawSettings();
    public void Stop() => OnCommand(Command,"stop");

    private void RecordLoot(Coffer chest,Shards? gain)
    {
        var message=config.Totals.Record(chest,gain);
        Save();
        chat.Print(message);
    }

    private bool AfterChest(bool repair,long now)
    {
        if (!loop.Enabled || !config.RenewIsland || client.TerritoryType!=Hunt.Pyros) return false;
        try
        {
            var renew=island.AfterChest(true,repair,playerState.ContentId,now);
            log.Information("南兔开箱后剩余时间 {Seconds} 秒，换岛 {Renew}，修理 {Repair}",island.LastSeconds ?? -1,renew,repair);
            return renew;
        }
        catch (Exception ex) { log.Warning(ex,"读取剩余时间失败，本轮正常返回。"); return false; }
    }

    private bool Loading => conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
        conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.WatchingCutscene78] ||
        conditions[ConditionFlag.RidingPillion] || conditions[ConditionFlag.Unconscious] ||
        conditions[ConditionFlag.OccupiedInCutSceneEvent];

    private void RequestIsland()
    {
        if (client.TerritoryType!=Hunt.Pyros || hunt.State!=HuntState.Waiting ||
            objects.LocalPlayer is not { IsDead:false } || Loading || conditions[ConditionFlag.InCombat] ||
            game.Occupied || survey.Active || navigation.Active || trigger.Pending || !navigation.CanAutoStart)
        {
            chat.Print("请在涌火之地脱战、没有兔子且寻路空闲时使用 /tz renew。");
            return;
        }
        if (!island.Request(playerState.ContentId,Environment.TickCount64))
        { chat.Print("无法确认角色或已经在换岛。"); return; }
        loop.Stop();
        trigger.Cancel();
        chat.Print("正在执行一次真实换岛，返回后准备文理技能并开启南兔循环。/tz stop 可停止后续步骤。");
    }

    private void AdvanceIsland(long now)
    {
        try
        {
            var player=objects.LocalPlayer;
            var zone=client.TerritoryType;
            var loading=Loading;
            var blocked=loading || player==null || !client.IsLoggedIn ||
                zone==Hunt.Pyros && (player.Position==default || player.ClassJob.RowId==0 ||
                    !island.Preparing && game.Occupied);
            var busy=blocked || conditions[ConditionFlag.InCombat];
            if (player?.IsDead==true || config.Mode==PlayMode.Manual || !config.RenewIsland && !island.Requested)
                island.Cancel("角色或设置改变，换岛已停止。");
            else
            {
                if (island.Preparing && navigation.Active && blocked)
                    island.Cancel("前往文理融合器时角色无法移动，换岛已停止。");
                // Advance only our navigation while the mixer UI owns the character.
                if (island.BackInPyros && zone==Hunt.Pyros && !blocked && (!busy || navigation.Active))
                {
                    Refresh(false);
                    if (hunt.State!=HuntState.Waiting) island.Cancel("入岛后角色状态异常，未恢复循环。");
                }
                if (island.Tick(zone,client.IsLoggedIn && !loading ? playerState.ContentId : 0,busy,
                        zone==Hunt.Pyros && !busy && navigation.CanAutoStart,now))
                {
                    var repair=island.RepairPending;
                    island.Cancel();
                    if (repair) loot.ResumeRepair(panel.Player,now);
                    SetLoop(true);
                    if (loop.Enabled)
                    {
                        resumeGraceUntil=now+8000;
                        resumedCharacter=playerState.ContentId;
                        Open();
                        log.Information("换岛准备完成，已核对南兔循环开关开启。");
                    }
                    else island.Cancel("未能恢复南兔循环。"+loop.Status);
                }
            }
        }
        catch(Exception ex)
        {
            log.Warning(ex,"换岛时游戏接口异常。");
            island.Cancel("换岛接口异常，已停止。");
        }
        if (lastIsland!=island.Status)
        {
            lastIsland=island.Status;
            if (lastIsland.Length>0)
            {
                log.Information("南兔换岛 {Status}",lastIsland);
                if (!island.Active) chat.Print(lastIsland);
            }
        }
    }

    private void SetMode(PlayMode mode)
    {
        if (!Enum.IsDefined(mode) || mode==config.Mode) return;
        panel.StopAll();
        config.Mode=mode;
        if (mode==PlayMode.Manual) SetTrigger(false);
        Save();
    }

    private void SetLoop(bool enabled)
    {
        resumeGraceUntil=0;
        if (!enabled)
        {
            island.Cancel();
            loop.Stop();
            if (!trigger.Enabled) trigger.Cancel();
            return;
        }
        if (loop.Enabled || config.Mode==PlayMode.Manual) return;
        island.Cancel();
        loop.Start(panel.Player);
        if (loop.Enabled && !survey.Active && !navigation.Active) trigger.StartCurrent(Environment.TickCount64);
    }

    private void SetTrigger(bool enabled)
    {
        if (trigger.Enabled==enabled) return;
        trigger.SetEnabled(enabled,Environment.TickCount64);
        if (survey.Active || navigation.Active) trigger.Cancel();
        config.StartOnSouthBunny=enabled;
        Save();
    }

    private void Save()
    {
        try { persist(config); }
        catch (Exception ex)
        {
            log.Warning(ex,"无法保存南兔自动开始设置。");
            chat.Print("南兔寻宝设置未能保存，本次更改仅在当前加载期间生效。");
        }
    }

    private void StartRound()
    {
        if (survey.Active || navigation.Active || trigger.Pending) return;
        var now=Environment.TickCount64;
        if (hunt.State==HuntState.South && conditions[ConditionFlag.InCombat] && FateLoop.NearEvent(panel.Player))
            trigger.StartCurrent(now);
        else survey.Begin(panel.Player,now);
    }

    private void OnCommand(string command, string args)
    {
        var action = args.Trim().ToLowerInvariant();
        if (action=="nin")
        {
            chat.Print(battle.NinjaReport);
            return;
        }
        if (action=="smn")
        {
            chat.Print(battle.SummonerReport);
            return;
        }
        if (action == "stop")
        {
            panel.StopAll();
            SetTrigger(false);
            return;
        }
        Refresh(false);
        if (action.Length == 0)
        {
            if (panel.Visible) panel.Close();
            else Open();
            return;
        }
        Open();
        if (action.StartsWith("mode "))
        {
            if (int.TryParse(action[5..],out int n) && n is >=1 and <=4) SetMode((PlayMode)n);
            else chat.Print("使用 /tz mode 1 到 /tz mode 4 切换模式。");
            return;
        }
        if (config.Mode==PlayMode.Manual && action is "on" or "go" or "loop" or "auto" or "renew")
        {
            chat.Print("当前为手动定位。使用 /tz mode 2 切换到 vnavmesh 内置输出。");
            return;
        }
        if (island.Active && action!="off") { chat.Print("正在换岛。输入 /tz stop 可停止。"); return; }
        switch (action)
        {
            case "reset": panel.Clear(); hunt.Reset(); break;
            case "undo": panel.Clear(); hunt.Undo(); break;
            case "on": SetTrigger(true); break;
            case "loop": SetLoop(true); break;
            case "renew": RequestIsland(); break;
            case "off": SetLoop(false); trigger.Cancel(); SetTrigger(false); break;
            case "go" when !survey.Active: trigger.Cancel(); navigation.Go(panel.Player, Environment.TickCount64); break;
            case "auto": StartRound(); break;
            case "map" when hunt.State == HuntState.South && hunt.Locator.Candidates.Count == 1:
                panel.Mark(hunt.Locator.Candidates[0]);
                break;
        }
    }

    private void TerritoryChanged(uint id)
    {
        if (id is 0 or Hunt.Pyros && ResumeGrace(Environment.TickCount64)) return;
        timing.Reset();
        nextFateRead=0;
        hunt.Update(0, false, default);
        trigger.Observe(HuntState.Outside,Environment.TickCount64);
        panel.Clear();
        if (!island.Active) panel.Close();
        nextUpdate = 0;
    }

    private bool ResumeGrace(long now) => loop.Enabled && now<resumeGraceUntil &&
        (playerState.ContentId==0 || playerState.ContentId==resumedCharacter);

    private void Update(IFramework _)
    {
        var now = Environment.TickCount64;
        if (now < nextUpdate) return;
        nextUpdate = now + (navigation.Active || survey.Active ? 80 : 200);
        if (island.Active) { AdvanceIsland(now); return; }
        if (ResumeGrace(now) && client.TerritoryType is 0 or Hunt.Pyros && objects.LocalPlayer?.IsDead!=true &&
            (client.TerritoryType==0 || Loading || objects.LocalPlayer==null || !client.IsLoggedIn)) return;
        Refresh();
    }

    private void Refresh(bool advance = true)
    {
        var inPyros = client.IsLoggedIn && client.TerritoryType == Hunt.Pyros;
        var player = inPyros ? objects.LocalPlayer : null;
        var guided = player?.StatusList.Any(x => x.StatusId == Hunt.GuidingStatus) == true;
        panel.Player = player?.Position ?? default;
        panel.Job=player?.ClassJob.RowId ?? 0;
        var now = Environment.TickCount64;
        var combat = conditions[ConditionFlag.InCombat];
        var locked = !inPyros || player == null || player.IsDead || Loading;
        if (!inPyros) timing.Reset();
        else if (!locked && now>=nextFateRead)
        {
            nextFateRead=now+1000;
            try
            {
                var fate=fates.FirstOrDefault(f=>f.FateId==Hunt.SouthFate &&
                    f.State==Dalamud.Game.ClientState.Fates.FateState.Running);
                if (fate!=null) timing.Observe(now,FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime(),
                    fate.StartTimeEpoch,fate.Duration,fate.TimeRemaining);
            }
            catch (Exception ex)
            {
                timing.Reset();
                nextFateRead=now+15000;
                log.Warning(ex,"南兔刷新时间不可用，本轮将直接返程。");
            }
        }
        var hadSouth = hunt.State==HuntState.South;
        if (hunt.Update(inPyros ? Hunt.Pyros : 0, guided, panel.Player))
        {
            if (locked || !hadSouth || hunt.State!=HuntState.Waiting ||
                !survey.GuidanceEnded(now,trigger.Pending && loop.Enabled))
                panel.Clear();
            if (hunt.State == HuntState.South)
            {
                loop.LeaveEventCombat();
                timing.GotBunny(now);
                Open();
            }
            if (!inPyros) navigation.SetAuto(false);
        }
        trigger.Observe(hunt.State,now,loop.Enabled);
        // Incidental combat (e.g. passing Skoll) prevents interaction, not travel.
        navigation.Tick(panel.Player, locked, now);
        if (!advance) return;
        timing.Sample(now,panel.Player,!locked && navigation.IsMoving && hunt.State==HuntState.South && game.Mounted);
        if (trigger.Pending)
        {
            try
            {
                if (trigger.Tick(now,game.Occupied,navigation.CanAutoStart,
                    locked || survey.Active || navigation.Active && !navigation.Defending || hunt.Warning!=null,
                    combat,panel.Player))
                {
                    Open();
                    survey.Begin(panel.Player,now);
                }
            }
            catch (Exception ex)
            {
                log.Warning(ex,"南兔出发前检查异常。");
                trigger.Cancel();
                loop.Stop("出发前检查异常，请手动开始寻宝。");
            }
        }
        if (loop.Enabled && hunt.State==HuntState.South && !trigger.Pending && !survey.Active)
            loop.Stop("本轮寻宝未启动，南兔循环已停止。");
        var wasActive=survey.Active;
        survey.Tick(panel.Player, locked, now, combat);
        if (island.Active) { loop.Stop(); trigger.Cancel(); return; }
        if (loop.Enabled)
        {
            try
            {
                if (wasActive && !survey.Active && !survey.Returned)
                    loop.Stop("本轮未完成，南兔循环已停止。");
                else
                    loop.Tick(panel.Player,locked,combat,survey.Active,now);
            }
            catch (Exception ex)
            {
                log.Warning(ex,"南兔事件接口异常。");
                loop.Stop("事件接口异常，循环已停止。");
            }
        }
        var loopStatus=trigger.Pending ? trigger.Status : loop.Status;
        if (lastLoop!=loopStatus)
        {
            lastLoop=loopStatus;
            if (lastLoop.Length>0) log.Information("南兔循环 {Stage} | 职业 {Job} | 当前目标 {Npc}",lastLoop,
                player?.ClassJob.RowId ?? 0,player?.TargetObject?.BaseId ?? 0);
        }
        var leg = navigation.Status.Split('·')[0].TrimEnd();
        if (leg != lastLeg)
        {
            lastLeg=leg;
            if (leg.Contains("#09") || leg.Contains("#08") || leg.Contains("#18") || leg.Contains("石沿"))
                log.Information("南兔 {Route}，角色坐标 {Position}",leg,panel.Player);
        }
        if (lastStage != survey.Status)
        {
            lastStage=survey.Status;
            if (lastStage.Length>0)
                log.Information("南兔 {Stage} | 胡萝卜 {Count} | 寻路 {Navigation}",lastStage,survey.Uses,navigation.Status);
        }
    }

    private void OnChat(IHandleableChatMessage message)
    {
        if (message.LogKind == XivChatType.SystemMessage)
            Receive(message.OriginalMessage.ToString());
    }

    private void OnToast(ref SeString text, ref ToastOptions options, ref bool handled) => Receive(text.TextValue);
    private void OnQuest(ref SeString text, ref QuestToastOptions options, ref bool handled) => Receive(text.TextValue);
    private void OnError(ref SeString text, ref bool handled) => Receive(text.TextValue);

    private void Receive(string text)
    {
        if (text.Trim().TrimEnd('！','!') == "发现了财宝")
        {
            if (framework.IsInFrameworkUpdateThread) Found();
            else _ = framework.RunOnFrameworkThread(Found);
            return;
        }
        if (!Hint.TryParse(text, out var hint)) return;
        if (framework.IsInFrameworkUpdateThread) Record(hint);
        else _ = framework.RunOnFrameworkThread(() => Record(hint));
    }

    private void Found()
    {
        if (!disposed && survey.Active) survey.Discovered(true,Environment.TickCount64);
    }

    private void Record(Hint hint)
    {
        if (disposed) return;
        Refresh(false);
        survey.Observe(new(panel.Player, hint, Environment.TickCount64));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        commands.RemoveHandler(Command);
        framework.Update -= Update;
        client.TerritoryChanged -= TerritoryChanged;
        toasts.Toast -= OnToast;
        toasts.QuestToast -= OnQuest;
        toasts.ErrorToast -= OnError;
        chat.ChatMessage -= OnChat;
        panel.StopAll();
    }
}
