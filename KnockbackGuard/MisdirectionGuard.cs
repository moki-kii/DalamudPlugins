using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using System;
using System.Threading;
using SMDelegates = FFXIVClientStructs.FFXIV.Client.Game.StatusManager.Delegates;

namespace KnockbackGuard;

/// <summary>
/// 防小手指（Temporary Misdirection，临时误导）：在本地玩家的状态写入层丢弃该状态。
/// 只处理 1422 / 2936 / 3694 / 3909 四个变体；魅惑（991）、睡眠、眩晕、定身等状态不拦截。
/// </summary>
internal sealed unsafe class MisdirectionGuard : IDisposable
{
    private readonly Hook<SMDelegates.AddStatus>? addStatusHook;
    private readonly Hook<SMDelegates.SetStatus>? setStatusHook;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private readonly GuardState state;

    // 缓存本地玩家的 StatusManager 地址；只在框架线程更新，detour 中只读。
    private long localStatusManager;
    private long interceptedCount;
    private int detourErrorLogged;
    private int updateErrorLogged;
    private bool disposed;

    internal MisdirectionGuard(IGameInteropProvider interop, IObjectTable objectTable, IPluginLog log, GuardState state)
    {
        this.objectTable = objectTable;
        this.log = log;
        this.state = state;
        if (state.CompatibilityError != null) return;

        Hook<SMDelegates.AddStatus>? addCreated = null;
        Hook<SMDelegates.SetStatus>? setCreated = null;
        try
        {
            var addAddress = (nint)StatusManager.MemberFunctionPointers.AddStatus;
            var setAddress = (nint)StatusManager.MemberFunctionPointers.SetStatus;
            if (addAddress == 0 || setAddress == 0)
            {
                throw new InvalidOperationException("未找到 StatusManager 的状态写入函数地址。");
            }

            addCreated = interop.HookFromAddress<SMDelegates.AddStatus>(addAddress, this.AddStatusDetour);
            setCreated = interop.HookFromAddress<SMDelegates.SetStatus>(setAddress, this.SetStatusDetour);

            // 必须先保存字段再 Enable，保证 detour 首次触发时能读到 hook 与 Original。
            this.addStatusHook = addCreated;
            this.setStatusHook = setCreated;
            addCreated.Enable();
            setCreated.Enable();
            this.log.Information(
                $"[不动如山] 小手指状态 Hook 已安装：AddStatus=0x{addCreated.Address.ToInt64():X}（后端 {addCreated.BackendName}），" +
                $"SetStatus=0x{setCreated.Address.ToInt64():X}（后端 {setCreated.BackendName}）。");
        }
        catch (Exception ex)
        {
            this.addStatusHook = null;
            this.setStatusHook = null;
            this.log.Error(ex, "[不动如山] 安装小手指状态 Hook 失败；只停用这一项，其它防护不受影响。");
            TryCleanup(addCreated, "AddStatus");
            TryCleanup(setCreated, "SetStatus");
        }
    }

    internal bool Available => !this.disposed && this.addStatusHook != null && this.setStatusHook != null;

    internal IntPtr AddStatusAddress => this.Available ? this.addStatusHook!.Address : IntPtr.Zero;

    internal IntPtr SetStatusAddress => this.Available ? this.setStatusHook!.Address : IntPtr.Zero;

    internal bool PlayerReady => Volatile.Read(ref this.localStatusManager) != 0;

    internal bool IsBlockingActive => this.state.IsActive(GuardFeature.Misdirection) && this.Available;

    /// <summary>本次加载期间丢弃的状态写入次数（同一状态的刷新写入也会计数）。</summary>
    internal long InterceptedCount => Interlocked.Read(ref this.interceptedCount);

    internal void ResetCounter()
    {
        Interlocked.Exchange(ref this.interceptedCount, 0);
    }

    /// <summary>每帧刷新本地玩家的 StatusManager 地址；不在框架线程的 detour 只读取这个 volatile 值。</summary>
    internal void UpdateLocalPlayer()
    {
        if (this.disposed || !this.Available)
        {
            return;
        }

        long address = 0;
        try
        {
            var localPlayer = this.objectTable.LocalPlayer;
            if (localPlayer != null)
            {
                var character = (Character*)localPlayer.Address;
                if (character != null)
                {
                    var manager = character->GetStatusManager();
                    if (manager != null)
                    {
                        address = (nint)manager;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (Interlocked.Exchange(ref this.updateErrorLogged, 1) == 0)
            {
                this.log.Error(ex, "[不动如山] 读取本地玩家状态管理器失败，本帧按放行处理；后续错误不再重复记录。");
            }
        }

        Volatile.Write(ref this.localStatusManager, address);
    }

    private bool ShouldBlockStatus(StatusManager* manager, ushort statusId)
    {
        if (!this.state.IsActive(GuardFeature.Misdirection) || !GuardPolicy.IsMisdirectionStatus(statusId))
        {
            return false;
        }

        var local = Volatile.Read(ref this.localStatusManager);
        return local != 0 && (nint)manager == local;
    }

    private void AddStatusDetour(StatusManager* self, ushort statusId, ushort param, void* u3)
    {
        var hook = this.addStatusHook;
        if (hook == null)
        {
            return;
        }

        try
        {
            if (this.ShouldBlockStatus(self, statusId))
            {
                Interlocked.Increment(ref this.interceptedCount);
                return;
            }
        }
        catch (Exception ex)
        {
            this.ReportDetourError(ex);
        }

        hook.Original(self, statusId, param, u3);
    }

    private bool SetStatusDetour(StatusManager* self, int statusIndex, ushort statusId, float remaining,
        ushort param, GameObjectId sourceObject, bool refreshFlags)
    {
        var hook = this.setStatusHook;
        if (hook == null)
        {
            return false;
        }

        try
        {
            if (this.ShouldBlockStatus(self, statusId))
            {
                Interlocked.Increment(ref this.interceptedCount);
                return false;
            }
        }
        catch (Exception ex)
        {
            this.ReportDetourError(ex);
        }

        return hook.Original(self, statusIndex, statusId, remaining, param, sourceObject, refreshFlags);
    }

    private void ReportDetourError(Exception ex)
    {
        // 永远不让托管异常穿过 detour 进入游戏原生代码；出错时退回原函数行为。
        if (Interlocked.Exchange(ref this.detourErrorLogged, 1) == 0)
        {
            this.log.Error(ex, "[不动如山] 小手指状态检测发生异常，本次已放行；后续错误不再重复记录。");
        }
    }

    private void TryCleanup(Hook<SMDelegates.AddStatus>? hook, string name)
    {
        if (hook == null)
        {
            return;
        }

        try
        {
            hook.Disable();
            hook.Dispose();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, $"[不动如山] 清理状态 Hook {name} 失败。");
        }
    }

    private void TryCleanup(Hook<SMDelegates.SetStatus>? hook, string name)
    {
        if (hook == null)
        {
            return;
        }

        try
        {
            hook.Disable();
            hook.Dispose();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, $"[不动如山] 清理状态 Hook {name} 失败。");
        }
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        Volatile.Write(ref this.localStatusManager, 0);
        TryCleanup(this.addStatusHook, "AddStatus");
        TryCleanup(this.setStatusHook, "SetStatus");
    }
}
