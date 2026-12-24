using System.IO.Compression;
using System.Xml.Linq;

namespace EventRoster;

internal static class ExcelExport
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static int Number(string team) =>
        int.TryParse(new string(team.Where(char.IsAsciiDigit).ToArray()), out var n) ? n : 0;

    internal static void Write(Stream output, IEnumerable<Entry> entries, bool acceptInferred)
    {
        var included = entries.Where(e => !e.Excluded).OrderBy(e => e.Player.Key, StringComparer.Ordinal).ToArray();
        bool Assigned(Entry e) => e.Team != Roster.Unknown && (acceptInferred || !e.Inferred);
        var assigned = included.Where(Assigned).ToArray();
        var pending = included.Where(e => !Assigned(e)).ToArray();

        var teams = assigned.Select(e => e.Team).Distinct().ToArray();
        var ids = teams.Where(t => t.StartsWith("第 ")).ToDictionary(t => t, Number);
        int next = 1;
        foreach (var t in teams.Except(ids.Keys).OrderBy(t => t == "本队" ? 0 : t.StartsWith("友队") ? 1 : 2).ThenBy(Number))
        {
            while (ids.ContainsValue(next)) next++;
            ids[t] = next++;
        }
        var ordered = assigned.OrderBy(e => ids[e.Team]).ToArray();
        var details = new List<string[]> { new[] {"小队队号","队员 ID","区服","种族","部族","性别","分队依据","疾跑次数","","小队待确认"} };
        string Label(Entry e) => Assigned(e) ? $"第 {ids[e.Team]:D2} 队" : "（未确认）";
        var columns = (from race in Roster.Races.Skip(1)
                       from sex in Roster.Sexes.Take(2)
                       select new List<string> { $"{race} {sex}" }).ToArray();
        var tribeColumns = (from tribe in Enumerable.Range(1, 16)
                            from sex in Roster.Sexes.Take(2)
                            select new List<string> { $"{Roster.Races[(tribe + 1) / 2]}·{Roster.Tribes[tribe]} {sex}" }).ToArray();
        var leftRows = new List<Entry?>();
        int? lastTeamId = null;
        foreach (var e in ordered)
        {
            int id = ids[e.Team];
            if (lastTeamId != null && lastTeamId != id) leftRows.Add(null);
            leftRows.Add(e);
            lastTeamId = id;
        }
        for (int i = 0; i < Math.Max(leftRows.Count, pending.Length); i++)
        {
            var row = new string[10];
            if (i < leftRows.Count && leftRows[i] is { } left)
            {
                var p = left.Player;
                var parts = p.Key.Split('@', 2);
                row[0] = Label(left);
                row[1] = parts[0];
                row[2] = parts.ElementAtOrDefault(1) ?? "";
                row[3] = Roster.Races[p.Race];
                row[4] = Roster.TribeName(p.Tribe);
                row[5] = Roster.Sexes[p.Sex];
                row[6] = left.Inferred ? left.Source : left.Source == "手动" ? "手动" : left.Team;
                row[7] = left.Sprints.ToString();
            }
            if (i < pending.Length)
            {
                var e = pending[i];
                var p = e.Player;
                var raceText = p.Tribe is >= 1 and <= 16
                    ? $"{Roster.Races[p.Race]}·{Roster.TribeName(p.Tribe)}"
                    : Roster.Races[p.Race];
                row[9] = $"{p.Key}  {raceText} {Roster.Sexes[p.Sex]}  疾跑 {e.Sprints}次  ({(e.Inferred ? e.Team : e.Source)})";
            }
            details.Add(row);
        }
        foreach (var e in ordered.Concat(pending))
        {
            var p = e.Player;
            if (p.Race > 0 && p.Sex < 2)
                columns[(p.Race - 1) * 2 + p.Sex].Add($"{Label(e)}  {p.Key}");
            if (p.Tribe is >= 1 and <= 16 && p.Sex < 2)
                tribeColumns[(p.Tribe - 1) * 2 + p.Sex].Add($"{Label(e)}  {p.Key}");
        }
        var categories = Enumerable.Range(0, columns.Max(c => c.Count))
            .Select(i => columns.Select(c => c.ElementAtOrDefault(i) ?? "").ToArray()).ToList();
        var tribeCategories = Enumerable.Range(0, tribeColumns.Max(c => c.Count))
            .Select(i => tribeColumns.Select(c => c.ElementAtOrDefault(i) ?? "").ToArray()).ToList();

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
        void Add(string path, XElement xml)
        {
            using var stream = zip.CreateEntry(path).Open();
            xml.Save(stream, SaveOptions.DisableFormatting);
        }
        XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
        XElement Part(string path, string type) => new(types+"Override", new XAttribute("PartName", "/xl/"+path),
            new XAttribute("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{type}+xml"));
        Add("[Content_Types].xml", new XElement(types+"Types",
            new XElement(types+"Default", new XAttribute("Extension","rels"), new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
            Part("workbook.xml","sheet.main"), Part("styles.xml","styles"),
            Part("worksheets/sheet1.xml","worksheet"), Part("worksheets/sheet2.xml","worksheet"),
            Part("worksheets/sheet3.xml","worksheet")));
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XElement Link(int id, string kind, string path) => new(rel+"Relationship",new XAttribute("Id",$"rId{id}"),
            new XAttribute("Type",$"{R}/{kind}"), new XAttribute("Target",path));
        Add("_rels/.rels", new XElement(rel+"Relationships",Link(1,"officeDocument","xl/workbook.xml")));
        Add("xl/_rels/workbook.xml.rels", new XElement(rel+"Relationships",
            Link(1,"worksheet","worksheets/sheet1.xml"),Link(2,"worksheet","worksheets/sheet2.xml"),
            Link(3,"worksheet","worksheets/sheet3.xml"),Link(4,"styles","styles.xml")));
        Add("xl/workbook.xml", new XElement(S+"workbook", new XAttribute(XNamespace.Xmlns+"r", R),
            new XElement(S+"sheets",new[]{"小队明细","种族性别","部族性别"}.Select((name,i) => new XElement(S+"sheet",
                new XAttribute("name",name),new XAttribute("sheetId",i+1),new XAttribute(R+"id",$"rId{i+1}"))))));
        Add("xl/styles.xml", XElement.Parse($"""
            <styleSheet xmlns="{S}">
              <fonts count="2"><font><sz val="10"/><name val="Helvetica Neue"/></font><font><b/><sz val="10"/><name val="Helvetica Neue"/></font></fonts>
              <fills count="4"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
                <fill><patternFill patternType="solid"><fgColor rgb="FFD6EDEF"/></patternFill></fill>
                <fill><patternFill patternType="solid"><fgColor rgb="FFFFE6B5"/></patternFill></fill></fills>
              <borders count="1"><border/></borders>
              <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
              <cellXfs count="3">
                <xf xfId="0" fontId="0" fillId="0" borderId="0" applyAlignment="1"><alignment vertical="center"/></xf>
                <xf xfId="0" fontId="1" fillId="2" borderId="0" applyFill="1" applyFont="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
                <xf xfId="0" fontId="1" fillId="3" borderId="0" applyFill="1" applyFont="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
              </cellXfs>
              <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """));
        Add("xl/worksheets/sheet1.xml", Sheet(details,[16,28,21,17,15,11,17,12,3,84],9,7));
        Add("xl/worksheets/sheet2.xml", Sheet(categories,Enumerable.Repeat(48,16).ToArray()));
        Add("xl/worksheets/sheet3.xml", Sheet(tribeCategories,Enumerable.Repeat(48,32).ToArray()));
    }

    private static string ColName(int index)
    {
        string name = "";
        for (int n = index + 1; n > 0; n = (n - 1) / 26)
            name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    private static XElement Sheet(List<string[]> rows, int[] widths, int pendingCol = -1, int numericCol = -1) => new(S+"worksheet",
        new XElement(S+"sheetViews", new XElement(S+"sheetView",new XAttribute("workbookViewId",0),
            new XElement(S+"pane",new XAttribute("ySplit",1),new XAttribute("topLeftCell","A2"),
                new XAttribute("activePane","bottomLeft"),new XAttribute("state","frozen")))),
        new XElement(S+"cols",widths.Select((w,i) => new XElement(S+"col",new XAttribute("min",i+1),
            new XAttribute("max",i+1),new XAttribute("width",w),new XAttribute("customWidth",1)))),
        new XElement(S+"sheetData", rows.Select((row,i) => new XElement(S+"row",new XAttribute("r",i+1),
            new XAttribute("ht",i == 0 ? 24 : 19),new XAttribute("customHeight",1),
            row.Select((v,j) => string.IsNullOrEmpty(v) ? null :
                i != 0 && j == numericCol && int.TryParse(v, out _)
                    ? new XElement(S+"c", new XAttribute("r",$"{ColName(j)}{i+1}"), new XAttribute("s",0), new XElement(S+"v",v))
                    : new XElement(S+"c",
                        new XAttribute("r",$"{ColName(j)}{i+1}"),new XAttribute("t","inlineStr"),
                        new XAttribute("s",i != 0 ? 0 : j == pendingCol ? 2 : 1),
                        new XElement(S+"is",new XElement(S+"t",v))))))));
}
