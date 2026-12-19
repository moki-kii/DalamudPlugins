using Dalamud.Bindings.ImGui;
using PyrosBunny.Core;
using PyrosBunny.Core.Mixing;
using static Dalamud.Bindings.ImGui.ImGui;

namespace PyrosBunny;

internal sealed class LogosOptions
{
    private LogosFavorite[]? favorites;
    private string? loadError;
    private readonly string[] search=["",""];
    private static readonly LogosRecipe[] skills=LogosRecipe.All.OrderBy(s=>s.Skill).ToArray();

    private void Load()
    {
        try
        {
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "XIVLauncherCN","pluginConfigs","AutoLogos","favorites.json");
            favorites=LogosFavorite.Load(path);
            loadError=null;
        }
        catch (Exception)
        {
            favorites=[];
            loadError="无法读取 AutoLogos 收藏，可在下方单独设置。";
        }
    }

    public void Draw(Configuration config,uint job,Action save)
    {
        var setup=config.ReadLogos();
        var label=setup.Disabled ? "不合成" : setup.Valid ? setup.Name : "请检查文理组合";
        if (!TreeNode($"换岛文理 · {label}###bunny-logos")) return;
        try
        {
            TextWrapped("自动重进和 /tz renew 生效。手动进岛不触发。");
            var choice=setup.Choice;
            if (favorites==null) Load();
            SetNextItemWidth(-GetFontSize()*5);
            if (BeginCombo("##favorites",favorites!.Length==0 ? "暂无 AutoLogos 收藏" : "从 AutoLogos 收藏载入"))
            {
                for (int i=0;i<favorites.Length;i++)
                {
                    var item=favorites[i];
                    var fav=new LogosSetup(item.Choice,1);
                    var title=string.IsNullOrWhiteSpace(item.Name) ? fav.Name : item.Name.Replace('#','＃')+" · "+fav.Name;
                    if (Selectable($"{title}##fav{i}",choice==item.Choice)) choice=item.Choice;
                    if (IsItemHovered()) SetTooltip($"星极  {Method(item.Choice.First,item.Choice.Astral)}\n灵极  {Method(item.Choice.Second,item.Choice.Umbral)}");
                }
                EndCombo();
            }
            SameLine();
            if (Button("刷新收藏")) Load();
            if (loadError!=null) TextWrapped(loadError);
            DrawSide(ref choice,0);
            if (choice.First>0) DrawSide(ref choice,1);
            if (choice!=setup.Choice)
            {
                config.ApplyLogos(choice);
                setup=config.ReadLogos();
                save();
            }
            if (setup.Disabled) return;
            if (!setup.Valid) { TextWrapped("组合或配方无效，不能搭配两种互斥记忆。请重新选择。"); return; }
            if (LogosRecipe.KnownJob(job) && !setup.Allows(job))
                TextWrapped("当前职业不能使用整组技能，重进时会跳过合成。");
            var (min,max)=setup.Chances();
            TextWrapped(min==max ? $"每次提取成功率 {min}%" : $"每次提取成功率 {min}%–{max}%，以实际配方为准。");
            var limit=config.LogosAttempts;
            SetNextItemWidth(GetFontSize()*7);
            if (InputInt("最多提取几次",ref limit))
            {
                config.LogosAttempts=Math.Clamp(limit,1,10);
                save();
            }
            TextWrapped("每次换岛 1–10 次，含首次。失败会消耗材料，成功即停。");
            if (config.LogosAttempts>1)
            {
                bool locked=config.LogosLocked;
                if (Checkbox("重试时锁定本轮配方",ref locked)) { config.LogosLocked=locked; save(); }
            }
            TextWrapped("自动配方先选可用且碎晶少的组合。碎晶不足或提取失败达到上限时，跳过本次文理并继续所选区域循环。记忆和英杰的加护会自动使用，其他技能仅继承。");
        }
        finally { TreePop(); }
    }

    private static string Method(int skill,int key)
    {
        if (skill==0) return "不选择";
        var options=Recipes.BySkill[skill];
        if (key==0) return options.Length==1 ? LogosRecipe.Describe(options[0]) : "自动 · 按库存选择";
        var ids=Array.Find(options,r=>Selection.Key(r)==key);
        return ids==null ? "请重新选择" : LogosRecipe.Describe(ids);
    }

    private void DrawSide(ref Selection choice,int side)
    {
        var first=side==0;
        var skill=first ? choice.First : choice.Second;
        var current=LogosRecipe.BySkill(skill);
        var other=LogosRecipe.BySkill(first ? choice.Second : choice.First);
        var empty=first ? "不合成" : "不选择";
        TextUnformatted(first ? "星极" : "灵极");
        SameLine();
        SetNextItemWidth(-1);
        if (BeginCombo($"##side{side}",current?.Name ?? empty,ImGuiComboFlags.HeightLarge))
        {
            if (IsWindowAppearing()) search[side]="";
            SetNextItemWidth(-1);
            InputTextWithHint("##search","名称或图鉴编号",ref search[side],64);
            if (Selectable(empty,skill==0)) choice=first ? default : choice with {Second=0,Umbral=0};
            foreach (var item in skills)
            {
                var title=$"{item.Skill:00}  {item.Name}";
                if (!title.Contains(search[side].Trim(),StringComparison.OrdinalIgnoreCase)) continue;
                if (!first && (item==other || item.Memory && other?.Memory==true)) continue;
                if (!Selectable(title,item.Skill==skill) || item.Skill==skill) continue;
                if (first)
                {
                    choice=choice with { First=item.Skill,Astral=0 };
                    if (other==item || item.Memory && other?.Memory==true) choice=choice with { Second=0,Umbral=0 };
                }
                else choice=choice with { Second=item.Skill,Umbral=0 };
            }
            EndCombo();
        }
        skill=first ? choice.First : choice.Second;
        if (LogosRecipe.BySkill(skill) is not { } recipe) return;
        TextDisabled($"{recipe.Roles}可用 · {(recipe.Buff==0 ? "仅继承" : "继承并使用")}");
        var options=Recipes.BySkill[skill];
        var key=first ? choice.Astral : choice.Umbral;
        if (options.Length==1) { TextWrapped("材料  "+LogosRecipe.Describe(options[0])); return; }
        TextUnformatted("配方");
        SameLine();
        SetNextItemWidth(-1);
        if (!BeginCombo($"##method{side}",Method(skill,key))) return;
        for (int i=-1;i<options.Length;i++)
        {
            var option=i<0 ? 0 : Selection.Key(options[i]);
            if (!Selectable(Method(skill,option),key==option)) continue;
            choice=first ? choice with { Astral=option } : choice with { Umbral=option };
        }
        EndCombo();
    }
}
