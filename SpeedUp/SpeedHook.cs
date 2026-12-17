using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using System;
using System.Threading;

namespace SpeedUp;

/// <summary>
/// Hook 游戏内的“状态移速倍率”计算函数（国服 7.x / 2026.11.25，模块内 RVA 0x8D5060）。
/// 该函数返回角色当前受到的移速倍率（默认 1.0，例如冲刺等状态带来的倍率），
/// 本地玩家的移动速度计算（步行/坐骑/冲刺等）和强制移动逻辑都会调用它。
/// 我们在它的返回值上再乘一个系数，因此完全不需要写入游戏内存，也不覆盖基础速度字段（坐骑等倍率自然保留）。
/// 注意：签名与游戏版本相关。游戏更新后若 Hook 安装失败，插件会安全降级为不加速，需要重新校准签名。
/// </summary>
public sealed unsafe class SpeedHook : IDisposable
{
    // 0x8D5060 函数入口的固定字节（已用全 .text 扫描验证唯一）：
    // push rdi; sub rsp, 0x20; mov rdi, rcx; mov rcx, [rcx+8]; mov rax, [rcx];
    // call qword ptr [rax+0x278]; test rax, rax; jne +0x0E
    private const string Signature = "40 57 48 83 EC 20 48 8B F9 48 8B 49 08 48 8B 01 FF 90 78 02 00 00 48 85 C0 75 0E";

    private delegate float CalculateMovementSpeedMultiplierDelegate(IntPtr statusManager);

    private readonly Hook<CalculateMovementSpeedMultiplierDelegate>? hook;
    private readonly IPluginLog log;
    private float factor = 1f;
    private bool disposed;

    public SpeedHook(IGameInteropProvider interopProvider, IPluginLog log)
    {
        this.log = log;

        Hook<CalculateMovementSpeedMultiplierDelegate>? created = null;
        try
        {
            created = interopProvider.HookFromSignature<CalculateMovementSpeedMultiplierDelegate>(
                Signature,
                this.Detour,
                IGameInteropProvider.HookBackend.Automatic);

            // 必须在 Enable 之前把 hook 字段赋值好，避免 detour 里读到 null。
            this.hook = created;
            created.Enable();
            this.Available = true;
            this.log.Information($"[SpeedUp] 移速 Hook 已安装：0x{created.Address.ToInt64():X}（后端 {created.BackendName}）。");
        }
        catch (Exception ex)
        {
            this.hook = null;
            this.Available = false;
            this.log.Error(ex, "[SpeedUp] 安装移速 Hook 失败（签名可能已随游戏更新失效），本次不会加速。");
            try
            {
                created?.Dispose();
            }
            catch
            {
                // 忽略清理失败。
            }
        }
    }

    /// <summary>Hook 是否安装成功。</summary>
    public bool Available { get; }

    /// <summary>被 Hook 的函数地址（模块内实际地址）。</summary>
    public IntPtr Address => this.hook?.Address ?? IntPtr.Zero;

    /// <summary>当前在游戏移速倍率上额外乘的系数（1.0 表示不改变速度）。</summary>
    public float Factor => Volatile.Read(ref this.factor);

    /// <summary>设置额外倍率；1.0 表示恢复正常速度；非法值回退为 1.0。</summary>
    public void SetFactor(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value < 0.1f || value > 10f)
        {
            value = 1f;
        }

        Volatile.Write(ref this.factor, value);
    }

    private float Detour(IntPtr statusManager)
    {
        // 先调用原函数，拿到游戏自己的移速倍率（例如冲刺 1.x、各种状态修正）。
        var result = this.hook!.Original(statusManager);

        var extra = Volatile.Read(ref this.factor);
        if (extra == 1f)
        {
            return result;
        }

        return result * extra;
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;

        // 卸载前先把系数归 1，再移除 Hook。
        Volatile.Write(ref this.factor, 1f);

        try
        {
            this.hook?.Disable();
            this.hook?.Dispose();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "[SpeedUp] 卸载移速 Hook 失败");
        }
    }
}
