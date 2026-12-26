namespace DeepReadDuo.Core;

/// <summary>
/// 尾王后自动修理装备的小队同步状态机（纯逻辑、可离线单测）。
/// 规则：
/// 1) 打完尾王进入宝库时，若已装备槽位（0..12，不含灵魂水晶）最低耐久 &lt; 30%，立刻在小队频道发 "1"；
/// 2) 队长记录所有发过 "1" 的队员（含自己），必须等每一个 "1" 都收到对应发言者的 "2" 才允许排下一把；
/// 3) 修完装备后发 "2"；若为队员且队长仍未开始排本，每隔 20 秒重发一次 "2" 防丢消息，进队列或进本即停。
/// </summary>
public sealed class RepairSync
{
    public const string Request = "[DRD] 1";
    public const string Complete = "[DRD] 2";
    public static bool IsRepaired(int? minimum) => minimum is >= 100;
    public static bool MayRequest(int? minimum, int count, long last, long now, bool confirmed) =>
        minimum is >= 0 and < 100 && !confirmed && count < 3 && (count == 0 || now - last >= 2500);

    public static bool CanConfirm(long clickedAt, long now, int quote, string prompt) =>
        clickedAt > 0 && now - clickedAt is >= 0 and <= 8000 && quote > 0 &&
        prompt.StartsWith("要修理当前所有装备吗？", StringComparison.Ordinal) && prompt.Contains("费用") &&
        int.TryParse(string.Concat(prompt.Where(char.IsAsciiDigit)), out var amount) && amount == quote;

    public const int DurabilityThresholdPercent = 30;
    public const long ResendTwoIntervalMs = 20_000;

    private readonly HashSet<string> pending = new(StringComparer.OrdinalIgnoreCase);

    public bool LocalCheckedVault { get; private set; }
    public bool NeedLocalRepair { get; private set; }
    public bool SentTwo { get; private set; }
    public long NextResendTwoAt { get; private set; }
    public int PendingCount => pending.Count;
    public bool CanLeaderQueue => !NeedLocalRepair && pending.Count == 0;
    public IReadOnlyCollection<string> PendingSenders => pending;

    public void ResetAll()
    {
        pending.Clear();
        LocalCheckedVault = false;
        NeedLocalRepair = false;
        SentTwo = false;
        NextResendTwoAt = 0;
    }

    /// <summary>进入深读商客奇谭新一轮副本时清空上一轮修理同步状态。</summary>
    public void OnEnterDuty()
    {
        pending.Clear();
        LocalCheckedVault = false;
        NeedLocalRepair = false;
        SentTwo = false;
        NextResendTwoAt = 0;
    }

    /// <summary>
    /// 尾王后检查本机已装备耐久；每次副本仅检查一次。
    /// 若低于阈值则返回 true（调用方立即发 /p 1）。
    /// </summary>
    public bool OnVaultDurability(int? minConditionPercent, string? localSender)
    {
        if (LocalCheckedVault || minConditionPercent == null) return false;
        LocalCheckedVault = true;
        if (minConditionPercent.Value >= DurabilityThresholdPercent) return false;
        NeedLocalRepair = true;
        var key = NormalizeSender(localSender);
        if (key.Length > 0) pending.Add(key);
        return true;
    }

    /// <summary>处理小队/跨服小队频道消息，返回识别到的信号（1 或 2，非信号返回 0）。</summary>
    public int OnPartyChat(string? senderName, string? messageText)
    {
        int sig = ParseSignal(messageText);
        if (sig == 0) return 0;
        var key = NormalizeSender(senderName);
        if (key.Length == 0) return 0;
        if (sig == 1) pending.Add(key);
        else pending.Remove(key);
        return sig;
    }

    /// <summary>本机自动修理完成后调用，返回 true 表示调用方应立即发 /p 2。</summary>
    public bool OnLocalRepairCompleted(string? localSender, long now)
    {
        NeedLocalRepair = false;
        var key = NormalizeSender(localSender);
        if (key.Length > 0) pending.Remove(key);
        SentTwo = true;
        NextResendTwoAt = now + ResendTwoIntervalMs;
        return true;
    }

    /// <summary>检测到队长已开始排本或进入确认窗口时停止重发 2。</summary>
    public void OnQueueStarted()
    {
        SentTwo = false;
        NextResendTwoAt = 0;
    }

    /// <summary>若队员已发 2 但队长仍未排本，每隔 20 秒返回 true 提醒重发一次 2。</summary>
    public bool ShouldResendTwo(bool isLeader, bool inQueueOrDuty, long now)
    {
        if (inQueueOrDuty)
        {
            SentTwo = false;
            NextResendTwoAt = 0;
            return false;
        }
        if (isLeader || !SentTwo || now < NextResendTwoAt) return false;
        NextResendTwoAt = now + ResendTwoIntervalMs;
        return true;
    }

    /// <summary>移除私用区图标（跨服图标/小队序号等）与首尾空白，确保本内 Party 与本外 CrossParty 同人同名对齐。</summary>
    public static string NormalizeSender(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        Span<char> buf = raw.Length <= 128 ? stackalloc char[raw.Length] : new char[raw.Length];
        int len = 0;
        foreach (var ch in raw)
        {
            if (ch is >= '\uE000' and <= '\uF8FF') continue;
            if (ch is '\u200B' or '\uFEFF') continue;
            buf[len++] = ch;
        }
        return new string(buf[..len]).Trim();
    }

    public static int ParseSignal(string? raw)
    {
        var clean = NormalizeSender(raw);
        if (clean == Request) return 1;
        if (clean == Complete) return 2;
        return 0;
    }

    /// <summary>
    /// 标准 FFXIV 地图坐标 (mapX, mapY) → 世界坐标 (X, Z) 反算。
    /// 与 Dalamud MapUtil.ConvertWorldCoordXZToMapCoord 互为逆变换。
    /// </summary>
    public static Planar MapToWorld(float mapX, float mapY, ushort sizeFactor, short offsetX, short offsetY)
    {
        float scale = sizeFactor <= 0 ? 1f : sizeFactor / 100f;
        float half = 20.5f / scale;
        float k = 2048f / 41f;
        float wx = (mapX - 1f - half) * k - offsetX;
        float wz = (mapY - 1f - half) * k - offsetY;
        return new(wx, wz);
    }
}
