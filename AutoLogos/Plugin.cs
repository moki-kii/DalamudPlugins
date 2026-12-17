using System.Numerics;
using AutoLogos.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace AutoLogos;

public sealed partial class Plugin : IDalamudPlugin
{
    private const string Command = "/autologos";
    private readonly IDalamudPluginInterface plugin;
    private readonly IFramework framework;
    private readonly ICommandManager commands;
    private readonly IPluginLog log;
    private readonly Mixer mixer;
    private readonly Fusion fusion = new();
    private readonly string[] actions = new string[Recipes.BySkill.Length];
    private readonly string[] shards = new string[Recipes.ShardCount + 1];
    private readonly int[] probability = new int[7];
    private static readonly Vector4 Accent = new(0.43f, 0.88f, 0.8f, 1);
    private static readonly Vector4 Warning = new(1, 0.77f, 0.4f, 1);

    private ushort windowId;
    private Frame? frame;
    private string error = "", search = "";
    private Selection choice;
    private bool visible;
    private long nextPoll;

    public Plugin(IDalamudPluginInterface plugin, IFramework framework, IGameGui gui,
        ICommandManager commands, IDataManager data, IPluginLog log)
    {
        this.plugin = plugin;
        this.framework = framework;
        this.commands = commands;
        this.log = log;
        mixer = new Mixer(gui);
        LoadFavorites();
        actions[0] = "不选择";
        var skills = data.GetExcelSheet<EurekaMagiaAction>();
        for (uint i = 1; i < actions.Length; i++)
            actions[i] = skills.GetRow(i).Action.Value.Name.ExtractText();
        var materials = data.GetExcelSheet<EurekaMagiciteItem>();
        for (uint i = 1; i < shards.Length; i++)
            shards[i] = materials.GetRow(i).Item.Value.Name.ExtractText();
        var rates = data.GetExcelSheet<EurekaLogosMixerProbability>();
        for (uint i = 1; i < probability.Length; i++)
            probability[i] = rates.GetRow(i).ProbabilityPercent;
        commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "在文理融合器中重新打开面板。/autologos stop 停止自动融合。"
        });
        plugin.UiBuilder.Draw += Draw;
        framework.Update += Update;
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase)) Cancel();
        else if (windowId != 0) visible = true;
    }

    private void Cancel() => fusion.Stop("已停止。已提交的提取仍会结算，未提交的碎晶可手动取回。");

    private unsafe void Update(IFramework _)
    {
        var now = Environment.TickCount64;
        if (now < nextPoll && !fusion.Running) return;
        nextPoll = now + (windowId == 0 ? 150 : 75);
        try
        {
            var addon = mixer.Find();
            ushort id = addon == null ? (ushort)0 : addon->Id;
            if (id != windowId)
            {
                fusion.Stop("");
                windowId = id;
                visible = id != 0;
                frame = null;
            }
            if (!visible || addon == null) return;
            frame = mixer.Read(addon, out error);
            if (frame == null)
            {
                if (fusion.Running) fusion.Stop("融合器数据不可用，已停止。");
                return;
            }
            if (!fusion.Running) return;
            var input = fusion.Tick(frame, now);
            if (input is { } value)
            {
                log.Debug($"AutoLogos {value} phase={frame.Phase} attempt={fusion.Attempts}");
                Mixer.Send(addon, value);
            }
            if (!fusion.Running) log.Information($"AutoLogos {fusion.Message} phase={frame.Phase}");
        }
        catch (Exception ex)
        {
            log.Error(ex, "无法操作文理融合器");
            fusion.Stop("读取或操作融合器失败，已停止。");
            frame = null;
            error = fusion.Message;
            nextPoll = now + 2000;
        }
    }

    private void Draw()
    {
        if (!visible) return;
        var em = ImGui.GetFontSize();
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.WorkPos + new Vector2(viewport.WorkSize.X - em, em * 5),
            ImGuiCond.FirstUseEver, new Vector2(1, 0));
        ImGui.SetNextWindowSize(new Vector2(26 * em, 0), ImGuiCond.Always);
        var expanded = ImGui.Begin("文理自动融合###AutoLogos", ref visible,
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
        try
        {
            if (!visible) { Cancel(); return; }
            if (!expanded) return;
            if (frame is not { } state) { ImGui.TextWrapped(error); return; }
            DrawPanel(state);
        }
        finally { ImGui.End(); }
    }

    private void DrawPanel(Frame state)
    {
        var busy = fusion.Running;
        ImGui.BeginDisabled(busy);
        DrawFavorites(state);
        ImGui.Separator();
        SelectSkill("星极", choice.First, choice.Second, false);
        SelectRecipe(false, state.Stock);
        if (state.Dual || choice.Second != 0)
        {
            SelectSkill("灵极", choice.Second, choice.First, true);
            SelectRecipe(true, state.Stock);
        }
        if (!state.Dual) ImGui.TextDisabled("灵极融合器尚未解锁");
        ImGui.EndDisabled();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        var plan = busy ? fusion.Current : Planner.Choose(choice, state.Stock, preview: true);
        var reason = state.Obstacle;
        if (reason == null && choice.First == 0) reason = "请选择星极技能。";
        if (reason == null && choice.Second != 0 && !state.Dual) reason = "请清空灵极选择。";
        if (reason == null && (plan == null || plan.Available(state.Stock) == 0))
            reason = "碎晶不足，请换配方或补齐材料。";
        if (plan != null)
        {
            ImGui.TextColored(Accent, $"成功率 {probability[plan.Total]}%     每次消耗 {plan.Total} 枚");
            RecipeLine("星极", plan.Astral);
            if (choice.Second != 0) RecipeLine("灵极", plan.Umbral);
            ImGui.Spacing();
            ImGui.TextDisabled("所需碎晶                         需要 / 持有");
            for (var i = 1; i < plan.Cost.Length; i++)
            {
                if (plan.Cost[i] == 0) continue;
                ImGui.TextUnformatted(shards[i]);
                ImGui.SameLine(15 * ImGui.GetFontSize());
                var amount = $"{plan.Cost[i]} / {state.Stock[i]}";
                if (!busy && plan.Cost[i] > state.Stock[i])
                    ImGui.TextColored(Warning, $"{amount}   缺 {plan.Cost[i] - state.Stock[i]}");
                else ImGui.TextUnformatted(amount);
            }
            var canSwitch = (choice.Astral == 0 && Recipes.BySkill[choice.First].Length > 1)
                || (choice.Umbral == 0 && Recipes.BySkill[choice.Second].Length > 1);
            if (canSwitch || choice.Locked)
            {
                var locked = choice.Locked;
                ImGui.BeginDisabled(busy);
                if (ImGui.Checkbox("重试时锁定本轮全部配方", ref locked))
                    choice = choice with { Locked = locked };
                ImGui.EndDisabled();
            }
            ImGui.TextWrapped(!canSwitch || choice.Locked ? "按原配方重试，碎晶不足即停。"
                : "仅自动配方可在重试时更换，手选配方始终固定。");
        }

        if (fusion.Message.Length > 0) ImGui.TextWrapped(fusion.Message);
        if (!busy && reason != null) ImGui.TextColored(Warning, reason);
        ImGui.Spacing();
        var size = new Vector2(-1, ImGui.GetFrameHeight() * 1.35f);
        if (busy)
        {
            if (ImGui.Button("停止自动融合", size)) Cancel();
        }
        else
        {
            ImGui.BeginDisabled(reason != null);
            if (ImGui.Button("确认并开始融合", size))
                fusion.Start(state, choice, Environment.TickCount64);
            ImGui.EndDisabled();
        }
    }

    private string RecipeText(byte[] recipe)
    {
        var parts = recipe.GroupBy(x => x).Select(g =>
            g.Count() == 1 ? shards[g.Key] : $"{shards[g.Key]} ×{g.Count()}");
        return string.Join(" + ", parts);
    }

    private void RecipeLine(string side, byte[] recipe) => ImGui.TextWrapped($"{side}   {RecipeText(recipe)}");

    private void SelectSkill(string label, int selected, int other, bool optional)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        var preview = selected == 0 ? (optional ? "不选择（单技能）" : "选择文理技能") : actions[selected];
        if (!ImGui.BeginCombo("##" + label, preview, ImGuiComboFlags.HeightLarge)) return;
        if (ImGui.IsWindowAppearing())
        {
            search = "";
            ImGui.SetKeyboardFocusHere();
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "搜索技能名或编号", ref search, 64);
        for (var i = optional ? 0 : 1; i < actions.Length; i++)
        {
            if (i != 0 && (i == other || (!actions[i].Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                && !i.ToString("D2").Contains(search.Trim())))) continue;
            if (ImGui.Selectable(i == 0 ? actions[0] : $"{i:D2}   {actions[i]}", selected == i) && selected != i)
            {
                choice = optional
                    ? choice with { Second = i, Umbral = 0 }
                    : choice with { First = i, Astral = 0 };
                fusion.Stop("");
            }
        }
        ImGui.EndCombo();
    }

    public void Dispose()
    {
        framework.Update -= Update;
        plugin.UiBuilder.Draw -= Draw;
        commands.RemoveHandler(Command);
        fusion.Stop("");
    }
}
