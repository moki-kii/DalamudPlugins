using System.Numerics;
using AutoLogos.Core;
using Dalamud.Bindings.ImGui;

namespace AutoLogos;

public sealed partial class Plugin
{
    private Favorites? favorites;
    private string editName = "";
    private string saveError = "";
    private bool removing;

    private void LoadFavorites()
    {
        try { favorites = new Favorites(plugin.ConfigDirectory.FullName); }
        catch (Exception ex)
        {
            // Keep the existing file untouched and allow ordinary fusion to continue.
            log.Error(ex, "读取文理收藏失败");
        }
    }

    private string SkillNames(Selection item) => item.Second == 0
        ? actions[item.First] : $"{actions[item.First]} + {actions[item.Second]}";

    private string FavoriteTitle(Favorite item) =>
        item.Name.Length == 0 ? SkillNames(item.Choice) : item.Name.Replace('#', '＃');

    private string Method(int skill, int key)
    {
        var recipes = Recipes.BySkill[skill];
        if (key == 0 && recipes.Length > 1) return "自动配方";
        return RecipeText(key == 0 ? recipes[0] : recipes.First(r => Selection.Key(r) == key));
    }

    private void DrawFavorites(Frame state)
    {
        if (favorites == null)
        {
            ImGui.TextColored(Warning, "收藏读取失败，原文件未改动。");
            return;
        }

        var current = favorites.Items.FirstOrDefault(f => f.Choice == choice);
        var empty = favorites.Items.Count == 0;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("收藏");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-5 * ImGui.GetFontSize());
        ImGui.BeginDisabled(empty);
        var title = current != null ? FavoriteTitle(current) : empty ? "暂无收藏" : "载入常用组合";
        if (ImGui.BeginCombo("##favorites", title, ImGuiComboFlags.HeightLarge))
        {
            for (var i = 0; i < favorites.Items.Count; i++)
            {
                var item = favorites.Items[i];
                var saved = item.Choice;
                var status = saved.Second != 0 && !state.Dual ? "  · 未解锁"
                    : Planner.Choose(saved, state.Stock) == null ? "  · 缺料" : "";
                if (ImGui.Selectable($"{FavoriteTitle(item)}{status}##fav{i}", item == current))
                {
                    choice = saved;
                    current = item;
                    fusion.Stop("");
                }
                if (ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(SkillNames(saved));
                    ImGui.TextUnformatted($"星极   {Method(saved.First, saved.Astral)}");
                    if (saved.Second != 0) ImGui.TextUnformatted($"灵极   {Method(saved.Second, saved.Umbral)}");
                    if (saved.Locked) ImGui.TextDisabled("重试时锁定全部配方");
                    ImGui.EndTooltip();
                }
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!choice.IsValid);
        if (ImGui.Button(current == null ? "收藏当前" : "管理", new Vector2(-1, 0)))
        {
            editName = current?.Name ?? "";
            removing = false;
            saveError = "";
            ImGui.OpenPopup("EditFavorite");
        }
        ImGui.EndDisabled();
        if (!ImGui.BeginPopup("EditFavorite")) return;
        ImGui.TextColored(Accent, SkillNames(choice));
        ImGui.SetNextItemWidth(21 * ImGui.GetFontSize());
        ImGui.InputTextWithHint("##name", "收藏名称（可留空）", ref editName, 96);
        if (removing)
        {
            ImGui.TextUnformatted("确定取消这个组合的收藏吗？");
            if (ImGui.Button("确认移除")) UpdateFavorite(remove: true);
            ImGui.SameLine();
            if (ImGui.Button("返回")) removing = false;
        }
        else
        {
            ImGui.TextDisabled("同时保存两侧的配方选择和重试设置");
            if (ImGui.Button("保存收藏")) UpdateFavorite(remove: false);
            if (current != null)
            {
                ImGui.SameLine();
                if (ImGui.Button("取消收藏")) removing = true;
            }
            ImGui.SameLine();
            if (ImGui.Button("关闭")) ImGui.CloseCurrentPopup();
        }
        if (saveError.Length > 0) ImGui.TextColored(Warning, saveError);
        ImGui.EndPopup();
    }

    private void UpdateFavorite(bool remove)
    {
        try
        {
            if (remove) favorites!.Remove(choice);
            else favorites!.Save(choice, editName);
            ImGui.CloseCurrentPopup();
        }
        catch (Exception ex)
        {
            log.Error(ex, "写入文理收藏失败");
            saveError = "收藏未更新，请检查配置目录权限。";
        }
    }

    private void SelectRecipe(bool umbral, int[] stock)
    {
        var skill = umbral ? choice.Second : choice.First;
        var recipes = Recipes.BySkill[skill];
        if (recipes.Length <= 1) return;
        var selected = umbral ? choice.Umbral : choice.Astral;
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("配方");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        var preview = selected == 0 ? "自动 · 优先少用碎晶" : Method(skill, selected);
        if (!ImGui.BeginCombo(umbral ? "##umbral" : "##astral", preview)) return;

        for (var i = -1; i < recipes.Length; i++)
        {
            var key = i < 0 ? 0 : Selection.Key(recipes[i]);
            var option = umbral ? choice with { Umbral = key } : choice with { Astral = key };
            var plan = Planner.Choose(option, stock, preview: true);
            var label = i < 0 ? "自动 · 优先少用碎晶" : RecipeText(recipes[i]);
            if (plan != null)
                label += plan.Available(stock) == 0 ? "    缺料" : $"    {probability[plan.Total]}%";
            if (ImGui.Selectable(label, selected == key))
            {
                choice = option;
                fusion.Stop("");
            }
        }
        ImGui.EndCombo();
    }
}
