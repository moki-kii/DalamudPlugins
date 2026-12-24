using System;
using System.Globalization;

namespace SpeedUp;

public enum SpeedLimitReason
{
    None,
    OpenWorld,
    City,
    Housing,
    FieldOperation,
    GoldSaucer,
    Pvp,
    CustomTerritory,
}

/// <summary>
/// 地图自动限速规则（大世界野外、其他可选区域分类、单图自定义勾选）与倍率输入解析。
/// 纯逻辑、不依赖 Dalamud 服务，便于离线测试。
/// </summary>
public static class TerritorySpeedPolicy
{
    /// <summary>Lumina TerritoryType.TerritoryIntendedUse：1 = 大世界野外地图。</summary>
    public const uint OpenWorldIntendedUse = 1;

    /// <summary>限速地图默认最高加速倍率（大世界野外实测坐骑开 1.12 倍不掉线）。</summary>
    public const float DefaultMaxMultiplier = 1.12f;

    public const float MinMultiplier = 0.1f;
    public const float MaxMultiplier = 10.0f;

    /// <summary>大世界野外地图：TerritoryIntendedUse == 1 且非 PvP（排除狼狱停船场 250）。</summary>
    public static bool IsOpenWorld(uint? territoryIntendedUse, bool isPvpZone = false) =>
        territoryIntendedUse == OpenWorldIntendedUse && !isPvpZone;

    /// <summary>主城 / 城镇。</summary>
    public static bool IsCity(uint? territoryIntendedUse) =>
        territoryIntendedUse == 0;

    /// <summary>住宅区（室外与室内）。</summary>
    public static bool IsHousing(uint? territoryIntendedUse) =>
        territoryIntendedUse is 13 or 14;

    /// <summary>特殊探索区（优雷卡、博兹雅、新月岛、宇宙探索、云冠群岛、无人岛）。</summary>
    public static bool IsFieldOperation(uint? territoryIntendedUse) =>
        territoryIntendedUse is 26 or 38 or 41 or 47 or 48 or 49 or 60 or 61;

    /// <summary>金碟游乐场及相关活动场地。</summary>
    public static bool IsGoldSaucer(uint? territoryIntendedUse) =>
        territoryIntendedUse is 20 or 23 or 25 or 44 or 59 or 64 or 65;

    public static bool IsCustomLimited(Configuration config, uint territoryId)
    {
        if (territoryId == 0 || config.CustomLimitedTerritories == null)
        {
            return false;
        }

        foreach (var entry in config.CustomLimitedTerritories)
        {
            if (entry != null && entry.TerritoryId == territoryId)
            {
                return true;
            }
        }

        return false;
    }

    public static string GetCategoryLabel(uint? territoryIntendedUse, bool isPvpZone)
    {
        if (isPvpZone) return "PvP 区域";
        if (IsOpenWorld(territoryIntendedUse, isPvpZone)) return "大世界野外";
        if (IsCity(territoryIntendedUse)) return "主城/城镇";
        if (IsHousing(territoryIntendedUse)) return "住宅区";
        if (IsFieldOperation(territoryIntendedUse)) return "特殊探索区";
        if (IsGoldSaucer(territoryIntendedUse)) return "金碟游乐场";
        return "其他地图";
    }

    public static string GetReasonLabel(SpeedLimitReason reason) => reason switch
    {
        SpeedLimitReason.OpenWorld => "大世界野外",
        SpeedLimitReason.City => "主城/城镇",
        SpeedLimitReason.Housing => "住宅区",
        SpeedLimitReason.FieldOperation => "特殊探索区",
        SpeedLimitReason.GoldSaucer => "金碟游乐场",
        SpeedLimitReason.Pvp => "PvP 区域",
        SpeedLimitReason.CustomTerritory => "自选地图",
        _ => string.Empty,
    };

    /// <summary>判断当前地图命中了哪一条已启用的限速规则（未命中返回 None）。</summary>
    public static SpeedLimitReason MatchLimitReason(Configuration config, uint territoryId, uint? territoryIntendedUse, bool isPvpZone)
    {
        if (territoryId == 0)
        {
            return SpeedLimitReason.None;
        }

        if (config.LimitOpenWorldSpeed && IsOpenWorld(territoryIntendedUse, isPvpZone))
        {
            return SpeedLimitReason.OpenWorld;
        }

        if (config.LimitCitySpeed && IsCity(territoryIntendedUse))
        {
            return SpeedLimitReason.City;
        }

        if (config.LimitHousingSpeed && IsHousing(territoryIntendedUse))
        {
            return SpeedLimitReason.Housing;
        }

        if (config.LimitFieldOpSpeed && IsFieldOperation(territoryIntendedUse))
        {
            return SpeedLimitReason.FieldOperation;
        }

        if (config.LimitGoldSaucerSpeed && IsGoldSaucer(territoryIntendedUse))
        {
            return SpeedLimitReason.GoldSaucer;
        }

        if (config.LimitPvpSpeed && isPvpZone)
        {
            return SpeedLimitReason.Pvp;
        }

        if (IsCustomLimited(config, territoryId))
        {
            return SpeedLimitReason.CustomTerritory;
        }

        return SpeedLimitReason.None;
    }

    /// <summary>
    /// 计算当前地图实际生效的加速倍率：
    /// 若当前地图命中任一已启用的限速规则且原倍率高于上限，则自动压低至上限；否则保持原倍率。
    /// </summary>
    public static float ResolveMultiplier(
        Configuration config,
        uint territoryId,
        uint? territoryIntendedUse,
        bool isPvpZone,
        out SpeedLimitReason matchedReason,
        out bool limited)
    {
        matchedReason = MatchLimitReason(config, territoryId, territoryIntendedUse, isPvpZone);
        var target = config.Multiplier;
        if (matchedReason != SpeedLimitReason.None && target > config.OpenWorldMaxMultiplier)
        {
            limited = true;
            return config.OpenWorldMaxMultiplier;
        }

        limited = false;
        return target;
    }

    /// <summary>
    /// 解析手动输入的倍率字符串（允许前后空白和结尾 x/X，例如 "1.12"、"1.12x"），
    /// 解析成功时自动限制在 [0.1, 10.0] 范围内。
    /// </summary>
    public static bool TryParseMultiplier(string? text, out float value)
    {
        value = 0f;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.EndsWith("x", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^1].Trim();
        }

        if (!float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            float.IsNaN(parsed) ||
            float.IsInfinity(parsed))
        {
            return false;
        }

        value = Math.Clamp(parsed, MinMultiplier, MaxMultiplier);
        return true;
    }
}
