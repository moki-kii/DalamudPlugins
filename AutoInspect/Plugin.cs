using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace AutoInspect;

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    private const string Command = "/ainspect";
    private readonly IDalamudPluginInterface plugin;
    private readonly IGameGui gui;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IPluginLog log;
    private readonly IDataManager data;
    private readonly Batch batch = new();
    private readonly Dictionary<uint,string> names = [];
    private readonly List<Row> rows = [];
    private readonly bool supported;
    private record struct Row(uint Id, int Index, int Quantity, bool Available);
    private ushort session;
    private long next, generation, frameNumber;
    private readonly IAddonLifecycle lifecycle;
    private bool polling;
    private bool Active => supported && batch.Running;
    private readonly Timing timing = new();

    private void OnResult(AddonEvent type, AddonArgs args)
    {
        generation++;
        if (!Active || batch.State != Phase.Confirmed || !framework.IsInFrameworkUpdateThread) return;
        timing.Result(Environment.TickCount64);
        if (type != AddonEvent.PostSetup) return;
        // Only this instance of the result window. Keep normal game
        // processing, including its check for whether Continue is permitted.
        var window = (AtkUnitBase*)args.Addon.Address;
        if (window == null) return;
        window->ShowTransitionDuration = 0;
        window->DisableHideTransition = true;
    }

    private void AfterUiUpdate(AddonEvent type, AddonArgs args)
    {
        // Catch an update that arrived after Framework.Update in the same frame.
        if (Active && !polling && framework.IsInFrameworkUpdateThread &&
            batch.State is Phase.Requested or Phase.Confirmed)
            PollIfDue();
    }
    private bool visible;
    private int free = -1;

    public Plugin(IDalamudPluginInterface plugin, IGameGui gui, ICommandManager commands,
        IFramework framework, IDataManager data, IPluginLog log, IAddonLifecycle lifecycle, IClientState client)
    {
        this.plugin = plugin;
        this.gui = gui;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.data = data;
        this.log = log;
        if (Environment.ProcessPath is { } path)
        {
            var file = Path.Combine(Path.GetDirectoryName(path)!, "ffxivgame.ver");
            supported = new FileInfo(path).Length == 51916032 && File.Exists(file)
                && File.ReadAllText(file).Trim() == "2026.11.25.0000.0000";
        }
        commands.AddHandler(Command, new CommandInfo(OnCommand)
            { HelpMessage = "打开连续鉴定面板，/ainspect stop 停止。" });
        this.lifecycle = lifecycle;
        lifecycle.RegisterListener(AddonEvent.PostSetup, "ItemInspectionResult", OnResult);
        lifecycle.RegisterListener(AddonEvent.PostRefresh, "ItemInspectionResult", OnResult);
        lifecycle.RegisterListener(AddonEvent.PostUpdate, "ItemInspectionResult", AfterUiUpdate);
        lifecycle.RegisterListener(AddonEvent.PostUpdate, "SelectYesno", AfterUiUpdate);
        lifecycle.RegisterListener(AddonEvent.PostSetup, "ItemInspectionList", Wake);
        lifecycle.RegisterListener(AddonEvent.PostRefresh, "ItemInspectionList", Wake);
        lifecycle.RegisterListener(AddonEvent.PostShow, "ItemInspectionList", Wake);
        plugin.UiBuilder.OpenMainUi += OpenPanel;
        plugin.UiBuilder.OpenConfigUi += OpenPanel;
        framework.Update += Update;
        plugin.UiBuilder.Draw += Draw;
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) StopAll("已手动停止");
        else OpenPanel();
    }

    private void OpenPanel()
    {
        visible = true;
        next = 0;
    }

    private void Wake(AddonEvent type, AddonArgs args)
    {
        if (!batch.Running) next = 0;
    }

    private AtkUnitBase* Find(string name)
    {
        var a = gui.GetAddonByName<AtkUnitBase>(name, 1);
        return a != null && a->IsVisible && a->IsReady ? a : null;
    }

    // CN ItemInspectionList keeps the original, unfiltered callback index.
    private void ReadRows(AtkUnitBase* list)
    {
        rows.Clear();
        // A refresh supplies quantities only. Read the live display rows, which
        // retain the item IDs, required amounts and callback indices from setup.
        // These offsets are restricted to the client build checked above.
        var start = (byte*)list + 0x238;
        var displayed = (byte**) ((byte*)list + 0x1138);
        int count = *((byte*)list + 0x1240);
        if (count is < 1 or > 32) return;
        for (int i = 0; i < count; i++)
        {
            var r = displayed[i];
            long offset = r - start;
            if (offset < 0 || offset >= 32 * 0x78 || offset % 0x78 != 0) continue;
            uint id = *(uint*)(r + 0x68);
            int quantity = *(int*)(r + 0x70);
            int index = r[0x75];
            if (id == 0 || r[0x74] != 1 || quantity <= 0 || index != offset / 0x78) continue;
            if (!names.ContainsKey(id))
            {
                if (!data.GetExcelSheet<Item>().TryGetRow(id, out var item)) continue;
                string name = item.Name.ExtractText();
                if (string.IsNullOrWhiteSpace(name)) continue;
                names[id] = name;
            }
            rows.Add(new(id, index, quantity, r[0x74] == 1 && r[0x76] == 0));
        }
    }

    private static int ReadBags(uint target, out int stock, Dictionary<uint, int>? boxes = null)
    {
        stock = 0;
        int empty = 0;
        var manager = InventoryManager.Instance();
        if (manager == null) return -1;
        for (int page = 0; page < 4; page++)
        {
            var bag = manager->GetInventoryContainer((InventoryType)((int)InventoryType.Inventory1 + page));
            if (bag == null || !bag->IsLoaded || bag->Size != 35) return -1;
            // Normal bags are contiguous, non-symbolic slots. Never retain a
            // pointer past this call. Validate each page before scanning it.
            var slots = bag->Items;
            if (slots == null) return -1;
            for (int i = 0; i < 35; i++)
            {
                var slot = slots + i;
                if (slot->ItemId == 0) empty++;
                else if (boxes != null) BagBatch.CountBox(boxes, slot->ItemId, slot->Quantity);
                else if (slot->ItemId == target) stock += slot->Quantity;
            }
        }
        return empty;
    }

    private void Update(IFramework _)
    {
        frameNumber++;
        PollIfDue();
    }

    private void PollIfDue()
    {
        long now = Environment.TickCount64;
        if (!supported || polling || now < next) return;
        polling = true;
        next = batch.Running || bags.Running ? 0 : now + (session == 0 && !visible ? 1500 : 250);
        bool wasRunning = bags.Running;
        try { Poll(now); }
        catch (Exception ex)
        {
            rows.Clear();
            choices.Clear();
            StopAll("读取界面失败，请检查卫月日志");
            log.Error(ex, "AutoInspect");
            next = now + 3000;
        }
        finally
        {
            polling = false;
            if (wasRunning && !bags.Running)
                LogBagStop();
            if (!batch.Running && timing.Active)
            {
                timing.End();
                log.Information($"AutoInspect item={batch.Target} done={batch.Done} rate={batch.Rate:F2}/s steady={batch.SteadyRate:F2}/s repeat={timing.Repeats} fallback={timing.Fallbacks} territory={timing.Territory} {timing.Averages} stop={batch.Status}");
            }
        }
    }

    private void Poll(long now)
    {
        if (batch.Running && timing.Territory != client.TerritoryType)
        {
            batch.Stop("区域已切换");
            return;
        }
        if (bags.Running) { PollBags(now); return; }
        var list = Find("ItemInspectionList");
        if (list == null && !batch.Running)
        {
            if (session != 0) visible = false;
            free = -1;
            session = 0;
            rows.Clear();
            if (visible) PollBags(now);
            return;
        }
        if (list != null)
        {
            if (!Active || session != list->Id || batch.State is Phase.Ready or Phase.Closing) ReadRows(list);
            if (session != list->Id)
            {
                if (batch.Running) batch.Stop("鉴定窗口已更换");
                session = list->Id;
                visible = rows.Count > 0;
            }
        }
        if (!batch.Running && !visible) return;
        free = ReadBags(batch.Target, out int stock);
        if (Active) timing.Inventory(stock, now);
        if (!batch.Running) return;
        var result = Find("ItemInspectionResult");
        var prompt = (AddonSelectYesno*)Find("SelectYesno");
        if (list == null && result == null && prompt == null && Find("ItemInspection") == null
            && gui.GetAddonByName<AtkUnitBase>("ItemInspectionList", 1) == null)
        {
            if (batch.State == Phase.Closing && (stock == 0 || batch.NeedsSpace && free == 0))
                batch.Stop(stock == 0 ? "所选物品已用完" : "普通背包已满");
            else batch.Stop("鉴定窗口已关闭");
            return;
        }
        Row row = default;
        if (batch.State is Phase.Ready or Phase.Closing)
            foreach (var candidate in rows)
                if (candidate.Id == batch.Target) { row = candidate; break; }
        bool ready = list != null && list->NumBlockingAddons == 0 && row.Available
            && row.Quantity == stock;
        // Node 74 is the native Continue button. Node 73 returns to the list.
        var repeat = result == null ? null : result->GetComponentButtonById(74);
        bool canRepeat = repeat != null && repeat->IsEnabled && repeat->AtkComponentBase.OwnerNode != null
            && repeat->AtkComponentBase.OwnerNode->AtkResNode.IsVisible();
        var step = batch.Tick(new(free, stock, ready, prompt != null,
            result != null && result->NumBlockingAddons == 0, canRepeat, generation,
            prompt != null && prompt->YesButton != null && prompt->YesButton->IsEnabled
                && prompt->PromptText != null && prompt->PromptText->NodeText.Length > 0, frameNumber), now);
        if (step is Step.Repeat or Step.CloseResult)
            timing.Complete(step, stock, now, batch.NeedsSpace && free == 0);
        switch (step)
        {
            case Step.Select:
                var args = stackalloc AtkValue[2];
                args[0] = new() { Type = AtkValueType.Int, Int = 0 };
                args[1] = new() { Type = AtkValueType.Int, Int = row.Index };
                list->FireCallback(2, args, true);
                break;
            case Step.Confirm:
                if ((prompt->ParentId != session && prompt->BlockedParentId != session) ||
                    prompt->PromptText == null || prompt->YesButton == null || !prompt->YesButton->IsEnabled ||
                    !prompt->PromptText->NodeText.ToString().Contains(names[batch.Target], StringComparison.Ordinal))
                {
                    log.Warning($"AutoInspect item={batch.Target}, list={session}, parent={prompt->ParentId}, blocked={prompt->BlockedParentId}");
                    batch.Stop("确认框与目标不匹配，请手动检查");
                    return;
                }
                prompt->AtkUnitBase.DisableHideTransition = true;
                timing.Submit(stock, Environment.TickCount64);
                prompt->FireCallbackInt(0);
                break;
            case Step.Repeat:
                timing.Submit(stock, Environment.TickCount64);
                result->FireCallbackInt(0);
                break;
            case Step.CloseResult:
                result->FireCallbackInt(-1);
                break;
        }
        if (step == Step.CloseResult || step == Step.Repeat && (batch.Done <= 5 || batch.Done % 20 == 0))
            log.Information($"AutoInspect item={batch.Target} n={batch.Done} action={step} stock={stock} free={free} territory={timing.Territory} {timing.Summary} avg={batch.Rate:F2}/s");
    }

    private void Draw()
    {
        if (!visible)
        {
            DrawBoxHint();
            return;
        }
        hintRefresh = 0;
        bool show = ImGui.Begin("连续鉴定、开箱与精选###AutoInspect", ref visible,
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
        try
        {
            if (!show) return;
            if (!supported) { ImGui.TextUnformatted("版本不匹配，仅支持国服 2026.11.25.0000.0000"); return; }
            ImGui.TextUnformatted(free < 0 ? "等待普通背包数据" : $"普通背包剩余 {free} 格    开箱至 0 格停止");
            if (session == 0 && !batch.Running) { DrawBags(); return; }
            if (batch.Target != 0)
            {
                ImGui.Separator();
                ImGui.TextUnformatted($"{names[batch.Target]}    已完成 {batch.Done} 次");
                ImGui.TextUnformatted(batch.Status);
                if (batch.Done > 0)
                {
                    var unit = Batch.Box(batch.Target) ? "箱" : Batch.Record(batch.Target) ? "份" : "枚";
                    ImGui.TextUnformatted($"平均 {batch.Rate:F2} {unit}/秒    首次之后 {batch.SteadyRate:F2} {unit}/秒");
                    ImGui.TextUnformatted($"剩余 {batch.Remaining} {unit}    连续提交 {timing.Repeats} 次    返回列表 {timing.Fallbacks} 次");
                    ImGui.TextDisabled(timing.Summary);
                }
            }
            ImGui.Separator();
            if (batch.Running)
            {
                if (batch.Initial > 0)
                    ImGui.ProgressBar(Math.Min(1f, (float)batch.Done / batch.Initial), new(420, 0), $"{batch.Done} / {batch.Initial}");
                if (ImGui.Button("停止连续操作")) StopAll("已手动停止");
                return;
            }
            if (rows.Count == 0) ImGui.TextUnformatted("当前列表没有可逐件鉴定的物品。");
            else if (rows.Exists(r => Batch.Record(r.Id))) ImGui.TextDisabled("古代记录只鉴定所选种类，普通背包满时停止。");
            else ImGui.TextDisabled("点击后仅连续处理所选物品");
            ImGui.BeginChild("items", new(420, Math.Clamp(rows.Count, 1, 9) * ImGui.GetFrameHeightWithSpacing()));
            foreach (var row in rows)
            {
                bool box = Batch.Box(row.Id);
                ImGui.BeginDisabled(!row.Available || free < 0 || Batch.RequiresSpace(row.Id) && free == 0);
                if (ImGui.Button($"{(box ? "连续开箱" : "连续鉴定")}##{row.Id}"))
                {
                    next = 0;
                    showBags = false;
                    batch.Start(row.Id, Environment.TickCount64, singleItemRow: true);
                    timing.Start(client.TerritoryType);
                }
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.TextUnformatted($"{names[row.Id]} × {row.Quantity}");
            }
            ImGui.EndChild();
        }
        finally
        {
            ImGui.End();
            if (!visible) StopAll("面板已关闭");
        }
    }

    public void Dispose()
    {
        plugin.UiBuilder.OpenMainUi -= OpenPanel;
        plugin.UiBuilder.OpenConfigUi -= OpenPanel;
        lifecycle.UnregisterListener(Wake);
        lifecycle.UnregisterListener(AfterUiUpdate);
        lifecycle.UnregisterListener(OnResult);
        framework.Update -= Update;
        plugin.UiBuilder.Draw -= Draw;
        commands.RemoveHandler(Command);
    }
}
