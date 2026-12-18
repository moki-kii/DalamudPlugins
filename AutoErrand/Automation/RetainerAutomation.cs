using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AutoErrand.Automation;

/// <summary>自动收取雇员委托并重派。仅在雇员列表/相关窗口已经打开时工作。</summary>
internal sealed unsafe class RetainerAutomation
{
    private readonly record struct VentureState(ushort VentureId, uint Complete);

    private enum VentureKind
    {
        Unknown,
        Idle,
        InProgress,
        Completed,
    }

    private readonly record struct RetainerSnapshot(int Index, string Name, VentureKind Kind, VentureState State);

    private readonly Dictionary<int, VentureState> handledStates = new();
    private readonly HashSet<string> warned = new();
    private bool sessionActive;
    private bool suppressOpenWindow;
    private long askSince;
    private long previousTick;
    private long uiTime;
    private long lastWindowAt;
    private int dispatchedIndex = -1;
    private bool waitingForRetainer;
    private int selectedIndex = -1;
    private long nextActionAt;
    private long waitingSince;
    private long leavePromptUntil;
    private long selectStringSince;
    private bool selectStringRetried;
    private long nextListPollAt;
    private int scanStart;

    public string Status { get; private set; } = "待机";

    public bool IsActive => sessionActive;
    public bool IsProcessing => sessionActive && (selectedIndex >= 0 || uiTime < leavePromptUntil);

    public void Reset()
    {
        handledStates.Clear();
        warned.Clear();
        sessionActive = false;
        suppressOpenWindow = false;
        askSince = 0;
        lastWindowAt = 0;
        previousTick = 0;
        uiTime = 0;
        dispatchedIndex = -1;
        waitingForRetainer = false;
        selectedIndex = -1;
        nextActionAt = 0;
        waitingSince = 0;
        leavePromptUntil = 0;
        selectStringSince = 0;
        selectStringRetried = false;
        nextListPollAt = 0;
        scanStart = 0;
        Status = "待机";
    }

    public void Tick()
    {
        if (!Svc.Config.Enabled || !Svc.Config.AutoRetainers)
        {
            if (sessionActive) Reset();
            return;
        }

        var list = GameUi.GetAddon(GameUi.RetainerList);
        var select = GameUi.GetAddon<AddonSelectString>(GameUi.SelectString);
        var result = GameUi.GetAddon<AddonRetainerTaskResult>(GameUi.RetainerTaskResult);
        var ask = GameUi.GetAddon<AddonRetainerTaskAsk>(GameUi.RetainerTaskAsk);
        var supply = GameUi.GetAddon(GameUi.RetainerTaskSupply);
        var yesno = GameUi.GetAddon<AddonSelectYesno>(GameUi.SelectYesno);

        var listReady = GameUi.IsReady(list);
        var selectReady = GameUi.IsReady((AtkUnitBase*)select);
        var resultReady = GameUi.IsReady((AtkUnitBase*)result);
        var askReady = GameUi.IsReady((AtkUnitBase*)ask);
        var supplyReady = GameUi.IsReady(supply);
        var yesnoReady = GameUi.IsReady((AtkUnitBase*)yesno);

        var anyWindow = listReady || selectReady || resultReady || askReady || supplyReady || yesnoReady;

        if (!sessionActive)
        {
            if (!listReady)
            {
                suppressOpenWindow = false;
                return;
            }

            if (suppressOpenWindow) return;
            sessionActive = true;
            waitingForRetainer = false;
            selectedIndex = -1;
            dispatchedIndex = -1;
            lastWindowAt = uiTime;
            nextListPollAt = 0;
            scanStart = 0;
            handledStates.Clear();
            warned.Clear();
            Status = "开始处理雇员";
            Log("打开雇员列表，开始自动处理。");
        }

        var now = Environment.TickCount64;
        // 后台可能数秒才收到一次更新。仅界面超时按有效更新累计，轮询和委托完成时间仍走真实时间。
        if (previousTick != 0) uiTime += Math.Min(now - previousTick, 250);
        previousTick = now;
        if (!anyWindow)
        {
            // 窗口切换可能有一两帧的空档，给一点宽限时间再判断会话结束。
            if (uiTime - lastWindowAt > (IsProcessing ? 3500 : 1200)) Reset();
            return;
        }

        lastWindowAt = uiTime;

        // 列表轮询不代表插件选中了雇员。手动打开的菜单、委托和确认框交给玩家。
        if (selectedIndex < 0)
        {
            if (yesnoReady || selectReady || resultReady || askReady || supplyReady)
            {
                // 自动离开时已释放选择，只允许短时间内确认对应的离开提示。
                if (yesnoReady && uiTime < leavePromptUntil && now >= nextActionAt &&
                    GameUi.SameText(GameUi.GetYesnoText(yesno), GameUi.RetainerBellText(215)) &&
                    GameUi.ClickButton((AtkUnitBase*)yesno, yesno->YesButton))
                {
                    leavePromptUntil = 0;
                    Wait(300);
                }

                return;
            }

            if (now >= nextActionAt) leavePromptUntil = 0;
        }

        if (askReady)
        {
            if (askSince == 0) askSince = uiTime;
        }
        else
        {
            askSince = 0;
        }

        if (now < nextActionAt) return;

        // 当前有雇员任务相关窗口时，说明选中操作已经生效。
        if (selectReady || resultReady || askReady || supplyReady)
        {
            waitingForRetainer = false;
        }

        if (yesnoReady)
        {
            HandleYesno(yesno);
            return;
        }

        if (supplyReady)
        {
            Status = "关闭雇员委托物品窗口";
            supply->Close(true);
            Wait(160);
            return;
        }

        if (resultReady)
        {
            HandleTaskResult(result);
            return;
        }

        if (askReady)
        {
            HandleTaskAsk(ask);
            return;
        }

        if (selectReady)
        {
            HandleSelectString(select);
            return;
        }

        // 没有任何任务窗口，且雇员列表就绪。
        if (listReady)
        {
            if (dispatchedIndex >= 0)
            {
                // 已经完成派遣并回到列表：继续等待，不再重复选择该雇员。
                if (selectedIndex == dispatchedIndex) selectedIndex = -1;
                dispatchedIndex = -1;
                waitingForRetainer = false;
                Wait(200);
                return;
            }

            if (waitingForRetainer)
            {
                if (uiTime - waitingSince < 2500) return;
                // 选中的雇员没有弹出任何窗口：稍后重试，并优先检查后面的雇员，避免一个异常雇员卡住其余人。
                if (selectedIndex >= 0)
                {
                    handledStates.Remove(selectedIndex);
                    scanStart = (selectedIndex + 1) % 10;
                    WarnOnce($"retainer-open-{selectedIndex}", $"雇员 {selectedIndex + 1} 没有打开委托界面，稍后重试。");
                }

                selectedIndex = -1;
                waitingForRetainer = false;
                nextListPollAt = now + 2500;
                Wait(200);
                return;
            }

            // 委托界面也可能直接返回列表，不能把上一次选择带入手动操作。
            selectedIndex = -1;
            if (now < nextListPollAt) return;
            SelectNextRetainer(list, now);
        }
    }

    private void SelectNextRetainer(AtkUnitBase* list, long now)
    {
        var nowSeconds = GetServerTime();
        var snapshots = ReadSnapshots(list, nowSeconds);
        if (snapshots.Count == 0)
        {
            Status = "等待雇员列表数据";
            nextListPollAt = now + 500;
            return;
        }

        RetainerSnapshot? pick = null;
        // 从上次失败/处理的位置之后继续扫描，保证一个异常的雇员不会挡住其他雇员。
        for (var pass = 0; pass < 2 && pick == null; pass++)
        {
            foreach (var snapshot in snapshots)
            {
                if (pass == 0 ? snapshot.Index < scanStart : snapshot.Index >= scanStart) continue;
                var eligible = snapshot.Kind == VentureKind.Completed ||
                               (snapshot.Kind == VentureKind.Idle && Svc.Config.AssignQuickExploration);
                if (!eligible) continue;
                if (handledStates.TryGetValue(snapshot.Index, out var handled) && handled == snapshot.State) continue;
                pick = snapshot;
                break;
            }
        }

        if (pick == null)
        {
            var status = DescribeWaiting(snapshots, nowSeconds);
            if (!string.Equals(Status, status, StringComparison.Ordinal))
            {
                Status = status;
                Log(status);
            }

            // 列表保持打开时每 2 秒检查一次雇员状态，有雇员完成后自动继续。
            nextListPollAt = now + 2000;
            return;
        }

        var next = pick.Value;

        handledStates[next.Index] = next.State;
        selectedIndex = next.Index;
        dispatchedIndex = -1;
        waitingForRetainer = true;
        waitingSince = uiTime;
        selectStringSince = 0;
        selectStringRetried = false;
        nextListPollAt = 0;
        Status = $"选择雇员 {next.Name}（{KindText(next.Kind)}）";
        GameUi.Fire(list, GameUi.UInt(2), GameUi.UInt((uint)next.Index), GameUi.Zero, GameUi.Zero);
        Log($"选择雇员 {next.Name}（#{next.Index}，{KindText(next.Kind)}）。");
        Wait(160);
    }

    private static List<RetainerSnapshot> ReadSnapshots(AtkUnitBase* list, long nowSeconds)
    {
        var result = new List<RetainerSnapshot>();
        var manager = RetainerManager.Instance();
        var managerReady = manager != null && manager->IsReady;
        var count = (int)list->AtkValuesCount;

        for (var i = 0; i < 10; i++)
        {
            var start = 3 + i * 10;
            if (start + 8 >= count) break;
            var name = GameUi.ReadString(list->AtkValues[start]);
            if (string.IsNullOrWhiteSpace(name)) continue;

            var activeValue = list->AtkValues[start + 8];
            if (activeValue.Type != AtkValueType.Bool || !activeValue.Bool) continue;

            var kind = VentureKind.Unknown;
            var state = default(VentureState);
            if (managerReady)
            {
                for (var r = 0; r < manager->Retainers.Length; r++)
                {
                    ref var ret = ref manager->Retainers[r];
                    if (ret.RetainerId == 0) continue;
                    if (!GameUi.SameText(ReadName(ret.Name), name)) continue;
                    var ventureId = ret.VentureId;
                    if (ventureId == 0)
                    {
                        kind = VentureKind.Idle;
                        state = new VentureState(0, 0);
                    }
                    else
                    {
                        var complete = ret.VentureComplete;
                        state = new VentureState(ventureId, complete);
                        kind = complete > 0 && complete <= nowSeconds ? VentureKind.Completed : VentureKind.InProgress;
                    }

                    break;
                }
            }

            result.Add(new RetainerSnapshot(i, name, kind, state));
        }

        return result;
    }

    private static string ReadName(ReadOnlySpan<byte> name)
    {
        var length = name.IndexOf((byte)0);
        if (length < 0) length = name.Length;
        return length == 0 ? string.Empty : Encoding.UTF8.GetString(name[..length]);
    }

    private static string DescribeWaiting(List<RetainerSnapshot> snapshots, long nowSeconds)
    {
        var unknown = 0;
        var idle = 0;
        var inProgress = 0;
        var completed = 0;
        var soonest = long.MaxValue;
        foreach (var snapshot in snapshots)
        {
            switch (snapshot.Kind)
            {
                case VentureKind.Unknown:
                    unknown++;
                    break;
                case VentureKind.Idle:
                    idle++;
                    break;
                case VentureKind.Completed:
                    completed++;
                    break;
                case VentureKind.InProgress:
                    inProgress++;
                    if (snapshot.State.Complete < soonest) soonest = snapshot.State.Complete;
                    break;
            }
        }

        if (unknown > 0) return "等待雇员数据";
        if (inProgress > 0)
        {
            var remaining = soonest > nowSeconds ? soonest - nowSeconds : 0;
            var scope = inProgress == snapshots.Count ? $"全部 {inProgress} 名雇员已出发" : $"{inProgress} 名雇员已出发";
            return $"{scope}，等待完成（最快约 {FormatWait(remaining)}）";
        }

        if (idle > 0)
        {
            return Svc.Config.AssignQuickExploration
                ? $"{idle} 名空闲雇员待处理"
                : $"{idle} 名空闲雇员，未开启快速探索，等待";
        }

        if (completed > 0) return "已完成雇员本轮已处理，等待状态更新";
        return "没有可处理的雇员";
    }

    private static string KindText(VentureKind kind)
    {
        return kind switch
        {
            VentureKind.Completed => "可收取",
            VentureKind.Idle => "空闲，派发快速探索",
            VentureKind.InProgress => "已出发",
            _ => "状态未知",
        };
    }

    private static string FormatWait(long seconds)
    {
        if (seconds <= 60) return "不到 1 分钟";
        var minutes = (seconds + 59) / 60;
        if (minutes < 60) return $"{minutes} 分钟";
        var hours = minutes / 60;
        var remain = minutes % 60;
        return remain == 0 ? $"{hours} 小时" : $"{hours} 小时 {remain} 分钟";
    }

    private void HandleYesno(AddonSelectYesno* yesno)
    {
        var prompt = GameUi.GetYesnoText(yesno);
        Status = "处理确认框";

        if (GameUi.SameText(prompt, GameUi.RetainerBellText(215)))
        {
            if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->YesButton))
            {
                Log("确认离开雇员。");
                Wait(300);
                return;
            }
        }

        // 不是雇员流程里已知的确认框：选择“否”并停止本次自动会话，避免误操作。
        if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->NoButton))
        {
            WarnOnce("unknown-yesno", "雇员流程中出现未知确认框，已选择“否”并停止本次自动收雇员。");
            Reset();
            suppressOpenWindow = true;
            return;
        }

        Wait(200);
    }

    private void HandleTaskResult(AddonRetainerTaskResult* result)
    {
        var baseAddon = (AtkUnitBase*)result;
        Status = "处理委托结果";

        if (Svc.Config.AutoRedeploy &&
            result->ReassignButton != null && result->ReassignButton->IsEnabled &&
            GameUi.ClickButton(baseAddon, result->ReassignButton))
        {
            Log("收取完成奖励，并选择重派原委托。");
            Wait(300);
            return;
        }

        if (result->ConfirmButton != null && result->ConfirmButton->IsEnabled &&
            GameUi.ClickButton(baseAddon, result->ConfirmButton))
        {
            Log("确认收取委托奖励。");
            Wait(300);
            return;
        }

        Wait(200);
    }

    private void HandleTaskAsk(AddonRetainerTaskAsk* ask)
    {
        Status = "确认派遣委托";
        if (ask->AssignButton != null && ask->AssignButton->IsEnabled &&
            GameUi.ClickButton((AtkUnitBase*)ask, ask->AssignButton))
        {
            Log("确认派遣委托。");
            dispatchedIndex = selectedIndex;
            Wait(400);
            return;
        }

        if (uiTime - askSince > 5000)
        {
            // 按钮长时间不可用（通常是探险币不足等）：返回，避免卡死。
            if (ask->ReturnButton != null && ask->ReturnButton->IsEnabled &&
                GameUi.ClickButton((AtkUnitBase*)ask, ask->ReturnButton))
            {
                WarnOnce("ask-return", "派遣确认按钮不可用，已点击“返回”。");
                dispatchedIndex = selectedIndex;
                Wait(350);
                return;
            }

            if (GameUi.IsReady((AtkUnitBase*)ask))
            {
                GameUi.Fire((AtkUnitBase*)ask, GameUi.Int(-1));
                WarnOnce("ask-close", "派遣确认按钮不可用，已关闭派遣窗口。");
                dispatchedIndex = selectedIndex;
                Wait(350);
                return;
            }
        }

        Wait(200);
    }

    private void HandleSelectString(AddonSelectString* select)
    {
        var baseAddon = (AtkUnitBase*)select;
        var now = Environment.TickCount64;
        if (selectStringSince == 0) selectStringSince = uiTime;

        Status = "处理雇员菜单";
        var leavingAfterAssign = dispatchedIndex >= 0;
        var entries = GameUi.GetSelectStringEntries(select);

        // 1) 指派委托后选择“快速探索”。（“快速探索”来自雇员传唤铃对话表）
        if (!leavingAfterAssign && Svc.Config.AssignQuickExploration &&
            GameUi.TrySelectString(baseAddon, entries, GameUi.RetainerBellText(402)))
        {
            Log("选择快速探索。");
            selectStringSince = uiTime;
            selectStringRetried = false;
            Wait(400);
            return;
        }

        // 2) 查看已完成委托的报告。（2385 等选项来自 Addon 表）
        if (!leavingAfterAssign && GameUi.TrySelectString(baseAddon, entries, GameUi.AddonText(2385)))
        {
            Log("查看委托报告。");
            selectStringSince = uiTime;
            selectStringRetried = false;
            Wait(350);
            return;
        }

        // 3) 空闲雇员：选择“委托”后进入快速探索。
        if (!leavingAfterAssign && Svc.Config.AssignQuickExploration &&
            GameUi.TrySelectString(baseAddon, entries, GameUi.AddonText(2386), GameUi.AddonText(2387)))
        {
            Log("选择委托。");
            selectStringSince = uiTime;
            selectStringRetried = false;
            Wait(400);
            return;
        }

        // 4) 离开当前雇员（派遣完成后也只走这一步，避免重复派遣）。
        if (GameUi.TrySelectString(baseAddon, entries, GameUi.AddonText(2383)))
        {
            selectedIndex = -1;
            dispatchedIndex = -1;
            waitingForRetainer = false;
            selectStringSince = 0;
            selectStringRetried = false;
            leavePromptUntil = uiTime + 2500;
            Log("离开雇员。");
            Wait(350);
            return;
        }

        // 不认识的菜单：等待一会儿让界面刷新；如果一直不认识，就安全关闭。
        if (uiTime - selectStringSince > 2500 && !selectStringRetried)
        {
            selectStringRetried = true;
            var text = string.Join(" | ", entries.Select(e => e.Text));
            WarnOnce($"unknown-select-{text}", $"雇员菜单中没有可识别的选项，已关闭菜单。选项：{text}");
            GameUi.Fire(baseAddon, GameUi.Int(-1));
            if (selectedIndex >= 0)
            {
                handledStates.Remove(selectedIndex);
                scanStart = (selectedIndex + 1) % 10;
            }

            selectedIndex = -1;
            dispatchedIndex = -1;
            nextListPollAt = now + 2500;
            Wait(350);
            return;
        }

        // 有些菜单项可能要等界面动画结束才启用，短暂重试。
        Wait(200);
    }

    private static long GetServerTime()
    {
        try
        {
            return Framework.GetServerTime();
        }
        catch
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }

    private void Wait(int milliseconds)
    {
        nextActionAt = Environment.TickCount64 + milliseconds;
    }

    private void WarnOnce(string key, string message)
    {
        if (!warned.Add(key)) return;
        Svc.ChatGui.Print(new XivChatEntry
        {
            Type = XivChatType.Echo,
            Message = $"[AutoErrand] {message}",
        });
        Svc.Log.Warning(message);
    }

    private void Log(string message)
    {
        if (Svc.Config.DebugLog)
        {
            Svc.Log.Info($"[雇员] {message}");
        }
    }
}
