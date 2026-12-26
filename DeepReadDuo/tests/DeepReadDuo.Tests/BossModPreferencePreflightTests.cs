using DeepReadDuo.Core;
using DeepReadDuo.Services;

internal static class BossModPreferencePreflightTests
{
    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== BossMod 寻路偏好前置核对：只读身份、构建与形状指纹 ==");
        BossModPreferenceFacts Facts(
            int copies = 1,
            string? name = BossModPreferencePreflight.ExpectedAssemblyName,
            string? version = BossModPreferencePreflight.ExpectedVersion,
            string? mvid = BossModPreferencePreflight.ExpectedModuleVersionId,
            IReadOnlyList<string>? missing = null,
            string error = "") => new(copies, name, version, mvid, missing, error);

        var matched = BossModPreferencePreflight.Evaluate(Facts());
        check(matched.Verdict == BossModPreferencePreflightVerdict.FingerprintMatched && matched.Matched,
            "身份齐全且形状无缺口时只返回 FingerprintMatched/Matched=true");
        check(matched.Summary.Contains("不代表") && matched.Summary.Contains("尚未安装补丁") && matched.Summary.Contains("未写 AIHints"),
            "匹配文案明确限于另行验证的兼容试验，不宣称偏好已接入、生效或已写 AIHints");
        check(BossModPreferencePreflight.InspectedDllSha256.Length == 64 && BossModPreferencePreflight.InspectedDllSha256.All(c => Uri.IsHexDigit(c)),
            "离线检查 DLL 指纹只作为固定元数据记录（这里只验证格式，不在运行时读取 DLL）");

        var notLoaded = BossModPreferencePreflight.Evaluate(BossModPreferenceFacts.NotLoaded);
        check(notLoaded.Verdict == BossModPreferencePreflightVerdict.NotLoaded && !notLoaded.Matched && notLoaded.Summary.Contains("不会主动加载"),
            "未加载 BossMod 时仅为 NotLoaded；不主动加载它");
        var multiple = BossModPreferencePreflight.Evaluate(Facts(copies: 2));
        check(multiple.Verdict == BossModPreferencePreflightVerdict.MultipleLoads && !multiple.Matched && multiple.Summary.Contains("唯一目标"),
            "多个已加载同名程序集不能任选其一，返回 MultipleLoads");
        var negative = BossModPreferencePreflight.Evaluate(Facts(copies: -1));
        check(negative.Verdict == BossModPreferencePreflightVerdict.InspectionFailed && !negative.Matched,
            "无效负计数视为检查失败而非未加载或匹配");
        var nullFacts = BossModPreferencePreflight.Evaluate(null!);
        check(nullFacts.Verdict == BossModPreferencePreflightVerdict.InspectionFailed && !nullFacts.Matched,
            "缺少事实对象时失败关闭");
        var errored = BossModPreferencePreflight.Evaluate(Facts(error: "ReflectionTypeLoadException: unavailable"));
        check(errored.Verdict == BossModPreferencePreflightVerdict.InspectionFailed && !errored.Matched && errored.Summary.Contains("ReflectionTypeLoadException"),
            "读取元数据异常时保留异常类型用于面板诊断，同时判为不匹配");
        check(!matched.Summary.Contains(BossModPreferencePreflight.InspectedDllSha256),
            "面板判定文案不输出长 DLL 哈希，也不把物理文件哈希当作运行时加载证明");

        var wrongName = BossModPreferencePreflight.Evaluate(Facts(name: "BossMod"));
        check(wrongName.Verdict == BossModPreferencePreflightVerdict.VersionMismatch && !wrongName.Matched,
            "同名版本但程序集显示名不符也拒绝");
        var wrongVersion = BossModPreferencePreflight.Evaluate(Facts(version: "7.5.8.20"));
        check(wrongVersion.Verdict == BossModPreferencePreflightVerdict.VersionMismatch && wrongVersion.Summary.Contains("7.5.8.20"),
            "其他版本拒绝进入本次受控兼容核对");
        var noVersion = BossModPreferencePreflight.Evaluate(Facts(version: null));
        check(noVersion.Verdict == BossModPreferencePreflightVerdict.VersionMismatch && !noVersion.Matched,
            "缺失版本不能通过");
        var badGuid = BossModPreferencePreflight.Evaluate(Facts(mvid: "not-a-guid"));
        check(badGuid.Verdict == BossModPreferencePreflightVerdict.BuildMismatch && !badGuid.Matched,
            "非法 MVID 判为构建标识不匹配");
        var otherBuild = BossModPreferencePreflight.Evaluate(Facts(mvid: Guid.NewGuid().ToString("D")));
        check(otherBuild.Verdict == BossModPreferencePreflightVerdict.BuildMismatch && otherBuild.Summary.Contains("同版本号的其他构建"),
            "同版本号但不同 MVID 必须拒绝，不能只信版本字符串");
        var normalized = BossModPreferencePreflight.Evaluate(Facts(
            version: " " + BossModPreferencePreflight.ExpectedVersion + " ",
            mvid: BossModPreferencePreflight.ExpectedModuleVersionId.ToUpperInvariant()));
        check(normalized.Matched, "只读标识比较容许版本首尾空白与 GUID 大小写等价，不放宽实际版本或构建值");

        var missingShape = BossModPreferencePreflight.Evaluate(Facts(missing: new[] { "GoalZones", "StartPathfind" }));
        check(missingShape.Verdict == BossModPreferencePreflightVerdict.ShapeMismatch && !missingShape.Matched &&
              missingShape.Summary.Contains("GoalZones") && missingShape.Summary.Contains("StartPathfind"),
            "身份匹配但缺失任一接触面时返回 ShapeMismatch 并列出缺失项");
        var emptyShape = BossModPreferencePreflight.Evaluate(Facts(missing: Array.Empty<string>()));
        check(emptyShape.Matched, "无缺失项时形状核对通过；空集合不是 null 或未知");
        var nullShape = BossModPreferencePreflight.Evaluate(Facts(missing: null));
        check(nullShape.Matched, "Core 对 null 形状表保守视为空列表；反射探针实际始终给出明确列表");
        var versionBeforeShape = BossModPreferencePreflight.Evaluate(Facts(version: "0.0.0.0", missing: new[] { "anything" }));
        check(versionBeforeShape.Verdict == BossModPreferencePreflightVerdict.VersionMismatch && !versionBeforeShape.Summary.Contains("anything"),
            "版本不符先停止，不读取或罗列其他形状缺口");
        var errorBeforeIdentity = BossModPreferencePreflight.Evaluate(Facts(error: "IOException: denied"));
        check(errorBeforeIdentity.Verdict == BossModPreferencePreflightVerdict.InspectionFailed && !errorBeforeIdentity.Matched,
            "读取异常优先关闭，即使其余身份字段看起来匹配");
        check(!new[] { notLoaded, multiple, negative, nullFacts, errored, wrongName, wrongVersion, badGuid, otherBuild, missingShape }.Any(x => x.Matched),
            "所有不完整、不匹配和失败分支都不授权任何匹配状态");

        var probe = new BossModPreferenceProbe();
        var unloadedProbe = probe.Inspect();
        check(unloadedProbe.Verdict == BossModPreferencePreflightVerdict.NotLoaded && !unloadedProbe.Matched &&
              unloadedProbe.Summary.Contains("不会主动加载"),
            "反射探针在未加载目标程序集的隔离测试进程中实际执行，返回 NotLoaded 且不宣称匹配");
        check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == BossModPreferencePreflight.ExpectedAssemblyName),
            "只读探针调用后测试进程仍未加载 BossModReborn，未以任何方式隐式加载目标");
    }
}
