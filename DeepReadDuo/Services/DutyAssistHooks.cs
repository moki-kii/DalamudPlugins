using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using DeepReadDuo.Core;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;

namespace DeepReadDuo.Services;

/// <summary>
/// 商客奇谭深读（CFC 1084）专用本内辅助：进本自动开启防击退、防吸引、防强制移动与 2.5 倍移速，出本或停用立即自动关闭。
/// 复用本地 SpeedUp 与 KnockbackGuard（不动如山）已校准的国服 7.x Hook，不检测周围玩家，不影响本外任何游戏内容。
/// </summary>
internal sealed unsafe class DutyAssistHooks : IDisposable
{
    public const float DutySpeedFactor = 2.5f;

    // SpeedUp (0x8D5060 状态移速倍率计算函数)
    private const string SpeedSignature =
        "40 57 48 83 EC 20 48 8B F9 48 8B 49 08 48 8B 01 FF 90 78 02 00 00 48 85 C0 75 0E";

    // KnockbackGuard / ForceMoveGuard (强制行走入口)
    private const string ForcedMovementSignature =
        "40 53 48 83 EC ?? 0F 57 C0 F3 0F 11 4C 24";

    private static readonly ConditionFlag[] ForcedMovementConditionFlags =
    [
        ConditionFlag.SufferingStatusAffliction,
        ConditionFlag.SufferingStatusAffliction2,
        ConditionFlag.SufferingStatusAffliction63,
        ConditionFlag.SufferingStatusAffliction72,
        ConditionFlag.SufferingStatusAffliction73,
    ];

    [Flags]
    private enum Protection : byte { None = 0, Knockback = 1, DrawIn = 2, Both = Knockback | DrawIn }

    private delegate float CalcSpeedDelegate(nint statusManager);
    private delegate nint ForcedMovementDelegate(Character* character, float destX, float destY, float destZ, int rotationLow, nint movementParams);

    private readonly IObjectTable objects;
    private readonly ICondition condition;
    private readonly IClientState client;
    private readonly IPluginLog log;

    private readonly Hook<CalcSpeedDelegate>? speedHook;
    private readonly Hook<Delegates.Receive>? actionHook;
    private readonly Hook<ForcedMovementDelegate>? forceMoveHook;

    private float speedFactor = 1f;
    private long actionSnapshot; // (Protection << 32) | localEntityId
    private int forceMoveEnabled;
    private int detourErrorLogged;
    private bool actionFailed;
    private bool disposed;

    public bool SpeedAvailable => speedHook != null && !disposed;
    public bool ActionAvailable => actionHook != null && !actionFailed && !disposed;
    public bool ForcedMoveAvailable => forceMoveHook != null && !disposed;

    public bool Active { get; private set; }
    public bool SpeedActive => Active && SpeedAvailable && Volatile.Read(ref speedFactor) > 1.01f;
    public bool KnockbackActive => Active && ActionAvailable && Volatile.Read(ref actionSnapshot) != 0;
    public bool DrawInActive => KnockbackActive;
    public bool ForcedMoveActive => Active && ForcedMoveAvailable && Volatile.Read(ref forceMoveEnabled) != 0;

    public string Status
    {
        get
        {
            if (!Active) return "本外自动关闭（移速 1.0x / 本内防护待机）";
            var parts = new List<string>(4);
            if (SpeedActive) parts.Add($"移速 {DutySpeedFactor:F1}x");
            if (KnockbackActive) parts.Add("防击退/防吸引");
            if (ForcedMoveActive) parts.Add("防强制移动");
            return parts.Count > 0 ? "本内自动生效：" + string.Join(" + ", parts) : "本内 Hook 均不可用";
        }
    }

    public DutyAssistHooks(IGameInteropProvider interop, IObjectTable objects, ICondition condition, IClientState client, IPluginLog log)
    {
        this.objects = objects;
        this.condition = condition;
        this.client = client;
        this.log = log;

        try
        {
            var created = interop.HookFromSignature<CalcSpeedDelegate>(SpeedSignature, SpeedDetour, IGameInteropProvider.HookBackend.Automatic);
            speedHook = created;
            created.Enable();
            log.Information($"[DeepReadDuo] 本内移速 Hook 已安装：0x{created.Address.ToInt64():X}");
        }
        catch (Exception ex)
        {
            speedHook = null;
            log.Warning(ex, "[DeepReadDuo] 安装本内移速 Hook 失败，将保持原移速。");
        }

        try
        {
            var addr = (nint)MemberFunctionPointers.Receive;
            if (addr != 0)
            {
                var created = interop.HookFromAddress<Delegates.Receive>(addr, ReceiveEffects);
                actionHook = created;
                created.Enable();
                log.Information($"[DeepReadDuo] 本内防击退/防吸引 Hook 已安装：0x{created.Address.ToInt64():X}");
            }
        }
        catch (Exception ex)
        {
            actionHook = null;
            log.Warning(ex, "[DeepReadDuo] 安装本内防击退/防吸引 Hook 失败。");
        }

        try
        {
            var created = interop.HookFromSignature<ForcedMovementDelegate>(ForcedMovementSignature, ForcedMoveDetour, IGameInteropProvider.HookBackend.Automatic);
            forceMoveHook = created;
            created.Enable();
            log.Information($"[DeepReadDuo] 本内防强制移动 Hook 已安装：0x{created.Address.ToInt64():X}");
        }
        catch (Exception ex)
        {
            forceMoveHook = null;
            log.Warning(ex, "[DeepReadDuo] 安装本内防强制移动 Hook 失败。");
        }
    }

    /// <summary>每帧调用：仅在深读商客奇谭（CFC 1084）且非 PvP 时自动开启，离开副本立刻恢复原样。</summary>
    public void Sync(bool allowBoost)
    {
        if (disposed) return;
        var game = GameMain.Instance();
        bool inDuty = allowBoost && client.IsLoggedIn && !client.IsPvP &&
            game != null && game->CurrentContentFinderConditionId == BossCatalog.AdvancedGroupId;

        if (!inDuty)
        {
            DisableNow();
            return;
        }

        var local = objects.LocalPlayer;
        uint entityId = local != null && local.Address != 0 ? local.EntityId : 0;
        if (entityId is 0 or 0xE0000000)
        {
            DisableNow();
            return;
        }

        Active = true;
        Volatile.Write(ref speedFactor, SpeedAvailable ? DutySpeedFactor : 1f);
        Volatile.Write(ref actionSnapshot, ActionAvailable ? (((long)Protection.Both << 32) | entityId) : 0L);
        Volatile.Write(ref forceMoveEnabled, ForcedMoveAvailable ? 1 : 0);
    }

    public void DisableNow()
    {
        Active = false;
        Volatile.Write(ref speedFactor, 1f);
        Volatile.Write(ref actionSnapshot, 0L);
        Volatile.Write(ref forceMoveEnabled, 0);
    }

    private float SpeedDetour(nint statusManager)
    {
        var result = speedHook!.Original(statusManager);
        var extra = Volatile.Read(ref speedFactor);
        if (extra <= 1f) return result;
        // 避免与外部 SpeedUp 同时开启时叠乘超速（正常冲刺仅 ~1.3x）
        if (result >= extra) return result;
        return MathF.Min(result * extra, extra * 1.35f);
    }

    private void ReceiveEffects(uint casterId, Character* caster, Vector3* position, Header* header,
        TargetEffects* effects, GameObjectId* ids)
    {
        var current = actionHook;
        if (current == null) return;
        var original = current.OriginalDisposeSafe;
        var snap = Volatile.Read(ref actionSnapshot);
        var player = (uint)snap;
        var forwarded = effects;
        try
        {
            if (snap != 0 && caster != null && header != null && effects != null && ids != null &&
                player is not (0 or 0xE0000000) && casterId != player &&
                caster->ObjectKind is not (ObjectKind.Pc or ObjectKind.None) &&
                header->NumTargets is > 0 and <= 32)
            {
                int count = header->NumTargets;
                var copy = stackalloc TargetEffects[count];
                var selected = (Protection)(snap >> 32);
                if (CopyFiltered(player, selected, new ReadOnlySpan<GameObjectId>(ids, count),
                    new ReadOnlySpan<TargetEffects>(effects, count), new Span<TargetEffects>(copy, count)))
                {
                    forwarded = copy;
                }
            }
        }
        catch (Exception ex)
        {
            actionFailed = true;
            Volatile.Write(ref actionSnapshot, 0L);
            log.Error(ex, "[DeepReadDuo] 本内防击退/防吸引过滤异常，已自动停用并放行。");
        }
        original(casterId, caster, position, header, forwarded, ids);
    }

    private static bool CopyFiltered(uint player, Protection selected, ReadOnlySpan<GameObjectId> ids,
        ReadOnlySpan<TargetEffects> input, Span<TargetEffects> output)
    {
        if (ids.Length != input.Length || output.Length < input.Length ||
            ids.Length is 0 or > 32 || selected == Protection.None) return false;
        bool changed = false;
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i].Id != player) continue;
            var effects = input[i].Effects;
            int kept = 0;
            for (int j = 0; j < effects.Length; j++)
            {
                var eff = effects[j];
                var block = (eff.Param4 & 0x80) != 0 ? Protection.None : eff.Type switch
                {
                    31 => Protection.Knockback,
                    32 or 33 or 34 or 35 or 36 => Protection.DrawIn,
                    _ => Protection.None,
                };
                if ((block & selected) != Protection.None)
                {
                    if (!changed) { input.CopyTo(output); changed = true; }
                    continue;
                }
                if (changed && j != kept) output[i].Effects[kept] = eff;
                kept++;
            }
            if (changed && kept < effects.Length) output[i].Effects[kept..].Clear();
        }
        return changed;
    }

    private nint ForcedMoveDetour(Character* character, float destX, float destY, float destZ, int rotationLow, nint movementParams)
    {
        var original = forceMoveHook?.Original;
        if (original == null) return 0;
        try
        {
            if (Volatile.Read(ref forceMoveEnabled) != 0)
            {
                var local = objects.LocalPlayer;
                if (local != null && (nint)character == local.Address &&
                    !condition[ConditionFlag.WatchingCutscene] && !condition[ConditionFlag.OccupiedInCutSceneEvent])
                {
                    var condAddr = condition.Address;
                    if (condAddr != 0)
                    {
                        var flags = (byte*)condAddr;
                        foreach (var flag in ForcedMovementConditionFlags) flags[(int)flag] = 0;
                        return 0;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (Interlocked.Exchange(ref detourErrorLogged, 1) == 0)
                log.Error(ex, "[DeepReadDuo] 本内防强制移动拦截异常，已放行。");
        }
        return original(character, destX, destY, destZ, rotationLow, movementParams);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        DisableNow();
        try { speedHook?.Disable(); speedHook?.Dispose(); } catch { }
        try { actionHook?.Disable(); actionHook?.Dispose(); } catch { }
        try { forceMoveHook?.Disable(); forceMoveHook?.Dispose(); } catch { }
    }
}
