namespace SpeedUp;

/// <summary>
/// 附近玩家快照：由 SpeedManager 扫描后交给界面显示，也作为加入白名单的来源。
/// 只在内存中存在，不会保存到配置。
/// </summary>
public sealed class NearbyPlayerInfo
{
    /// <summary>角色名。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>所属服务器名（HomeWorld）。</summary>
    public string HomeWorldName { get; init; } = string.Empty;

    /// <summary>所属服务器 RowId。</summary>
    public uint HomeWorldId { get; init; }

    /// <summary>角色 ContentId（全局唯一）；0 表示读取失败。</summary>
    public ulong ContentId { get; init; }

    /// <summary>与自己的距离（米）。</summary>
    public float Distance { get; init; }

    /// <summary>是否是自己小队的成员。</summary>
    public bool IsPartyMember { get; init; }

    /// <summary>是否已在白名单中。</summary>
    public bool IsWhitelisted { get; init; }

    /// <summary>界面显示用：角色名 @ 服务器。</summary>
    public string DisplayName => string.IsNullOrEmpty(this.HomeWorldName) ? this.Name : $"{this.Name} @ {this.HomeWorldName}";
}
