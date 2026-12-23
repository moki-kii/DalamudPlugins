// DeepHoard CN 2026-12-18, GPL-3.0
using System.Numerics;
using DeepDungeon.Fsd.Dalamud.Actions;
using FFXIVClientStructs.FFXIV.Client.Game;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DeepDungeon.Fsd.Runtime;
using DeepDungeon.Fsd.Dalamud;

namespace DeepHoard;

internal sealed class CombatWatch(FsdApplication app, Configuration cfg, YAxisAdjustController axis,
    IDalamudPluginInterface pi, IPluginLog log, IObjectTable objects, IPartyList party,
    ITargetManager targets, ICondition condition, Plugin host, IDataManager data) : IDisposable
{
    internal readonly TravelAssist Travel = new(app, cfg, pi, log, objects, party, condition, data);
    private readonly EmbeddedCombat embedded = new(app, cfg, pi, log, objects, party, targets, condition, host);
    public void Dispose() => embedded.Dispose();
    private string Engine => cfg.Mode == CombatMode.BuiltIn ? "内置循环" :
        cfg.Mode == CombatMode.External ? "外部 RSR" : "战斗接管关闭";
    private readonly GcdProbe probe = new();
    private uint monitoredJob;
    private long incomingCount, incomingTotal;
    private uint? previousHp;
    private Vector3 lastPosition;
    private long movedAt;
    private readonly WatchPolicy policy = new();
    private long nextTick, nextLog, nextError;
    private byte floor;
    private string status = "等待 FSD 单人战斗", lastEvent = "暂无", previousGate = "";
    private bool inFight;
    private const string Ipc = "RotationSolverReborn.";
    private bool? Active()
    {
        if (cfg.Mode == CombatMode.BuiltIn) return embedded.Active;
        if (cfg.Mode != CombatMode.External) return false;
        try
        {
            var state = pi.GetIpcSubscriber<bool>(Ipc + "AutorotationActive");
            if (state.HasFunction) return state.InvokeFunc();
        }
        catch (Exception e) { Report(e); }
        return null;
    }

    private void Report(Exception e)
    {
        if (Environment.TickCount64 < nextError) return;
        nextError = Environment.TickCount64 + 30000;
        log.Warning("[CombatWatch] " + e.GetType().Name + ": " + e.Message);
    }

    private string Restart(out bool confirmed)
    {
        confirmed = false;
        if (cfg.Mode == CombatMode.BuiltIn)
        {
            if (!embedded.Active) return "内置循环暂停";
            embedded.Restart();
            confirmed = true;
            return "已清空内置循环的动作和战斗记录，等待重新计算";
        }
        if (cfg.Mode != CombatMode.External) return "战斗接管已关闭";
        var mode = pi.GetIpcSubscriber<string, object>(Ipc + "ChangeOperatingMode");
        if (!mode.HasAction || Active() != true) return "IPC 不可用或 RSR 已关闭";
        string requested = WatchPolicy.RestartMode(cfg.RestartRsrInAuto);
        // Never leave a delayed restart pending across floors or after unload.
        try { mode.InvokeAction("Off"); }
        finally
        {
            try { mode.InvokeAction(requested); }
            catch (Exception e)
            {
                Report(e);
                if (Active() == false) mode.InvokeAction(requested);
            }
        }
        confirmed = Active() == true;
        return confirmed ? $"已请求 {requested}，等待输出" : "未确认启动，请检查 RSR";
    }

    private static unsafe bool ReadRecast(out float? elapsed)
    {
        elapsed = null;
        var manager = ActionManager.Instance();
        if (manager == null) return false;
        var gcd = manager->GetRecastGroupDetail(WatchPolicy.GcdRecastIndex);
        if (gcd == null) return false;
        if (!gcd->IsActive) return true;
        if (!float.IsFinite(gcd->Elapsed) || gcd->Elapsed < 0) return false;
        elapsed = gcd->Elapsed;
        return true;
    }

    private unsafe string TryBasicGcd(long now, IBattleNpc enemy, ulong id)
    {
        var player = objects.LocalPlayer;
        var mgr = ActionManager.Instance();
        if (player == null || player.ClassJob.RowId != monitoredJob || player.IsCasting || player.IsDead ||
            mgr == null || mgr->ActionQueued || mgr->AnimationLock > 0 || enemy.Address == 0 ||
            enemy.TargetObjectId != player.GameObjectId || targets.Target?.GameObjectId != id ||
            enemy.IsDead || !enemy.IsTargetable || !ReadRecast(out var elapsed) || elapsed != null)
            return "";
        var options = BasicGcd.Actions(monitoredJob);
        if (options.IsEmpty) return "";
        uint shot = mgr->GetAdjustedActionId(options[0]);
        if (!options.Contains(shot) ||
            (now - movedAt < 500 && ActionManager.GetAdjustedCastTime(ActionType.Action, shot) > 0) || mgr->GetActionStatus(ActionType.Action, shot, id) != 0 ||
            !ActionManager.CanUseActionOnTarget(shot, (NativeObject*)enemy.Address) || Active() != true)
            return "";
        // Count even a rejected request. Never loop or clear the native action queue.
        probe.MarkAttempt(now);
        bool accepted = FsdActionExecutor.TryUseAction(ActionType.Action, shot, id, requireReady: true);
        if (!accepted) probe.Reject();
        return $"单次补技 {shot}，客户端{(accepted ? "已接受，等待后续 GCD" : "未接受")}";
    }

    public void Tick()
    {
        long now = Environment.TickCount64;
        embedded.Tick(now);
        if (now < nextTick) return;
        nextTick = now + 250;
        try { Travel.Tick(now, embedded.Active); }
        catch (Exception e) { Travel.Suspend(now); Report(e); }
        try { Observe(now); }
        catch (Exception e)
        {
            policy.Clear();
            probe.Clear();
            status = "监测异常，已暂停恢复";
            Report(e);
            nextTick = now + 3000;
        }
    }

    private void Observe(long now)
    {
        var s = app.CurrentDeepDungeonState;
        var player = objects.LocalPlayer;
        if (cfg.CombatDiagnostics && inFight && player is { IsDead: true } && floor == s.Floor && party.Length <= 1)
        {
            var final = app.DamageTaken();
            Write(new {
                at = DateTimeOffset.Now, floor, engine = cfg.Mode.ToString(), result = "角色死亡",
                selfHp = player.CurrentHp, selfMaxHp = player.MaxHp,
                hpDelta = (long)player.CurrentHp - (previousHp ?? player.CurrentHp),
                incomingHits = Math.Max(0, final.Count - incomingCount),
                incomingDamage = Math.Max(0, final.Total - incomingTotal),
                lastIncomingAction = final.Count > incomingCount ? final.Skill : 0,
                lastIncomingAmount = final.Count > incomingCount ? final.Amount : 0,
                trace = cfg.Mode == CombatMode.BuiltIn ? embedded.TakeTrace(now) : null
            });
        }
        if (!cfg.CombatDiagnostics || !app.IsRunActive || !s.IsValid || !s.IsInDuty ||
            !s.IsInDeepDungeonTerritory || s.IsTransitioning || s.Floor == 0 ||
            s.FloorKind is not (DeepDungeonFloorKind.Mob or DeepDungeonFloorKind.Boss) ||
            player == null || player.IsDead || party.Length > 1 ||
            condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51])
        {
            Reset();
            floor = 0;
            return;
        }

        bool changed = floor != s.Floor;
        if (changed) { Reset(); floor = s.Floor; }
        var obs = app.CombatObservation();
        bool combat = condition[ConditionFlag.InCombat];
        var target = targets.Target as IBattleNpc;
        var id = target?.GameObjectId ?? 0;
        float range = target == null ? -1 : Vector3.Distance(player.Position, target.Position)
            - player.HitboxRadius - target.HitboxRadius;
        int role = player.ClassJob.Value.Role;
        int maxRange = WatchPolicy.AttackRange(role);
        string gate = !combat ? "未进入战斗" : !obs.Ready ? "技能观测不可用" :
            obs.Gate.Length != 0 ? obs.Gate :
            !player.IsTargetable || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
            condition[ConditionFlag.SufferingStatusAffliction2] ||
            player.StatusList.Any(x => x.StatusId is 960 or 2 or 3 or 6 or 7) ? "角色状态受限" :
            target == null || id == 0 || target.IsDead || !target.IsTargetable || target.CurrentHp == 0 ?
            "无有效目标" : maxRange == 0 ? "非战斗职业" : !float.IsFinite(range) || range > maxRange ? "距离过远" : "";
        if (!combat && !changed && !inFight)
        {
            var idle = app.DamageTaken();
            if (idle.Count == incomingCount && player.CurrentHp >= (previousHp ?? 0))
            {
                previousHp = player.CurrentHp;
                return;
            }
        }
        if (cfg.Mode == CombatMode.BuiltIn && !embedded.Active && gate == "") gate = "内置循环暂停";
        bool? rsr = Active();
        bool recover = WatchPolicy.MayRecover(role, range, cfg.RecoverRotation, rsr, player.IsCasting,
            targets.Target?.GameObjectId == id);
        uint job = player.ClassJob.RowId;
        bool useGcd = cfg.SingleGcdRecovery && cfg.RecoverRotation && !BasicGcd.Actions(job).IsEmpty;
        if (monitoredJob != (useGcd ? job : 0))
        {
            policy.NewEpisode();
            probe.Clear();
            monitoredJob = useGcd ? job : 0;
        }
        if (Vector3.DistanceSquared(lastPosition, player.Position) > 0.0001f) movedAt = now;
        lastPosition = player.Position;
        float? elapsed = null;
        if (useGcd && !ReadRecast(out elapsed)) gate = "无法读取 GCD";
        if (!combat) probe.Clear();
        ulong valid = gate == "" ? id : 0;
        bool pending = probe.Pending;
        long previousStart = probe.LastStart;
        string result = useGcd && combat ? probe.Observe(now, valid, elapsed, recover, rsr == true) : "";
        if (useGcd && !probe.Pending && (pending || probe.LastStart != previousStart))
            policy.NewEpisode();
        var step = probe.Pending ? WatchStep.None :
            policy.Sample(now, valid, useGcd ? probe.LastStart : obs.HitAt, recover,
                useGcd && cfg.Mode == CombatMode.BuiltIn && embedded.Corrected &&
                probe.SawCooldown && elapsed == null && target?.TargetObjectId == player.GameObjectId);
        string metric = useGcd ? "GCD" : "伤害技能";
        if (step == WatchStep.Refocus && target != null)
        {
            try { targets.Target = null; }
            finally { if (targets.Target == null && target.IsTargetable && !target.IsDead) targets.Target = target; }
            result = "重新选中原目标";
        }
        if (step == WatchStep.Restart)
        {
            result = Restart(out bool confirmed);
            if (useGcd && confirmed) probe.Arm(now, valid);
        }
        if (useGcd && recover && target != null && probe.ShouldTry(now, valid, policy.PersistentMismatch))
        {
            result = TryBasicGcd(now, target, valid);
            if (probe.Pending) policy.Clear();
        }
        if (step == WatchStep.OutputSeen && result == "") result = $"再次检测到{metric}";
        if (step == WatchStep.Suspect) result = $"连续 10 秒未检测到{metric}";
        if (step == WatchStep.Unresolved) result = $"60 秒仍无{metric}，暂停重试";
        if (result != "")
        {
            lastEvent = DateTime.Now.ToString("HH:mm:ss ") + result;
            log.Info("[CombatWatch] " + lastEvent);
        }
        status = $"第 {floor} 层 · {Engine} {(rsr == true ? "开启" : rsr == false ? "关闭" : "不可用")} · " +
            (gate != "" ? gate : probe.State switch
            {
                ProbeState.Stuck => "完全卡死，等待后续 GCD",
                ProbeState.Unconfirmed => "补技观察未确认，暂停恢复",
                ProbeState.AwaitFirst => "等待补技启动 GCD",
                ProbeState.AwaitNext => "等待后续 GCD（15 秒）",
                _ => $"连续 {policy.Seconds} 秒未见{metric}"
            });
        bool transition = changed || inFight != combat || gate != previousGate;
        previousGate = gate;
        inFight = combat;
        var incoming = app.DamageTaken();
        bool received = incoming.Count > incomingCount;
        long damage = received ? incoming.Total - incomingTotal : 0;
        long hits = received ? incoming.Count - incomingCount : 0;
        incomingCount = incoming.Count;
        incomingTotal = incoming.Total;
        long hpDelta = (long)player.CurrentHp - (previousHp ?? player.CurrentHp);
        previousHp = player.CurrentHp;
        if (!received && hpDelta >= 0 && result == "" && step == WatchStep.None && !transition && now < nextLog) return;
        nextLog = now + (policy.Seconds >= 10 ? 2000 : 5000);
        var attempt = app.LastSkillAttempt();
        Write(new {
            engine = cfg.Mode.ToString(), embedded.NextSkill, embedded.NextGcd,
            trace = cfg.Mode == CombatMode.BuiltIn ? embedded.TakeTrace(now) : null,
            selfHp = player.CurrentHp, selfMaxHp = player.MaxHp, hpDelta,
            incomingDamage = damage, incomingHits = hits,
            lastIncomingAction = received ? incoming.Skill : 0,
            lastIncomingAmount = received ? incoming.Amount : 0,
            lastIncomingFromTarget = received && target != null && incoming.Source == target.EntityId,
            targetAttackingSelf = target?.TargetObjectId == player.GameObjectId,
            incomingAgeMs = incoming.At == 0 ? -1 : Math.Max(0, now - incoming.At),
            lastDispatchAccepted = embedded.Accepted, metric, policy.PersistentMismatch, gcdIndex = WatchPolicy.GcdRecastIndex, probeState = probe.State.ToString(), gcdElapsed = elapsed, gcdObserved = useGcd && probe.SawCooldown,
            attemptedSkill = attempt.Skill, requestAgeMs = attempt.At == 0 ? -1 : now - attempt.At,
            attempt.Blocked, attempt.Accepted,
            at = DateTimeOffset.Now, floor, dungeon = s.DungeonId, job = player.ClassJob.RowId,
            combat, gate, rsr, recover, role, maxRange, restartMode = cfg.Mode == CombatMode.External ? WatchPolicy.RestartMode(cfg.RestartRsrInAuto) : Engine, step = step.ToString(), result, policy.Seconds,
            target = target?.BaseId, hp = target?.CurrentHp, range = float.IsFinite(range) ? Math.Round(range, 2) : -1,
            configuredY = cfg.MovementYSubtract, activeY = axis.ActualYOffset, localY = player.Position.Y,
            bossOffsetWarning = s.FloorKind == DeepDungeonFloorKind.Boss && axis.ActualYOffset != 0,
            casting = player.IsCasting, statuses = player.StatusList.Select(x => x.StatusId).Where(x => x != 0).ToArray(),
            obs.Ready, obs.Skill, hitAgeMs = obs.HitAt == 0 ? -1 : now - obs.HitAt,
            obs.Effect, effectAgeMs = obs.EffectAt == 0 ? -1 : now - obs.EffectAt
        });
    }

    private void Reset()
    {
        policy.Clear();
        probe.Clear();
        monitoredJob = 0;
        previousHp = null;
        var incoming = app.DamageTaken();
        incomingCount = incoming.Count;
        incomingTotal = incoming.Total;
        embedded.ClearTrace();
        inFight = false;
        previousGate = "";
        status = "等待 FSD 单人战斗";
    }

    private void Write(object row)
    {
        try
        {
            var path = Path.Combine(pi.GetPluginConfigDirectory(), "CombatWatch.jsonl");
            if (File.Exists(path) && new FileInfo(path).Length >= 4194304)
                File.Move(path, path + ".old", true);
            File.AppendAllText(path, JsonSerializer.Serialize(row) + Environment.NewLine);
        }
        catch (Exception e) { Report(e); }
    }

    public void Draw()
    {
        ImGui.TextWrapped("深宫挖宝 · 仅在 FSD 单人运行期间监测");
        ImGui.BeginDisabled(app.IsRunActive);
        int mode = (int)cfg.Mode;
        if (ImGui.Combo("战斗模式", ref mode, new[] { "内置 RSR 核心", "外部 RSR", "关闭接管" }, 3))
        {
            cfg.Mode = (CombatMode)mode;
            Reset();
            cfg.Save(cfg.Fsd);
        }
        ImGui.EndDisabled();
        if (cfg.Mode == CombatMode.BuiltIn)
            ImGui.TextWrapped("由 FSD 选敌。请停用外部循环。当前状态：" + embedded.Status);
        ImGui.TextWrapped("停止 FSD 后可切换模式。关闭接管时仅记录诊断。");
        bool enabled = cfg.CombatDiagnostics, recover = cfg.RecoverRotation;
        if (ImGui.Checkbox("记录战斗诊断", ref enabled))
        {
            cfg.CombatDiagnostics = enabled;
            cfg.Save(cfg.Fsd);
        }
        ImGui.BeginDisabled(!enabled || cfg.Mode == CombatMode.Off);
        if (ImGui.Checkbox("全战斗职业自动恢复循环", ref recover))
        {
            cfg.RecoverRotation = recover;
            cfg.Save(cfg.Fsd);
        }
        ImGui.BeginDisabled(!recover);
        bool single = cfg.SingleGcdRecovery;
        if (ImGui.Checkbox("全职业：每次停手尝试一次基础 GCD（测试）", ref single))
        {
            cfg.SingleGcdRecovery = single;
            cfg.Save(cfg.Fsd);
        }
        ImGui.EndDisabled();
        ImGui.TextWrapped("重启循环后再等 5 秒，若仍无 GCD 且目标正在攻击自己，尝试一次基础技能。补技启动后 15 秒无后续 GCD 判为完全卡死。检测到后续 GCD 后可再次恢复。");
        ImGui.BeginDisabled(cfg.Mode != CombatMode.External);
        bool auto = cfg.RestartRsrInAuto;
        if (ImGui.Checkbox("重启后使用 Auto（自动选敌）", ref auto))
        {
            cfg.RestartRsrInAuto = auto;
            cfg.Save(cfg.Fsd);
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        ImGui.TextWrapped("外部模式未勾选时重启到 Manual，由 FSD 选敌。无法自动识别原模式，请按 RSR 设置选择。Auto 可能切换目标。");
        ImGui.TextWrapped("通常停手 15 秒重新选中、25 秒重启。内置补技开启且冷却持续矛盾时，提前至约 10 秒和 15 秒。");
        ImGui.Separator();
        ImGui.TextWrapped(status);
        ImGui.TextWrapped("最近事件：" + lastEvent);
        ImGui.TextWrapped("本地日志：" + Path.Combine(pi.GetPluginConfigDirectory(), "CombatWatch.jsonl"));
    }
}
