// Schedule, NPCs, wind position and duty checks adapted from Saucy. See Saucy-LICENCE.txt.
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Utility;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace AutoGATE;

public sealed unsafe partial class Plugin
{
    private static readonly Vector3 AirDesk = new(-55.109875f, 3.2676394f, -64.57151f);
    private static readonly Vector3 StageDesk = new(77.432045f, -5, -66.563446f);
    private static readonly Vector3 WindPoint = new(66.96f, -4.48f, -24.69f);
    private long handled = -1, interaction, confirmed, nextClick, lastPlaying;
    private Gate joining, playing;
    private ulong npcId;
    private readonly GateQueue signupQueue=new();
    private string? signupText;
    private long nextPop;

    private bool Enabled(Gate g) => g switch
    {
        Gate.Wind => cfg.Wind,
        Gate.Leap => cfg.LeapSignup,
        Gate.Bird => cfg.RescueBird,
        Gate.Air => cfg.Air && air.Ready,
        Gate.Slice => cfg.Slice && boss.Available && !string.IsNullOrWhiteSpace(cfg.Preset),
        _ => false
    };

    private static bool Loading() => Conditions[ConditionFlag.BetweenAreas] || Conditions[ConditionFlag.BetweenAreas51];
    private static bool Busy() => Loading() || Conditions[ConditionFlag.OccupiedInQuestEvent] ||
        Conditions[ConditionFlag.OccupiedInEvent] || Conditions[ConditionFlag.InCombat] ||
        Addon("Talk") != null || Addon("SelectYesno") != null || Addon("SelectString") != null;

    private static ContentsFinderQueueState QueueState()
    {
        var f = ContentsFinder.Instance();
        return f == null ? ContentsFinderQueueState.None : f->QueueInfo.QueueState;
    }

    private static bool Queued(bool allowInContent = false)
    {
        var state = QueueState();
        return (state != ContentsFinderQueueState.None && !(allowInContent && state == ContentsFinderQueueState.InContent)) ||
            Conditions[ConditionFlag.WaitingForDuty] || Conditions[ConditionFlag.WaitingForDutyFinder];
    }

    private void ResetJoin()
    {
        joining = playing = Gate.None;
        signupQueue.Clear(); signupText=null; nextPop=0;
        returningToDesk=false;
        npcId = 0;
        interaction = confirmed = nextClick = lastPlaying = 0;
    }

    private static AtkUnitBase* Addon(string name)
    {
        var a = (AtkUnitBase*)Gui.GetAddonByName(name, 1).Address;
        return a != null && a->IsReady && a->IsVisible ? a : null;
    }

    private void Run()
    {
        var pos = Objects.LocalPlayer!.Position;
        var slot = now / 1200 * 1200;
        var inGold = Client.TerritoryType == 144;
        var mgr = inGold ? GoldSaucerManager.Instance() : null;
        var director = mgr == null ? null : mgr->CurrentGFateDirector;
        var live = director == null ? Gate.None : (Gate)director->GateType;
        var joined = director != null && director->Flags.HasFlag(GFateDirectorFlag.IsJoined) &&
            !director->Flags.HasFlag(GFateDirectorFlag.IsFinished);
        if(birdSlot!=slot){birdSlot=slot;birdRestarts=0;returningToDesk=false;}
        if(returningToDesk && live==Gate.Bird)
        {
            if(director->Flags.HasFlag(GFateDirectorFlag.IsFinished))
            {travel.Stop();ResetJoin();handled=slot;return;}
            var site=Bird.Site(director->MapMarkerLevelId,(int)director->GatePositionType);
            if(joined && interaction!=0 && pos.Y>(site==Bird.Pillar?11f:4.6f)) returningToDesk=false;
            else joined=false;
        }
        var airDuty = Conditions[ConditionFlag.BoundByDuty95] && Addon("RideShooting") != null;
        var result = Addon("RideShootingResult");
        var active = airDuty || result != null ? Gate.Air :
            Client.TerritoryType is 792 or 899 or 1098 ? Gate.Leap :
            joined && live is Gate.Wind or Gate.Slice or Gate.Bird ? live : Gate.None;
        trace.State("GATE", $"forecast={Schedule.Predict(slot)} live={live} director={director != null} joined={joined} active={active} duty={airDuty} result={result != null}", 60,
            $" age={now-slot}s zone={Client.TerritoryType}");

        if(active==Gate.Bird && joining==Gate.None && playing==Gate.None && !returningToDesk &&
           Client.TerritoryType==144 && Enabled(Gate.Bird) && !leapRunning &&
           Bird.Site(director->MapMarkerLevelId,(int)director->GatePositionType) is {} resumeSite)
        {
            if(pos.Y<=(resumeSite==Bird.Pillar?11f:4.6f) && handled==slot)
            { status="小雏鸟 · 等待进入平台或重新挑战"; return; }
            joining=Gate.Bird;
            trace.Event("BIRD_RESUME",$"pos={pos:F2} marker={director->MapMarkerLevelId}");
        }
        if (active != Gate.None && (active == joining || active == playing) && Enabled(active))
        {
            if (playing == Gate.None)
            {
                travel.Stop();
                playing = active;
                if(active==Gate.Leap && cfg.AutoLeap && !leapRunning) StartLeap();
                if(active==Gate.Bird) StartBird(director->MapMarkerLevelId,(int)director->GatePositionType);
                if(active==Gate.Slice)BeginSlice(count!.Value);
                handled = slot;
                if(active!=Gate.Bird || birdRestarts==0)played++;
                trace.Event("ENTER", $"gate={active} round={played} held={count}");
            }
            lastPlaying = now;
            status = "进行中 · " + active.Label();
            if (active == Gate.Air)
            {
                if (result != null && now >= nextClick)
                {
                    trace.Event("RESULT", $"RideShootingResult values={result->AtkValuesCount} held={count} close=true");
                    nextClick = now + 2;
                    result->FireCallbackInt(-1);
                }
                else if (result == null && airDuty) air.Tick();
            }
            else if (active is Gate.Leap or Gate.Bird) status += " · "+leapMessage;
            else if (active == Gate.Slice)
            {
                if (!boss.Apply(cfg.Preset)) Stop("移动预设启用失败或已被切换");
                else SliceLoot(pos);
            }
            else
            {
                var distance = Vector3.Distance(pos, WindPoint);
                trace.State("WIND", $"onSpot={distance <= 0.25f}", 4, $" distance={distance:F3}");
                if (distance > 0.25f) status += " · " + travel.Go(pos, WindPoint, true);
                else travel.Stop();
            }
            return;
        }
        if (playing != Gate.None)
        {
            if(playing==Gate.Slice)StopGold();
            if(playing is Gate.Bird or Gate.Leap && leapRunning) EndLeap("机遇任务状态已结束");
            travel.Stop();
            boss.Restore();
            status = "等待结算";
            if (now - lastPlaying < (inGold ? 6 : 35)) return;
            trace.Event("EXIT", $"gate={playing} zone={Client.TerritoryType} held={count} earned={session.Earned}");
            ResetJoin();
        }
        if (!inGold)
        {
            travel.Stop();
            if (joining == Gate.Air && now - Math.Max(confirmed,interaction) < 90 && Client.TerritoryType is 832 or 1335)
            { status = "等待射击界面"; return; }
            Stop("离开金碟游乐场");
            return;
        }
        bool inQueue=Addon("ContentsFinderConfirm") != null || Queued();
        bool tracked=signupQueue.Update(joining,now,inQueue);
        if (inQueue)
        {
            travel.Stop();
            status = "等待排队结果";
            trace.State("QUEUE", $"popup={Addon("ContentsFinderConfirm") != null} joining={joining} confirmed={confirmed != 0} tracked={tracked} age={now-interaction}", 8);
            if (tracked && npcId != 0 && Enabled(joining) && now >= nextPop) ConfirmDuty();
            return;
        }
        if (joined || handled == slot) { travel.Stop(); status = "本场已参与，等待下场"; return; }
        var gate = live == Gate.None ? Schedule.Predict(slot) : live;
        // Keep an already started retry alive through the final seconds of the live event.
        bool retryOpen=gate==Gate.Bird && returningToDesk && live==Gate.Bird &&
            director!=null && !director->Flags.HasFlag(GFateDirectorFlag.IsFinished) && now-slot is >=0 and <600;
        if ((!Schedule.Open(gate, now - slot) && !retryOpen) || !Enabled(gate))
        {
            travel.Stop();
            ResetJoin();
            status = gate.Label() + " · 本场跳过或报名已结束";
            trace.State("SKIP", $"gate={gate} open={Schedule.Open(gate, now-slot)} enabled={Enabled(gate)}", 120);
            return;
        }
        if (gate != joining) { travel.Stop(); ResetJoin(); joining = gate; }
        if(signupText!=null)
        {
            var dialog=(AddonSelectYesno*)Addon("SelectYesno");
            var visiblePrompt=dialog!=null && dialog->PromptText!=null ? dialog->PromptText->NodeText.ExtractText() : null;
            if(Schedule.ContinuePrompt(npcId,Targets.Target?.GameObjectId ?? 0,
                Objects.Any(o=>o.GameObjectId==npcId && Vector3.Distance(o.Position,pos)<6),gate,live,signupText,visiblePrompt))
            {
                signupQueue.Observe(gate,now);
            }
            else signupText=null;
        }
        if (now < nextClick) return;
        var desk = gate is Gate.Air or Gate.Leap ? AirDesk : StageDesk;
        if(gate==Gate.Bird)
        {
            if(director==null || Bird.Site(director->MapMarkerLevelId,(int)director->GatePositionType) is not {} site)
            { travel.Stop();status="等待小雏鸟场地标记";return; }
            desk=site.Desk;
            trace.State("BIRD_SITE",$"site={site.Name} marker={director->MapMarkerLevelId} type={director->GatePositionType}",30);
        }
        var anchor = desk;
        if (director != null && Data.GetExcelSheet<Level>().GetRowOrDefault(director->MapMarkerLevelId) is { } level)
        {
            var marker = new Vector3(level.X, level.Y, level.Z);
            if (Vector3.Distance(marker, desk) < 10) anchor = marker;
        }
        var nearby = Objects.Where(o => o.Address != 0 && o.ObjectKind == ObjectKind.EventNpc &&
            Vector3.DistanceSquared(o.Position, anchor) < 64).ToArray();
        var npc = nearby.Where(o => o.IsTargetable && (gate==Gate.Bird ? Bird.Attendant(o.BaseId) : o.BaseId == Schedule.Actor(gate) ||
            live == gate && Vector3.DistanceSquared(o.Position,anchor) < 4 &&
            Data.GetExcelSheet<ENpcResident>().GetRowOrDefault(o.BaseId)?.Title.ToString() == "机遇任务"))
            .MinBy(o => Vector3.DistanceSquared(pos, o.Position));
        status = "报名 · " + gate.Label();
        if (trace.Enabled)
            trace.State("NPC", $"gate={gate} base={npc?.BaseId} ownsDialog={Schedule.OwnDialog(npcId, Targets.Target?.GameObjectId ?? 0, now-interaction)} talk={Addon("Talk") != null} yesno={Addon("SelectYesno") != null} select={Addon("SelectString") != null}", 6,
                $" distance={Vector3.Distance(pos,npc?.Position ?? desk):F2}");
        if (live == gate && (signupText!=null || Schedule.OwnDialog(npcId, Targets.Target?.GameObjectId ?? 0, now - interaction)) &&
            Objects.Any(o => o.GameObjectId == npcId && Vector3.Distance(o.Position, pos) < 6))
        {
            var yes = (AddonSelectYesno*)Addon("SelectYesno");
            if (yes != null)
            {
                var text = yes->PromptText == null ? "" : yes->PromptText->NodeText.ExtractText();
                var matched = Schedule.JoinChoice(gate, text);
                trace.RegistrationPrompt(gate, interaction, text, matched);
                if (!matched)
                {
                    trace.State("PROMPT", $"unmatched gate={gate} length={text.Length} 机遇={text.Contains("机遇")} 参加={text.Contains("参加")} 参与={text.Contains("参与")}", 10);
                    status = "请手动确认未识别的报名提示"; return;
                }
                signupText=text;
                signupQueue.Observe(gate,now);
                var clicked = yes->YesButton != null && yes->YesButton->IsEnabled;
                if (clicked) yes->FireCallbackInt(0);
                trace.State("PROMPT", $"matched gate={gate} sent={clicked}", 2);
                if (clicked) { confirmed = now; nextClick = now + 2; }
                return;
            }
            var menu = (AddonSelectString*)Addon("SelectString");
            if (menu != null)
            {
                if (menu->PopupMenu.EntryNames == null || menu->PopupMenu.EntryCount is <= 0 or > 32) return;
                var choices = new List<int>();
                var labels = new List<string>();
                for (int i = 0; i < menu->PopupMenu.EntryCount; i++)
                {
                    var label = SeString.Parse(menu->PopupMenu.EntryNames[i].AsSpan()).TextValue;
                    labels.Add(label.ReplaceLineEndings(" "));
                    if (Schedule.JoinChoice(gate,label)) choices.Add(i);
                }
                trace.State("MENU", $"gate={gate} count={menu->PopupMenu.EntryCount} matches={string.Join(',',choices)}", 4, $" options={string.Join(" | ",labels)}");
                if (choices.Count != 1) { status = "请手动选择报名选项"; return; }
                menu->FireCallbackInt(choices[0]);
                signupQueue.Observe(gate,now);
                nextClick = now + 1;
                return;
            }
            var talk = Addon("Talk");
            if (talk != null) { trace.Event("TALK", "推进报名对话"); talk->FireCallbackInt(0); nextClick = now + 1; return; }
        }
        if (Busy() || now - confirmed < 8 || now - interaction < 4)
        {
            trace.State("WAIT", $"busy={Busy()} confirmCooldown={now-confirmed < 8} interactCooldown={now-interaction < 4}", 8);
            travel.Stop(); return;
        }
        var target = npc?.Position ?? anchor;
        if (Vector3.Distance(pos, target) > 3.2f)
        {
            status += " · " + travel.Go(pos, target, false);
            return;
        }
        travel.Stop();
        if (npc == null || live != gate)
        {
            trace.State("DESK",$"live={live} expected={Schedule.Actor(gate)} nearby={string.Join(',',nearby.Select(o=>$"{o.BaseId}/{o.IsTargetable}"))}", 6);
            status += " · 等待现场报名 NPC"; return;
        }
        Targets.Target = npc;
        npcId = npc.GameObjectId;
        interaction = now;
        signupQueue.Observe(gate,now);
        var resultCode = TargetSystem.Instance()->InteractWithObject((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)npc.Address, false);
        trace.Event("INTERACT", $"gate={gate} npcBase={npc.BaseId} distance={Vector3.Distance(pos,target):F2} result={resultCode}");
        nextClick = now + 1;
    }

    private void ConfirmDuty()
    {
        var pop = (AddonContentsFinderConfirm*)Addon("ContentsFinderConfirm");
        var finder = ContentsFinder.Instance();
        if (pop == null || finder == null) return;
        var queue = finder->GetQueueInfo();
        if (queue == null || queue->QueueState != ContentsFinderQueueState.Ready) return;
        var entry = queue->PoppedQueueEntry;
        var row = Data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(entry.Id);
        var zone=row?.TerritoryType.RowId ?? 0;
        var matches=GateQueue.Matches(joining,entry.Id,zone,entry.ContentType==ContentsType.Regular);
        var sent = matches && pop->CommenceButton != null && pop->CommenceButton->IsEnabled;
        if (sent) pop->FireCallbackInt(8);
        trace.State("POP", $"type={entry.ContentType} duty={entry.Id} zone={zone} matched={matches} sent={sent}", 3);
        if (sent) { nextPop = nextClick = now + 2; confirmed = now; }
    }
}
