using System;

namespace SpeedUp;

/// <summary>
/// 白名单条目：记录玩家的 ContentId（全局唯一的角色编号）以及角色名和所属服务器
/// （名字和服务器用于界面显示，也用于读取不到 ContentId 时回退匹配）。
/// 随插件配置保存到本机 pluginConfigs\SpeedUp.json，重启游戏后仍然保留。
/// </summary>
[Serializable]
public sealed class WhitelistEntry
{
    /// <summary>角色 ContentId（全局唯一）；0 表示添加时未能读取到。</summary>
    public ulong ContentId { get; set; }

    /// <summary>角色名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>所属服务器（HomeWorld）的 RowId。</summary>
    public uint HomeWorldId { get; set; }

    /// <summary>所属服务器名（仅用于显示）。</summary>
    public string HomeWorldName { get; set; } = string.Empty;

    /// <summary>界面显示用：角色名 @ 服务器。</summary>
    public string DisplayName => string.IsNullOrEmpty(this.HomeWorldName) ? this.Name : $"{this.Name} @ {this.HomeWorldName}";

    /// <summary>
    /// 是否与给定的玩家是同一个角色。
    /// 双方都有 ContentId 时按 ContentId 比较（改名、转服、跨服来访都不会失效）；
    /// 任一方 ContentId 缺失时才回退到「角色名 + 所属服务器」。
    /// </summary>
    public bool Matches(ulong contentId, string name, uint homeWorldId)
    {
        if (this.ContentId != 0 && contentId != 0)
        {
            return this.ContentId == contentId;
        }

        return this.HomeWorldId != 0 &&
               this.HomeWorldId == homeWorldId &&
               !string.IsNullOrEmpty(this.Name) &&
               string.Equals(this.Name, name, StringComparison.Ordinal);
    }
}
