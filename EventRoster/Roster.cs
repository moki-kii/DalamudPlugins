namespace EventRoster;

[Flags]
internal enum Evidence { None = 0, Heal = 1, Buff = 2 }

internal record Player(uint Id, string Key, int Race, int Sex, float Distance, string Direct = "", int Tribe = 0);
internal record Entry(Player Player, string Team, string Source, bool Excluded)
{
    internal bool Visible { get; init; }
    internal int SharedCasts { get; init; }
    internal int Sprints { get; init; }
    internal bool Inferred => Source is "群疗" or "增益" or "群疗+增益";
    internal bool Matches(int race, int sex, string team, string search, int tribe = -1) =>
        (race < 0 || race == Player.Race) && (tribe < 0 || tribe == Player.Tribe) && (sex < 0 || sex == Player.Sex) &&
        (team == "" || team == Team) && Player.Key.Contains(search, StringComparison.OrdinalIgnoreCase);
}

internal sealed class Roster
{
    internal static readonly string[] Races = ["未知", "人族", "精灵族", "拉拉菲尔族", "猫魅族", "鲁加族", "敖龙族", "硌狮族", "维埃拉族"];
    internal static readonly string[] Tribes = [
        "未知",
        "中原之民", "高地之民",
        "森林之民", "黑影之民",
        "平原之民", "沙漠之民",
        "逐日之民", "护月之民",
        "北洋之民", "红焰之民",
        "晨曦之民", "暮晖之民",
        "掠日之民", "迷踪之民",
        "密林之民", "山林之民"
    ];
    internal static string TribeName(int tribe) => tribe is >= 1 and <= 16 ? Tribes[tribe] : Tribes[0];
    internal static readonly string[] Sexes = ["男", "女", "未知"];
    internal readonly Dictionary<string,string> Manual = [];
    internal readonly HashSet<string> Excluded = [];
    internal const int Required = 5;
    internal const uint SprintAction = 3;
    internal const ushort SprintStatus = 50;
    private const long DedupWindow = 90_000;
    private const long SprintStatusDedupWindow = 25_000;
    private const long SprintPacketMergeWindow = 3_000;
    private sealed record SprintRecord(uint Sequence, long At, bool FromPacket);
    private sealed record Cast(string Caster, uint Action, uint Sequence, ushort Status, long At)
    {
        // Preserve insertion order for late packets that add new targets.
        internal List<string> Members { get; } = [Caster];
        internal void Add(string name)
        {
            if (!Members.Contains(name)) Members.Add(name);
        }
        internal int CountedMembers;
        internal Evidence Kind;
    }
    private readonly List<Cast> casts = [];
    private readonly Dictionary<string,Player> history = [];
    private readonly Dictionary<(string A,string B), Pair> totals = [];
    private readonly Dictionary<string,int> numbers = [];
    private readonly Dictionary<string,int> sprints = [];
    private readonly Dictionary<string,SprintRecord> recentSprints = [];
    private sealed record Pair(string A, string B, int Count, Evidence Kind);
    private sealed record Snapshot(Player[] Players, Pair[] Totals, Dictionary<string,int> Locks,
        Dictionary<string,string> Overrides, HashSet<string> Exclusions, bool IncludeSelf,
        string Self, int Radius, bool AcceptInferred, string[] ActiveStatuses, bool Collecting = false,
        Dictionary<string,int>? Sprints = null, string[]? ActiveSprintStatuses = null);
    internal bool IncludeSelf = true, AcceptInferred = true;
    internal bool Collecting { get; private set; }
    private long nextScan;
    internal void SetCollecting(bool enabled)
    {
        Collecting = enabled;
        nextScan = 0;
        Dirty = true;
    }

    internal bool TryBeginScan(long now)
    {
        if (!Collecting || now < nextScan) return false;
        nextScan = now + 750;
        return true;
    }
    internal string Self = "";
    internal int Radius = 40;
    internal bool Dirty { get; private set; }
    private HashSet<string> activeKeys = [];
    private HashSet<string> activeSprintKeys = [];
    private int serial;
    internal const string Unknown = "待确认";

    internal static bool IsPartyHeal(uint action) => action is
        124 or 133 or 16534 or 37010 or
        186 or 3583 or 37013 or
        3600 or 3601 or 37030 or
        24286 or 24292 or 24299 or 37034 or
        12992 or 37016 or 23272 or 41639; // 文理愈疗、降临之章、天使的点心、天之恩典

    // Only use a status when its applying action is also party restricted.
    internal static ushort PartyStatus(uint action) => action switch
    {
        13002 => 1651, // 优雷卡 文理醒神
        114 => 2217, 116 => 2218, 3559 => 2216, // 诗人三首战歌
        7385 => 1176, 34686 => 3687, // 武装戍卫、油性坦培拉涂层
        3585 or 37016 => 297, 188 => 299, 3569 => 1912, // 展开战术、降临之章、野战治疗阵、庇护所
        3613 => 1206, 16557 => 1890, 25874 => 2718, 37031 => 3896, // 占星
        24311 => 2613, 37035 => 3899, // 泛输血、智慧之爱
        18304 => 2114, 23272 => 2495, // 青魔
        22355 => 2443, 22356 => 2444, 23918 => 2335, 23920 => 2342, // 博兹雅
        41607 => 4246, 41608 => 4247, 41609 => 4244, 41610 => 4249, // 辅助吟游诗人
        41614 => 4280, 41615 => 4253, 41616 => 4254, 41617 => 4255,
        41618 => 4256, 41639 => 4270, 49082 => 5320, 49088 => 5321,
        7557 => 1199, // 速行
        3540 => 727, 7388 => 1457, 16471 => 1894, 16160 => 1839, // 坦克群盾、减伤
        65 => 102, 7396 => 1185, 3557 => 786, 24405 => 2599, // 真言、义结金兰、战斗连祷、神秘环
        118 => 141, 7405 => 1934, 7408 => 1202, 25785 => 2964, // 吟游诗人
        16889 => 1951, 16012 => 1826, 25789 => 2697, // 策动、防守之桑巴、即兴表演结束
        16193 or 16194 or 16195 or 16196 or 33215 or 33216 or 33217 or 33218 => 1822,
        7520 => 1297, 25857 => 2707, 25801 => 2703, 34675 => 3685, // 魔法远程
        7433 => 1219, 37011 => 3903, 16536 => 1873, // 白魔
        25868 => 2711, 37014 => 3885, 16552 => 1878, // 学者、占星
        24288 => 2617, 24298 => 2618, 24302 => 2620, 24310 => 3003, // 贤者
        // Group heals may also apply a shield or regeneration at full HP.
        133 => 150, 37010 => 3880, 186 or 37013 => 297,
        3601 => 836, 37030 => 3894, 24292 or 37034 => 2609,
        _ => 0
    };

    internal static Evidence Classify(uint action, byte type, byte flags, ushort value)
    {
        if ((flags & 0x80) != 0) return Evidence.None;
        if (type == 4 && IsPartyHeal(action)) return Evidence.Heal;
        if (type != 14 || value == 0) return Evidence.None;
        if (value == PartyStatus(action)) return Evidence.Buff;
        return (action, value) switch
        {
            (3613, 956) or (25868, 2712) or (24311, 2643) or (24310, 3365) or
            (7388, 2108) or (24302, 2621) or (24298, 2938) or (23920, 2343) => Evidence.Buff,
            _ => Evidence.None
        };
    }

    // Some party auras arrive separately from the cast. Never accept a shared
    // status such as Galvanize here: a single-target cast can also apply it.

    internal static bool IsSprintEffect(byte type, ushort value) => type is 14 or 15 && value == SprintStatus;

    private HashSet<(uint Caster, uint Target, uint Status)> observed = [];
    private readonly HashSet<uint> observedSprintActors = [];

    internal void TrackSprintStatus(uint actor)
    {
        if (actor is not (0 or 0xE0000000)) observedSprintActors.Add(actor);
    }

    internal void ObserveSprint(string key, uint sequence, long now)
    {
        if (recentSprints.TryGetValue(key, out var last))
        {
            if (last.FromPacket &&
                (sequence != 0 ? last.Sequence == sequence && now - last.At < DedupWindow : now - last.At < 500))
                return;
            if (!last.FromPacket && Math.Abs(now - last.At) <= SprintPacketMergeWindow)
            {
                recentSprints[key] = new(sequence, now, true);
                return;
            }
        }
        sprints[key] = sprints.GetValueOrDefault(key) + 1;
        recentSprints[key] = new(sequence, now, true);
        Dirty = true;
    }

    internal void TrackStatus(uint caster, uint target, uint status)
    {
        if (caster == target || caster is 0 or 0xE0000000) return;
        if (status is 1651 or 1199 or 2216 or 2217 or 2218 or 1176 or 299 or 1912
            or 956 or 1206 or 1873 or 3885 or 2613 or 2643 or 3899 or 1890 or 2718
            or 3896 or 3687 or 2443 or 2444 or 4246 or 4247 or 4249 or 4253 or 4254
            or 4255 or 4256 or 4280 or 4270)
            observed.Add((caster,target,status));
    }

    internal void CollectStatuses(Dictionary<uint,string> names, long now)
    {
        observed.RemoveWhere(hit => !names.ContainsKey(hit.Caster) || !names.ContainsKey(hit.Target));
        var currentKeys = new HashSet<string>();
        foreach (var hit in observed)
        {

            var caster = names[hit.Caster];
            var target = names[hit.Target];
            var key = $"{caster}|{target}|{hit.Status}";
            currentKeys.Add(key);
            if (activeKeys.Contains(key)) continue;
            // A single action can apply multiple statuses (e.g. Panhaima).
            ushort status = hit.Status switch { 956 => 1206, 2643 => 2613, _ => (ushort)hit.Status };
            var recent = casts.LastOrDefault(c => c.Caster == caster && c.Status == status &&
                (now - c.At <= 3000 || c.Members.Contains(target) && now - c.At < DedupWindow));
            if (recent == null)
            {
                recent = new Cast(caster, 0, 0, status, now);
                casts.Add(recent);
            }
            recent.Kind |= Evidence.Buff;
            recent.Add(target);
        }
        if (!currentKeys.SetEquals(activeKeys)) Dirty = true;
        activeKeys = currentKeys;
        observed.Clear();
        var currentSprintKeys = new HashSet<string>();
        foreach (var actor in observedSprintActors)
        {
            if (!names.TryGetValue(actor, out var key)) continue;
            currentSprintKeys.Add(key);
            if (activeSprintKeys.Contains(key)) continue;
            if (recentSprints.TryGetValue(key, out var last) && now - last.At < SprintStatusDedupWindow) continue;
            sprints[key] = sprints.GetValueOrDefault(key) + 1;
            recentSprints[key] = new(0, now, false);
            Dirty = true;
        }
        if (!currentSprintKeys.SetEquals(activeSprintKeys)) Dirty = true;
        activeSprintKeys = currentSprintKeys;
        observedSprintActors.Clear();
    }

    // All targets of one action share its sequence. Coalesce packets with no
    // sequence in a short window, and reconcile a status seen before the packet.
    internal void ObserveCast(string caster, uint action, uint sequence, long now,
        IEnumerable<string> targets, Evidence kind)
    {
        if (kind == Evidence.None) return;
        var status = PartyStatus(action);
        var cast = casts.LastOrDefault(c => c.Caster == caster && c.Action == action &&
            c.Sequence == sequence && now - c.At < (sequence == 0 ? 500 : DedupWindow));
        if (cast == null)
        {
            cast = new Cast(caster, action, sequence, status, now);
            casts.Add(cast);
        }
        if (status != 0)
        {
            var fallback = casts.LastOrDefault(c => c.Action == 0 && c.Caster == caster &&
                c.Status == status && Math.Abs(now - c.At) <= 1500);
            if (fallback != null)
            {
                if (cast.CountedMembers == 0)
                {
                    cast.Members.Clear();
                    cast.Members.AddRange(fallback.Members);
                    cast.CountedMembers = fallback.CountedMembers;
                }
                else foreach (var name in fallback.Members) cast.Add(name);
                cast.Kind |= fallback.Kind;
                casts.Remove(fallback);
            }
        }
        foreach (var name in targets) cast.Add(name);
        cast.Kind |= kind;
    }

    internal void Clear()
    {
        // Keep the active status baseline so a lingering buff cannot count again.
        casts.Clear();
        observed.Clear();
        observedSprintActors.Clear();
        sprints.Clear();
        recentSprints.Clear();
        totals.Clear();
        history.Clear();
        numbers.Clear();
        Manual.Clear();
        Excluded.Clear();
        serial = 0;
        SetCollecting(false);
        AcceptInferred = true;
        Self = "";
        Dirty = true;
    }

    internal void Save(string path)
    {
        var data = new Snapshot(history.Values.ToArray(), totals.Values.ToArray(), numbers,
            Manual, Excluded, IncludeSelf, Self, Radius, AcceptInferred,
            history.Count == 0 ? [] : activeKeys.ToArray(), Collecting,
            history.Count == 0 ? [] : new Dictionary<string,int>(sprints),
            history.Count == 0 ? [] : activeSprintKeys.ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(data));
        File.Move(temp, path, true);
        Dirty = false;
    }

    internal static Roster Load(string path)
    {
        if (!File.Exists(path)) return new();
        var data = System.Text.Json.JsonSerializer.Deserialize<Snapshot>(File.ReadAllBytes(path))
            ?? throw new InvalidDataException("名单为空");
        var roster = new Roster { Collecting = data.Collecting, IncludeSelf = data.IncludeSelf, Self = data.Self,
            Radius = data.Radius, AcceptInferred = data.AcceptInferred, activeKeys = [..data.ActiveStatuses] };
        foreach (var p in data.Players) roster.history.Add(p.Key,p);
        foreach (var pair in data.Totals) roster.totals.Add((pair.A,pair.B),pair);
        foreach (var (key,id) in data.Locks) roster.numbers.Add(key,id);
        roster.serial = roster.numbers.Values.DefaultIfEmpty().Max();
        foreach (var (key,label) in data.Overrides) roster.Manual.Add(key,label);
        roster.Excluded.UnionWith(data.Exclusions);
        if (data.Sprints != null)
            foreach (var (key, count) in data.Sprints)
                if (count > 0) roster.sprints[key] = count;
        if (data.ActiveSprintStatuses != null)
            roster.activeSprintKeys = [..data.ActiveSprintStatuses];
        return roster;
    }

    private void Accumulate(long now)
    {
        // Only the packet deduplication cache ages out. Totals and locks never do.
        foreach (var cast in casts)
        {
            if (cast.CountedMembers == cast.Members.Count) continue;
            var members = cast.Members;
            for (int i = cast.CountedMembers; i < members.Count; i++)
            for (int j = 0; j < i; j++)
            {
                var (a,b) = string.CompareOrdinal(members[i],members[j]) < 0
                    ? (members[i],members[j]) : (members[j],members[i]);
                if (!history.TryGetValue(a,out var x) || !history.TryGetValue(b,out var y) ||
                    x.Direct != "" || y.Direct != "") continue;
                var previous = totals.GetValueOrDefault((a,b));
                if (previous?.Count >= Required) continue;
                totals[(a,b)] = new(a,b,(previous?.Count ?? 0)+1,(previous?.Kind ?? Evidence.None) | cast.Kind);
                Dirty = true;
            }
            cast.CountedMembers = members.Count;
        }
        casts.RemoveAll(c => now - c.At >= DedupWindow);
    }

    internal Entry[] Resolve(IEnumerable<Player> players, long now)
    {
        var visible = new HashSet<string>();
        foreach (var p in players)
        {
            visible.Add(p.Key);
            var saved = history.GetValueOrDefault(p.Key);
            var direct = numbers.ContainsKey(p.Key) ? "" :
                saved is { Direct.Length: > 0 } ? saved.Direct : p.Direct;
            var updated = p with { Direct = direct,
                Race = p.Race == 0 && saved != null ? saved.Race : p.Race,
                Tribe = p.Tribe == 0 && saved != null ? saved.Tribe : p.Tribe,
                Sex = p.Sex == 2 && saved != null ? saved.Sex : p.Sex };
            if (saved == null || saved.Direct != direct || saved.Race != updated.Race ||
                saved.Tribe != updated.Tribe || saved.Sex != updated.Sex)
                Dirty = true;
            history[p.Key] = updated;
        }
        Accumulate(now);
        var graph = history.Keys.ToDictionary(k => k, _ => new List<string>());
        var progress = history.Keys.ToDictionary(k => k, _ => 0);
        var evidence = history.Keys.ToDictionary(k => k, _ => Evidence.None);
        foreach (var (a,b,count,kind) in totals.Values)
        {
            if (history[a].Direct != "" || history[b].Direct != "") continue;
            if (numbers.TryGetValue(a,out var left) && numbers.TryGetValue(b,out var right) && left != right)
                continue;
            progress[a] = Math.Max(progress[a],count);
            progress[b] = Math.Max(progress[b],count);
            if (count < Required) continue;
            evidence[a] |= kind;
            evidence[b] |= kind;
            graph[a].Add(b);
            graph[b].Add(a);
        }

        var visited = new HashSet<string>();
        var conflicts = new HashSet<string>();
        foreach (var key in history.Keys.Order(StringComparer.Ordinal))
        {
            if (!visited.Add(key) || graph[key].Count == 0) continue;
            var group = new List<string> { key };
            for (int i = 0; i < group.Count; i++)
                foreach (var name in graph[group[i]])
                    if (visited.Add(name)) group.Add(name);
            var locks = group.Where(numbers.ContainsKey).Select(k => numbers[k]).Distinct().ToArray();
            if (group.Count > 8 || locks.Length > 1)
            {
                conflicts.UnionWith(group);
                continue;
            }
            int number = locks.Length == 1 ? locks[0] : ++serial;
            foreach (var k in group)
                if (numbers.TryAdd(k,number)) Dirty = true;
        }
        var kinds = numbers.GroupBy(x => x.Value).ToDictionary(g => g.Key,
            g => g.Aggregate(Evidence.None,(all,x) => all | evidence[x.Key]));
        var result = new List<Entry>();
        foreach (var (k,p) in history)
        {
            if (!IncludeSelf && k == Self) continue;
            string label = Unknown;
            string source = conflicts.Contains(k) ? "分队冲突" :
                progress[k] > 0 ? $"共同 {progress[k]}/{Required}" : "无依据";
            if (numbers.TryGetValue(k,out int number))
            {
                label = $"锁定 {number:D2}";
                source = kinds[number] switch
                {
                    Evidence.Heal => "群疗",
                    Evidence.Buff => "增益",
                    _ => "群疗+增益"
                };
            }
            else if (p.Direct != "") { label = p.Direct; source = "直读"; }
            if (Manual.TryGetValue(k,out var team)) { label = team; source = "手动"; }
            result.Add(new(p,label,source,Excluded.Contains(k)) { SharedCasts = progress[k], Sprints = sprints.GetValueOrDefault(k), Visible = visible.Contains(k) });
        }
        return result.OrderBy(e => e.Team).ThenBy(e => e.Player.Key).ToArray();
    }

    internal static string Export(IEnumerable<Entry> entries) =>
        "角色@原服\t种族\t部族\t性别\t小队\t依据\t疾跑次数\t距离(m)\r\n" +
        string.Join("\r\n", entries.Where(e => !e.Excluded).Select(e =>
            $"{e.Player.Key}\t{Races[e.Player.Race]}\t{TribeName(e.Player.Tribe)}\t{Sexes[e.Player.Sex]}\t{e.Team}\t{e.Source}\t{e.Sprints}\t{(e.Visible ? e.Player.Distance.ToString("F1") : "离视野")}"));
}



