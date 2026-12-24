using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace EventRoster;

public sealed partial class Plugin
{
    private int race = -1, tribe = -1, sex = -1;
    private string team = "", search = "";
    private long copiedUntil;

    private string exportStatus = "";

    private void ExportExcel()
    {
        try
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (folder.Length == 0) throw new IOException("无法定位文档目录");
            var dir = Directory.CreateDirectory(Path.Combine(folder, "活动车点名册"));
            var path = Path.Combine(dir.FullName, $"点名册-{DateTime.Now:yyyyMMdd-HHmmss-fff}.xlsx");
            using var buffer = new MemoryStream();
            ExcelExport.Write(buffer, entries, roster.AcceptInferred);
            File.WriteAllBytes(path, buffer.ToArray());
            exportStatus = $"已保存到 {path}";
        }
        catch (Exception ex) { exportStatus = $"导出失败，{ex.Message}"; }
    }
    private static float Unit => ImGui.GetFontSize();

    private void Draw()
    {
        if (!open) return;
        ImGui.SetNextWindowSize(new Vector2(57, 36) * Unit, ImGuiCond.FirstUseEver);
        var visible = ImGui.Begin("活动车点名册###EventRoster", ref open);
        try
        {
            if (!visible) return;
            ImGui.BeginDisabled(loadFailed);
            if (ImGui.Button(roster.Collecting ? "停止采集" : "开始采集"))
                SetCollecting(!roster.Collecting);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(Unit * 11);
            ImGui.SliderInt("半径", ref roster.Radius, 1, 150, "%d m");
            if (ImGui.IsItemDeactivatedAfterEdit()) SaveActivity();
            ImGui.SameLine();
            if (ImGui.Checkbox("含自己", ref roster.IncludeSelf)) Refresh();
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("清空本车")) confirmClear = true;
            if (confirmClear)
            {
                ImGui.TextWrapped("停止采集并清空全部名单、累计次数、锁定小队和手动调整？已导出的文件会保留。");
                if (ImGui.Button("确认清空并关闭")) { ClearActivity(); return; }
                ImGui.SameLine();
                if (ImGui.Button("取消")) confirmClear = false;
            }
            if (persistenceError != "") ImGui.TextWrapped(persistenceError);
            if (loadFailed) return;
            ImGui.TextUnformatted(!roster.Collecting ? "已停止采集 · 名单和进度已保留，可筛选或导出" :
                client.IsPvP ? "后台采集已开启 · 离开 PvP 区域后自动继续" :
                objects.LocalPlayer == null ? "后台采集已开启 · 等待角色加载" :
                "后台采集中 · 关闭窗口后仍会继续，点“停止采集”冻结名单");
            if (roster.Collecting && !partyEffects.Available)
                ImGui.TextDisabled("技能监听不可用 · 仅直读及部分增益状态推测");
            ImGui.Separator();
            ImGui.BeginDisabled(!entries.Any(e => !e.Excluded));
            if (ImGui.Button("导出全部入选到 Excel")) ExportExcel();
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(roster.Collecting);
            if (ImGui.Checkbox("导出锁定队伍（停止后可改）", ref roster.AcceptInferred)) SaveActivity();
            ImGui.EndDisabled();
            if (exportStatus.Length > 0) ImGui.TextWrapped(exportStatus);
            ImGui.Separator();
            Filter("种族", Roster.Races, ref race);
            if (race > 0 && tribe > 0 && (tribe + 1) / 2 != race) tribe = -1;
            ImGui.SameLine();
            FilterTribe(race, ref tribe);
            ImGui.SameLine();
            Filter("性别", Roster.Sexes, ref sex);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(Unit * 7);
            if (ImGui.BeginCombo("小队", team == "" ? "全部" : team))
            {
                if (ImGui.Selectable("全部", team == "")) team = "";
                foreach (var t in entries.Select(e => e.Team).Distinct())
                    if (ImGui.Selectable(t, team == t)) team = t;
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            if (ImGui.Button("重置筛选")) { race = tribe = sex = -1; search = team = ""; }

            ImGui.SetNextItemWidth(11 * Unit);
            ImGui.InputTextWithHint("##search", "角色或原服", ref search, 80);
            var shown = entries.Where(e => e.Matches(race, sex, team, search, tribe)).ToArray();
            var pool = shown.Where(e => !e.Excluded).ToArray();
            ImGui.SameLine();
            ImGui.BeginDisabled(pool.Length == 0);
            if (ImGui.Button("复制候选表格"))
            {
                ImGui.SetClipboardText(Roster.Export(pool));
                copiedUntil = Environment.TickCount64 + 2000;
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextUnformatted($"候选 {pool.Length} / 已采集 {entries.Length}  ·  共排除 {entries.Count(e => e.Excluded)}");
            if (Environment.TickCount64 < copiedUntil) ImGui.TextUnformatted("已复制，可粘贴到 Excel");
            ImGui.TextWrapped("候选分队  " + string.Join("   ", pool.GroupBy(e => e.Team).Select(g => $"{g.Key} ({g.Count()})")));
            if (ImGui.CollapsingHeader("候选种族 × 性别", ImGuiTreeNodeFlags.DefaultOpen))
            {
                if (ImGui.BeginTable("summary", 5, ImGuiTableFlags.RowBg))
                {
                    foreach (var h in new[] { "种族", "男", "女", "未知", "合计" }) ImGui.TableSetupColumn(h);
                    ImGui.TableHeadersRow();
                    foreach (var g in pool.GroupBy(e => e.Player.Race).OrderBy(g => g.Key))
                    {
                        Cell(Roster.Races[g.Key]);
                        for (int i = 0; i < 3; i++) Cell(g.Count(e => e.Player.Sex == i).ToString());
                        Cell(g.Count().ToString());
                    }
                    ImGui.EndTable();
                }
            }
            DrawRows(shown);
        }
        finally
        {
            ImGui.End();
            if (!open) confirmClear = false;
        }
    }

    private static void Cell(string value)
    {
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(value);
    }

    private static void Filter(string title, string[] options, ref int selected)
    {
        ImGui.SetNextItemWidth(Unit * 7);
        if (!ImGui.BeginCombo(title, selected == -1 ? "全部" : options[selected])) return;
        for (int i = -1; i < options.Length; i++)
            if (ImGui.Selectable(i < 0 ? "全部" : options[i], selected == i)) selected = i;
        ImGui.EndCombo();
    }

    private static void FilterTribe(int race, ref int selected)
    {
        ImGui.SetNextItemWidth(Unit * 7);
        if (!ImGui.BeginCombo("部族", selected == -1 ? "全部" : Roster.TribeName(selected))) return;
        if (ImGui.Selectable("全部", selected == -1)) selected = -1;
        if (race is >= 1 and <= 8)
        {
            for (int i = race * 2 - 1; i <= race * 2; i++)
                if (ImGui.Selectable(Roster.Tribes[i], selected == i)) selected = i;
            if (ImGui.Selectable(Roster.Tribes[0], selected == 0)) selected = 0;
        }
        else
        {
            for (int i = 0; i < Roster.Tribes.Length; i++)
                if (ImGui.Selectable(Roster.Tribes[i], selected == i)) selected = i;
        }
        ImGui.EndCombo();
    }

    private void DrawRows(Entry[] shown)
    {
        if (!ImGui.BeginTable("players", 9, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var (title, width) in new[] { ("入选",3), ("角色@原服",14), ("种族",7), ("部族",6), ("性别",3), ("小队",8), ("依据",10), ("疾跑",4), ("距离",4) })
            ImGui.TableSetupColumn(title, ImGuiTableColumnFlags.WidthStretch, width);
        ImGui.TableHeadersRow();
        foreach (var e in shown)
        {
            var p = e.Player;
            ImGui.PushID(p.Key);
            ImGui.TableNextColumn();
            bool included = !e.Excluded;
            if (ImGui.Checkbox("##include", ref included))
            {
                if (included) roster.Excluded.Remove(p.Key);
                else roster.Excluded.Add(p.Key);
                Refresh();
            }
            Cell(p.Key);
            Cell(Roster.Races[p.Race]);
            Cell(Roster.TribeName(p.Tribe));
            Cell(Roster.Sexes[p.Sex]);
            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##team", e.Team))
            {
                if (ImGui.Selectable("恢复自动")) { roster.Manual.Remove(p.Key); Refresh(); }
                if (!roster.Collecting)
                {
                    foreach (var label in entries.Where(row => row.Inferred || row.Source == "直读")
                                 .Select(row => row.Team).Distinct())
                    {
                        if (ImGui.Selectable(label, label == e.Team))
                        {
                            roster.Manual[p.Key] = label;
                            Refresh();
                        }
                    }
                }
                for (int i = 1; i <= 24; i++)
                {
                    string label = $"第 {i:D2} 队";
                    if (ImGui.Selectable(label, label == e.Team)) { roster.Manual[p.Key] = label; Refresh(); }
                }
                ImGui.EndCombo();
            }
            Cell(e.Inferred ? $"{e.Source} {e.SharedCasts}次" : e.Source);
            Cell(e.Sprints.ToString());
            Cell(e.Visible ? $"{p.Distance:F1}" : "离视野");
            ImGui.PopID();
        }
        ImGui.EndTable();
    }
}

