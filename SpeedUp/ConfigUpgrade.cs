using System.Collections.Generic;

namespace SpeedUp;

/// <summary>
/// 配置加载时的校正、旧版本迁移与白名单清理。纯逻辑、不依赖 Dalamud 服务，便于单独测试。
/// </summary>
public static class ConfigUpgrade
{
    /// <summary>当前配置结构版本。0 = 0.3 及更早（默认忽略小队队员）；1 = 0.4（白名单 + 小队忽略默认关闭）。</summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// 校正非法数值并把旧配置升级到当前版本。返回 true 表示配置有改动，调用方应保存配置。
    /// </summary>
    public static bool Upgrade(Configuration config)
    {
        var changed = false;

        // 版本 0（0.3 及更早）默认忽略小队队员。新版改为默认只忽略白名单里的玩家：
        // 旧配置首次升级时关闭“忽略小队队员”，开关仍然保留，用户之后可自行再打开。
        if (config.Version < CurrentVersion)
        {
            config.IgnorePartyMembers = false;
            config.Version = CurrentVersion;
            changed = true;
        }

        // 用取反写法同时拦住 NaN（NaN 与任何数比较都是 false）。
        if (!(config.Multiplier >= 0.1f && config.Multiplier <= 10f))
        {
            config.Multiplier = 2.0f;
            changed = true;
        }

        if (!(config.OpenWorldMaxMultiplier >= 0.1f && config.OpenWorldMaxMultiplier <= 10f))
        {
            config.OpenWorldMaxMultiplier = TerritorySpeedPolicy.DefaultMaxMultiplier;
            changed = true;
        }

        if (config.CustomLimitedTerritories == null)
        {
            config.CustomLimitedTerritories = new List<LimitedTerritoryEntry>();
            changed = true;
        }
        else
        {
            var cleanedTerritories = new List<LimitedTerritoryEntry>();
            var removedTerritory = false;
            foreach (var entry in config.CustomLimitedTerritories)
            {
                if (entry == null || entry.TerritoryId == 0)
                {
                    removedTerritory = true;
                    continue;
                }

                if (entry.Name == null)
                {
                    entry.Name = string.Empty;
                    changed = true;
                }

                var trimmedName = entry.Name.Trim();
                if (!ReferenceEquals(trimmedName, entry.Name))
                {
                    entry.Name = trimmedName;
                    changed = true;
                }

                LimitedTerritoryEntry? existing = null;
                foreach (var kept in cleanedTerritories)
                {
                    if (kept.TerritoryId == entry.TerritoryId)
                    {
                        existing = kept;
                        break;
                    }
                }

                if (existing != null)
                {
                    if (string.IsNullOrEmpty(existing.Name) && !string.IsNullOrEmpty(entry.Name))
                    {
                        existing.Name = entry.Name;
                        changed = true;
                    }

                    removedTerritory = true;
                    continue;
                }

                cleanedTerritories.Add(entry);
            }

            if (removedTerritory)
            {
                config.CustomLimitedTerritories = cleanedTerritories;
                changed = true;
            }
        }

        if (!(config.PlayerCheckRadius >= 1f && config.PlayerCheckRadius <= 200f))
        {
            config.PlayerCheckRadius = 100f;
            changed = true;
        }

        if (config.HotkeyKey < 0 || config.HotkeyKey > 254)
        {
            config.HotkeyKey = 16;
            changed = true;
        }

        // 旧国服 6.4 默认偏移迁移到国服 7.x (2026.11.25) 的新偏移。
        if (config.Offset == 0x214A218)
        {
            config.Offset = 0x2AA7B98;
            changed = true;
        }

        // 旧版检测半径上限是 50 米，已调到上限的配置升级到新默认值 100 米。
        if (config.PlayerCheckRadius == 50f)
        {
            config.PlayerCheckRadius = 100f;
            changed = true;
        }

        if (config.Whitelist == null)
        {
            config.Whitelist = new List<WhitelistEntry>();
            return true;
        }

        // 清理损坏或重复的白名单条目（null、空名字、重复项），避免界面或匹配出错。
        var cleaned = new List<WhitelistEntry>();
        var removed = false;
        foreach (var entry in config.Whitelist)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Name))
            {
                removed = true;
                continue;
            }

            var trimmed = entry.Name.Trim();
            if (!ReferenceEquals(trimmed, entry.Name))
            {
                entry.Name = trimmed;
                changed = true;
            }

            if (entry.HomeWorldName == null)
            {
                entry.HomeWorldName = string.Empty;
                changed = true;
            }

            var duplicate = false;
            foreach (var kept in cleaned)
            {
                if (kept.Matches(entry.ContentId, entry.Name, entry.HomeWorldId) &&
                    entry.Matches(kept.ContentId, kept.Name, kept.HomeWorldId))
                {
                    // 保留先出现的条目；但如果它缺少 ContentId 或服务器名，而重复项里有，就补全，
                    // 避免一次保存顺序的变化让白名单退化成只按名字匹配。
                    if (kept.ContentId == 0 && entry.ContentId != 0)
                    {
                        kept.ContentId = entry.ContentId;
                        changed = true;
                    }

                    if (string.IsNullOrEmpty(kept.HomeWorldName) && !string.IsNullOrEmpty(entry.HomeWorldName))
                    {
                        kept.HomeWorldName = entry.HomeWorldName;
                        changed = true;
                    }

                    duplicate = true;
                    break;
                }
            }

            if (duplicate)
            {
                removed = true;
                continue;
            }

            cleaned.Add(entry);
        }

        if (removed)
        {
            config.Whitelist = cleaned;
            changed = true;
        }

        return changed;
    }
}
