using System.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace PvPEx;

public sealed partial class Plugin
{
    private const long MaxLogBytes = 8L * 1024 * 1024;

    private readonly object fileLogLock = new();
    private string? logFilePath;
    private int logLinesWritten;
    private long logFileBytes;
    private int logWriteErrors;
    private int lastLoggedMode = -1;

    private void InitializeDiagnostics()
    {
        try
        {
            var dir = plugin.GetPluginConfigDirectory();
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "probe.log");
            if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                File.Move(path, path + ".old", true);

            logFilePath = path;
            logFileBytes = File.Exists(path) ? new FileInfo(path).Length : 0;

            var version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "?";
            var sb = new StringBuilder();
            sb.AppendLine($"===== PvPEx session {DateTime.Now:yyyy-MM-dd HH:mm:ss} v{version} =====");
            sb.AppendLine($"hooks receive={receiveHook != null} addStatus={addStatusHook != null} setStatus={setStatusHook != null} startCooldown={startCooldownHook != null} setCooldown={setCooldownHook != null}");
            sb.Append("config ").AppendLine(DescribeConfig());
            foreach (var error in initErrors)
                sb.AppendLine("init-error: " + error);
            WriteLogRaw(sb.ToString());
        }
        catch (Exception ex)
        {
            logFilePath = null;
            log.Warning("PvPEx 无法初始化日志文件，探针只保留在内存面板中：" + ex.Message);
        }
    }

    private string DescribeConfig() =>
        $"Enabled={config.Enabled} AntiKnockback={config.AntiKnockback} AntiDrawIn={config.AntiDrawIn} ZeroDamage={config.ZeroDamage} " +
        $"ProbeEnabled={config.ProbeEnabled} StatusFilter={config.StatusFilter} CcStatusIds=[{config.CcStatusIds}] " +
        $"NoCooldown={config.NoCooldown} NoAnimationLock={config.NoAnimationLock} InstantCast={config.InstantCast} " +
        $"NoFallDamage={config.NoFallDamage} FallThreshold={config.FallThreshold:0.0#} TeleportEnabled={config.TeleportEnabled} " +
        $"EspEnabled={config.EspEnabled}";

    private string DescribeCounters() =>
        $"pushes={Volatile.Read(ref pushes)} pulls={Volatile.Read(ref pulls)} damageZeroed={Volatile.Read(ref damageZeroed)} " +
        $"statusesBlocked={Volatile.Read(ref statusesBlocked)} cdSkipped={Volatile.Read(ref cdSkipped)} " +
        $"animLocksCleared={Volatile.Read(ref animLocksCleared)} castsAccelerated={Volatile.Read(ref castsAccelerated)} " +
        $"fallRescues={Volatile.Read(ref fallRescues)} teleports={Volatile.Read(ref teleports)}";

    private int ComputeModeMask(bool active)
    {
        var mask = active ? 1 : 0;
        if (config.AntiKnockback) mask |= 1 << 1;
        if (config.AntiDrawIn) mask |= 1 << 2;
        if (config.ZeroDamage) mask |= 1 << 3;
        if (config.ProbeEnabled) mask |= 1 << 4;
        if (config.StatusFilter) mask |= 1 << 5;
        if (config.NoCooldown) mask |= 1 << 6;
        if (config.NoAnimationLock) mask |= 1 << 7;
        if (config.InstantCast) mask |= 1 << 8;
        if (config.NoFallDamage) mask |= 1 << 9;
        if (config.TeleportEnabled) mask |= 1 << 10;
        if (config.EspEnabled) mask |= 1 << 11;
        return mask;
    }

    /// <summary>生效状态或任一功能开关变化时写一行 STATE（含当前计数），便于事后核对。</summary>
    private void LogModeIfChanged(IPlayerCharacter? local, bool active)
    {
        var mask = ComputeModeMask(active);
        if (mask == lastLoggedMode)
            return;
        lastLoggedMode = mask;

        var localInfo = local == null ? "none" : $"{local.Name} entity={local.EntityId:X}";
        WriteLog($"STATE active={active} inPvP={client.IsPvP} enabled={config.Enabled} loggedIn={client.IsLoggedIn} " +
                 $"territory={client.TerritoryType} local=[{localInfo}] | {DescribeCounters()}");
        if (logLinesWritten == 1)
            WriteLog("config " + DescribeConfig());
    }

    private void WriteLog(string line)
    {
        if (logFilePath == null)
            return;
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        WriteLogRaw(stamp + " " + line + Environment.NewLine);
    }

    private void WriteLogRaw(string text)
    {
        var path = logFilePath;
        if (path == null)
            return;

        lock (fileLogLock)
        {
            try
            {
                if (logFileBytes + text.Length > MaxLogBytes)
                {
                    if (File.Exists(path))
                        File.Move(path, path + ".old", true);
                    logFileBytes = 0;
                }
                File.AppendAllText(path, text, new UTF8Encoding(false));
                logFileBytes += Encoding.UTF8.GetByteCount(text);
                logLinesWritten++;
            }
            catch
            {
                if (logWriteErrors++ < 3)
                    log.Warning("PvPEx 写入日志文件失败：" + path);
            }
        }
    }

    private void LogSessionEnd(string reason)
    {
        WriteLog($"===== PvPEx {reason} | {DescribeCounters()} =====");
    }
}
