using Dalamud.Configuration;

namespace PvPEx;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>总开关。所有功能只在 PVP 区域且总开关开启时生效。</summary>
    public bool Enabled { get; set; } = true;

    // ---- 动作效果过滤 ----
    public bool AntiKnockback { get; set; } = true;
    public bool AntiDrawIn { get; set; } = true;
    /// <summary>实验：把命中自己的伤害类动作效果数值改写为 0。只影响本机动作效果，不影响服务器 HP。</summary>
    public bool ZeroDamage { get; set; } = false;
    public bool ProbeEnabled { get; set; } = true;

    // ---- 状态过滤 ----
    public bool StatusFilter { get; set; } = false;
    /// <summary>逗号分隔的禁止添加到自己身上的状态 ID。</summary>
    public string CcStatusIds { get; set; } = "2,3,5,13,14,15";

    // ---- 动作管理 ----
    public bool NoCooldown { get; set; } = false;
    public bool NoAnimationLock { get; set; } = false;
    public bool InstantCast { get; set; } = false;

    // ---- 位移 ----
    public bool NoFallDamage { get; set; } = false;
    public float FallThreshold { get; set; } = 4.0f;
    public bool TeleportEnabled { get; set; } = false;
    /// <summary>单次传送的最大距离（米）；超过则取消，避免远距离瞬移触发服务器位置校验掉线。</summary>
    public float TeleportMaxDistance { get; set; } = 30f;

    // ---- ESP ----
    public bool EspEnabled { get; set; } = false;
    public bool EspRadar { get; set; } = true;
    /// <summary>雷达随镜头水平旋转：上方 = 镜头前方。关闭则固定为世界坐标（+X 右，+Z 下）。</summary>
    public bool EspRadarRotate { get; set; } = true;
    public bool EspNames { get; set; } = true;
    public bool EspCastBars { get; set; } = true;
    public bool EspTargetLine { get; set; } = true;
    public bool EspOffscreenArrows { get; set; } = true;
    public bool EspOnlyHostile { get; set; } = true;
    public float RadarRadius { get; set; } = 30f;
    public float RadarSize { get; set; } = 180f;
    public float RadarX { get; set; } = 40f;
    public float RadarY { get; set; } = 200f;
}
