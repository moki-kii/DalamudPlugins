// Adapted from Saucy AirForceAutomation (Puni.sh). See Saucy-LICENCE.txt.
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace AutoGATE;

internal sealed unsafe class Air(Diagnostics trace)
{
    private const string FireCachedTargetSignature = "48 8B C4 53 48 81 EC ?? ?? ?? ?? 0F 29 70 ?? 0F 57 C9 0F 29 78 ?? 48 8B D9 F3 0F 10 B9 ?? ?? ?? ?? BA FF FF 00 00";
    private delegate nint Fire(nint context);
    private Fire? shoot;
    private long next;
    public bool Ready => shoot != null;

    public void Init(ISigScanner scanner)
    {
        if (scanner.TryScanText(FireCachedTargetSignature, out var address) && address != 0)
            shoot = Marshal.GetDelegateForFunctionPointer<Fire>(address);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Region
    {
        public nint Base, Allocation;
        public uint AllocationProtect;
        public ushort Partition;
        public nuint Size;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll")]
    private static extern nuint VirtualQuery(nint address, out Region info, nuint size);

    private static bool Valid(nint p, int len, bool write = false) =>
        p > 65535 && (p & 7) == 0 && VirtualQuery(p, out var info, (nuint)sizeof(Region)) != 0 &&
        info.State == 0x1000 && (info.Protect & 0x101) == 0 &&
        (info.Protect & (write ? 0xCCu : 0xEEu)) != 0 &&
        (nuint)(p - info.Base) + (nuint)len <= info.Size;

    // Only called while RideShooting is visible in a duty. Fail closed on layout drift.
    public void Tick()
    {
        if (shoot == null) throw new InvalidOperationException("空军射击函数不匹配");
        if (Environment.TickCount64 < next) return;
        next = Environment.TickCount64 + 500;
        var agent = (nint)AgentModule.Instance()->GetAgentByInternalId(AgentId.RideShooting);
        if (agent == 0) { trace.State("AIR", "等待 RideShooting agent", 5); return; }
        var context = *(nint*)(agent + 0x30) - 0x20;
        if (context == -0x20) { trace.State("AIR", "等待射击上下文", 5); return; }
        if (!Valid(context, 0xCB6, true)) throw Layout("context");
        var root = *(nint*)(context + 0xC58);
        if (root == 0) { trace.State("AIR", "等待目标列表", 5); return; }
        if (!Valid(root, 8)) throw Layout("root");
        var node = *(nint*)root;
        var best = 0;
        ushort id = 0;
        Vector3 aim = default;
        int i = 0;
        for (; node != root; i++, node = *(nint*)node)
        {
            if (i >= 128 || !Valid(node, 24)) throw Layout("node");
            var target = *(nint*)(node + 16);
            if (target == 0) continue;
            if (!Valid(target, 0x54)) throw Layout("target");
            if (*(int*)(target + 0x4C) != 2 || *(int*)(target + 0x50) != 0) continue;
            var type = *(nint*)(target + 0x40);
            if (type == 0) continue;
            if (!Valid(type, 6)) throw Layout("type");
            var score = *(short*)(type + 4);
            if (score <= best) continue;
            var point = *(Vector3*)target;
            if (!(point.LengthSquared() < 100000000f)) throw Layout("point");
            best = score;
            aim = point;
            id = *(ushort*)(target + 0x30);
        }
        if (best == 0) { trace.State("AIR", "暂无正分目标", 4, $" scanned={i}"); return; }
        trace.Event("SHOT", $"begin scanned={i} score={best}");
        *(Vector3*)(context + 0xCA0) = aim;
        *(int*)(context + 0xCB0) = 1;
        *(ushort*)(context + 0xCB4) = id;
        shoot(context);
        trace.Event("SHOT", "射击调用已返回");
    }

    private Exception Layout(string step)
    {
        trace.Event("AIR", $"布局检查失败 step={step}");
        return new InvalidOperationException("空军客户端结构异常，已停止");
    }
}
