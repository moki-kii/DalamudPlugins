using Dalamud.Configuration;
using System;

namespace KnockbackGuard;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>总开关。关闭时四项防护都不生效，并取消临时放行与限时暂停。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>防击退：过滤动作效果中的击退。</summary>
    public bool Knockback { get; set; } = true;

    /// <summary>防吸引：过滤动作效果中的吸引 / 拉近。</summary>
    public bool DrawIn { get; set; } = true;

    /// <summary>防强制行走 / 强制行军：在步行类强制位移入口拦截。</summary>
    public bool ForcedMovement { get; set; } = true;

    /// <summary>防小手指（Temporary Misdirection / 临时误导）：不让该状态挂到本地玩家。</summary>
    public bool Misdirection { get; set; } = true;

    /// <summary>临时放行热键（VirtualKey 枚举值）；0 表示未设置。只切换临时放行，不改总开关。</summary>
    public int PauseHotkey { get; set; } = 0;
}
