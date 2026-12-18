using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace PlateAlbum;

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly Lumina.Excel.ExcelModule data;
    private readonly ITextureProvider textures;
    private readonly ITextureReadbackProvider reader;
    private readonly bool supported;
    private Entry? selected;
    private bool open, plates = true, starred;
    private string query = "", status = "";

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework,
        IClientState client, IDataManager data, ITextureProvider textures, IGameInventory inventory, ITextureReadbackProvider reader, IGameInteropProvider interop)
    {
        this.plugin = plugin;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.data = data.Excel;
        this.textures = textures;
        this.reader = reader;
        this.interop = interop;
        this.inventory = inventory;
        if (Environment.ProcessPath is { } path)
        {
            var file = Path.Combine(Path.GetDirectoryName(path)!, "ffxivgame.ver");
            supported = new FileInfo(path).Length == 51916032 && File.Exists(file)
                && File.ReadAllText(file).Trim() == "2026.11.25.0000.0000";
        }
        commands.AddHandler("/palbum", new CommandInfo((_,_) => open = !open)
            { HelpMessage = "打开或关闭本次游戏的铭牌与肖像相册" });
        plugin.UiBuilder.OpenMainUi += Open;
        plugin.UiBuilder.Draw += Draw;
        framework.Update += Update;
    }

    private void Open() => open = true;
    public void Dispose()
    {
        framework.Update -= Update;
        EndComposition();
        portraitErrors?.Dispose();
        plugin.UiBuilder.Draw -= Draw;
        plugin.UiBuilder.OpenMainUi -= Open;
        commands.RemoveHandler("/palbum");
        Clear();
    }

    private void Draw()
    {
        if (!open) { preview = pendingDelete = null; return; }
        var u = ImGui.GetFontSize();
        PreviewWindow(u);
        ImGui.SetNextWindowSize(new(54*u,36*u),ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new(42*u,24*u),new(float.MaxValue,float.MaxValue));
        var show = ImGui.Begin("铭牌拾影  /  本次游戏###PlateAlbum",ref open);
        try
        {
            if (!show) return;
            if (!supported) { ImGui.TextUnformatted("仅支持国服 2026.11.25.0000.0000，已停用记录和导入。"); return; }
            if (ImGui.Checkbox("暂停记录",ref paused)) warning = "";
            ImGui.SameLine();
            ImGui.Checkbox("只看收藏",ref starred);
            ImGui.SameLine();
            if (ImGui.Button("清空相册")) ImGui.OpenPopup("确认清空");
            if (ImGui.BeginPopup("确认清空"))
            {
                ImGui.TextUnformatted("两类记录和收藏都会清除，无法恢复。");
                if (ImGui.Button("全部清除")) { Clear(); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("取消")) ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
            ImGui.SameLine();
            ImGui.TextDisabled("退出游戏或卸载后清空");
            if (warning.Length > 0) ImGui.TextUnformatted(warning);
            ImGui.TextDisabled($"缓存 {entries.Count}/{Capacity}    已自动移除 {evicted} 条    满时替换最早未收藏项");
            if (entries.Count >= Capacity && !entries.Any(x=>!x.Star && x!=selected && x!=preview && x!=pendingDelete))
                ImGui.TextWrapped("没有可替换记录，暂停新增。请删除或取消收藏。");
            if (ImGui.Checkbox("自动放宽肖像构图限制（试验）",ref relaxComposition))
            {
                if (relaxComposition) rawCamera=true;
                else EndComposition();
            }
            ImGui.SameLine();
            ImGui.Checkbox("原始镜头",ref rawCamera);
            if (relaxComposition) ImGui.TextDisabled(importedView==0 ?
                "等待肖像编辑器打开，关闭相册后开关仍有效" : "已应用到当前肖像编辑器，保存后可重开核对");
            var count = entries.Count(x=>x.Design != null);
            if (ImGui.BeginTabBar("来源"))
            {
                Tab($"冒险者铭牌  {count}###plate",true);
                Tab($"小队肖像  {entries.Count-count}###portrait",false);
                ImGui.EndTabBar();
            }
            ImGui.BeginChild("list",new(16*u,0));
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##search","姓名、动作、装备、编号",ref query,100);
            var results = entries.Where(Matches).Reverse().ToList();
            if (selected == null || !results.Contains(selected))
            {
                selected = results.FirstOrDefault();
                status = "";
            }
            foreach (var e in results)
            {
                ImGui.PushID(e.Index);
                if (e.Picture.Image is { } thumb)
                {
                    ImGui.Image(thumb.Handle,new(1.524f*u,2.5f*u));
                    ImGui.SameLine();
                }
                if (ImGui.Selectable($"{(e.Star ? "★ " : "")}{e.Name}\n{e.Time:HH:mm:ss}   {e.Source}",selected == e,0,new(0,2.5f*u)))
                {
                    if (preview != null) preview = e;
                    selected = e;
                    status = "";
                }
                ImGui.PopID();
            }
            ImGui.EndChild();
            ImGui.SameLine();
            ImGui.BeginChild("detail",new(0,0),false,ImGuiWindowFlags.HorizontalScrollbar);
            if (selected != null) Detail(selected,u);
            else ImGui.TextWrapped(query != "" || starred ? "没有匹配项，试试取消筛选。" :
                plates ? "打开一张冒险者铭牌，等肖像加载完成后再关闭。" : "小队或最优队员肖像显示并加载完成后，记录会出现在这里。");
            ImGui.EndChild();
        }
        finally
        {
            ImGui.End();
            if (!open) preview = pendingDelete = null;
        }
    }

    private void Tab(string title,bool isPlate)
    {
        if (!ImGui.BeginTabItem(title)) return;
        if (plates != isPlate) { plates = isPlate; selected = null; query = status = ""; }
        ImGui.EndTabItem();
    }

    private bool Matches(Entry e) => (e.Design != null) == plates && (!starred || e.Star)
        && (e.Name.Contains(query,StringComparison.OrdinalIgnoreCase) || e.Details.Contains(query,StringComparison.OrdinalIgnoreCase));

    private void TryApply(Entry e, bool cameraOnly)
    {
        try { status = Apply(e,cameraOnly); }
        catch (Exception ex) { EndComposition(); status = $"试用中断（{ex.GetType().Name}），请取消本次编辑。"; }
    }

    private void Detail(Entry e,float u)
    {
        if (e.Picture.Image is { } t)
        {
            ImGui.Image(t.Handle,new(6.095f*u,10*u));
            ImGui.SameLine();
        }
        ImGui.BeginGroup();
        ImGui.TextUnformatted(e.Name);
        if (ImGui.Button(e.Design == null ? "放大预览" : "铭牌预览与对照")) preview = e;
        ImGui.SameLine();
        if (ImGui.Button("删除此条")) { pendingDelete = e; ImGui.OpenPopup("删除记录"); }
        if (ImGui.BeginPopup("删除记录"))
        {
            if (pendingDelete is { } target)
            {
                ImGui.TextUnformatted($"删除{(target.Star ? "收藏的" : "")}{target.Source} · {target.Name}？");
                if (ImGui.Button("确认删除")) { Remove(target); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("取消")) { pendingDelete = null; ImGui.CloseCurrentPopup(); }
            }
            ImGui.EndPopup();
        }
        else pendingDelete = null;
        if (selected == null) { ImGui.EndGroup(); return; }
        ImGui.Checkbox("收藏",ref e.Star);
        ImGui.SameLine();
        if (ImGui.Button("复制清单")) ImGui.SetClipboardText(e.Details);
        if (ImGui.Button("试用肖像")) TryApply(e,false);
        ImGui.SameLine();
        if (ImGui.Button("仅构图和灯光")) TryApply(e,true);
        ImGui.EndGroup();
        if (e.Design != null) ApplyControl(e);
        if (ImGui.Button("核对重开后的肖像参数"))
        {
            try { status = VerifyEditor(e); }
            catch { status = "当前无法读取肖像参数。"; }
        }
        if (status != "") ImGui.TextWrapped(status);
        ImGui.TextWrapped("先打开自己的肖像编辑器。试用会改动预览，保留自身装备，取消编辑可放弃。");
        ImGui.TextWrapped(plates ? "套用前请打开自己的“编辑铭牌样式”。只选可确认的已解锁项，不自动保存。" : "只试用已识别的相框和贴饰，未读取的项目沿用自己的设置。");
        ImGui.Separator();
        DrawDetails(e);
        if (e.Items.Length > 0) CheckGear(e);
    }
}
