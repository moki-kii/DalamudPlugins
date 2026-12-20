using System;
using System.Threading;
using System.IO;
using System.Collections.Generic;

namespace KnockbackGuard;

/// <summary>四项可独立选择的防护。前两项由动作效果 Hook 处理，后两项各有自己的 Hook。</summary>
[Flags]
internal enum GuardFeature
{
    None = 0,
    Knockback = 1,
    DrawIn = 2,
    ActionEffects = Knockback | DrawIn,
    ForcedMovement = 4,
    Misdirection = 8,
    All = ActionEffects | ForcedMovement | Misdirection,
}

/// <summary>不接触游戏内存的开关、暂停与状态判断，便于离线验证。</summary>
internal static class GuardPolicy
{
    internal static GuardFeature Ready(GuardFeature requested, GuardFeature available,
        bool playerReady, bool statusReady, bool inCutscene)
    {
        if (!playerReady) return GuardFeature.None;
        var ready = requested & available & GuardFeature.All;
        if (!statusReady) ready &= ~GuardFeature.Misdirection;
        if (inCutscene) ready &= ~GuardFeature.ForcedMovement;
        return ready;
    }

    internal static string Describe(GuardFeature selected, GuardFeature available, GuardFeature active, bool cutscene)
    {
        var enabled = active & selected & available;
        var missing = selected & ~available;
        var waiting = selected & available & ~enabled;
        var released = cutscene && (waiting & GuardFeature.ForcedMovement) != 0;
        if (released) waiting &= ~GuardFeature.ForcedMovement;
        if (enabled == GuardFeature.All) return "四项防护正在生效";
        var parts = new List<string>(4);
        if (enabled != 0) parts.Add($"生效中：{Names(enabled)}");
        if (missing != 0) parts.Add($"不可用：{Names(missing)}");
        if (released) parts.Add("过场自动放行强制行走");
        if (waiting != 0) parts.Add($"等待就绪：{Names(waiting)}");
        return parts.Count == 0 ? "未选择任何防护" : string.Join("。", parts);
    }

    private static string Names(GuardFeature features)
    {
        var names = new List<string>(4);
        if ((features & GuardFeature.Knockback) != 0) names.Add("防击退");
        if ((features & GuardFeature.DrawIn) != 0) names.Add("防吸引");
        if ((features & GuardFeature.ForcedMovement) != 0) names.Add("防强制行走");
        if ((features & GuardFeature.Misdirection) != 0) names.Add("防小手指");
        return string.Join("、", names);
    }

    // 与 BossMod 的 PlayerHasMisdirection 一致：玩家可持有的所有 Temporary Misdirection 变体。
    internal static bool IsMisdirectionStatus(ushort statusId) => statusId is 1422 or 2936 or 3694 or 3909;

    internal static GuardFeature Selected(bool knockback, bool drawIn, bool forcedMovement, bool misdirection) =>
        (knockback ? GuardFeature.Knockback : GuardFeature.None) |
        (drawIn ? GuardFeature.DrawIn : GuardFeature.None) |
        (forcedMovement ? GuardFeature.ForcedMovement : GuardFeature.None) |
        (misdirection ? GuardFeature.Misdirection : GuardFeature.None);

    internal static GuardFeature Resolve(bool masterEnabled, GuardFeature selected, bool loggedIn, bool pvp,
        bool manuallySuspended, long now, long resumeAt)
    {
        if (!masterEnabled || !loggedIn || pvp || manuallySuspended || now < resumeAt)
        {
            return GuardFeature.None;
        }

        return selected & GuardFeature.All;
    }

    internal static bool IsSuspended(bool manuallySuspended, long now, long resumeAt) =>
        manuallySuspended || now < resumeAt;

    /// <summary>剩余整秒数；到点或未限时暂停时为 0。</summary>
    internal static long RemainingSeconds(long now, long resumeAt) =>
        now >= resumeAt ? 0 : (resumeAt - now + 999) / 1000;

    /// <summary>把限时暂停的截止时刻转成单调时钟值，供各 Hook 无锁读取当前真正生效的防护。</summary>
    internal static long Deadline(long now, int seconds) => seconds <= 0 ? 0 : now + seconds * 1000L;
}

/// <summary>由框架线程发布、原生 Hook 只读的当前生效防护。</summary>
internal sealed class GuardState(string? compatibilityError = null)
{
    internal string? CompatibilityError { get; } = compatibilityError;
    private int active;

    internal GuardFeature Active => (GuardFeature)Volatile.Read(ref this.active);

    internal void Publish(GuardFeature features) => Volatile.Write(ref this.active, this.CompatibilityError == null ? (int)features : 0);

    internal bool IsActive(GuardFeature feature) => (this.Active & feature) != 0;
}

internal static class ClientCompatibility
{
    internal const string Version = "2026.11.25.0000.0000";
    internal const long Size = 51916032;

    internal static string? Check(string? executable)
    {
        try
        {
            if (string.IsNullOrEmpty(executable) || !File.Exists(executable))
                return "未找到客户端程序，四项防护已停用";
            var file = Path.Combine(Path.GetDirectoryName(executable)!, "ffxivgame.ver");
            if (!File.Exists(file)) return "未找到客户端版本文件，四项防护已停用";
            if (new FileInfo(executable).Length != Size || File.ReadAllText(file).Trim() != Version)
                return $"客户端版本或程序大小不匹配，四项防护已停用。仅适配国服 {Version}";
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return $"无法校验客户端，四项防护已停用（{ex.GetType().Name}）";
        }
    }
}
