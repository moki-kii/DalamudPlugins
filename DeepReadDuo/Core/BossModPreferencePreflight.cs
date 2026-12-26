namespace DeepReadDuo.Core;

/// <summary>只读前置核对的结果。即使 FingerprintMatched 也只表示身份与形状匹配，不授予写入或寻路权限。</summary>
public enum BossModPreferencePreflightVerdict
{
    NotLoaded,
    MultipleLoads,
    InspectionFailed,
    VersionMismatch,
    BuildMismatch,
    ShapeMismatch,
    FingerprintMatched,
}

/// <summary>
/// 由只读检查器收集的 BossMod 已加载程序集身份与缺失的形状项；不包含任何可执行对象、实例或写入端。
/// Error 只保存脱敏的异常类型与说明，供本机面板显示，不写入日志或发送给他人。
/// </summary>
public sealed record BossModPreferenceFacts(
    int LoadedCopyCount,
    string? AssemblyName,
    string? Version,
    string? ModuleVersionId,
    IReadOnlyList<string>? MissingShape,
    string Error)
{
    public static BossModPreferenceFacts NotLoaded { get; } = new(0, null, null, null, Array.Empty<string>(), "");
}

public sealed record BossModPreferenceAssessment(BossModPreferencePreflightVerdict Verdict, bool Matched, string Summary);

/// <summary>
/// 针对本机 BossModReborn 7.5.8.19（已安装 DLL）的偏好适配前置核对。
/// 这里只比较程序集身份、MVID 与预期字段/方法形状；不读取实时 GoalZones、不取任何实例、不附加评分、不写 AIHints、不调用寻路。
/// 形状来自离线元数据检查，不能证明 Harmony 注入、热重载、异步快照或原生避险行为已经在实机验证。
/// </summary>
public static class BossModPreferencePreflight
{
    public const string ExpectedAssemblyName = "BossModReborn";
    public const string ExpectedVersion = "7.5.8.19";
    public const string ExpectedModuleVersionId = "b664be68-2f32-44d0-96ca-2b4936ccd5cc";
    public const string InspectedDllSha256 = "387BAD127E415026BF0869BB4448CC886FB18FC560FBF03A5EFBD10B1304B55A";
    private static readonly Guid ExpectedMvid = Guid.Parse(ExpectedModuleVersionId);

    public static BossModPreferenceAssessment Evaluate(BossModPreferenceFacts facts)
    {
        if (facts == null) return Fail(BossModPreferencePreflightVerdict.InspectionFailed, "没有取得只读核对事实；视为不匹配。");
        if (facts.LoadedCopyCount < 0)
            return Fail(BossModPreferencePreflightVerdict.InspectionFailed, "加载副本计数无效；视为不匹配。");
        if (!string.IsNullOrWhiteSpace(facts.Error))
            return Fail(BossModPreferencePreflightVerdict.InspectionFailed,
                "读取已加载 BossMod 元数据异常：" + facts.Error.Trim() + "。视为不匹配；未附加任何评分。");
        if (facts.LoadedCopyCount == 0)
            return Fail(BossModPreferencePreflightVerdict.NotLoaded,
                "当前加载上下文未发现 BossModReborn；可能未安装、未启用或尚未加载。本检查不会主动加载它；未附加任何评分。");
        if (facts.LoadedCopyCount > 1)
            return Fail(BossModPreferencePreflightVerdict.MultipleLoads,
                "发现多个 BossModReborn 加载副本；无法确定唯一目标，视为不匹配；未附加任何评分。");
        if (!string.Equals(facts.AssemblyName, ExpectedAssemblyName, StringComparison.Ordinal))
            return Fail(BossModPreferencePreflightVerdict.VersionMismatch,
                "加载的程序集标识不是已核对的 BossModReborn；视为不匹配；未附加任何评分。");
        if (!string.Equals(facts.Version?.Trim(), ExpectedVersion, StringComparison.Ordinal))
            return Fail(BossModPreferencePreflightVerdict.VersionMismatch,
                $"已加载 BossMod 版本为“{Safe(facts.Version)}”，不是已核对的 {ExpectedVersion}；视为不匹配；未附加任何评分。");
        if (!Guid.TryParse(facts.ModuleVersionId, out var actualMvid) || actualMvid != ExpectedMvid)
            return Fail(BossModPreferencePreflightVerdict.BuildMismatch,
                $"已加载 BossMod 的 MVID 为“{Safe(facts.ModuleVersionId)}”，不是已核对构建标识 {ExpectedModuleVersionId}；同版本号的其他构建也视为不匹配；未附加任何评分。");
        var missing = facts.MissingShape ?? Array.Empty<string>();
        if (missing.Count > 0)
            return Fail(BossModPreferencePreflightVerdict.ShapeMismatch,
                "版本身份匹配，但下列只读适配接触面缺失或形状不符：" + string.Join("、", missing) +
                "。视为不匹配；未附加任何评分。");
        return new(BossModPreferencePreflightVerdict.FingerprintMatched, true,
            $"与已核对的 BossModReborn {ExpectedVersion} 程序集身份、MVID 和离线检查的只读形状一致。仅表示可进入另行验证的兼容试验，不代表寻路偏好已接入、已生效或原生避险一定优先；本插件尚未安装补丁、未写 AIHints、未调用寻路或移动。");
    }

    private static string Safe(string? value) => string.IsNullOrWhiteSpace(value) ? "（空）" : value.Trim();

    private static BossModPreferenceAssessment Fail(BossModPreferencePreflightVerdict verdict, string summary) => new(verdict, false, summary);
}
