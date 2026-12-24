using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using SpeedUp;

internal static class Program
{
    private static int passed;
    private static int failed;

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            passed++;
            Console.WriteLine($"PASS  {name}");
        }
        else
        {
            failed++;
            Console.WriteLine($"FAIL  {name}");
        }
    }

    private static Configuration OldConfig()
    {
        return new Configuration
        {
            Version = 0,
            Enabled = false,
            BoostWithoutKey = true,
            Multiplier = 1.68f,
            Offset = 44727192,
            HotkeyKey = 16,
            PauseNearPlayers = true,
            PlayerCheckRadius = 200f,
            IgnorePartyMembers = true,
            RestoreOnDispose = true,
            Whitelist = null,
        };
    }

    private static int Main()
    {
        // ---------- 默认值与升级 ----------
        var fresh = new Configuration();
        Check(fresh.Version == 1, "新配置 Version=1");
        Check(fresh.LimitOpenWorldSpeed && Math.Abs(fresh.OpenWorldMaxMultiplier - 1.12f) < 1e-5f, "新配置默认开启大世界野外限速 1.12x");
        Check(!fresh.IgnorePartyMembers, "新配置默认不忽略小队队员");
        Check(fresh.Whitelist != null && fresh.Whitelist.Count == 0, "新配置白名单为空列表");
        Check(!ConfigUpgrade.Upgrade(fresh), "新配置无需升级/保存");
        Check(fresh.Version == 1 && !fresh.IgnorePartyMembers, "新配置升级后保持默认");

        var old = OldConfig();
        Check(ConfigUpgrade.Upgrade(old), "旧版配置（Version 0）会升级并请求保存");
        Check(old.Version == 1, "旧配置 Version -> 1");
        Check(!old.IgnorePartyMembers, "旧配置升级后不再忽略小队队员");
        Check(old.Enabled == false && old.BoostWithoutKey && Math.Abs(old.Multiplier - 1.68f) < 1e-5f, "旧配置保留倍率/常驻加速/启用状态");
        Check(old.Offset == 0x2AA7B98 && old.HotkeyKey == 16 && old.PauseNearPlayers && old.PlayerCheckRadius == 200f, "旧配置保留偏移/热键/检测设置");
        Check(old.Whitelist != null && old.Whitelist.Count == 0, "旧配置补空白名单");
        Check(!ConfigUpgrade.Upgrade(old), "升级只执行一次，再次加载不再改动");

        var oldFifty = OldConfig();
        oldFifty.PlayerCheckRadius = 50f;
        Check(ConfigUpgrade.Upgrade(oldFifty) && oldFifty.PlayerCheckRadius == 100f, "旧版 50 米检测半径迁移到 100 米");

        var optedIn = new Configuration { Version = 1, IgnorePartyMembers = true };
        Check(!ConfigUpgrade.Upgrade(optedIn) && optedIn.IgnorePartyMembers, "新版用户主动开启的小队忽略不会被重置");

        // ---------- 数值校正 ----------
        var bad = new Configuration { Multiplier = float.NaN, OpenWorldMaxMultiplier = float.NaN, PlayerCheckRadius = float.NaN, HotkeyKey = 999, Offset = 0x214A218 };
        Check(ConfigUpgrade.Upgrade(bad), "损坏/旧值配置会升级并请求保存");
        Check(bad.Multiplier == 2.0f, "NaN 倍率重置为 2.0");
        Check(Math.Abs(bad.OpenWorldMaxMultiplier - 1.12f) < 1e-5f, "NaN 野外限速上限重置为 1.12");
        Check(bad.PlayerCheckRadius == 100f, "NaN 半径重置为 100");
        Check(bad.HotkeyKey == 16, "越界热键重置为 SHIFT");
        Check(bad.Offset == 0x2AA7B98, "旧 6.4 偏移迁移到 0x2AA7B98");

        var high = new Configuration { Multiplier = 99f, OpenWorldMaxMultiplier = 99f, PlayerCheckRadius = 0f, HotkeyKey = -3 };
        ConfigUpgrade.Upgrade(high);
        Check(high.Multiplier == 2.0f && Math.Abs(high.OpenWorldMaxMultiplier - 1.12f) < 1e-5f && high.PlayerCheckRadius == 100f && high.HotkeyKey == 16, "越界倍率/野外上限/半径/热键被校正");

        var boundaries = new Configuration { Multiplier = 0.1f, OpenWorldMaxMultiplier = 0.1f, PlayerCheckRadius = 1f, HotkeyKey = 0 };
        Check(!ConfigUpgrade.Upgrade(boundaries), "边界值（倍率 0.1、野外上限 0.1、半径 1、热键 0）不被误改");
        boundaries = new Configuration { Multiplier = 10f, OpenWorldMaxMultiplier = 10f, PlayerCheckRadius = 200f, HotkeyKey = 254 };
        Check(!ConfigUpgrade.Upgrade(boundaries), "边界值（倍率 10、野外上限 10、半径 200、热键 254）不被误改");

        // ---------- 地图自动限速策略 ----------
        Check(TerritorySpeedPolicy.IsOpenWorld(1, false), "TerritoryIntendedUse=1 且非 PvP 判定为大世界野外");
        Check(!TerritorySpeedPolicy.IsOpenWorld(1, true), "狼狱停船场（Use=1 且 PvP=true）不按大世界野外处理");
        Check(TerritorySpeedPolicy.IsCity(0) && TerritorySpeedPolicy.IsHousing(13) && TerritorySpeedPolicy.IsHousing(14) &&
              TerritorySpeedPolicy.IsFieldOperation(41) && TerritorySpeedPolicy.IsFieldOperation(48) && TerritorySpeedPolicy.IsFieldOperation(61) &&
              TerritorySpeedPolicy.IsGoldSaucer(23), "主城/住宅区/探索区/金碟分类判定正确");
        Check(!TerritorySpeedPolicy.IsOpenWorld(0, false) && !TerritorySpeedPolicy.IsOpenWorld(3, false) &&
              !TerritorySpeedPolicy.IsOpenWorld(13, false) && !TerritorySpeedPolicy.IsOpenWorld(41, false) &&
              !TerritorySpeedPolicy.IsOpenWorld(null, false), "主城/副本/住宅区/优雷卡/空值不按大世界野外处理");

        var owCfg = new Configuration { Multiplier = 3.0f, LimitOpenWorldSpeed = true, OpenWorldMaxMultiplier = 1.12f };
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 134, 1, false, out var reason, out var owLimited) - 1.12f) < 1e-5f && owLimited && reason == SpeedLimitReason.OpenWorld, "大世界野外且高于上限时压低至 1.12x");
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 159, 3, false, out reason, out owLimited) - 3.0f) < 1e-5f && !owLimited && reason == SpeedLimitReason.None, "非限速地图保持原倍率 3.0x");
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 795, 41, false, out reason, out owLimited) - 3.0f) < 1e-5f && !owLimited && reason == SpeedLimitReason.None, "默认不勾选探索区时优雷卡保持原倍率");

        owCfg.LimitFieldOpSpeed = true;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 795, 41, false, out reason, out owLimited) - 1.12f) < 1e-5f && owLimited && reason == SpeedLimitReason.FieldOperation, "勾选特殊探索区后优雷卡自动限速至 1.12x");
        owCfg.LimitFieldOpSpeed = false;

        owCfg.LimitCitySpeed = true;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 129, 0, false, out reason, out owLimited) - 1.12f) < 1e-5f && owLimited && reason == SpeedLimitReason.City, "勾选主城后自动限速");
        owCfg.LimitCitySpeed = false;

        owCfg.LimitHousingSpeed = true;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 339, 13, false, out reason, out owLimited) - 1.12f) < 1e-5f && owLimited && reason == SpeedLimitReason.Housing, "勾选住宅区后自动限速");
        owCfg.LimitHousingSpeed = false;

        owCfg.LimitGoldSaucerSpeed = true;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 144, 23, false, out reason, out owLimited) - 1.12f) < 1e-5f && owLimited && reason == SpeedLimitReason.GoldSaucer, "勾选金碟后自动限速");
        owCfg.LimitGoldSaucerSpeed = false;

        owCfg.LimitPvpSpeed = true;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 250, 1, true, out reason, out owLimited) - 1.12f) < 1e-5f && owLimited && reason == SpeedLimitReason.Pvp, "勾选 PvP 后狼狱停船场自动限速");
        owCfg.LimitPvpSpeed = false;

        owCfg.CustomLimitedTerritories.Add(new LimitedTerritoryEntry { TerritoryId = 561, Name = "死者宫殿" });
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 561, 31, false, out reason, out owLimited) - 1.12f) < 1e-5f && owLimited && reason == SpeedLimitReason.CustomTerritory, "自选单图勾选后自动限速至 1.12x");
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 562, 31, false, out reason, out owLimited) - 3.0f) < 1e-5f && !owLimited && reason == SpeedLimitReason.None, "未勾选的其他同类型地图不受影响");

        owCfg.Multiplier = 1.10f;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 134, 1, false, out reason, out owLimited) - 1.10f) < 1e-5f && !owLimited && reason == SpeedLimitReason.OpenWorld, "限速地图但原倍率低于上限时不抬高");
        owCfg.Multiplier = 0.5f;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 134, 1, false, out reason, out owLimited) - 0.5f) < 1e-5f && !owLimited, "限速地图减速模式保持 0.5x");
        owCfg.Multiplier = 3.0f;
        owCfg.LimitOpenWorldSpeed = false;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 134, 1, false, out reason, out owLimited) - 3.0f) < 1e-5f && !owLimited, "关闭野外限速开关后恢复原倍率");
        owCfg.LimitOpenWorldSpeed = true;
        owCfg.OpenWorldMaxMultiplier = 1.0f;
        Check(Math.Abs(TerritorySpeedPolicy.ResolveMultiplier(owCfg, 134, 1, false, out reason, out owLimited) - 1.0f) < 1e-5f && owLimited, "限速上限设为 1.0x 时生效倍率为 1.0x");

        // ---------- 自选地图清理 ----------
        var dirtyTerr = new Configuration
        {
            Version = 1,
            CustomLimitedTerritories = new List<LimitedTerritoryEntry>
            {
                null,
                new LimitedTerritoryEntry { TerritoryId = 0, Name = "无效" },
                new LimitedTerritoryEntry { TerritoryId = 795, Name = "" },
                new LimitedTerritoryEntry { TerritoryId = 795, Name = " 优雷卡涌火之地 " },
                new LimitedTerritoryEntry { TerritoryId = 159, Name = null },
            },
        };
        Check(ConfigUpgrade.Upgrade(dirtyTerr) && dirtyTerr.CustomLimitedTerritories.Count == 2 &&
              dirtyTerr.CustomLimitedTerritories[0].TerritoryId == 795 && dirtyTerr.CustomLimitedTerritories[0].Name == "优雷卡涌火之地" &&
              dirtyTerr.CustomLimitedTerritories[1].TerritoryId == 159 && dirtyTerr.CustomLimitedTerritories[1].Name == "", "自选限速地图清理空项、去重并补全地图名");
        Check(!ConfigUpgrade.Upgrade(dirtyTerr), "自选限速地图清理后稳定不再重复保存");

        // ---------- 倍率手动输入解析 ----------
        Check(TerritorySpeedPolicy.TryParseMultiplier("1.12", out var parsedVal) && Math.Abs(parsedVal - 1.12f) < 1e-5f, "输入 1.12 解析正确");
        Check(TerritorySpeedPolicy.TryParseMultiplier(" 1.12x ", out parsedVal) && Math.Abs(parsedVal - 1.12f) < 1e-5f, "输入带空格和 x 后缀解析正确");
        Check(TerritorySpeedPolicy.TryParseMultiplier("0.01", out parsedVal) && Math.Abs(parsedVal - 0.1f) < 1e-5f, "过小输入自动钳位到 0.1");
        Check(TerritorySpeedPolicy.TryParseMultiplier("25", out parsedVal) && Math.Abs(parsedVal - 10.0f) < 1e-5f, "过大输入自动钳位到 10.0");
        Check(!TerritorySpeedPolicy.TryParseMultiplier("", out _) &&
              !TerritorySpeedPolicy.TryParseMultiplier("abc", out _) &&
              !TerritorySpeedPolicy.TryParseMultiplier("NaN", out _) &&
              !TerritorySpeedPolicy.TryParseMultiplier("Infinity", out _), "非法倍率输入被拒绝");

        // ---------- 匹配规则 ----------
        var withId = new WhitelistEntry { ContentId = 0x1122334455667788UL, Name = "阿野藤", HomeWorldId = 1042, HomeWorldName = "白银乡" };
        Check(withId.Matches(0x1122334455667788UL, "完全不同的名字", 9999), "有 ContentId：改名/转服仍匹配");
        Check(!withId.Matches(0x8877665544332211UL, "阿野藤", 1042), "双方 ContentId 不同时不按名字误匹配");
        Check(withId.Matches(0, "阿野藤", 1042), "名单有 ContentId、对方读取不到时回退名字+服务器");
        Check(!withId.Matches(0, "阿野藤", 1041), "回退匹配需要服务器一致");
        Check(!withId.Matches(0, "阿野", 1042), "回退匹配不接受部分名字");
        Check(!withId.Matches(0, "阿野藤 ", 1042), "回退匹配不做模糊/空白清洗");

        var byName = new WhitelistEntry { ContentId = 0, Name = "阿野藤", HomeWorldId = 1042, HomeWorldName = "白银乡" };
        Check(byName.Matches(0x1234, "阿野藤", 1042), "名单无 ContentId 时按名字+服务器匹配并可用于回填 ContentId");
        Check(!byName.Matches(0x1234, "阿野藤", 0), "对方缺 HomeWorld 时无法按名字确认");
        var noWorld = new WhitelistEntry { ContentId = 0, Name = "阿野藤", HomeWorldId = 0, HomeWorldName = "" };
        Check(!noWorld.Matches(0x1234, "阿野藤", 0), "缺服务器的名单条目不按名字匹配");
        Check(withId.DisplayName == "阿野藤 @ 白银乡", "DisplayName 含服务器");
        Check(byName.DisplayName == "阿野藤 @ 白银乡", "DisplayName 正常");
        Check(new WhitelistEntry { Name = "X", HomeWorldName = "" }.DisplayName == "X", "无服务器名时 DisplayName 只显示名字");

        // ---------- 白名单清理 ----------
        var cleaned = new Configuration
        {
            Version = 1,
            IgnorePartyMembers = true,
            Whitelist = new List<WhitelistEntry>
            {
                null,
                new WhitelistEntry { ContentId = 0, Name = "   ", HomeWorldId = 1042 },
                new WhitelistEntry { ContentId = 0xAA, Name = " 阿野藤 ", HomeWorldId = 1042, HomeWorldName = null },
                new WhitelistEntry { ContentId = 0xAA, Name = "别名", HomeWorldId = 1042, HomeWorldName = "白银乡" },
                new WhitelistEntry { ContentId = 0, Name = "阿野藤", HomeWorldId = 1042, HomeWorldName = "白银乡" },
                new WhitelistEntry { ContentId = 0xBB, Name = " 蟹蟹泥 ", HomeWorldId = 1043, HomeWorldName = "延夏" },
                new WhitelistEntry { ContentId = 0, Name = "蟹蟹泥", HomeWorldId = 1043, HomeWorldName = "延夏" },
                new WhitelistEntry { ContentId = 0, Name = "蟹蟹泥", HomeWorldId = 1044, HomeWorldName = "神意之地" },
            },
        };
        Check(ConfigUpgrade.Upgrade(cleaned), "损坏/重复白名单会触发保存");
        Check(cleaned.Whitelist.Count == 3, $"白名单清理后剩 3 条（实际 {cleaned.Whitelist.Count}）");
        Check(cleaned.Whitelist[0].Name == "阿野藤" && cleaned.Whitelist[0].ContentId == 0xAA && cleaned.Whitelist[0].HomeWorldName == "白银乡", "名字去空白，并从重复项补全服务器名（原为 null）");
        Check(cleaned.Whitelist[1].Name == "蟹蟹泥" && cleaned.Whitelist[1].HomeWorldId == 1043 && cleaned.Whitelist[1].ContentId == 0xBB, "按 ContentId 去重并保留先出现的条目");
        Check(cleaned.Whitelist[2].Name == "蟹蟹泥" && cleaned.Whitelist[2].HomeWorldId == 1044 && cleaned.Whitelist[2].ContentId == 0, "同名不同服务器且无 ContentId 的不同角色都保留");
        Check(cleaned.IgnorePartyMembers, "清理白名单不影响新版用户的小队开关");
        Check(!ConfigUpgrade.Upgrade(cleaned), "清理后稳定，不再重复保存");

        // 重复项补全：先出现的是无 ContentId 的旧条目，后出现的是带 ContentId 的同一角色，应保留一条并补全 ContentId。
        var backfill = new Configuration
        {
            Version = 1,
            Whitelist = new List<WhitelistEntry>
            {
                new WhitelistEntry { ContentId = 0, Name = "阿野藤", HomeWorldId = 1042, HomeWorldName = "" },
                new WhitelistEntry { ContentId = 0xAA, Name = "阿野藤", HomeWorldId = 1042, HomeWorldName = "白银乡" },
            },
        };
        Check(ConfigUpgrade.Upgrade(backfill), "重复项补全 ContentId/服务器名会触发保存");
        Check(backfill.Whitelist.Count == 1 && backfill.Whitelist[0].ContentId == 0xAA && backfill.Whitelist[0].HomeWorldName == "白银乡", "保留的条目补全 ContentId 与服务器名");
        Check(!ConfigUpgrade.Upgrade(backfill), "补全后稳定不再重复保存");

        // ---------- JSON 持久化往返 ----------
        var second = new WhitelistEntry { ContentId = 0, Name = "蟹蟹泥", HomeWorldId = 1043, HomeWorldName = "延夏" };
        var saved = new Configuration { Version = 1, IgnorePartyMembers = false, Multiplier = 2.5f, Whitelist = new List<WhitelistEntry> { withId, second } };
        var json = JsonConvert.SerializeObject(saved, Formatting.Indented);
        var parsed = Newtonsoft.Json.Linq.JObject.Parse(json);
        var wl = parsed["Whitelist"] as Newtonsoft.Json.Linq.JArray;
        Check(wl != null && wl.Count == 2 && (ulong)wl[0]["ContentId"] == 0x1122334455667788UL && (uint)wl[0]["HomeWorldId"] == 1042, "保存的 JSON 含白名单及完整 ContentId/HomeWorldId");
        var loaded = JsonConvert.DeserializeObject<Configuration>(json);
        Check(loaded != null && loaded.Version == 1 && loaded.Whitelist.Count == 2, "重新读取后白名单保留 2 条");
        Check(loaded.Whitelist[0].ContentId == 0x1122334455667788UL && loaded.Whitelist[0].Name == "阿野藤" && loaded.Whitelist[0].HomeWorldId == 1042 && loaded.Whitelist[0].HomeWorldName == "白银乡", "重新读取后 ContentId/名字/服务器完整");
        Check(loaded.Whitelist[1].ContentId == 0 && loaded.Whitelist[1].Name == "蟹蟹泥" && loaded.Whitelist[1].HomeWorldId == 1043 && loaded.Whitelist[1].HomeWorldName == "延夏", "重新读取后无 ContentId 的条目完整");
        Check(!ConfigUpgrade.Upgrade(loaded) && loaded.Whitelist.Count == 2, "重启加载不丢白名单、不重复保存");
        Check(loaded.Whitelist[0].Matches(0x1122334455667788UL, "x", 0), "重启后仍按 ContentId 匹配");
        Check(loaded.Whitelist[1].Matches(0, "蟹蟹泥", 1043), "重启后无 ContentId 条目仍按名字+服务器匹配");

        // 旧版真实形状的 JSON（Version 0、无 Whitelist 字段）
        var legacyJson = "{\"Version\":0,\"Enabled\":false,\"BoostWithoutKey\":true,\"Multiplier\":1.68,\"Offset\":44727192,\"HotkeyKey\":16,\"PauseNearPlayers\":true,\"PlayerCheckRadius\":200.0,\"IgnorePartyMembers\":true,\"RestoreOnDispose\":true}";
        var migrated = JsonConvert.DeserializeObject<Configuration>(legacyJson);
        Check(migrated != null && migrated.Whitelist != null, "反序列化旧版 JSON：Whitelist 字段缺省为空列表");
        Check(ConfigUpgrade.Upgrade(migrated) && migrated.Version == 1 && !migrated.IgnorePartyMembers && migrated.Whitelist.Count == 0, "旧版 JSON 升级为 v1：不忽略小队、白名单为空");
        Check(Math.Abs(migrated.Multiplier - 1.68f) < 1e-5f && migrated.Enabled == false && migrated.BoostWithoutKey, "旧版 JSON 升级保留其余设置");
        Check(migrated.LimitOpenWorldSpeed && Math.Abs(migrated.OpenWorldMaxMultiplier - 1.12f) < 1e-5f, "旧版 JSON 缺省野外限速字段时默认开启 1.12x");

        var v1Json = "{\"Version\":1,\"Enabled\":true,\"Multiplier\":3.0,\"LimitOpenWorldSpeed\":true,\"OpenWorldMaxMultiplier\":1.15,\"Whitelist\":[]}";
        var v1Loaded = JsonConvert.DeserializeObject<Configuration>(v1Json);
        Check(v1Loaded != null && v1Loaded.LimitOpenWorldSpeed && Math.Abs(v1Loaded.OpenWorldMaxMultiplier - 1.15f) < 1e-5f && !ConfigUpgrade.Upgrade(v1Loaded), "新版 JSON 保留自定义野外限速上限");

        Console.WriteLine($"\n结果：{passed} 通过，{failed} 失败");
        return failed == 0 ? 0 : 1;
    }
}
