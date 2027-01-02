using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Application.Network;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace CarrotHunt;

// Native movement for the underground leg. This intentionally does not use vnavmesh: vnavmesh has no
// underground mesh. The collision resolver is bypassed only while this engine is actively diving or
// flying. The outbound packet hook is passive (it only remembers the client pointer and forwards
// every packet unchanged) and lets us submit the raw position updates synchronously, like the
// reference plugin does.
internal sealed unsafe class DiveEngine : IDisposable
{
    private const string PositionUpdatePattern = "C7 44 24 ?? ?? ?? ?? ?? F7 D9";
    private const string PositionUpdateInstancePattern =
        "C7 44 24 ?? ?? ?? ?? ?? 48 8D 54 24 ?? 48 C7 44 24 ?? ?? ?? ?? ?? 0F 11 44 24";
    private const string CollisionPattern =
        "48 89 74 24 ?? 48 89 7C 24 ?? 55 41 56 41 57 48 8D AC 24 ?? ?? ?? ?? 48 81 EC ?? ?? ?? ?? F3 0F 10 42";
    // The client stores a 2-bit movement state in the high word of the position packet's Move
    // field. The reference plugin reads these same game functions. They are optional: if a game
    // update changes either signature, basic underground movement still initializes and the
    // diagnostic log explicitly reports that the native state is unavailable.
    private const string ZoneMoveStateBasePattern =
        "48 8D 0D ?? ?? ?? ?? E9 ?? ?? ?? ?? CC CC CC CC CC CC CC CC CC CC CC CC CC CC CC CC CC CC CC CC 48 89 5C 24 ?? 57 48 83 EC ?? 48 8B B9";
    private const string ZoneMoveStatePattern = "E8 ?? ?? ?? ?? 66 83 C8 40";
    // Reference traces moved at about 23.4 m/s while mounted underground. This engine always
    // dismounts but uses the same 24 m/s ceiling for travel, direct descent and surfacing.
    // Disconnects were traced to the removed emergency teleport, not to this sustained speed.
    private const float CruiseSpeed = 24f;
    // Probe from well above the character: the old trace ray started only 12 m up, which misses
    // the surface when the player is underground. A long downward ray finds the top collision
    // surface at the requested X/Z; a miss is fail-closed and never produces an upward update.
    private const float GroundProbeClearance = 1024f;
    private const float GroundProbeDistance = 4096f;

    // Allocate for the complete highest field. The wire length intentionally stays at OmenTools'
    // values (40 / 56); extra bytes are only stack padding and are not part of the packet.
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct PositionPacket
    {
        [FieldOffset(0)] public int Opcode;
        [FieldOffset(8)] public uint Length;
        [FieldOffset(32)] public float Rotation;
        [FieldOffset(36)] public uint Move;
        [FieldOffset(40)] public Vector3 Position;
    }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct PositionInstancePacket
    {
        [FieldOffset(0)] public int Opcode;
        [FieldOffset(8)] public uint Length;
        [FieldOffset(32)] public float Rotation;
        [FieldOffset(36)] public float RotationNew;
        [FieldOffset(40)] public uint Move;
        [FieldOffset(44)] public Vector3 Position;
        [FieldOffset(56)] public Vector3 PositionNew;
    }

    private delegate bool SendPacketDelegate(ZoneClient* client, nint packet, uint a3, uint a4, bool prioritize);
    private delegate nint CollisionDelegate(nint moveControl, Vector3* expected, nint controlState,
        Vector3* current, nint collisionFlags, ushort movementType);
    private delegate ushort GetZoneMoveStateDelegate(byte* instance);

    private readonly IObjectTable objects;
    private readonly ICondition conditions;
    private readonly IPluginLog log;
    private readonly Hook<SendPacketDelegate>? sendHook;
    private readonly SendPacketDelegate? sendOriginal;
    private readonly Hook<CollisionDelegate>? collisionHook;
    private readonly CollisionDelegate? collisionOriginal;
    private readonly int positionOpcode, instanceOpcode;
    private readonly GetZoneMoveStateDelegate? getZoneMoveState;
    private readonly nint zoneMoveStateBase;
    private uint moveFlags;
    private int loggedMoveState = -1;
    private long lastDiagnostic;
    private long lastProbeDiagnostic;
    private float lastRawGround;
    private float lastProbeX, lastProbeZ;
    private nint lastClient;
    private Vector3 target, holdPosition, sessionStart, returnAnchor;
    private bool hasTarget, holding;
    private bool returningToGround;
    private float returnGroundY, returnHoldY;
    private bool followTerrain;
    private bool coasting;
    private readonly TerrainMemory terrain = new();
    private float sessionSurfaceY;
    private volatile bool active;
    private long lastError;
    private long firstFailure;
    private int failureCount;
    private string fault = "";
    // Diagnostic-only counters. They do not influence movement decisions. The disconnect reports
    // so far were preceded by a probe miss, so keep independent evidence of what the engine
    // actually commanded, what the local player reported reading back, and how many position
    // packets were submitted during this native session.
    private bool traceStarted;
    private long traceStartMono, traceLastLogMono, traceFrames, traceSent;
    private bool traceHasActual, traceHasCommand;
    private Vector3 traceLastActual, traceLastCommand;
    private double traceActualPath, traceCommandPath, traceUp, traceDown, tracePeakActualSpeed;
    private TerrainMoveState lastTerrainState;

    public bool Available { get; }
    public string Error { get; } = "";
    public bool Active => active;
    public bool Faulted => fault.Length != 0;
    public string Fault => fault;
    public bool GroundUnavailable => active && followTerrain && lastTerrainState == TerrainMoveState.WaitingForGround;
    public bool ReturningToGround => active && returningToGround;
    public bool Coasting => active && coasting;
    public float CoastingDistance { get; private set; }
    // While true the smooth return keeps hovering at the height where it was paused. The plugin
    // raises this as soon as another player is loaded and lowers it only after everyone leaves.
    private bool returnPaused;
    public bool ReturnPaused
    {
        get => returnPaused;
        set
        {
            if (value && !returnPaused)
                returnHoldY = objects.LocalPlayer is { Address: not 0 } player ? player.Position.Y : traceLastActual.Y;
            returnPaused = value;
        }
    }

    public DiveEngine(IGameInteropProvider interop, ISigScanner signatures, IObjectTable objects,
        ICondition conditions, IPluginLog log)
    {
        this.objects = objects;
        this.conditions = conditions;
        this.log = log;
        Hook<SendPacketDelegate>? send = null;
        Hook<CollisionDelegate>? collision = null;
        try
        {
            positionOpcode = Marshal.ReadInt32(signatures.ScanText(PositionUpdatePattern) + 4);
            instanceOpcode = Marshal.ReadInt32(signatures.ScanText(PositionUpdateInstancePattern) + 4);
            if (positionOpcode is <= 0 or > ushort.MaxValue || instanceOpcode is <= 0 or > ushort.MaxValue ||
                positionOpcode == instanceOpcode)
                throw new InvalidOperationException($"无效的位置包操作码：{positionOpcode:X4}/{instanceOpcode:X4}");
            var collisionAddress = signatures.ScanText(CollisionPattern);
            if (collisionAddress == nint.Zero) throw new InvalidOperationException("未找到碰撞解析函数");

            send = interop.HookFromAddress((nint)ZoneClient.MemberFunctionPointers.SendPacket,
                (SendPacketDelegate)OnSendPacket);
            sendOriginal = send.Original;
            collision = interop.HookFromAddress(collisionAddress, (CollisionDelegate)OnCollision);
            collisionOriginal = collision.Original;
            send.Enable();
            sendHook = send;
            collisionHook = collision;
            Available = true;
            try
            {
                var stateBase = signatures.GetStaticAddressFromSig(ZoneMoveStateBasePattern);
                var stateFunction = signatures.ScanText(ZoneMoveStatePattern);
                if (stateBase != nint.Zero && stateFunction != nint.Zero)
                {
                    zoneMoveStateBase = stateBase;
                    getZoneMoveState = Marshal.GetDelegateForFunctionPointer<GetZoneMoveStateDelegate>(stateFunction);
                    log.Information($"[DiveNative] 位置操作码={positionOpcode:X4}/{instanceOpcode:X4}，区域移动状态可读取");
                }
                else log.Warning("[DiveNative] 未找到区域移动状态签名，位置包移动状态将使用 0");
            }
            catch (Exception ex)
            {
                log.Warning(ex, "[DiveNative] 区域移动状态不可用，位置包移动状态将使用 0");
            }
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            try { collision?.Dispose(); } catch { }
            try { send?.Dispose(); } catch { }
            log.Warning(ex, "地下移动初始化失败，地下模式不可用。");
        }
    }

    private bool OnSendPacket(ZoneClient* client, nint packet, uint a3, uint a4, bool prioritize)
    {
        if (client != null) lastClient = (nint)client;
        // While diving, the game's own movement updates still describe the last grounded position
        // (or a fall). The reference prevents those conflicting updates. Our hand-built packets go
        // through sendOriginal, so they are not affected by this filter.
        if (active && packet != 0)
        {
            int opcode = *(int*)packet;
            if (opcode == positionOpcode || opcode == instanceOpcode) return true;
        }
        return sendOriginal!(client, packet, a3, a4, prioritize);
    }

    private nint OnCollision(nint moveControl, Vector3* expected, nint controlState, Vector3* current,
        nint collisionFlags, ushort movementType)
    {
        if (active) return nint.Zero;
        return collisionOriginal!(moveControl, expected, controlState, current, collisionFlags, movementType);
    }

    private bool SendPosition(Vector3 pos, float rotation)
    {
        var send = sendOriginal;
        var client = lastClient;
        if (send == null || client == 0) return false;
        uint flags = 0;
        if (getZoneMoveState != null && zoneMoveStateBase != nint.Zero)
        {
            try
            {
                uint state = (uint)(getZoneMoveState((byte*)zoneMoveStateBase) % 4);
                flags = state << 16;
                if (state != loggedMoveState)
                {
                    log.Information($"[DiveNative] 位置包区域移动状态={state}，Move=0x{flags:X8}");
                    loggedMoveState = (int)state;
                }
            }
            catch (Exception ex)
            {
                log.Warning(ex, "[DiveNative] 读取区域移动状态失败，本次位置包使用 Move=0");
                flags = 0;
            }
        }
        moveFlags = flags;
        if (conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BoundByDuty56] ||
            conditions[ConditionFlag.BoundByDuty95])
        {
            var packet = new PositionInstancePacket
            {
                Opcode = instanceOpcode,
                Length = 56,
                Rotation = rotation,
                RotationNew = rotation,
                Move = flags,
                Position = pos,
                PositionNew = pos,
            };
            send((ZoneClient*)client, (nint)(&packet), 0, 0x9876543, true);
        }
        else
        {
            var packet = new PositionPacket
            {
                Opcode = positionOpcode,
                Length = 40,
                Rotation = rotation,
                Move = flags,
                Position = pos,
            };
            send((ZoneClient*)client, (nint)(&packet), 0, 0x9876543, true);
        }
        return true;
    }

    private bool Place(Vector3 pos, float rotation)
    {
        var player = objects.LocalPlayer;
        var controller = DiveControllerAccess.Controller();
        if (player == null || player.Address == 0 || controller == null) return ReportFailure("角色或移动控制器不可用");
        if (sendOriginal == null || lastClient == 0) return ReportFailure("尚未捕获游戏的发送通道，位置包没有发出");
        if (!DiveMotionGuard.WithinStep(player.Position, pos))
            return ReportFailure($"拒绝超限位置跳变（当前 {player.Position}，请求 {pos}）");
        try
        {
            DiveControllerAccess.PrepareForPlace(controller);
            ((BattleChara*)player.Address)->SetPosition(pos.X, pos.Y, pos.Z);
            // The collision bypass stops the game from resolving a floor, not from integrating its
            // own falling velocity. Leaving that velocity untouched lets native gravity accelerate
            // downwards and fight every upward terrain update. Our position is authoritative here.
            DiveControllerAccess.ClearVerticalVelocity(controller);
            if (!SendPosition(pos, rotation)) return ReportFailure("位置包发送失败");
            if (traceStarted)
            {
                if (traceHasCommand) traceCommandPath += (pos - traceLastCommand).Length();
                traceLastCommand = pos;
                traceHasCommand = true;
                traceSent++;
            }
            firstFailure = 0;
            failureCount = 0;
            if (fault.Length != 0)
            {
                log.Information($"[DiveNative] 位置同步已恢复（此前：{fault}）");
                fault = "";
            }
            return true;
        }
        catch (Exception ex)
        {
            var now = Environment.TickCount64;
            if (now - lastError >= 5000)
            {
                lastError = now;
                log.Warning(ex, "同步地下位置失败");
            }
            return ReportFailure("发送位置更新时出现异常：" + ex.Message);
        }
    }

    private bool ReportFailure(string message)
    {
        var now = Environment.TickCount64;
        if (firstFailure == 0) firstFailure = now;
        if (++failureCount < 3 || now - firstFailure < 1500) return false;
        if (fault.Length == 0)
        {
            fault = message;
            log.Error("地下移动故障：" + message);
        }
        return false;
    }

    public bool MoveTo(Vector3 goal, bool followGround = false, float depth = 40f)
    {
        if (!Available) return false;
        if (!active)
        {
            var player = objects.LocalPlayer;
            var controller = DiveControllerAccess.Controller();
            if (player == null || controller == null) return false;
            try
            {
                sessionStart = player.Position;
                sessionSurfaceY = sessionStart.Y;
                collisionHook!.Enable();
                active = true;
                lastDiagnostic = 0;
                traceStarted = true;
                traceStartMono = traceLastLogMono = Environment.TickCount64;
                traceFrames = traceSent = 0;
                traceHasActual = traceHasCommand = false;
                traceLastActual = traceLastCommand = player.Position;
                traceActualPath = traceCommandPath = traceUp = traceDown = tracePeakActualSpeed = 0;
                lastTerrainState = default;
                DiveControllerAccess.SetMovementInputLocked(controller, true);
                log.Information($"[DiveNative] 启用地下控制：地形跟随={followGround}，原生移动状态可用={getZoneMoveState != null}，位置=({sessionStart.X:F2},{sessionStart.Y:F2},{sessionStart.Z:F2})");
            }
            catch (Exception ex)
            {
                active = false;
                try { collisionHook?.Disable(); } catch { }
                log.Warning(ex, "启用地下列车失败");
                return false;
            }
        }
        target = goal;
        hasTarget = true;
        holding = false;
        returningToGround = false;
        ReturnPaused = false;
        if (!followGround) ClearCoasting();
        if (followGround)
        {
            // MoveTo is called every frame of a terrain leg, and an intentional Ascend followed by
            // an enemy/player Retreat toggles followGround off and on. Only a fresh native-control
            // session (or a depth change inside TerrainMemory) may replace the follower. Keeping
            // the same object preserves its trusted ground through the direct ascent.
            terrain.Enter(depth, sessionSurfaceY);
            followTerrain = true;
        }
        else followTerrain = false;
        return true;
    }

    // Keep the body pinned while scanning or waiting. Merely stopping updates would let gravity
    // move the character below the intended scan plane.
    public void Hold()
    {
        if (!active) return;
        ClearCoasting();
        returningToGround = false;
        ReturnPaused = false;
        hasTarget = false;
        if (holding) return;
        holdPosition = objects.LocalPlayer?.Position ?? target;
        holding = true;
    }

    // Manual stop while underground: abandon the patrol target and keep the character servo-held
    // at the current position using the same follower (including its trusted-ground memory).
    // During a terrain-following leg this tracks the ground below at the configured depth; during
    // the deliberate direct ascent it pins the current in-air position, like a player pause.
    // Collision bypass and input lock stay enabled until resume or an explicit return to ground.
    public bool Hover(float depth)
    {
        if (!active) return false;
        ClearCoasting();
        returningToGround = false;
        ReturnPaused = false;
        hasTarget = false;
        holding = true;
        holdPosition = objects.LocalPlayer is { Address: not 0 } player ? player.Position : traceLastActual;
        return true;
    }

    private bool ProbeGround(float x, float z, out float groundY)
    {
        groundY = 0f;
        lastProbeX = x;
        lastProbeZ = z;
        try
        {
            var player = objects.LocalPlayer;
            if (player == null || player.Address == 0) return false;
            var origin = new Vector3(x, player.Position.Y + terrain.Follower.Depth + GroundProbeClearance, z);
            if (!BGCollisionModule.RaycastMaterialFilter(origin, -Vector3.UnitY, out RaycastHit hit, GroundProbeDistance))
                return false;
            if (!float.IsFinite(hit.Point.Y)) return false;
            groundY = hit.Point.Y;
            lastRawGround = groundY;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void TickTerrain(Vector3 current, float rotation, float dt)
    {
        var follower = terrain.Follower;
        Vector3 goal;
        if (holding) goal = holdPosition;
        else if (hasTarget) goal = target;
        else return;
        var move = follower.Step(current, goal, holding, dt, ProbeGround);
        lastTerrainState = move.State;
        if (move.State == TerrainMoveState.WaitingForGround)
        {
            long missNow = Environment.TickCount64;
            if (hasTarget && !holding)
            {
                // The ground ahead is temporarily invisible to the ray (typically a gap under a
                // shore or bridge). Do not stop and do not guess an altitude: keep the last Y and
                // collision bypass, and continue along the same straight horizontal line. Only a
                // small per-frame step is ever written; the normal follower resumes immediately
                // once its probe succeeds again.
                var coast = DiveCoast.Next(current, target, dt);
                CoastingDistance = coast.Remaining;
                // Remaining==0 also covers the final small step onto the target column, which
                // must still be written once. Only an already-stationary current==next stays put.
                bool advance = Vector3.DistanceSquared(coast.Position, current) > 0.0000001f;
                coasting = advance && coast.Remaining > 0f;
                if (advance)
                {
                    bool placed = Place(coast.Position, rotation);
                    if (coasting && placed && missNow - lastProbeDiagnostic >= 500)
                    {
                        lastProbeDiagnostic = missNow;
                        log.Warning($"[DiveCoast] 地面暂不可探测，保持高度沿直线向候选点续飞 local=({current.X:F2},{current.Y:F2},{current.Z:F2}) target=({target.X:F2},{target.Z:F2}) remaining={CoastingDistance:F2}m keepY={current.Y:F2} depth={follower.Depth:F1} trustedGround={follower.TrustedGround:F2}");
                    }
                    return;
                }
            }
            // Holding (manual stop, scanning, waiting) or already at the candidate's column: pin
            // the body at the last observed position and keep retrying. Still never relocate it.
            ClearCoasting();
            Place(current, rotation);
            if (missNow - lastProbeDiagnostic >= 500)
            {
                lastProbeDiagnostic = missNow;
                log.Warning($"[DiveDiag] 地面探针未命中，已原地保护并重试 local=({current.X:F2},{current.Y:F2},{current.Z:F2}) probe=({lastProbeX:F2},{lastProbeZ:F2}) depth={follower.Depth:F1} trustedGround={follower.TrustedGround:F2} rawGround={lastRawGround:F2}");
            }
            return;
        }
        // A valid probe result recovered the ground lock. Stop coasting on this same frame; the
        // ordinary terrain move below is authoritative for altitude and horizontal progress.
        ClearCoasting();
        // A valid probe result recovered the ground lock. Send the safe position every active frame
        // even when it is already equal to the observed position: the game can pull the character
        // down between frames, and skipping the "unchanged" command lets gravity accumulate until
        // the correction becomes a large vertical spike. Do not clear the failure streak here:
        // only a successful Place does that. A probe may succeed while position synchronization
        // still fails, and those consecutive failures must be allowed to become a recoverable fault.
        Place(move.Position, rotation);
        long now = Environment.TickCount64;
        if (now - lastDiagnostic >= 1000)
        {
            lastDiagnostic = now;
            log.Information($"[DiveDiag] local=({current.X:F2},{current.Y:F2},{current.Z:F2}) trustedGround={follower.TrustedGround:F2} rawGround={lastRawGround:F2} command=({move.Position.X:F2},{move.Position.Y:F2},{move.Position.Z:F2}) state={move.State} move=0x{moveFlags:X8}");
        }
    }

    public void Tick(float deltaSeconds)
    {
        if (!active) return;
        // Drop any native fall speed accumulated since the previous update. The terrain follower
        // also sends its safe position every frame, so gravity cannot freely sag below the ceiling
        // while the servo is idle at its anchor or at the requested depth.
        var controller = DiveControllerAccess.Controller();
        if (controller != null) DiveControllerAccess.ClearVerticalVelocity(controller);
        var player = objects.LocalPlayer;
        if (player != null && player.Address != 0) TraceTick(player.Position, deltaSeconds);
        if (returningToGround)
        {
            if (player == null || player.Address == 0)
            {
                ReportFailure("返回地面途中角色暂时不可用");
                return;
            }
            TickGroundReturn(player.Position, player.Rotation, deltaSeconds);
            return;
        }
        if (player == null || player.Address == 0)
        {
            ReportFailure("角色暂时不可用");
            return;
        }
        var current = player.Position;
        if (followTerrain)
        {
            TickTerrain(current, player.Rotation, Math.Clamp(deltaSeconds, 0.001f, 0.1f));
            return;
        }
        if (holding)
        {
            if (Vector3.DistanceSquared(current, holdPosition) > 0.0001f) Place(holdPosition, player.Rotation);
            return;
        }
        if (!hasTarget) return;
        var delta = target - current;
        var distance = delta.Length();
        if (distance < 0.12f)
        {
            if (!Place(target, player.Rotation)) return;
            hasTarget = false;
            holding = true;
            holdPosition = target;
            return;
        }
        float dt = Math.Clamp(deltaSeconds, 0.001f, 0.1f);
        float step = CruiseSpeed * dt;
        Vector3 next;
        float horizontalSq = delta.X * delta.X + delta.Z * delta.Z;
        if (delta.Y < 0f)
        {
            // Descend vertically before crossing ground whenever the next point is lower.
            float vertical = Math.Min(step, -delta.Y);
            next = new Vector3(current.X, current.Y - vertical, current.Z);
        }
        else if (horizontalSq > 0.0001f)
        {
            // When climbing, move at scan altitude only over the destination, then rise vertically.
            float horizontal = MathF.Sqrt(horizontalSq);
            float along = Math.Min(step, horizontal);
            next = new Vector3(current.X + delta.X / horizontal * along, current.Y, current.Z + delta.Z / horizontal * along);
        }
        else
        {
            float vertical = Math.Min(step, delta.Y);
            next = new Vector3(target.X, current.Y + vertical, target.Z);
        }
        Place(next, player.Rotation);
    }

    // Move vertically towards the trusted terrain height at this column at the normal ascent
    // speed. This replaces the old single-packet "recover to start" teleport entirely. There is
    // no horizontal motion and no historical start coordinate involved. The collision bypass is
    // released only on the frame the climber reaches the surface, so a pause or sync failure
    // remains protected at its current height.
    private void TickGroundReturn(Vector3 current, float rotation, float deltaSeconds)
    {
        if (!float.IsFinite(returnGroundY) || !float.IsFinite(returnHoldY))
        {
            ReportFailure("没有可用的可信地面高度，继续保持原地保护");
            return;
        }
        if (ReturnPaused)
        {
            // Pause at the exact altitude where the player was first observed, not wherever
            // gravity would pull the character while waiting. The correction is local and tiny.
            var waitAt = new Vector3(current.X, returnHoldY, current.Z);
            if (Vector3.DistanceSquared(current, waitAt) > 0.000001f) Place(waitAt, rotation);
            return;
        }
        if (current.Y >= returnGroundY - TerrainFollower.Tolerance)
        {
            log.Information($"[DiveNative] 已连续上浮到可信地面高度，交还原生移动；全程无传送");
            Deactivate();
            return;
        }
        float nextY = DiveMotionGuard.NextAscentY(current.Y, returnGroundY, deltaSeconds);
        Place(new Vector3(returnAnchor.X, nextY, returnAnchor.Z), rotation);
    }

    public void Release()
    {
        ClearCoasting();
        hasTarget = false;
        holding = false;
        returningToGround = false;
        ReturnPaused = false;
        if (!active) return;
        Deactivate();
    }

    private void Deactivate()
    {
        TraceSummary();
        ClearCoasting();
        active = false;
        returningToGround = false;
        ReturnPaused = false;
        followTerrain = false;
        terrain.Reset();
        firstFailure = 0;
        failureCount = 0;
        fault = "";
        try
        {
            var controller = DiveControllerAccess.Controller();
            if (controller != null) DiveControllerAccess.SetMovementInputLocked(controller, false);
        }
        catch (Exception ex) { log.Warning(ex, "恢复移动输入失败"); }
        try { collisionHook?.Disable(); } catch (Exception ex) { log.Warning(ex, "关闭地下移动失败"); }
    }

    private void ClearCoasting()
    {
        coasting = false;
        CoastingDistance = 0f;
    }

    private void TraceTick(Vector3 current, float dt)
    {
        if (!traceStarted) return;
        traceFrames++;
        if (traceHasActual)
        {
            var delta = current - traceLastActual;
            var length = delta.Length();
            traceActualPath += length;
            if (delta.Y > 0f) traceUp += delta.Y;
            else traceDown -= delta.Y;
            var speed = length / Math.Clamp(dt, 0.001f, 0.25f);
            if (float.IsFinite(speed) && speed > tracePeakActualSpeed) tracePeakActualSpeed = speed;
        }
        traceLastActual = current;
        traceHasActual = true;
        var now = Environment.TickCount64;
        if (now - traceLastLogMono < 1000) return;
        traceLastLogMono = now;
        var mode = returningToGround ? (ReturnPaused ? "return-paused" : "return-up") : coasting ? "coast" : followTerrain ? "terrain" : holding ? "hold" : hasTarget ? "direct" : "idle";
        var wanted = hasTarget ? target : holdPosition;
        var extra = followTerrain ? $" terrainState={lastTerrainState} depth={terrain.Follower.Depth:F1} trustedGround={terrain.Follower.TrustedGround:F2} rawGround={lastRawGround:F2}" : "";
        log.Information($"[DiveTrace] t={now - traceStartMono}ms mode={mode} frames={traceFrames} sent={traceSent} local=({current.X:F2},{current.Y:F2},{current.Z:F2}) wanted=({wanted.X:F2},{wanted.Y:F2},{wanted.Z:F2}) move=0x{moveFlags:X8} actualPath={traceActualPath:F1}m commandPath={traceCommandPath:F1}m actualUp={traceUp:F1}m actualDown={traceDown:F1}m peakActualSpeed={tracePeakActualSpeed:F2}m/s{extra}");
    }

    private void TraceSummary()
    {
        if (!traceStarted) return;
        var now = Environment.TickCount64;
        log.Information($"[DiveSummary] elapsed={now - traceStartMono}ms frames={traceFrames} sent={traceSent} actualPath={traceActualPath:F1}m commandPath={traceCommandPath:F1}m actualUp={traceUp:F1}m actualDown={traceDown:F1}m peakActualSpeed={tracePeakActualSpeed:F2}m/s endLocal=({traceLastActual.X:F2},{traceLastActual.Y:F2},{traceLastActual.Z:F2}) fault={fault}");
        traceStarted = false;
    }

    // Explicit request to surface. This only selects a destination altitude and begins the smooth
    // vertical climb in TickGroundReturn; it never writes a distant coordinate. The trusted ground
    // history belongs to the follower at the current column, so roofs encountered during the dive
    // are not adopted as a new surface just because the player presses a button.
    public bool BeginGroundReturn()
    {
        if (!active) return false;
        try
        {
            var player = objects.LocalPlayer;
            if (player == null || player.Address == 0) return false;
            if (!followTerrain || terrain.Follower == null) return false;
            // A miss means the trusted height belongs to an earlier column. Never use it to guess a
            // release altitude here. Stay protected and let the caller retry after ground returns.
            if (lastTerrainState == TerrainMoveState.WaitingForGround || coasting) return false;
            float ground = terrain.Follower.TrustedGround;
            if (!float.IsFinite(ground) || !float.IsFinite(player.Position.Y)) return false;
            returnAnchor = player.Position;
            returnGroundY = ground;
            returnHoldY = player.Position.Y;
            ClearCoasting();
            returnPaused = false;
            returningToGround = true;
            hasTarget = false;
            holding = false;
            log.Information($"[DiveNative] 开始原地限速上浮返回地面：当前=({player.Position.X:F2},{player.Position.Y:F2},{player.Position.Z:F2}) 目标高度={ground:F2} 距离={MathF.Max(0f, ground - player.Position.Y):F2}m，全程无传送");
            return true;
        }
        catch (Exception ex)
        {
            ReportFailure("准备原地返回地面时出错：" + ex.Message);
            return false;
        }
    }

    public void Dispose()
    {
        // NEVER teleport on unload. Releasing collision underground can drop the character, but a
        // remote position packet is worse: it is exactly the jump that makes the server disconnect.
        // Keep disposal side-effect free apart from restoring local hooks; the UI warns before this.
        try { if (active) log.Warning("[DiveNative] 地下控制仍激活时插件被卸载；不传送，仅恢复本地钩子"); } catch { }
        try { if (active) Deactivate(); } catch { }
        var send = sendHook;
        if (send != null)
        {
            try { if (send.IsEnabled) send.Disable(); } catch { }
            try { send.Dispose(); } catch { }
        }
        var collision = collisionHook;
        if (collision != null)
        {
            try { if (collision.IsEnabled) collision.Disable(); } catch { }
            try { collision.Dispose(); } catch { }
        }
    }
}
