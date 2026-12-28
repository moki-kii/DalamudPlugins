using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace DeepReadDuo.Services;

/// <summary>
/// 独立自动传送海都并修理装备驱动（零 vnavmesh 依赖）。
/// 使用原生 Telepo 传送至利姆萨·罗敏萨下层甲板（以太之光 8，地图 129），
/// 通过 Lumina Map 表换算官方路点 + 原生 BGCollisionModule 3D 射线避障步行至 (6.3, 12.3) 找独立修理工阿利斯泰尔，
/// 自动点击全部修理并确认。
/// </summary>
internal sealed unsafe class AutoRepairDriver
{
    public const uint LimsaLowerTerritoryId = 129;
    public const uint LimsaAetheryteId = 8;

    // 利姆萨·罗敏萨下层甲板：从以太之光广场西侧出口沿商业街中线直达西国际商贩路 (6.3, 12.3) 独立修理工阿利斯泰尔。
    private static readonly (float X, float Y)[] LimsaMapWaypoints =
    [
        (9.05f, 11.40f), // 以太之光广场西口
        (8.50f, 11.60f), // 东国际商贩路入口
        (7.90f, 11.82f), // 东国际商贩路中段
        (7.30f, 12.02f), // 商业街中段
        (6.90f, 12.10f), // 国际市场小广场北侧（绕开小以太之晶底座）
        (6.60f, 12.22f), // 西国际商贩路入口
        (6.30f, 12.30f), // 独立修理工阿利斯泰尔
    ];

    private readonly IGameGui gui;
    private readonly IClientState client;
    private readonly IDataManager data;
    private readonly RunDiagnostics trace;

    private Planar[]? cachedWaypoints;
    private Planar cachedCrystal;
    private Planar cachedMender;

    private int wpIndex;
    private long nextTeleport, nextInteract, nextUiClick, nextSprint;
    private long stuckSince, avoidUntil;
    private Planar stuckOrigin;
    private int turnSign = 1;
    private long repairClickedAt, menderUntil;
    private int attempts, quote;
    private ulong vendorId;
    private bool confirmed;
    private readonly RepairApproach approach=new();
    internal Action<IGameObject?>? Control;
    internal Func<RepairLog?>? Diagnostics;
    internal Func<string>? ControlStatus;
    private string lastStatus="";
    private long nextLog;
    private void Log(string message)=>Diagnostics?.Invoke()?.Write(message);
    private void LogProgress(long now)
    {
        if (Diagnostics?.Invoke() is not {} log || (now<nextLog && Status==lastStatus)) return;
        lastStatus=Status;
        nextLog=now+5000;
        log.Write($"{Status} | 交互={approach.Interactions} 报价={quote} 请求={attempts} 已确认={confirmed} | {ControlStatus?.Invoke()}");
    }

    public bool Active { get; private set; }
    public bool TestMode { get; private set; }
    public string Status { get; private set; } = "";

    public AutoRepairDriver(IGameGui gui, IClientState client, IDataManager data, RunDiagnostics trace)
    {
        this.gui = gui;
        this.client = client;
        this.data = data;
        this.trace = trace;
    }

    public void Start(bool testMode)
    {
        approach.Reset(); lastStatus=""; nextLog=0;
        Log(testMode?"启动修理测试":"启动自动修理");
        Active = true;
        TestMode = testMode;
        wpIndex = -1;
        nextTeleport = nextInteract = nextUiClick = nextSprint = 0;
        stuckSince = avoidUntil = 0;
        turnSign = 1;
        attempts = quote = 0;
        vendorId = 0;
        confirmed = false;
        repairClickedAt = menderUntil = 0;
        Status = testMode ? "测试模式：准备传送至海都修理" : "准备传送至海都修理装备";
        EnsureLimsaWaypoints();
    }

    public void Stop()
    {
        if (Active) Log("停止修理 · "+Status);
        Active = false;
        TestMode = false;
        wpIndex = -1;
        attempts = quote = 0;
        vendorId = 0;
        confirmed = false;
        repairClickedAt = menderUntil = 0;
        Status = "";
    }

    /// <summary>读取当前已装备槽位（0..12，跳过 13 号灵魂水晶）的最低耐久百分比（0..100）。</summary>
    public static int? ReadMinEquippedConditionPercent()
    {
        var inv = InventoryManager.Instance();
        if (inv == null) return null;
        var eq = inv->GetInventoryContainer(InventoryType.EquippedItems);
        if (eq == null || !eq->IsLoaded || eq->Size <= 0) return null;
        int min = int.MaxValue;
        int count = Math.Min(13, eq->Size);
        for (int i = 0; i < count; i++)
        {
            var item = eq->GetInventorySlot(i);
            if (item == null || item->ItemId == 0) continue;
            int pct = item->GetCondition() / 300; // 29999/30000 must not count as fully repaired
            if (pct < min) min = pct;
        }
        return min == int.MaxValue ? null : min;
    }

    /// <summary>通过原生聊天输入框发送小队频道消息（如 "/p 1"、"/p 2"）。</summary>
    public static bool SendPartyChat(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var ui = UIModule.Instance();
        if (ui == null) return false;
        var msg = Utf8String.FromString("/p " + text.Trim());
        if (msg == null) return false;
        try
        {
            ui->ProcessChatBoxEntry(msg, 0, false);
            return true;
        }
        finally
        {
            msg->Dtor(true);
        }
    }

    /// <summary>
    /// 每帧推进自动修理流程。
    /// 返回 (walkTarget, completed)：若 walkTarget 非空由本机步行输入驱动前进；completed 为 true 时流程结束。
    /// </summary>
    public (Planar? WalkTarget, bool Completed) Tick(bool manual, long now)
    {
        if (!Active) return (null, false);
        try { return Step(manual,now); }
        catch(Exception ex) { Log("修理异常 "+ex.GetType().Name); throw; }
        finally { LogProgress(now); }
    }

    private (Planar? WalkTarget,bool Completed) Step(bool manual,long now)
    {
        if (DuoCombat.Loading) { Status = "海都切换场景中..."; return (null, false); }
        var local = Plugin.ObjectTable.LocalPlayer;
        if (local == null || local.IsDead) { Status = "等待本机角色就绪"; return (null, false); }
        if ((local.StatusFlags & StatusFlags.InCombat) != 0) { Status = "战斗中，暂停修理"; return (null, false); }
        var vendor=vendorId!=0 && client.TerritoryType==LimsaLowerTerritoryId
            ? Plugin.ObjectTable.SearchById(vendorId) : null;
        Control?.Invoke(vendor?.ObjectKind==ObjectKind.EventNpc ? vendor : null);
        if (manual) { Status = "手动让行中"; return (null, false); }

        EnsureLimsaWaypoints();

        // 若已在修理界面 / 确认框，先优先处理界面交互。
        if (HandleRepairUi(now, out bool uiDone))
        {
            if (uiDone)
            {
                Active = false;
                Status = "装备修理完成";
                return (null, true);
            }
            return (null, false);
        }

        // 1) 不在利姆萨·罗敏萨下层甲板（129）时先传送到海都大水晶。
        if (client.TerritoryType != LimsaLowerTerritoryId)
        {
            wpIndex = -1;
            if (local.IsCasting) { Status = "正在传送至海都..."; return (null, false); }
            if (now >= nextTeleport)
            {
                var telepo = Telepo.Instance();
                if (telepo == null) { Status = "传送接口未就绪"; return (null, false); }
                nextTeleport = now + 4500;
                trace.Add(new("repair", "teleport-limsa", LimsaAetheryteId));
                telepo->Teleport(LimsaAetheryteId, 0);
            }
            Status = "正在传送至利姆萨·罗敏萨下层甲板...";
            return (null, false);
        }

        var pos3 = local.Position;
        var pos = new Planar(pos3.X, pos3.Z);

        // 若已在本图但离海都广场和商业街都很远（例如在渡口/其他角落），传送一次回大水晶。
        if (wpIndex < 0 && pos.DistanceTo(cachedCrystal) > 120f && pos.DistanceTo(cachedMender) > 120f)
        {
            if (local.IsCasting) { Status = "正在传送至海都大水晶..."; return (null, false); }
            if (now >= nextTeleport)
            {
                var telepo = Telepo.Instance();
                if (telepo != null)
                {
                    nextTeleport = now + 4500;
                    trace.Add(new("repair", "teleport-limsa-recenter", LimsaAetheryteId));
                    telepo->Teleport(LimsaAetheryteId, 0);
                }
            }
            Status = "距离商业街较远，传送回海都大水晶...";
            return (null, false);
        }

        // 2) 进入商业街后若能直接看到修理工（按 Lumina ENpcResident.Title 含“修理/Mender”或名字匹配），瞄准实机坐标并在 3.2m 内交互，失败后靠近到 2.6m。
        var mender = FindMenderNpc();
        var finalTarget = mender != null ? new Planar(mender.Position.X, mender.Position.Z) : cachedMender;
        float distToMender = pos.DistanceTo(finalTarget);

        if (mender != null && approach.CanInteract(distToMender,now))
        {
            if (local.IsCasting) { Status = "等待读条结束"; return (null, false); }
            if (now >= nextInteract)
            {
                var targetSys = TargetSystem.Instance();
                if (targetSys != null && mender.Address != 0)
                {
                    nextInteract = now + 1300;
                    menderUntil = now + 30000;
                    vendorId = mender.GameObjectId;
                    Control?.Invoke(mender);
                    approach.Sent(now);
                    Log($"交互 #{approach.Interactions} NPC={mender.BaseId} 距离={distToMender:F2}m 选中={Plugin.TargetManager.Target?.GameObjectId==vendorId}");
                    trace.Add(new("repair", $"interact-mender/{mender.Name.TextValue}", mender.BaseId, Value: (long)(distToMender * 100)));
                    targetSys->InteractWithObject((NativeObject*)mender.Address);
                }
            }
            Status = $"正在与修理工 {mender.Name.TextValue} 对话（距 {distToMender:F1}m）...";
            return (null, false);
        }
        if (mender == null && distToMender <= 6.0f)
        {
            Status = $"已到 (6.3, 12.3) 但未匹配到修理工（最近 NPC：{DescribeNearestNpc(pos)}）";
            return (null, false);
        }

        if (mender!=null && distToMender<=4f)
        {
            // Close the last metre without steering away from the counter.
            var offset=Planar.From((finalTarget.Vector-pos.Vector)/distToMender);
            var step=Planar.From(pos.Vector+offset.Vector*Math.Min(1.4f,distToMender-approach.Range+.5f));
            Status=$"靠近修理工（距 {distToMender:F1}m，目标 {approach.Range:F1}m）";
            if (ClearAhead(pos3,step)) return (step,false);
            Status=$"修理工前方受阻，等待就地交互（距 {distToMender:F1}m）";
            return (null,false);
        }

        // 3) 独立内置路点 + 原生 BGCollisionModule 3D 射线避障寻路（不用 vnavmesh）。
        var wps = cachedWaypoints!;
        if (wpIndex < 0)
        {
            // 选择当前位置前方最合理的起始路点，避免在商业街里倒走回大水晶。
            wpIndex = 0;
            float bestScore = float.MaxValue;
            for (int i = 0; i < wps.Length; i++)
            {
                float dToWp = pos.DistanceTo(wps[i]);
                float dWpToEnd = wps[i].DistanceTo(finalTarget);
                // 若某个更靠后的路点离我们很近，或者比当前离终点更近且不绕远，优先从它接续。
                if (dToWp + dWpToEnd < bestScore && dWpToEnd <= distToMender + 18f)
                {
                    bestScore = dToWp + dWpToEnd;
                    wpIndex = i;
                }
            }
        }

        // 若在大水晶东侧刷新，先绕过中央以太之光底座再进商业街西口。
        Planar rawTarget;
        if (wpIndex == 0 && pos.DistanceTo(cachedCrystal) < 16f && pos.X > cachedCrystal.X - 2f && MathF.Abs(pos.Z - cachedCrystal.Z) < 7.5f)
        {
            float zOff = pos.Z < cachedCrystal.Z ? -9.5f : 9.5f;
            rawTarget = new Planar(cachedCrystal.X - 4f, cachedCrystal.Z + zOff);
        }
        else
        {
            while (wpIndex < wps.Length - 1 && pos.DistanceTo(wps[wpIndex]) < 3.4f)
                wpIndex++;
            // 若已在商业街后段看到 NPC 且距离 < 20m 且直线无遮挡，直接走过去。
            if (mender != null && distToMender < 20f && ClearAhead(pos3, finalTarget))
                wpIndex = wps.Length - 1;
            rawTarget = wpIndex >= wps.Length - 1 ? finalTarget : wps[wpIndex];
        }

        // 城内自动开冲刺加快赶路。
        if (distToMender > 16f && !local.IsCasting && now >= nextSprint)
        {
            nextSprint = now + 4000;
            var am = ActionManager.Instance();
            if (am != null && am->GetActionStatus(ActionType.GeneralAction, 4) == 0)
                am->UseAction(ActionType.GeneralAction, 4);
        }

        // 卡墙检测与自动绕障。
        if (stuckSince == 0 || stuckOrigin.DistanceTo(pos) > 0.55f)
        {
            stuckSince = now;
            stuckOrigin = pos;
        }
        else if (now - stuckSince > 1100)
        {
            turnSign = -turnSign;
            avoidUntil = now + 900;
            stuckSince = now;
            stuckOrigin = pos;
            trace.Add(new("repair", "unstick", Value: wpIndex));
        }

        Planar steered = SteerWithCollision(pos3, rawTarget, now < avoidUntil);
        Status = $"前往海都修理工 (6.3, 12.3)（路点 {wpIndex + 1}/{wps.Length} · 剩余 {distToMender:F0}m）";
        return (steered, false);
    }

    private bool HandleRepairUi(long now, out bool done)
    {
        done = false;

        var yesno = gui.GetAddonByName<AddonSelectYesno>("SelectYesno", 1);
        var repair = gui.GetAddonByName<AddonRepair>("Repair", 1);
        bool visible = repair != null && repair->IsVisible && repair->IsReady;
        bool own = client.TerritoryType == LimsaLowerTerritoryId && menderUntil > now;
        bool dialog = yesno != null && yesno->IsVisible;
        if (!dialog && (attempts > 0 || (visible && own)) && RepairSync.IsRepaired(ReadMinEquippedConditionPercent()))
        {
            if (now < nextUiClick) return true;
            if (visible && own) ((AtkUnitBase*)repair)->Close(true);
            done = true;
            trace.Add(new("repair", "repair-done", Value: 100));
            return true;
        }
        if (visible || dialog || attempts > 0)
        {
            if (!visible || !own || vendorId == 0 || Plugin.ObjectTable.SearchById(vendorId) == null)
            {
                Status = "等待本次修理工窗口，若已关闭或超时请重新启动修理";
                return true;
            }
            var agent = AgentRepair.Instance();
            var mgr = RepairManager.Instance();
            var inv = InventoryManager.Instance();
            if (agent == null || mgr == null || inv == null || agent->UseSelfRepair || agent->IsSelfRepairOpen ||
                agent->NpcRepairCallback == null || agent->Filter != AgentRepair.ItemFilter.Equipped)
            {
                Status = "请在修理工窗口选择当前装备";
                return true;
            }
            if (confirmed)
            {
                Status = "已确认一次付款，等待装备满耐久，未生效请手动检查";
                return true;
            }
            if (now < nextUiClick) return true;
            if (dialog)
            {
                Status = "等待核对本次修理金额，请检查确认窗口";
                if (!yesno->IsReady || yesno->PromptText == null || yesno->YesButton == null ||
                    !yesno->YesButton->IsEnabled || (agent->DialogAddonId > 0 && yesno->Id != agent->DialogAddonId) ||
                    quote > inv->GetGil() || !RepairSync.CanConfirm(repairClickedAt, now, quote,
                        yesno->PromptText->NodeText.ExtractText())) return true;
                Log($"确认修理付款 金额={quote}");
                confirmed = true;
                nextUiClick = now + 1200;
                yesno->FireCallbackInt(0);
                trace.Add(new("repair", "confirm-yes"));
                return true;
            }
            int? minimum = ReadMinEquippedConditionPercent();
            if (minimum == null || agent->IsAddonRefreshPending || agent->ShownRepairEntryAmount < 1 || agent->TotalRepairCost <= 0)
            {
                Status = $"等待装备修理报价（耐久 {minimum}%，可修 {agent->ShownRepairEntryAmount} 件，费用 {agent->TotalRepairCost}）";
                return true;
            }
            if (!RepairSync.MayRequest(minimum, attempts, repairClickedAt, now, confirmed))
            {
                Status = attempts >= 3 ? "三次请求后仍未见确认框，请手动检查" : "等待修理确认框";
                return true;
            }
            int cost = agent->TotalRepairCost;
            if (cost > inv->GetGil()) { Status = "修理金币不足"; return true; }
            Log($"请求修理 耐久={minimum}% 件数={agent->ShownRepairEntryAmount} 费用={cost}");
            attempts++;
            repairClickedAt = now;
            nextUiClick = now + 400;
            bool accepted = mgr->RepairEquipped(true);
            quote = accepted ? cost : 0;
            Status = accepted ? $"已申请修理当前装备（{attempts}/3），等待确认" : $"修理请求未受理（{attempts}/3）";
            trace.Add(new("repair", accepted ? "repair-request" : "repair-rejected", Value: attempts));
            return true;
        }
        if (!own) return false;

        // 4) NPC 对话菜单 SelectIconString / SelectString（部分修理工有“修理装备 / 离开”选项）
        var iconMenu = gui.GetAddonByName<AddonSelectIconString>("SelectIconString", 1);
        if (iconMenu != null && iconMenu->IsVisible && iconMenu->IsReady)
        {
            if (now >= nextUiClick)
            {
                int idx = FindRepairMenuIndex((AtkUnitBase*)iconMenu, iconMenu->PopupMenu.PopupMenu.EntryCount, isIconString: true);
                if (idx < 0) { Status = "未找到修理选项"; return true; }
                nextUiClick = now + 700;
                iconMenu->FireCallbackInt(idx);
                trace.Add(new("repair", "select-icon-string", Value: idx));
            }
            Status = "正在选择修理装备菜单...";
            return true;
        }

        var strMenu = gui.GetAddonByName<AddonSelectString>("SelectString", 1);
        if (strMenu != null && strMenu->IsVisible && strMenu->IsReady)
        {
            if (now >= nextUiClick)
            {
                int idx = FindRepairMenuIndex((AtkUnitBase*)strMenu, strMenu->PopupMenu.PopupMenu.EntryCount, isIconString: false);
                if (idx < 0) { Status = "未找到修理选项"; return true; }
                nextUiClick = now + 700;
                strMenu->FireCallbackInt(idx);
                trace.Add(new("repair", "select-string", Value: idx));
            }
            Status = "正在选择修理选项...";
            return true;
        }

        // 5) Talk 气泡对话框
        var talk = gui.GetAddonByName<AtkUnitBase>("Talk", 1);
        if (talk != null && talk->IsVisible && talk->IsReady)
        {
            if (now >= nextUiClick)
            {
                nextUiClick = now + 450;
                talk->FireCallbackInt(0);
            }
            Status = "正在跳过修理工对话...";
            return true;
        }

        return false;
    }

    private static int FindRepairMenuIndex(AtkUnitBase* menu, int count, bool isIconString)
    {
        if (menu == null || menu->AtkValues == null || count <= 0) return -1;
        int baseSlot = isIconString ? 2 : 7;
        int stride = isIconString ? 1 : 1;
        for (int i = 0; i < count && i < 12; i++)
        {
            int slot = baseSlot + i * stride;
            if (slot >= menu->AtkValuesCount) break;
            ref var v = ref menu->AtkValues[slot];
            if (v.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString) || !v.String.HasValue) continue;
            var txt = Marshal.PtrToStringUTF8((nint)v.String.Value) ?? "";
            if (txt.Contains("修理") || txt.Contains("修补") || txt.Contains("Repair", StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private IGameObject? FindMenderNpc()
    {
        IGameObject? best = null;
        float bestDist = float.MaxValue;
        var npcSheet = data.GetExcelSheet<ENpcResident>();
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj.ObjectKind != ObjectKind.EventNpc || !obj.IsTargetable || obj.Address == 0) continue;
            var p = new Planar(obj.Position.X, obj.Position.Z);
            float d = p.DistanceTo(cachedMender);
            if (d > 28f) continue;
            var name = obj.Name.TextValue ?? "";
            var title = npcSheet != null && npcSheet.TryGetRow(obj.BaseId, out var row)
                ? row.Title.ToString()
                : "";
            bool isMender = title.Contains("修理") || title.Contains("修补") || title.Contains("维修") ||
                title.Contains("Mender", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("修理") || name.Contains("阿利斯") || name.Contains("阿里斯") || name.Contains("艾利斯") ||
                name.Contains("Alistair", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Mender", StringComparison.OrdinalIgnoreCase);
            if (!isMender) continue;
            if (d < bestDist) { bestDist = d; best = obj; }
        }
        return best;
    }

    private string DescribeNearestNpc(Planar pos)
    {
        IGameObject? nearest = null;
        float best = float.MaxValue;
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj.ObjectKind != ObjectKind.EventNpc || !obj.IsTargetable || obj.Address == 0) continue;
            float d = new Planar(obj.Position.X, obj.Position.Z).DistanceTo(pos);
            if (d < best) { best = d; nearest = obj; }
        }
        if (nearest == null) return "无";
        var npcSheet = data.GetExcelSheet<ENpcResident>();
        var title = npcSheet != null && npcSheet.TryGetRow(nearest.BaseId, out var row)
            ? row.Title.ToString()
            : "";
        return $"{nearest.Name.TextValue}({title}/0x{nearest.BaseId:X},{best:F1}m)";
    }

    private void EnsureLimsaWaypoints()
    {
        if (cachedWaypoints != null) return;
        ushort sizeFactor = 200;
        short offsetX = 0, offsetY = 0;
        try
        {
            var sheet = data.GetExcelSheet<TerritoryType>();
            if (sheet != null && sheet.TryGetRow(LimsaLowerTerritoryId, out var tt) && tt.Map.IsValid)
            {
                var map = tt.Map.Value;
                if (map.SizeFactor > 0)
                {
                    sizeFactor = map.SizeFactor;
                    offsetX = map.OffsetX;
                    offsetY = map.OffsetY;
                }
            }
        }
        catch { }

        cachedCrystal = RepairSync.MapToWorld(9.5f, 11.2f, sizeFactor, offsetX, offsetY);
        cachedWaypoints = new Planar[LimsaMapWaypoints.Length];
        for (int i = 0; i < LimsaMapWaypoints.Length; i++)
            cachedWaypoints[i] = RepairSync.MapToWorld(LimsaMapWaypoints[i].X, LimsaMapWaypoints[i].Y, sizeFactor, offsetX, offsetY);
        cachedMender = cachedWaypoints[^1];
    }

    private static bool FootRay(Vector3 start, Vector3 dir, out RaycastHit hit, float distance)
    {
        hit = default;
        var fw = GameFramework.Instance();
        var module = fw == null ? null : fw->BGCollisionModule;
        if (module == null || module->ShuttingDown || module->SceneManager == null ||
            module->SceneManager->NumScenes == 0 || !float.IsFinite(start.LengthSquared() + dir.LengthSquared()))
            return false;
        int* mask = stackalloc int[] { 0x2000, 0, 0x2000, 0 };
        fixed (RaycastHit* output = &hit)
            return module->RaycastMaterialFilter(output, &start, &dir, distance, 1, mask) &&
                   float.IsFinite(output->Point.LengthSquared());
    }

    private static bool ClearAhead(Vector3 pos3, Planar target)
    {
        float dx = target.X - pos3.X;
        float dz = target.Z - pos3.Z;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        if (dist < 0.4f) return true;
        var dir = new Vector3(dx / dist, 0f, dz / dist);
        var perp = new Vector3(-dir.Z, 0f, dir.X);
        float probe = MathF.Min(3.4f, dist - 0.25f);
        if (probe < 0.4f) return true;
        var chest = pos3 + new Vector3(0f, 0.9f, 0f);
        if (FootRay(chest, dir, out _, probe)) return false;
        if (FootRay(chest + perp * 0.42f, dir, out _, MathF.Min(2.4f, probe))) return false;
        if (FootRay(chest - perp * 0.42f, dir, out _, MathF.Min(2.4f, probe))) return false;
        // 确认前方脚下有地面，不踩空掉海里
        var stepCheck = pos3 + dir * MathF.Min(1.8f, dist) + new Vector3(0f, 1.5f, 0f);
        if (!FootRay(stepCheck, -Vector3.UnitY, out var floor, 4.2f)) return false;
        if (pos3.Y - floor.Point.Y > 2.4f) return false;
        return true;
    }

    private Planar SteerWithCollision(Vector3 pos3, Planar target, bool forceDetour)
    {
        float dx = target.X - pos3.X;
        float dz = target.Z - pos3.Z;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        if (dist < 0.4f) return target;
        if (!forceDetour && ClearAhead(pos3, target)) return target;

        float baseAngle = MathF.Atan2(dz, dx);
        float[] degs = forceDetour
            ? [80f, 55f, 110f, 35f, 135f]
            : [22f, 44f, 66f, 88f, 112f, 138f];
        foreach (var deg in degs)
        {
            foreach (var s in new[] { turnSign, -turnSign })
            {
                float rad = baseAngle + deg * s * (MathF.PI / 180f);
                var cand = new Planar(pos3.X + MathF.Cos(rad) * 4.5f, pos3.Z + MathF.Sin(rad) * 4.5f);
                if (ClearAhead(pos3, cand))
                {
                    if (!forceDetour) turnSign = s;
                    return cand;
                }
            }
        }
        return target;
    }
}
