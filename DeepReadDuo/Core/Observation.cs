namespace DeepReadDuo.Core;

/// <summary>一次本地读取的不可变值。这里只描述“看到了什么”，不携带任何行动授权。</summary>
public sealed record ObservedStatus(uint Id, ushort Param, float RemainingSeconds);

/// <summary>本机内存中一次只读扫描的结果。只描述读数，不表示任何已发生受击或交接。</summary>
public enum TetherScanState { Ok, Unavailable, Failed }

/// <summary>游戏对象容器中的原始定向线样本；Source/Target 为临时 GameObjectId，不写入日志或网络。</summary>
public sealed record TetherSample(ushort Id, byte Progress, ulong SourceGameObjectId, ulong TargetGameObjectId);

/// <summary>Ok + 空列表表示成功读到零条线；Unavailable/Failed 都不可当成“没有线”。</summary>
public sealed record TetherScan(TetherScanState State, IReadOnlyList<TetherSample> Values, string Note)
{
    public static TetherScan Ok(IReadOnlyList<TetherSample> values) => new(TetherScanState.Ok, values, "");
    public static TetherScan Unavailable(string note) => new(TetherScanState.Unavailable, Array.Empty<TetherSample>(), note);
    public static TetherScan Failed(string note) => new(TetherScanState.Failed, Array.Empty<TetherSample>(), note);
}

public sealed record ObservedPlayer(
    ulong ContentId, ulong GameObjectId, ulong EntityId, bool IsLocal, bool IsAlive, bool IsVisible,
    Planar Position, uint CurrentHp, uint MaxHp, uint CastActionId, bool IsCasting,
    IReadOnlyList<ObservedStatus>? Statuses, TetherScan? TetherScan = null,
    float CastElapsedSeconds = 0, float CastTotalSeconds = 0, float? Facing=null, uint Job=0); // null = 本次状态读取失败，空列表才表示成功读到零个状态。

public sealed record ObservedTarget(
    ulong GameObjectId, ulong EntityId, uint BaseId, uint DataId, bool IsAlive, bool IsTargetable,
    Planar Position, uint CastActionId, bool IsCasting, uint CurrentHp, uint MaxHp, TetherScan? TetherScan = null,
    ulong? CastTargetGameObjectId = null, float CastElapsedSeconds = 0, float CastTotalSeconds = 0);
// CastTargetGameObjectId：null = 本次未读取施法目标；0 = 读到空目标。原始对象 ID 只留在本帧内存。

/// <summary>
/// 观察阶段唯一的帧快照。Module/目标字段可未知；Party 是队伍解析结果；Plan 留空时 UI 不得沿用旧计划。
/// Frame 与 CollectedAtMs 由宿主注入，便于日志回放，不参与决定两人谁分到哪个位置。
/// </summary>
public sealed record ObservationSnapshot(
    long SessionGeneration, long Frame, long CollectedAtMs,
    bool ModuleActive, string? ModuleType, string? IpcError,
    ObservedTarget? Target, string TargetReadError,
    BossMatch Match, PartyResolution Party,
    IReadOnlyList<ObservedPlayer> Players, string? ReadError,
    DaryaCastObservation? DaryaCasts = null, // 仅海女活动模块且真实双人队就绪时采集；null = 本帧未采集。
    SwordWillObservation? SwordWill = null, // 仅剑士活动模块且真实双人队就绪时采集；null = 本帧未采集。
    SwordNearFarCastObservation? SwordNearFarCasts = null); // 仅剑士活动模块且真实双人队就绪时采集 46662/46663 计数；null = 本帧未采集。

/// <summary>日志里实际显示的提示：只含固定匿名槽位与展示文本，不含角色身份或原始对象 ID。</summary>
public sealed record ObservationLogHint(string Code, string Kind, string? MarkedSlot, string Headline, string Detail,
    double? MeasuredDistance = null);

/// <summary>可选的本地 JSONL 记录字段：不含角色名、ContentId、网络地址或原始内存。</summary>
public sealed record ObservationLogRecord(
    string Marker, string StrategyVersion, long Generation, long Frame, long AtMsFromStart,
    string? ModuleType, bool ModuleActive, string IpcError,
    string? BossKey, string Recognition, bool PartyValid, bool PartyReady,
    string? LocalSlot, string? PartnerSlot, string PartyReason,
    IReadOnlyList<ObservationLogActor> Players, string? ReadError,
    string? TetherSummary = null, IReadOnlyList<string>? TetherEdges = null,
    uint? TargetCastId = null, bool? TargetCasting = null, string? TargetCastTargetRole = null,
    string? NativeOutputVerdict = null, string? NativeOutputReason = null, IReadOnlyDictionary<string, bool?>? NativeOutputSignals = null,
    string? CoreProbeState = null, uint? CoreProbeAction = null, uint? CoreProbeNextGcd = null, string? CoreProbeRotation = null,
    string? CoreProbeReason = null, string? CoreProbeTargetRole = null, float? CoreProbeRemaining = null, float? CoreProbeAhead = null,
    string? NativeNavigationAvailability = null, string? NativeNavigationChange = null,
    float? NativeNavigationDistance = null, float? NativeLocalDisplacement = null,
    string? DaryaCastScan = null, int? Spread45811Count = null, int? Unexpected47089Count = null,
    string? SwordWillScan = null, string? SwordWillSummary = null,
    string? SwordNearFarScan = null, int? SwordNearInnerFirstCount = null, int? SwordNearOuterFirstCount = null,
    IReadOnlyList<ObservationLogHint>? Hints = null,
    int? SchemaVersion = null, string? CaptureId = null, string? CaptureReason = null,
    string? TargetReadError = null, bool? TargetAlive = null, bool? TargetTargetable = null,
    float? TargetX = null, float? TargetZ = null, uint? TargetHp = null, uint? TargetMaxHp = null,
    float? TargetCastElapsedSeconds = null, float? TargetCastTotalSeconds = null,
    string? DaryaCastNote = null, string? SwordWillNote = null, string? SwordWillDetail = null,
    string? SwordNearFarNote = null, string? NativeNavigationText = null,
    string? GuardStatus = null, string? WaterStatus = null, long WaterInputs = 0,
    string? EncounterCode = null, Planar? Goal = null, string? SceneTrace = null, bool LocalEncounter = false, string? Battle = null, FrameDetail? Detail=null, long? AtUtcMs=null);

public sealed record ObservationLogActor(
    string Ref, string? Slot, bool Local, bool Alive, bool Visible,
    float X, float Z, uint Hp, uint MaxHp, uint CastId, bool Casting,
    IReadOnlyList<ObservedStatus>? Statuses, string? TetherRead = null,
    float? CastElapsedSeconds = null, float? CastTotalSeconds = null,float? Facing=null,uint Job=0);

/// <summary>
/// 本地记录会话边界。与逐帧 ObservationLogRecord 共用同一 JSONL 流，Marker 不同；
/// 只含匿名代号、版本、时钟与节流配置，不含角色身份或游戏原始对象 ID。
/// </summary>
public sealed record ObservationLogSession(
    string Marker, int SchemaVersion, string Event, string CaptureId, string PluginVersion, string StrategyVersion,
    long Generation, long? AtMsFromStart, string AtUtc, string Reason,
    long? DurationMs = null, long? Frames = null, int? RecordsWritten = null,
    bool HintsEnabled = true, bool CoreProbeRequested = false,
    long? MinGapMs = null, long? HeartbeatMs = null, long? MaxSegmentBytes = null, int? MaxArchives = null, int? EventCount=null, int? Dropped=null, int? WriteErrors=null);
