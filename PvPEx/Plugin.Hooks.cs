using System.Numerics;
using System.Text;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;
using AMDelegates = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Delegates;
using SMDelegates = FFXIVClientStructs.FFXIV.Client.Game.StatusManager.Delegates;

namespace PvPEx;

internal readonly record struct ProbeEntry(DateTime Time, string Text);

public sealed unsafe partial class Plugin
{
    private Hook<Delegates.Receive>? receiveHook;
    private Hook<SMDelegates.AddStatus>? addStatusHook;
    private Hook<SMDelegates.SetStatus>? setStatusHook;
    private Hook<AMDelegates.StartCooldown>? startCooldownHook;
    private Hook<AMDelegates.SetCooldown>? setCooldownHook;

    // Receive 回调读取的单一快照：(flags << 32) | 玩家 EntityId；0 表示不处理。
    private long effectSnapshot;
    private long localStatusManager;
    private volatile bool statusFilterActive;
    private volatile ushort[] blockedStatuses = Array.Empty<ushort>();
    private volatile bool cooldownBypassActive;

    private int pushes, pulls, damageZeroed, statusesBlocked, cdSkipped, animLocksCleared, castsAccelerated;
    private int fallRescues, teleports;
    private bool castAcceleratedThisCast;
    private uint acceleratedCastActionId;

    // 防坠落状态（仅主线程访问）
    private Vector3 fallSafe;
    private Vector3 fallLastPos;
    private bool fallHasSafe;
    private bool fallWasEnabled;
    private int fallGroundTicks;

    // 探针环形缓冲
    private const int ProbeCapacity = 300;
    private readonly object probeLock = new();
    private readonly Queue<ProbeEntry> probes = new();

    private void InitializeHooks()
    {
        try
        {
            var address = (nint)MemberFunctionPointers.Receive;
            if (address == 0)
                throw new InvalidOperationException("未找到动作效果处理函数。");
            receiveHook = interop.HookFromAddress<Delegates.Receive>(address, ReceiveEffects);
            receiveHook.Enable();
        }
        catch (Exception ex)
        {
            receiveHook?.Dispose();
            receiveHook = null;
            initErrors.Add("动作效果 Hook 初始化失败：" + ex.Message);
            log.Error(ex, "PvPEx 动作效果 Hook 初始化失败");
        }

        try
        {
            var addAddress = (nint)StatusManager.MemberFunctionPointers.AddStatus;
            var setAddress = (nint)StatusManager.MemberFunctionPointers.SetStatus;
            if (addAddress == 0 || setAddress == 0)
                throw new InvalidOperationException("未找到状态处理函数。");
            addStatusHook = interop.HookFromAddress<SMDelegates.AddStatus>(addAddress, AddStatusDetour);
            setStatusHook = interop.HookFromAddress<SMDelegates.SetStatus>(setAddress, SetStatusDetour);
            addStatusHook.Enable();
            setStatusHook.Enable();
        }
        catch (Exception ex)
        {
            addStatusHook?.Dispose();
            setStatusHook?.Dispose();
            addStatusHook = null;
            setStatusHook = null;
            initErrors.Add("状态过滤 Hook 初始化失败：" + ex.Message);
            log.Error(ex, "PvPEx 状态过滤 Hook 初始化失败");
        }

        try
        {
            var startAddress = (nint)ActionManager.MemberFunctionPointers.StartCooldown;
            var setAddress = (nint)ActionManager.MemberFunctionPointers.SetCooldown;
            if (startAddress == 0 || setAddress == 0)
                throw new InvalidOperationException("未找到复唱处理函数。");
            startCooldownHook = interop.HookFromAddress<AMDelegates.StartCooldown>(startAddress, StartCooldownDetour);
            setCooldownHook = interop.HookFromAddress<AMDelegates.SetCooldown>(setAddress, SetCooldownDetour);
            startCooldownHook.Enable();
            setCooldownHook.Enable();
        }
        catch (Exception ex)
        {
            startCooldownHook?.Dispose();
            setCooldownHook?.Dispose();
            startCooldownHook = null;
            setCooldownHook = null;
            initErrors.Add("复唱 Hook 初始化失败：" + ex.Message);
            log.Error(ex, "PvPEx 复唱 Hook 初始化失败");
        }

        log.Info($"PvPEx hooks: receive={receiveHook != null} status={addStatusHook != null && setStatusHook != null} cooldown={startCooldownHook != null && setCooldownHook != null}");
    }

    private void DisposeHooks()
    {
        receiveHook?.Dispose();
        addStatusHook?.Dispose();
        setStatusHook?.Dispose();
        startCooldownHook?.Dispose();
        setCooldownHook?.Dispose();
        receiveHook = null;
        addStatusHook = null;
        setStatusHook = null;
        startCooldownHook = null;
        setCooldownHook = null;
    }

    private void UpdateEffectSnapshot(uint playerEntityId, bool inPvp)
    {
        var flags = EffectFilter.Flags.None;
        if (inPvp && receiveHook != null)
        {
            if (config.AntiKnockback) flags |= EffectFilter.Flags.Knockback;
            if (config.AntiDrawIn) flags |= EffectFilter.Flags.DrawIn;
            if (config.ZeroDamage) flags |= EffectFilter.Flags.ZeroDamage;
            if (config.ProbeEnabled) flags |= EffectFilter.Flags.Probe;
        }

        Volatile.Write(ref effectSnapshot, playerEntityId == 0 || flags == EffectFilter.Flags.None
            ? 0
            : ((long)flags << 32) | playerEntityId);
    }

    private void ReceiveEffects(uint casterId, Character* caster, Vector3* position, Header* header,
        TargetEffects* effects, GameObjectId* ids)
    {
        var original = receiveHook!.Original;
        var forwarded = effects;
        try
        {
            var state = Volatile.Read(ref effectSnapshot);
            var playerId = (uint)state;
            var flags = (EffectFilter.Flags)(state >> 32);

            if (caster != null && header != null && effects != null && ids != null)
            {
                var result = default(EffectFilter.Result);
                if (state != 0 && flags != EffectFilter.Flags.None && casterId != playerId)
                {
                    var count = header->NumTargets;
                    if (count is > 0 and <= EffectFilter.MaxTargets)
                    {
                        var copy = stackalloc TargetEffects[count];
                        result = EffectFilter.CopyFiltered(playerId, flags, new(ids, count),
                            new(effects, count), new(copy, count));
                        if (result.Modified)
                        {
                            if ((result.Removed & EffectFilter.Flags.Knockback) != 0)
                                Interlocked.Increment(ref pushes);
                            if ((result.Removed & EffectFilter.Flags.DrawIn) != 0)
                                Interlocked.Increment(ref pulls);
                            if (result.Zeroed > 0)
                                Interlocked.Add(ref damageZeroed, result.Zeroed);
                            forwarded = copy;
                        }
                    }
                }

                if (state != 0 && config.ProbeEnabled)
                    RecordProbe(casterId, header, effects, ids, playerId, flags, result);
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "PvPEx 动作效果过滤异常");
        }

        original(casterId, caster, position, header, forwarded, ids);
    }

    private void RefreshBlockedStatuses()
    {
        var text = config.CcStatusIds ?? string.Empty;
        if (text == lastCcString)
            return;

        lastCcString = text;
        var set = new SortedSet<ushort>();
        foreach (var part in text.Split(new[] { ',', ' ', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (ushort.TryParse(part, out var id) && id != 0)
                set.Add(id);
        }

        blockedStatuses = set.ToArray();
    }

    private void UpdateStatusFilter(IPlayerCharacter? local, bool inPvp)
    {
        RefreshBlockedStatuses();

        long address = 0;
        if (inPvp && local != null && addStatusHook != null && setStatusHook != null)
        {
            var character = (Character*)local.Address;
            if (character != null)
                address = (nint)character->GetStatusManager();
        }

        Volatile.Write(ref localStatusManager, address);
        statusFilterActive = address != 0 && config.StatusFilter && blockedStatuses.Length > 0;
    }

    private bool ShouldBlockStatus(StatusManager* manager, ushort statusId)
    {
        if (!statusFilterActive)
            return false;
        var address = Volatile.Read(ref localStatusManager);
        if (address == 0 || (nint)manager != (nint)address)
            return false;
        var ids = blockedStatuses;
        return Array.IndexOf(ids, statusId) >= 0;
    }

    private void AddStatusDetour(StatusManager* self, ushort statusId, ushort param, void* u3)
    {
        var original = addStatusHook!.Original;
        if (ShouldBlockStatus(self, statusId))
        {
            Interlocked.Increment(ref statusesBlocked);
            return;
        }
        original(self, statusId, param, u3);
    }

    private bool SetStatusDetour(StatusManager* self, int statusIndex, ushort statusId, float remaining,
        ushort param, GameObjectId sourceObject, bool refreshFlags)
    {
        var original = setStatusHook!.Original;
        if (ShouldBlockStatus(self, statusId))
        {
            Interlocked.Increment(ref statusesBlocked);
            return false;
        }
        return original(self, statusIndex, statusId, remaining, param, sourceObject, refreshFlags);
    }

    private void StartCooldownDetour(ActionManager* self, ActionType actionType, uint actionId)
    {
        var original = startCooldownHook!.Original;
        if (cooldownBypassActive && self == ActionManager.Instance())
        {
            Interlocked.Increment(ref cdSkipped);
            return;
        }
        original(self, actionType, actionId);
    }

    private void SetCooldownDetour(ActionManager* self, ActionType actionType, uint actionId,
        float newElapsed, float newTotal)
    {
        var original = setCooldownHook!.Original;
        if (cooldownBypassActive && self == ActionManager.Instance())
        {
            Interlocked.Increment(ref cdSkipped);
            return;
        }
        original(self, actionType, actionId, newElapsed, newTotal);
    }

    private void ApplyActionTweaks(IPlayerCharacter local, bool clearCooldowns, bool zeroAnimationLock, bool instantCast)
    {
        var bypass = clearCooldowns && startCooldownHook != null && setCooldownHook != null;
        cooldownBypassActive = bypass;

        var manager = ActionManager.Instance();
        if (manager != null)
        {
            if (zeroAnimationLock && manager->AnimationLock > 0f)
            {
                manager->AnimationLock = 0f;
                Interlocked.Increment(ref animLocksCleared);
            }

            if (bypass)
            {
                foreach (ref var cooldown in manager->Cooldowns)
                {
                    if (!cooldown.IsActive)
                        continue;
                    cooldown.Elapsed = cooldown.Total;
                    cooldown.IsActive = false;
                }
            }
        }

        if (!instantCast)
        {
            castAcceleratedThisCast = false;
            return;
        }

        var character = (Character*)local.Address;
        var cast = character != null ? character->GetCastInfo() : null;
        if (cast == null || !cast->IsCasting)
        {
            if (castAcceleratedThisCast)
            {
                var responseSpell = cast != null ? cast->ResponseSpellId : 0;
                var responseAction = cast != null ? cast->ResponseActionId : 0;
                var responseFlags = cast != null ? cast->ResponseFlags : (byte)0;
                WriteLog($"CAST ended action={acceleratedCastActionId} responseSpell={responseSpell} responseAction={responseAction} responseFlags={responseFlags}");
            }
            castAcceleratedThisCast = false;
            return;
        }

        if (cast->TotalCastTime > 0.05f && cast->CurrentCastTime < cast->TotalCastTime)
        {
            if (!castAcceleratedThisCast)
            {
                castAcceleratedThisCast = true;
                acceleratedCastActionId = cast->ActionId;
                Interlocked.Increment(ref castsAccelerated);
                WriteLog($"CAST accelerate action={cast->ActionId} type={cast->ActionType} base={cast->BaseCastTime:0.000} total={cast->TotalCastTime:0.000} current={cast->CurrentCastTime:0.000} flags={cast->Flags} job={local.ClassJob.RowId}");
            }
            cast->CurrentCastTime = cast->TotalCastTime;
        }
    }

    private void ApplyFallGuard(IPlayerCharacter local, Configuration cfg)
    {
        if (!cfg.NoFallDamage || !client.IsPvP || !cfg.Enabled)
        {
            fallWasEnabled = false;
            return;
        }

        var character = (Character*)local.Address;
        if (character == null)
            return;

        var pos = local.Position;
        if (!fallWasEnabled || !fallHasSafe)
        {
            fallWasEnabled = true;
            fallHasSafe = true;
            fallSafe = pos;
            fallLastPos = pos;
            fallGroundTicks = 0;
            return;
        }

        var threshold = Math.Clamp(cfg.FallThreshold, 1f, 60f);
        var dropped = fallSafe.Y - pos.Y;
        var horizontal = Vector2.Distance(new Vector2(fallSafe.X, fallSafe.Z), new Vector2(pos.X, pos.Z));

        // 比最后记录的安全落点低了超过阈值：本地拉回安全落点（服务器仍可能纠正）。
        if (dropped > threshold && horizontal < 60f)
        {
            character->SetPosition(fallSafe.X + 0.05f, fallSafe.Y, fallSafe.Z);
            Interlocked.Increment(ref fallRescues);
            fallGroundTicks = 0;
            fallLastPos = fallSafe;
            return;
        }

        var dy = pos.Y - fallLastPos.Y;
        var step = Vector2.Distance(new Vector2(pos.X, pos.Z), new Vector2(fallLastPos.X, fallLastPos.Z));

        // 近似判断站在地面：垂直方向稳定、水平移动不大，连续若干帧才刷新安全落点。
        if (MathF.Abs(dy) < 0.04f && step < 2f && horizontal < 60f)
            fallGroundTicks++;
        else
            fallGroundTicks = Math.Max(0, fallGroundTicks - 3);

        if (fallGroundTicks >= 6)
            fallSafe = pos;

        if (horizontal > 60f)
        {
            fallSafe = pos;
            fallGroundTicks = 0;
        }

        fallLastPos = pos;
    }

    private void TeleportToTarget()
    {
        var local = objects.LocalPlayer;
        var target = local?.TargetObject;
        if (local == null || target == null || target.Address == local.Address)
        {
            Print("请先选中一个可选中的目标。");
            return;
        }
        DoTeleport(target.Position, $"目标 {target.Name}");
    }

    private void DoTeleport(Vector3 pos, string what)
    {
        if (!config.Enabled)
        {
            Print("总开关未开启。");
            return;
        }
        if (!client.IsLoggedIn || !client.IsPvP)
        {
            Print("传送仅在 PVP 区域可用。");
            return;
        }
        if (!config.TeleportEnabled)
        {
            Print("请先在 /pvpex 面板的「位移」里勾选启用传送。");
            return;
        }

        var local = objects.LocalPlayer;
        if (local == null || local.IsDead)
        {
            Print("当前无法传送。");
            return;
        }

        if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y) || !float.IsFinite(pos.Z))
        {
            Print("坐标无效。");
            return;
        }

        var distance = Vector3.Distance(local.Position, pos);
        var maxDistance = Math.Clamp(config.TeleportMaxDistance, 1f, 200f);
        if (distance > maxDistance)
        {
            Print($"距离 {distance:0} 米，超过传送安全上限 {maxDistance:0} 米，已取消（远距离瞬移会导致掉线，可在面板调整上限）。");
            return;
        }

        var character = (Character*)local.Address;
        character->SetPosition(pos.X, pos.Y, pos.Z);
        Interlocked.Increment(ref teleports);
        Print($"已传送到 {what}（{pos.X:0.0}, {pos.Y:0.0}, {pos.Z:0.0}）。仅客户端位移，服务器可能拉回。");
    }

    private void RecordProbe(uint casterId, Header* header, TargetEffects* effects, GameObjectId* ids, uint playerId,
        EffectFilter.Flags flags, EffectFilter.Result result)
    {
        var count = (int)header->NumTargets;
        if (count is <= 0 or > EffectFilter.MaxTargets)
            return;

        // 只记录与自己相关的结算：自己施放的（证明探针活着）或命中自己的（核对过滤结果）。
        // 其他玩家之间的动作不记录，避免大规模战场里日志被无关事件淹没。
        var self = casterId == playerId;
        var involvesMe = self;
        if (!involvesMe)
        {
            for (var i = 0; i < count; i++)
            {
                if (ids[i].Id == playerId)
                {
                    involvesMe = true;
                    break;
                }
            }
        }
        if (!involvesMe)
            return;

        var sb = new StringBuilder(192);
        sb.Append(self ? "[self->others] " : "[against-me] ");
        sb.Append($"caster {casterId:X} action {header->ActionId} x{count}:");
        for (var i = 0; i < count; i++)
        {
            sb.Append(ids[i].Id == playerId ? " [me]" : $" [{ids[i].Id:X}]");
            var fx = effects[i].Effects;
            for (var j = 0; j < fx.Length; j++)
            {
                var e = fx[j];
                if (e.Type == 0 && e.Value == 0 && e.Param0 == 0 && e.Param1 == 0 && e.Param2 == 0 &&
                    e.Param3 == 0 && e.Param4 == 0)
                    break;
                sb.Append($" T{e.Type} p{e.Param0},{e.Param1},{e.Param2},{e.Param3},{e.Param4} v{e.Value};");
            }
        }

        if (self)
            sb.Append(" | not-filtered(self caster)");
        else if (result.Modified)
            sb.Append($" | FILTERED removed=[{result.Removed}] zeroed={result.Zeroed} flags=[{flags}]");
        else
            sb.Append($" | unchanged flags=[{flags}]");

        var line = sb.ToString();
        lock (probeLock)
        {
            probes.Enqueue(new ProbeEntry(DateTime.Now, line));
            while (probes.Count > ProbeCapacity)
                probes.Dequeue();
        }
        WriteLog(line);
    }

    private ProbeEntry[] SnapshotProbe(int count)
    {
        lock (probeLock)
        {
            return probes.Skip(Math.Max(0, probes.Count - count)).ToArray();
        }
    }
}
