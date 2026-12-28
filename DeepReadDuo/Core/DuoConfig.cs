namespace DeepReadDuo.Core;

/// <summary>v2 配置。没有任何连接字段参与运行；旧字段仅为读入旧 JSON 并丢弃。</summary>
public class DuoConfig
{
    public const int CurrentVersion = 5;
    public int Version { get; set; } = CurrentVersion;
    public DuoSlot PreferredSlot { get; set; } = DuoSlot.Unassigned;
    public RewardChoice FirstReward { get; set; }
    public RewardChoice SecondReward { get; set; }
    public bool AutoRequeue { get; set; } = true;
    public bool ExclusiveEncounter { get; set; } = true;
    public bool ExclusiveSkills { get; set; } = true;
    public bool PauseExternalAutomation { get; set; } = true;
    public bool RepairLogEnabled { get; set; }
    public bool AutoRepair { get; set; } = true;
    public bool AutoDutyBoost { get; set; } = true;
    public bool DrawLocalArena { get; set; } = true;
    public bool EnableHints { get; set; } = true;
    /// <summary>独立战斗短句 HUD。只投影 Action 提示；Blocked/None 不显示，不授予任何游戏动作权限。</summary>
    public bool EnableCombatHud { get; set; } = true;
    public bool EnableEmbeddedRotation { get; set; } = false;
    /// <summary>v5 实验性只读探测。默认 false；开启也只允许人工初始化并读取候选，不授予任何派发权限。</summary>
    public bool EnableReadOnlyCoreProbe { get; set; } = false;
    // Development builds persisted LogEnabled=true by default. Only honor explicit release opt-ins.
    [System.Text.Json.Serialization.JsonPropertyName("ObservationLogOptIn")]
    public bool LogEnabled { get; set; }
    public int TargetRotationJob { get; set; } = 0;

    // Legacy v1 values: never read after migration.
    public string? PeerHost { get; set; }
    public int Port { get; set; }
    public string? RoomCode { get; set; }
    public bool EnableBossModOverride { get; set; }
    public bool EnableAutoTether { get; set; }
    public int StateRateHz { get; set; }

    public bool Migrate()
    {
        if (Version >= CurrentVersion) return false;
#pragma warning disable CS0618
        if (PreferredSlot == DuoSlot.Silent) PreferredSlot = DuoSlot.Unassigned;
#pragma warning restore CS0618
        Version = CurrentVersion;
        EnableEmbeddedRotation = false; // 旧版默认 true 不允许升级成执行授权。
        EnableReadOnlyCoreProbe = false; // v5 新开关也必须由用户升级后重新显式开启，旧文件中的同名字段不能继承为授权。
        EnableBossModOverride = false;
        EnableAutoTether = false;
        PeerHost = null;
        RoomCode = null;
        Port = 0;
        StateRateHz = 0;
        LogEnabled = false;
        TargetRotationJob = 0;
        ClearExecutionAndNetwork();
        return true;
    }

    /// <summary>无论磁盘文件版本，执行类和连接类旧值都不得在加载后存活。</summary>
    public void Sanitize()
    {
#pragma warning disable CS0618
        if (PreferredSlot == DuoSlot.Silent) PreferredSlot = DuoSlot.Unassigned;
#pragma warning restore CS0618
        if (PreferredSlot is not (DuoSlot.Unassigned or DuoSlot.One or DuoSlot.Two)) PreferredSlot = DuoSlot.Unassigned;
        if (!Enum.IsDefined(FirstReward)) FirstReward=RewardChoice.Manual;
        if (!Enum.IsDefined(SecondReward)) SecondReward=RewardChoice.Manual;
        TargetRotationJob = 0;
        ClearExecutionAndNetwork();
    }

    private void ClearExecutionAndNetwork()
    {
        EnableEmbeddedRotation = false;
        EnableBossModOverride = false;
        EnableAutoTether = false;
        PeerHost = null;
        RoomCode = null;
        Port = 0;
        StateRateHz = 0;
    }
}
