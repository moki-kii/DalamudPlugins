using Dalamud.Configuration;
using Dalamud.Plugin;
using System;

namespace AutoErrand;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>总开关。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>打开雇员列表后自动收雇员。</summary>
    public bool AutoRetainers { get; set; } = true;

    /// <summary>收完委托后自动重派原委托。</summary>
    public bool AutoRedeploy { get; set; } = true;

    /// <summary>没有可重派委托时，为空闲雇员派发快速探索。</summary>
    public bool AssignQuickExploration { get; set; } = true;

    /// <summary>打开专家交付窗口后自动交军票。</summary>
    public bool AutoGcHandin { get; set; } = true;

    /// <summary>允许提交 HQ 装备（遇到 HQ 确认时自动确认）。</summary>
    public bool AllowHq { get; set; } = true;

    /// <summary>专家交付列表筛选：0=显示所有物品，1=隐去套装中的物品，2=隐去兵装库中的物品。</summary>
    public int ExpertDeliveryFilter { get; set; } = 1;

    /// <summary>军票满时自动兑换材料。</summary>
    public bool ExchangeWhenFull { get; set; } = true;

    /// <summary>军票兑换物品 ID。</summary>
    public uint ExchangeItemId { get; set; } = 0;

    /// <summary>每次军票满时最多兑换多少个。</summary>
    public int ExchangeQuantity { get; set; } = 1;

    /// <summary>输出详细日志。</summary>
    public bool DebugLog { get; set; } = false;

    public void Save()
    {
        Svc.PluginInterface.SavePluginConfig(this);
    }
}
