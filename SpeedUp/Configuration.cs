using Dalamud.Configuration;
using System;

namespace SpeedUp;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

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
    /// 附近玩家检测是否忽略自己的小队队员（小队成员不算“其他玩家”，可以继续加速）。
    /// </summary>
    public bool IgnorePartyMembers { get; set; } = true;

    /// <summary>插件卸载时停止加速（Hook 系数归 1）。</summary>
    public bool RestoreOnDispose { get; set; } = true;
}
