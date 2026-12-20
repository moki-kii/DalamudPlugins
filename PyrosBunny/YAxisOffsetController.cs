using System.Runtime.InteropServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Application.Network;
using PyrosBunny.Core;

namespace PyrosBunny;

// Hooks the client's outbound packet function and lowers the reported position
// while the north bunny is travelling to survey points and its chest.
internal sealed unsafe class YAxisOffsetController : IDisposable
{
    private const string PositionUpdatePattern = "C7 44 24 ?? ?? ?? ?? ?? F7 D9";
    private const string PositionUpdateInstancePattern =
        "C7 44 24 ?? ?? ?? ?? ?? 48 8D 54 24 ?? 48 C7 44 24 ?? ?? ?? ?? ?? 0F 11 44 24";
    private delegate bool SendPacketDelegate(ZoneClient* client, nint packet, uint a3, uint a4, bool prioritize);

    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly Hook<SendPacketDelegate>? hook;
    private readonly SendPacketDelegate? original;
    private readonly int positionOpcode, instanceOpcode;
    private volatile bool enabled;
    private volatile float meters;
    private long lastError;

    public bool Active => enabled;

    public YAxisOffsetController(IGameInteropProvider interop, ISigScanner signatures, IObjectTable objects, IPluginLog log)
    {
        this.objects = objects;
        this.log = log;
        Hook<SendPacketDelegate>? created = null;
        try
        {
            positionOpcode = Marshal.ReadInt32(signatures.ScanText(PositionUpdatePattern) + 4);
            instanceOpcode = Marshal.ReadInt32(signatures.ScanText(PositionUpdateInstancePattern) + 4);
            if (positionOpcode is <= 0 or > ushort.MaxValue || instanceOpcode is <= 0 or > ushort.MaxValue ||
                positionOpcode == instanceOpcode)
                throw new InvalidOperationException($"无效的位置包操作码：{positionOpcode:X4}/{instanceOpcode:X4}");
            created = interop.HookFromAddress((nint)ZoneClient.MemberFunctionPointers.SendPacket,
                (SendPacketDelegate)OnSendPacket);
            original = created.Original;
            hook = created;
        }
        catch (Exception ex)
        {
            try { created?.Dispose(); } catch { }
            log.Warning(ex, "北兔 Y 轴偏移初始化失败，将保留原有寻路与规避。");
        }
    }

    public void SetActive(bool active, float configuredMeters)
    {
        var requested = active ? YAxisOffset.Normalize(configuredMeters) : 0f;
        var want = active && MathF.Abs(requested) > YAxisOffset.Epsilon && hook != null && original != null;
        if (want == enabled)
        {
            if (want && MathF.Abs(meters - requested) > YAxisOffset.Epsilon)
            {
                meters = requested;
                log.Information("北兔 Y 轴偏移调整为：{Meters:F1} 米。", requested);
            }
            else if (!want) meters = 0f;
            return;
        }
        meters = requested;
        try
        {
            if (want)
            {
                hook!.Enable();
                enabled = true;
                log.Information("北兔 Y 轴偏移已启用：{Meters:F1} 米。", meters);
            }
            else
            {
                enabled = false;
                hook?.Disable();
                meters = 0f;
                log.Information("北兔 Y 轴偏移已停用。");
            }
        }
        catch (Exception ex)
        {
            enabled = false;
            meters = 0f;
            try { if (want) hook?.Disable(); } catch { }
            log.Warning(ex, "无法切换北兔 Y 轴偏移，将保留原有寻路与规避。");
        }
    }

    private bool OnSendPacket(ZoneClient* client, nint packet, uint a3, uint a4, bool prioritize)
    {
        var send = original!;
        if (enabled && packet != 0 && objects.LocalPlayer is { } player)
        {
            try
            {
                var opcode = (ushort)Marshal.ReadInt16(packet);
                if (opcode == positionOpcode || opcode == instanceOpcode)
                    YAxisOffset.TryAdjust(packet, opcode == instanceOpcode, meters, player.Position);
            }
            catch (Exception ex)
            {
                var now = Environment.TickCount64;
                if (now - lastError >= 10000)
                {
                    lastError = now;
                    log.Warning(ex, "北兔 Y 轴偏移处理移动包失败，本次移动保持不变。");
                }
            }
        }
        return send(client, packet, a3, a4, prioritize);
    }

    public void Dispose()
    {
        var current = hook;
        if (current == null) return;
        enabled = false;
        try { if (current.IsEnabled) current.Disable(); }
        catch (Exception ex) { log.Warning(ex, "停用北兔 Y 轴偏移时出错。"); }
        try { current.Dispose(); }
        catch (Exception ex) { log.Warning(ex, "释放北兔 Y 轴偏移时出错。"); }
    }
}
