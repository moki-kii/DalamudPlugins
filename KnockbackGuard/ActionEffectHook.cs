using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using System;
using System.Numerics;
using System.Threading;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;

namespace KnockbackGuard;

/// <summary>
/// 防击退 / 防吸引：来自原版 KnockbackGuard（作者 moki-kii，1.0.1.0）的动作效果过滤。
/// 只在同步结算前为本地玩家复制一份效果表并去掉位移条目，其它目标、伤害、状态与营救保持原样。
/// </summary>
internal sealed unsafe class ActionEffectHook : IDisposable
{
    private readonly Hook<Delegates.Receive>? hook;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private readonly GuardState state;

    // 高位是生效的防击退 / 防吸引选择，低位是本地玩家 EntityId。原生回调只读这一份快照。
    private long snapshot;
    private long pushes;
    private long pulls;
    private volatile string? error;
    private bool disposed;

    internal ActionEffectHook(IGameInteropProvider interop, IObjectTable objectTable, IPluginLog log, GuardState state)
    {
        this.objectTable = objectTable;
        this.log = log;
        this.state = state;

        if (state.CompatibilityError != null)
        {
            this.error = state.CompatibilityError;
            return;
        }

        try
        {
            var address = (nint)MemberFunctionPointers.Receive;
            if (address == 0)
            {
                throw new InvalidOperationException("未找到动作效果处理函数。");
            }

            var created = interop.HookFromAddress<Delegates.Receive>(address, this.ReceiveEffects);
            this.hook = created;
            created.Enable();
            this.log.Information($"[不动如山] 动作效果 Hook 已安装：0x{created.Address.ToInt64():X}（后端 {created.BackendName}）。");
        }
        catch (Exception ex)
        {
            this.error = "动作过滤初始化失败，防击退 / 防吸引已停用。请查看卫月日志。";
            this.log.Error(ex, $"[不动如山] {this.error}");
            try
            {
                this.hook?.Dispose();
            }
            catch
            {
                // 初始化失败时其它防护仍可独立工作。
            }

            this.hook = null;
        }
    }

    internal bool Available => this.hook != null && this.error == null && !this.disposed;

    internal string? Error => this.error;

    internal IntPtr Address => this.Available ? this.hook!.Address : IntPtr.Zero;

    internal long KnockbackCount => Interlocked.Read(ref this.pushes);

    internal long DrawInCount => Interlocked.Read(ref this.pulls);

    internal bool IsKnockbackActive => this.Available && this.state.IsActive(GuardFeature.Knockback);

    internal bool IsDrawInActive => this.Available && this.state.IsActive(GuardFeature.DrawIn);

    /// <summary>由插件在框架线程先发布 <see cref="GuardState"/>，再调用这里生成原生回调快照。</summary>
    internal void Refresh()
    {
        var current = this.hook;
        if (this.disposed || current == null || this.error != null)
        {
            Volatile.Write(ref this.snapshot, 0);
            return;
        }

        var selected = this.state.Active & GuardFeature.ActionEffects;
        uint id = selected == GuardFeature.None ? 0 : this.objectTable.LocalPlayer?.EntityId ?? 0;
        Volatile.Write(ref this.snapshot, id == 0 ? 0 : ((long)selected << 32) | id);
    }

    private void ReceiveEffects(uint casterId, Character* caster, Vector3* position, Header* header,
        TargetEffects* effects, GameObjectId* ids)
    {
        var current = this.hook;
        if (current == null)
        {
            return;
        }

        var original = current.OriginalDisposeSafe;
        var currentSnapshot = Volatile.Read(ref this.snapshot);
        var player = (uint)currentSnapshot;
        var forwarded = effects;
        try
        {
            if (currentSnapshot != 0 && caster != null && header != null && effects != null && ids != null &&
                MovementFilter.Applies(player, casterId, caster->ObjectKind, header->NumTargets))
            {
                int count = header->NumTargets;
                var copy = stackalloc TargetEffects[count];
                var removed = MovementFilter.CopyFiltered(player, (Protection)(currentSnapshot >> 32),
                    new ReadOnlySpan<GameObjectId>(ids, count), new ReadOnlySpan<TargetEffects>(effects, count),
                    new Span<TargetEffects>(copy, count));
                if (removed != Protection.None)
                {
                    if ((removed & Protection.Knockback) != 0)
                    {
                        Interlocked.Increment(ref this.pushes);
                    }

                    if ((removed & Protection.DrawIn) != 0)
                    {
                        Interlocked.Increment(ref this.pulls);
                    }

                    forwarded = copy;
                }
            }
        }
        catch (Exception ex)
        {
            // 过滤代码出错时立刻停用这一项并原样放行；其它三项防护不受影响。
            this.error = "过滤异常，防击退 / 防吸引已停用。请查看卫月日志。";
            Volatile.Write(ref this.snapshot, 0);
            this.log.Error(ex, $"[不动如山] {this.error}");
        }

        original(casterId, caster, position, header, forwarded, ids);
    }

    internal void ResetCounters()
    {
        Interlocked.Exchange(ref this.pushes, 0);
        Interlocked.Exchange(ref this.pulls, 0);
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        Volatile.Write(ref this.snapshot, 0);
        try
        {
            this.hook?.Disable();
            this.hook?.Dispose();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "[不动如山] 卸载动作效果 Hook 失败。");
        }
    }
}
