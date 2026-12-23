using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

internal static unsafe class InventoryButton
{
    public static bool Draw(AtkUnitBase* bag, bool pick, string label, Action? tooltip = null)
    {
        var viewport = ImGui.GetMainViewport();
        var origin = viewport.Pos + new Vector2(bag->X, bag->Y);
        var width = bag->GetScaledWidth(true);
        float scale = Math.Clamp(bag->Scale, .5f, 3f);
        float font = ImGui.GetFontSize();
        float zoom = Math.Clamp(15 * scale / font, 1f, 1.25f);
        var text = ImGui.CalcTextSize(label) * zoom;
        var size = new Vector2(MathF.Ceiling(text.X + 2 * font), MathF.Ceiling(Math.Max(text.Y + 8, 26 * scale)));
        float pickWidth = MathF.Ceiling(ImGui.CalcTextSize("框选").X * zoom + 2 * font);
        var pos = InventoryLayout.Position(pick, origin, width, scale, size, pickWidth, viewport.Pos, viewport.Size);
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.Zero);
        bool draw = ImGui.Begin(pick ? "###BagBatchPick" : "###AutoInspectBoxHint", ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoDocking);
        ImGui.PopStyleVar(2);
        try
        {
            if (!draw) return false;
            ImGui.SetWindowFontScale(zoom);
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, size.Y * .26f);
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(.13f, .08f, .02f, 1));
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(1, .78f, .31f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(1, .9f, .56f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.91f, .63f, .19f, 1));
            bool clicked = ImGui.Button(label, size);
            ImGui.PopStyleColor(4);
            ImGui.PopStyleVar();
            ImGui.SetWindowFontScale(1f);
            if (tooltip != null && ImGui.IsItemHovered()) tooltip();
            return clicked;
        }
        finally { ImGui.End(); }
    }
}
