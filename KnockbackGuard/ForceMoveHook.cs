using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using System;
using System.Threading;

namespace KnockbackGuard;

/// <summary>
/// 防强制行走 / 强制行军：在步行类强制位移入口挂钩。
/// 仅当共享状态显示本地玩家的这项防护生效时才清除维持位移的条件标志并取消调用；
/// 玩家自己的键盘 / 手柄移动、击退吸引以及过场动画都放行。
/// </summary>
internal sealed unsafe class ForceMoveHook : IDisposable
{
    // 原 ForceMoveGuard 校准的入口特征码；游戏更新后可能失效，失效时仅这一项降级。
    internal const string ForcedMovementSignature = "40 53 48 83 EC ?? 0F 57 C0 F3 0F 11 4C 24";

    private static readonly ConditionFlag[] ForcedMovementConditionFlags =
    {
        ConditionFlag.SufferingStatusAffliction,
        ConditionFlag.SufferingStatusAffliction2,
        ConditionFlag.SufferingStatusAffliction63,
        ConditionFlag.SufferingStatusAffliction72,
        ConditionFlag.SufferingStatusAffliction73,
    };

    private delegate nint ForcedMovementDelegate(Character* character, float destX, float destY, float destZ, int rotationLow, nint movementParams);

    private readonly Hook<ForcedMovementDelegate>? hook;
    private readonly IObjectTable objectTable;
    private readonly ICondition condition;
    private readonly IPluginLog log;
    private readonly GuardState state;

    private long interceptedCount;
    private int detourErrorLogged;
    private bool disposed;

    internal ForceMoveHook(IGameInteropProvider interop, IObjectTable objectTable, ICondition condition,
        IPluginLog log, GuardState state)
    {
        this.objectTable = objectTable;
        this.condition = condition;
        this.log = log;
        this.state = state;
        if (state.CompatibilityError != null) return;

        Hook<ForcedMovementDelegate>? created = null;
        try
        {
            created = interop.HookFromSignature<ForcedMovementDelegate>(
                ForcedMovementSignature,
                this.Detour,
                IGameInteropProvider.HookBackend.Automatic);

            // 必须在 Enable 前保存字段，detour 首次触发时才能安全读取字段与 Original。
            this.hook = created;
            created.Enable();
            this.Available = true;
            this.log.Information($"[不动如山] 强制行走 Hook 已安装：0x{created.Address.ToInt64():X}（后端 {created.BackendName}）。");
        }
        catch (Exception ex)
        {
            this.hook = null;
            this.Available = false;
            this.log.Error(ex, "[不动如山] 安装强制行走 Hook 失败（签名可能已随游戏更新失效）；只停用这一项，不修改游戏。");
            try
            {
                created?.Dispose();
            }
            catch
            {
                // 清理失败时其它防护继续独立工作。
            }
        }
    }

    internal bool Available { get; }

    internal IntPtr Address => this.hook?.Address ?? IntPtr.Zero;

    internal bool IsBlockingActive => this.Available && this.state.IsActive(GuardFeature.ForcedMovement);

    internal long InterceptedCount => Interlocked.Read(ref this.interceptedCount);

    internal bool IsInCutscene => this.condition[ConditionFlag.WatchingCutscene] || this.condition[ConditionFlag.OccupiedInCutSceneEvent];

    internal void ResetCounter()
    {
        Interlocked.Exchange(ref this.interceptedCount, 0);
    }

    private bool ShouldIntercept(Character* character)
    {
        if (!this.state.IsActive(GuardFeature.ForcedMovement))
        {
            return false;
        }

        var localPlayer = this.objectTable.LocalPlayer;
        if (localPlayer == null || (nint)character != localPlayer.Address)
        {
            return false;
        }

        // 过场动画里剧情脚本可能需要通过强制位移摆放角色，即使总开关打开也始终放行。
        if (this.IsInCutscene)
        {
            return false;
        }

        var conditionAddress = this.condition.Address;
        if (conditionAddress == 0)
        {
            return false;
        }

        // 清除维持强制行走的条件标志，随后调用方返回 0 即取消本次强制行走。
        var flags = (byte*)conditionAddress;
        foreach (var flag in ForcedMovementConditionFlags)
        {
            flags[(int)flag] = 0;
        }

        return true;
    }

    private nint Detour(Character* character, float destX, float destY, float destZ, int rotationLow, nint movementParams)
    {
        var original = this.hook?.Original;
        if (original == null)
        {
            return 0;
        }

        try
        {
            if (this.ShouldIntercept(character))
            {
                Interlocked.Increment(ref this.interceptedCount);
                return 0;
            }
        }
        catch (Exception ex)
        {
            // 永远不让托管异常穿过 detour 进入游戏原生代码；出错时退回原函数行为。
            if (Interlocked.Exchange(ref this.detourErrorLogged, 1) == 0)
            {
                this.log.Error(ex, "[不动如山] 强制行走拦截检测发生异常，本次已放行；后续错误不再重复记录。");
            }
        }

        return original(character, destX, destY, destZ, rotationLow, movementParams);
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        try
        {
            this.hook?.Disable();
            this.hook?.Dispose();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "[不动如山] 卸载强制行走 Hook 失败。");
        }
    }
}
