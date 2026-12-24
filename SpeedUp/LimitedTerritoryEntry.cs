using System;

namespace SpeedUp;

/// <summary>
/// 用户手动勾选的自定义限速地图条目，随插件配置保存在本机 SpeedUp.json 中。
/// </summary>
[Serializable]
public sealed class LimitedTerritoryEntry
{
    public uint TerritoryId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string DisplayName => string.IsNullOrEmpty(this.Name)
        ? $"地图 ID {this.TerritoryId}"
        : $"{this.Name} (ID {this.TerritoryId})";
}
