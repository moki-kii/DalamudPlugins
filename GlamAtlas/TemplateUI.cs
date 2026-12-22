using Dalamud.Bindings.ImGui;

namespace GlamAtlas;

public sealed partial class Plugin
{
    string TemplateError(Exception ex)
    {
        log.Warning(ex,"Template operation failed");
        return ex switch
        {
            InvalidDataException=>ex.Message,
            IOException or UnauthorizedAccessException=>"无法读写模板库，请检查 templates.json 和目录权限。",
            _=>"无法处理模板，请检查分享码或查看卫月日志。"
        };
    }
    void Choose(OutfitTemplate? t)
    {
        var view=t==null?null:Describe(t);
        currentTemplate=t;
        templateName=t?.Name??"";
        templateLook=view;
        plateLook=null;
    }
    string AddTemplates(params OutfitTemplate[] incoming)
    {
        foreach(var t in incoming)Describe(t);
        var store=Library();
        var count=store.Add(incoming);
        templateSearch="";
        Choose(store.Items.First(t=>t.Name==incoming[0].Name&&t.Pieces.SequenceEqual(incoming[0].Pieces)));
        return $"新增 {count} 套，跳过 {incoming.Length-count} 套重复模板。";
    }
    void TemplateActions(Look look)
    {
        bool wear=WearButton();
        ImGui.SameLine();
        bool preview=ImGui.SmallButton("试穿窗口");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("替换游戏试穿窗口中的搭配，不消耗染剂。");
        ImGui.SameLine();
        bool add=ImGui.SmallButton("存入模板库");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("只收录投影部位，未指定颜色按未染色保存。");
        if(wear||preview||add)
        {
            actionLook=look;
            try
            {
                var t=FromLook(look);
                actionResult=wear?StartWear(t):preview?Preview(t):AddTemplates(t);
                if(t.Pieces.Length<look.Items.Length)actionResult+=" 已跳过非投影部位或冲突装备。";
            }
            catch(Exception e){actionResult=TemplateError(e);}
        }
        if(actionLook==look)ImGui.TextWrapped(actionResult.Replace("%","%%"));
    }
    void DrawLibrary(float u)
    {
        try { LibraryBody(u); }
        catch(Exception e){templateNote=TemplateError(e);ImGui.TextWrapped(templateNote.Replace("%","%%"));}
    }
    void LibraryBody(float u)
    {
        var store=Library();
        if(ImGui.Button("收藏当前页"))templateNote=AddTemplates(Capture(false));
        if(ImGui.IsItemHovered())ImGui.SetTooltip("打开游戏的投影模板，收藏当前页面，包括已经选好的待染色。");
        ImGui.SameLine();
        if(ImGui.Button("备份全部"))templateNote=AddTemplates(Capture(true));
        if(ImGui.IsItemHovered())ImGui.SetTooltip("读取游戏里已保存的全部非空页，不含未保存改动。");
        SameLineIfFits(7*u);
        if(ImGui.Button("导入分享码"))templateNote=AddTemplates(OutfitTemplate.Parse(ImGui.GetClipboardText()));
        if(ImGui.IsItemHovered())ImGui.SetTooltip("复制图鉴导出的分享码，再点击此处。不会修改游戏模板。");
        if(templateNote!="")ImGui.TextWrapped(templateNote.Replace("%","%%"));
        if(store.Items.Length==0)
        {
            ImGui.TextWrapped("打开游戏的投影模板窗口后，点击「备份全部」保存所有非空页。也可以从幻化收藏中存入搭配。");
            return;
        }
        if(currentTemplate==null)Choose(store.Items[0]);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##templateSearch",$"查找模板名 · 共 {store.Items.Length} 套",ref templateSearch,128);
        bool wide=ImGui.GetContentRegionAvail().X>=40*u;
        if(wide)ImGui.BeginChild("templateList",new(15*u,0));
        bool expanded=wide;
        if(!wide)
        {
            ImGui.SetNextItemWidth(-1);
            expanded=ImGui.BeginCombo("##templateList",$"{currentTemplate!.Name} · {currentTemplate.SavedAt.LocalDateTime:MM/dd HH:mm}");
        }
        try
        {
            if(expanded)
            {
                bool any=false;
                for(int i=0;i<store.Items.Length;i++)
                {
                    var row=store.Items[i];
                    if(!row.Name.Contains(templateSearch,StringComparison.OrdinalIgnoreCase))continue;
                    any=true;
                    if(ImGui.Selectable($"{row.Name} · {row.Pieces.Length} 件##t{i}",row==currentTemplate))
                    {
                        Choose(row);
                        templateNote="";
                    }
                    if(ImGui.IsItemHovered())ImGui.SetTooltip(row.Name.Replace("%","%%"));
                    if(wide)ImGui.TextDisabled($"收录于 {row.SavedAt.LocalDateTime:yyyy/MM/dd HH:mm}");
                }
                if(!any)ImGui.TextDisabled("无匹配模板");
            }
        }
        finally
        {
            if(wide)ImGui.EndChild();
            else if(expanded)ImGui.EndCombo();
        }
        if(wide)ImGui.SameLine();
        ImGui.BeginChild("templateDetail",System.Numerics.Vector2.Zero);
        try { TemplateDetails(store,currentTemplate!,templateLook!,u); }
        finally {ImGui.EndChild();}
    }
    void TemplateDetails(TemplateStore store,OutfitTemplate t,Look look,float u)
    {
        ImGui.TextDisabled($"收录于 {t.SavedAt.LocalDateTime:yyyy/MM/dd HH:mm:ss}");
        ImGui.SetNextItemWidth(Math.Max(6*u,ImGui.GetContentRegionAvail().X-9*u));
        ImGui.InputText("##templateName",ref templateName,400);
        ImGui.SameLine();
        if(ImGui.SmallButton("改名"))
        {
            var updated=t with {Name=OutfitTemplate.Clean(templateName)};
            store.Commit(store.Items.Select(x=>x==t?updated:x).ToArray());
            Choose(updated);
            templateNote="已保存新名称。";
            return;
        }
        ImGui.SameLine();
        if(ImGui.SmallButton("删除"))ImGui.OpenPopup("删除本地模板");
        if(ImGui.BeginPopup("删除本地模板"))
        {
            try
            {
                ImGui.TextUnformatted("仅删除本地模板，不影响游戏。");
                ImGui.TextUnformatted(t.Name);
                if(ImGui.Button("确认删除"))
                {
                    store.Commit(store.Items.Where(x=>x!=t).ToArray());
                    Choose(null);
                    templateNote="已删除本地模板。";
                    ImGui.CloseCurrentPopup();
                    return;
                }
                ImGui.SameLine();
                if(ImGui.Button("取消"))ImGui.CloseCurrentPopup();
            }
            finally {ImGui.EndPopup();}
        }
        if(WearButton())templateNote=StartWear(t);
        ImGui.SameLine();
        if(ImGui.SmallButton("试穿窗口"))templateNote=Preview(t);
        if(ImGui.IsItemHovered())ImGui.SetTooltip("替换游戏试穿窗口中的搭配，不消耗染剂。");
        SameLineIfFits(6*u);
        if(ImGui.SmallButton("导出分享码"))
        {
            ImGui.SetClipboardText(t.Share());
            templateNote="已复制。可在图鉴导入，或在 Glamourer 中从剪贴板导入设计。";
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("分享模板名、部位、物品与双染。可尝试在 Glamourer 导入，仅应用装备与染色。");
        PlateButton(look,u,t);
        ImGui.Separator();
        Scan();
        for(int i=0;i<t.Pieces.Length;i++)
        {
            var p=t.Pieces[i];
            var gear=look.Items[i];
            ImGui.PushID(p.Slot);
            try
            {
                var icon=data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRow(gear.Id).Icon;
                var size=new System.Numerics.Vector2(1.65f*u);
                if(icon>0 && icons.TryGetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon),out var shared)
                    && shared.TryGetWrap(out var image,out _))
                {
                    ImGui.Image(image.Handle,size);
                    if(ImGui.IsItemHovered())ImGui.SetTooltip($"{gear.Label} · {gear.Id}".Replace("%","%%"));
                }
                else ImGui.Dummy(size);
                ImGui.SameLine();
                Owned(gear.Id,u);
                ImGui.SameLine();
                ImGui.TextColored(Mint,OutfitTemplate.Labels[p.Slot]);
                ImGui.SameLine();
                if(ImGui.SmallButton(gear.Label))ImGui.SetClipboardText(gear.Label);
                if(gear.Dyes is {Length:>0})
                {
                    var text=string.Join("   ",gear.Dyes.Select((d,k)=>$"{k+1} · {d}"));
                    SameLineIfFits(ImGui.CalcTextSize(text).X);
                    ImGui.TextUnformatted(text);
                }
            }
            finally {ImGui.PopID();}
        }
    }
}
