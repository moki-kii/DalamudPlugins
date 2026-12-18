// 简体中文界面修改，2026-12-18。
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace NewFolder3;

internal static class MapNotice
{
    internal static void Draw()
    {
        ImGui.Spacing();
        bool enabled = false;
        ImGui.BeginDisabled();
        ImGui.Checkbox("##fsdDetailedMap", ref enabled);
        ImGui.EndDisabled();
        bool hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        ImGui.SameLine();
        ImGui.TextColored(new Vector4(1f, 0.32f, 0.32f, 1f), "使用详细地图  (?)");
        if (hovered || ImGui.IsItemHovered())
            ImGui.SetTooltip("当前版本未提供详细地图服务，仍可正常搜索宝藏。");
    }
}
