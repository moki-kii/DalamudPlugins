using Dalamud.Configuration;
using System;
using System.Collections.Generic;

namespace SpeedUp;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>是否启用移速修改。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// 不按加速键也持续加速（常驻加速）。倍率、附近玩家检测（含小队忽略）与按住加速完全一致；
    /// 开启后按住加速键的功能仍然保留，两者可同时使用。
    /// </summary>
    public bool BoostWithoutKey { get; set; } = false;

    /// <summary>
    /// 加速倍率：Hook 会在游戏自己的移速倍率上再乘这个系数。
    /// 通过 Hook 游戏内的移速倍率计算函数实现（见 SpeedHook.cs），不再写入游戏内存。
    /// </summary>
    public float Multiplier { get; set; } = 2.0f;

    /// <summary>在大世界野外地图（TerritoryIntendedUse = 1）自动限制最高加速倍率，避免超速掉线。</summary>
    public bool LimitOpenWorldSpeed { get; set; } = true;

    /// <summary>在主城 / 城镇地图自动限制最高加速倍率（默认关闭）。</summary>
    public bool LimitCitySpeed { get; set; } = false;

    /// <summary>在住宅区地图自动限制最高加速倍率（默认关闭）。</summary>
    public bool LimitHousingSpeed { get; set; } = false;

    /// <summary>在特殊探索区（优雷卡/博兹雅/新月岛/宇宙探索/云冠群岛/无人岛）自动限制最高加速倍率（默认关闭）。</summary>
    public bool LimitFieldOpSpeed { get; set; } = false;

    /// <summary>在金碟游乐场相关地图自动限制最高加速倍率（默认关闭）。</summary>
    public bool LimitGoldSaucerSpeed { get; set; } = false;

    /// <summary>在 PvP 区域自动限制最高加速倍率（默认关闭）。</summary>
    public bool LimitPvpSpeed { get; set; } = false;

    /// <summary>限速地图允许的最高加速倍率（默认 1.12x，大世界野外坐骑开 1.12 倍不掉线）。</summary>
    public float OpenWorldMaxMultiplier { get; set; } = TerritorySpeedPolicy.DefaultMaxMultiplier;

    /// <summary>用户手动勾选的其他限速地图（按 TerritoryId 匹配）。</summary>
    public List<LimitedTerritoryEntry> CustomLimitedTerritories { get; set; } = new();

    /// <summary>
    /// 基础跑速字段相对模块基址的偏移（仅用于读取并显示当前基础速度，不再用于写入）。
    /// 国服 7.x (2026.11.25) 为 0x2AA7B98：移动控制静态对象 0x2AA7B40 的 +0x58 字段（基础跑速 6.0）。
    /// 旧国服 6.4 为 0x214A218，已自动迁移。
    /// </summary>
    public int Offset { get; set; } = 0x2AA7B98;

    /// <summary>加速热键（VirtualKey 枚举值），必须按住才加速；默认 SHIFT(16)。</summary>
    public int HotkeyKey { get; set; } = 16;

    /// <summary>加速过程中若附近检测到其他玩家，则临时恢复正常速度。</summary>
    public bool PauseNearPlayers { get; set; } = true;

    /// <summary>附近其他玩家的检测半径（米）。</summary>
    public float PlayerCheckRadius { get; set; } = 100.0f;

    /// <summary>
    /// 是否忽略自己的小队队员（旧版行为，默认关闭）。
    /// 新版默认只忽略白名单里的玩家，小队队员仍算“其他玩家”；需要旧行为时可手动开启此开关。
    /// </summary>
    public bool IgnorePartyMembers { get; set; } = false;

    /// <summary>
    /// 玩家白名单：加速时只忽略名单里的玩家（他们靠近不算“其他玩家”，可以继续加速）。
    /// 保存在插件配置文件中，重启游戏后仍然保留。
    /// </summary>
    public List<WhitelistEntry> Whitelist { get; set; } = new();

    /// <summary>插件卸载时停止加速（Hook 系数归 1）。</summary>
    public bool RestoreOnDispose { get; set; } = true;
}
