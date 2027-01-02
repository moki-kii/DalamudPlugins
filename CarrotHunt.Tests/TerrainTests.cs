using System.Numerics;
using CarrotHunt;

// Pure offline tests for the live terrain follower. The native ray and position packets are not
// executed here; these tests supply explicit ground heights at every requested X/Z.
internal static class TerrainTests
{
    private const float Tol = TerrainFollower.Tolerance + 0.0003f;

    public static void Run(Action<bool, string> check)
    {
        check(TerrainFollower.Speed == 24f && TerrainFollower.AscentSpeed == 24f,
            "地形: 排除紧急传送根因后，水平、下降与上浮统一恢复24米每秒");
        check(MathF.Abs(TerrainFollower.Speed * (1f / 60f) - 0.4f) < 1e-5f,
            "地形: 60帧下单帧巡航预算为0.4米");
        // Flat ground: first sink vertically without drifting sideways, then cruise at G - depth.
        {
            const float ground = 100f;
            var f = new TerrainFollower(40f);
            var p = new Vector3(0, ground, 0);
            var target = new Vector3(60, 999, 0);
            var first = f.Step(p, target, false, 0.1f, (float x, float z, out float y) => { y = ground; return true; });
            check(first.State == TerrainMoveState.Adjusting &&
                first.Position == new Vector3(0, ground - TerrainFollower.Speed * 0.1f, 0),
                "地形: 地下移动先从地面垂直下潜，不横移");
            bool submerged = false, invariant = true, horizontalOnlyWhenReady = true, arrived = false;
            for (int i = 0; i < 200; i++)
            {
                var m = f.Step(p, target, false, 0.1f, (float x, float z, out float y) => { y = ground; return true; });
                if (m.Position.X != p.X || m.Position.Z != p.Z)
                    if (p.Y > ground - 40f + Tol) horizontalOnlyWhenReady = false;
                if (m.Position.Y <= ground - 40f + Tol) submerged = true;
                if (submerged && m.Position.Y > ground - 40f + Tol) invariant = false;
                if (MathF.Abs(m.Position.X - p.X) > TerrainFollower.Speed * 0.1f + 1e-4f) invariant = false;
                p = m.Position;
                if (m.State == TerrainMoveState.Arrived) { arrived = true; break; }
            }
            check(arrived && horizontalOnlyWhenReady && invariant && submerged && p == new Vector3(60, 60, 0),
                "地形: 平地降到设定深度后水平巡航并停在目标下方");
        }

        // Continuously varying hills, including rising and falling ground. The target's Y is
        // deliberately nonsense: only its X/Z and the live ground supply the altitude.
        {
            static float Rolling(float x, float z) =>
                30f + 12f * MathF.Sin(x * 0.065f) + 8f * MathF.Cos(z * 0.09f) + 0.11f * x - 0.06f * z
                + 0.0008f * x * x;
            const float depth = 40f;
            var f = new TerrainFollower(depth);
            var p = new Vector3(0, Rolling(0, 0), 0);
            var target = new Vector3(155, -5000, -85);
            bool submerged = false, neverShallow = true, neverMissing = true, budget = true, sawClimb = false, sawFall = false;
            float previousClearance = depth;
            bool arrived = false;
            int ticks = 0;
            for (; ticks < 5000; ticks++)
            {
                var m = f.Step(p, target, false, 1f / 30f, (float x, float z, out float y) =>
                { y = Rolling(x, z); return float.IsFinite(y); });
                if (m.State == TerrainMoveState.WaitingForGround) { neverMissing = false; break; }
                float clearance = Rolling(m.Position.X, m.Position.Z) - m.Position.Y;
                if (m.Position.Y <= Rolling(p.X, p.Z) - depth + Tol) submerged = true;
                if (submerged && m.Position.Y > Rolling(m.Position.X, m.Position.Z) - depth + Tol) neverShallow = false;
                if (m.Position.Y < p.Y - 0.0001f) sawFall = true;
                if (m.Position.Y > p.Y + 0.0001f) sawClimb = true;
                previousClearance = clearance;
                float moved = Vector3.Distance(m.Position, p);
                // Horizontal, downward and upward travel all use the restored 24 m/s ceiling.
                // Upward movement may be applied in addition to horizontal movement in one update.
                float maxMoved = MathF.Sqrt(MathF.Pow(TerrainFollower.Speed / 30f, 2f) +
                    MathF.Pow(TerrainFollower.AscentSpeed / 30f, 2f));
                if (moved > maxMoved + 0.001f) budget = false;
                p = m.Position;
                if (m.State == TerrainMoveState.Arrived) { arrived = true; break; }
            }
            float desired = Rolling(target.X, target.Z) - depth;
            check(neverMissing && submerged && neverShallow && budget && arrived && ticks < 5000 &&
                MathF.Abs(p.X - target.X) <= 0.12f + Tol && MathF.Abs(p.Z - target.Z) <= 0.12f + Tol &&
                MathF.Abs(p.Y - desired) <= Tol && sawFall && sawClimb,
                $"地形: 起伏地形全程实时跟随且不露出设定深度 [ticks={ticks}, y={p.Y:F3}]");
        }

        // A tower/roof is the highest collision surface returned by the downward ray, but it is
        // not ground rising beneath our feet. Crossing underneath must never lift the character
        // forty metres to roofY - depth: that was the tower leak. Stay at the last trusted ground.
        {
            static float TowerRoof(float x, float z) => x >= 5f && x <= 15f ? 50f : 0f;
            const float depth = 40f;
            var f = new TerrainFollower(depth);
            var p = new Vector3(0, 0, 0);
            var target = new Vector3(24, 500, 0);
            bool submerged = false, neverRose = true, sawUnderRoof = false, arrived = false;
            int ticks = 0;
            for (; ticks < 500; ticks++)
            {
                var m = f.Step(p, target, false, 1f / 60f, (float x, float z, out float y) => { y = TowerRoof(x, z); return true; });
                if (m.Position.Y <= -depth + Tol) submerged = true;
                if (submerged && m.Position.Y > -depth + Tol) neverRose = false;
                if (TowerRoof(m.Position.X, m.Position.Z) >= 50f && m.Position.Y <= -depth + Tol) sawUnderRoof = true;
                p = m.Position;
                if (m.State == TerrainMoveState.Arrived) { arrived = true; break; }
            }
            check(arrived && submerged && neverRose && sawUnderRoof && p == new Vector3(24, -40, 0),
                $"地形: 塔下经过时拒绝把屋顶当作坡面而把人托出地面 [ticks={ticks}, y={p.Y:F3}]");
        }

        // Manual hold keeps the trusted-ground history. A roof crossing must not raise the body,
        // and resuming the same follower continues underground to the original destination.
        {
            static float Roof(float x) => x >= 5f && x <= 15f ? 50f : 0f;
            const float depth = 40f;
            var f = new TerrainFollower(depth);
            var p = new Vector3(0, 0, 0);
            bool Probe(float x, float z, out float y) { y = Roof(x); return true; }
            for (int i = 0; i < 1000 && p.X < 6f; i++)
            {
                var move = f.Step(p, new Vector3(10, 0, 0), false, 1f / 60f, Probe);
                if (move.State == TerrainMoveState.WaitingForGround) throw new Exception("悬停回归测试: 接近屋顶时意外丢失地面");
                p = move.Position;
            }
            check(p.X >= 6f && p.X < 16f && p.Y <= -depth + Tol,
                $"地形: 先正常移动到高塔下方并保持深度 [x={p.X:F2}, y={p.Y:F3}]");
            var anchor = p;
            bool held = true;
            for (int i = 0; i < 180; i++)
            {
                var move = f.Step(p, anchor, true, 1f / 60f, Probe);
                if (move.State != TerrainMoveState.Arrived || move.Position != anchor) held = false;
                p = move.Position;
            }
            check(held && p == anchor && f.TrustedGround == 0f,
                "地形: 塔下悬停沿用可信地面，不被屋顶抬升且位置不动");
            var target = new Vector3(24, 500, 0);
            bool resumed = false, stillHidden = true;
            for (int i = 0; i < 1000; i++)
            {
                var move = f.Step(p, target, false, 1f / 60f, Probe);
                if (move.State == TerrainMoveState.WaitingForGround) break;
                if (move.Position.Y > -depth + Tol) stillHidden = false;
                p = move.Position;
                if (move.State == TerrainMoveState.Arrived) { resumed = true; break; }
            }
            check(resumed && stillHidden && p == new Vector3(24, -40, 0),
                $"地形: 塔下悬停后原地恢复并沿原路线继续到目标下方 [x={p.X:F2}, y={p.Y:F3}]");
        }

        // Cliff down: pre-descent happens at the current column before crossing the lip. It may be
        // deeper than requested, which is safe; it must never cut the corner and expose the player.
        {
            static float StepDown(float x, float z) => x < 5f ? 0f : -80f;
            const float depth = 40f;
            var f = new TerrainFollower(depth);
            var p = new Vector3(0, 0, 0);
            var target = new Vector3(10, 500, 0);
            bool submerged = false, neverShallow = true, preDescended = false, arrived = false;
            for (int i = 0; i < 500; i++)
            {
                var m = f.Step(p, target, false, 0.1f, (float x, float z, out float y) => { y = StepDown(x, z); return true; });
                if (m.Position.Y <= StepDown(p.X, p.Z) - depth + Tol) submerged = true;
                if (submerged && m.Position.Y > StepDown(m.Position.X, m.Position.Z) - depth + Tol) neverShallow = false;
                if (p.X < 5f && m.Position.X == p.X && m.Position.Z == p.Z && m.Position.Y < -depth - 1f) preDescended = true;
                p = m.Position;
                if (m.State == TerrainMoveState.Arrived) { arrived = true; break; }
            }
            check(arrived && submerged && neverShallow && preDescended && p == new Vector3(10, -120, 0),
                "地形: 下坡前先在原地加深，宁可更深也不露出地面");
        }

        // Unknown ground: a missing current/forward probe freezes the position. It is not treated as
        // flat ground at Y=0 and never produces an upward move.
        {
            var f = new TerrainFollower(40f);
            var p = new Vector3(0, -40, 0);
            var target = new Vector3(20, 0, 0);
            var forward = f.Step(p, target, false, 0.1f, (float x, float z, out float y) =>
            { y = 0; return x < 0.05f; });
            check(forward.State == TerrainMoveState.WaitingForGround && forward.Position == p,
                "地形: 前方探不到地面时原地等待，不前进不上浮");
            var here = f.Step(p, target, false, 0.1f, (float x, float z, out float y) => { y = -999; return false; });
            check(here.State == TerrainMoveState.WaitingForGround && here.Position == p,
                "地形: 脚下探不到地面时保持最后位置，不使用无效高度");
            var hold = f.Step(p, p, true, 0.1f, (float x, float z, out float y) => { y = 9999; return false; });
            check(hold.State == TerrainMoveState.WaitingForGround && hold.Position == p,
                "地形: 地下悬停留空时不会按非法高度上浮");
            var resumed = f.Step(p, target, false, 0.1f, (float x, float z, out float y) => { y = 0; return true; });
            check(resumed.State == TerrainMoveState.Moving && resumed.Position.X > p.X && resumed.Position.Y == -40,
                "地形: 探测恢复后从原位置继续");
        }

        // Anchored Hold continuously follows the live surface both upward and downward.
        {
            float ground = 0f;
            var f = new TerrainFollower(40f);
            var holdAt = new Vector3(7, -40, -3);
            var p = holdAt;
            bool Probe(float x, float z, out float y) { y = ground; return true; }
            ground = 20f;
            var rising = f.Step(p, holdAt, true, 0.1f, Probe);
            check(rising.State == TerrainMoveState.Adjusting &&
                MathF.Abs(rising.Position.Y - (-40f + TerrainFollower.AscentSpeed * 0.1f)) < 1e-4f &&
                rising.Position.X == 7 && rising.Position.Z == -3,
                "地形: 脚下地面升高时悬停原地向上修正");
            float maxY = float.MinValue;
            for (int i = 0; i < 20; i++) { p = f.Step(p, holdAt, true, 0.1f, Probe).Position; maxY = MathF.Max(maxY, p.Y); }
            check(MathF.Abs(p.Y - (20f - 40f)) <= Tol && maxY <= -20f + Tol,
                "地形: 悬停上修不超过新高地下的设定深度");
            ground = -10f;
            var falling = f.Step(p, holdAt, true, 0.1f, Probe);
            check(falling.State == TerrainMoveState.Adjusting &&
                MathF.Abs(falling.Position.Y - (p.Y - TerrainFollower.Speed * 0.1f)) < 1e-4f,
                "地形: 脚下地面降低时悬停原地向下修正");
            for (int i = 0; i < 40; i++) p = f.Step(p, holdAt, true, 0.1f, Probe).Position;
            check(p == new Vector3(7, -50, -3), "地形: 悬停最终停在新地面以下设定深度");
        }

        // Mid-route changes without waiting for arrival or Hold.
        {
            float ground = 0f;
            var f = new TerrainFollower(40f);
            var target = new Vector3(100, 0, 0);
            bool Probe(float x, float z, out float y) { y = ground; return true; }
            var p = new Vector3(10, -40, 0);
            ground = 20f;
            var rise = f.Step(p, target, false, 0.1f, Probe);
            check(rise.State == TerrainMoveState.Moving &&
                MathF.Abs(rise.Position.Y - (-40f + TerrainFollower.AscentSpeed * 0.1f)) < 1e-4f &&
                rise.Position.X > 10 && rise.Position.X <= 10f + TerrainFollower.Speed * 0.1f + 1e-4f && rise.Position.Z == 0,
                "地形: 途中地面升高时一边前进一边按上浮预算追上新高地");
            p = rise.Position;
            bool neverAboveGround = true, arrived = false;
            for (int i = 0; i < 200; i++)
            {
                var m = f.Step(p, target, false, 0.1f, Probe);
                // The ground plane changes abruptly here. While sinking toward the new, lower
                // clearance the follower may temporarily be less deeply buried, but must stay
                // below the real surface the whole time and recover to the requested depth.
                if (m.Position.Y >= ground) neverAboveGround = false;
                p = m.Position;
                if (i == 1) ground = -30f;
                if (m.State == TerrainMoveState.Arrived) { arrived = true; break; }
            }
            check(neverAboveGround && arrived && p == new Vector3(100, -70, 0),
                $"地形: 途中地面先升后骤降，不穿出地表并修正到新深度 [aboveGround={neverAboveGround}, arrived={arrived}, pos={p}]");
            ground = -30f;
            p = new Vector3(50, -70, 0);
            ground = -30.8f;
            var sink = f.Step(p, target, false, 0.1f, Probe);
            check(sink.State == TerrainMoveState.Adjusting && sink.Position.X == p.X && sink.Position.Y < p.Y,
                "地形: 途中地面下降时先原地加深再继续水平移动");
        }

        // Manual stop mid-patrol: Drop the old destination and anchor a fresh follower at the
        // current horizontal position and depth. Even with native gravity sagging the body after
        // every placement, the hover stays at that spot instead of drifting to the old waypoint.
        {
            const float depth = 35f, ground = 30f, dt = 1f / 60f, sag = 0.235f;
            var anchor = new Vector3(23f, ground - depth, -11f);
            var follower = new TerrainFollower(depth);
            var p = anchor with { Y = anchor.Y - sag };
            bool Probe(float x, float z, out float y) { y = ground; return true; }
            bool fixedSpot = true, neverAboveTarget = true, settled = false;
            for (int i = 0; i < 120; i++)
            {
                var hold = follower.Step(p, anchor, true, dt, Probe);
                if (hold.Position.X != anchor.X || hold.Position.Z != anchor.Z) fixedSpot = false;
                if (hold.Position.Y > ground - depth + Tol) neverAboveTarget = false;
                if (hold.State == TerrainMoveState.Arrived && hold.Position == anchor) settled = true;
                p = hold.Position;
                p.Y -= sag;
            }
            check(fixedSpot && neverAboveTarget && settled && p.Y >= anchor.Y - sag - Tol,
                "地形: 中途停止后锚定当前位置和设定深度，不回到下潜起点也持续抵抗重力");
        }

        // Frame-time bounds: both a zero and an oversized delta stay within the downward/descent
        // cruise budget. Upward motion is clamped to the ascent budget as well.
        {
            var f = new TerrainFollower(40f);
            bool Probe(float x, float z, out float y) { y = 0; return true; }
            var tiny = f.Step(new Vector3(0, -39.5f, 0), new Vector3(100, 0, 0), false, 0f, Probe);
            var huge = f.Step(new Vector3(0, -39.5f, 0), new Vector3(100, 0, 0), false, 10f, Probe);
            check(MathF.Abs(tiny.Position.Y - (-39.5f - TerrainFollower.Speed * 0.001f)) < 1e-4f &&
                MathF.Abs(huge.Position.Y + 40f) < 1e-4f,
                "地形: 单帧位移受时间钳制，不超过巡航速度预算");
            check(new TerrainFollower(-5).Depth == 1f && new TerrainFollower(9999).Depth == 200f,
                "地形: 跟随深度限制在安全范围");
        }

        // Native falling gravity regression (live traces 2027-01-01/02): the engine clears
        // accumulated VerticalVelocity every tick, but the game still pulls the character down
        // between ticks. Simulate residual sag after every command. The follower must keep advancing
        // horizontally and must re-command the ceiling every frame; it cannot wait in a sag band.
        foreach (float sag in new[] { 0.015f, 0.035f, 0.22f, 0.235f, 0.32f })
        {
            const float ground = 100f, depth = 40f, dt = 1f / 60f;
            var f = new TerrainFollower(depth);
            var target = new Vector3(18, -999, 0);
            var p = new Vector3(0, ground - depth, 0);
            bool Probe(float x, float z, out float y) { y = ground; return true; }
            bool submerged = false, neverAboveCeiling = true, horizontalProgress = false, arrived = false;
            float lastCommandY = 0f;
            int ticks = 0;
            for (; ticks < 1800; ticks++)
            {
                // The command itself must never rise above ground - depth.
                var m = f.Step(p, target, false, dt, Probe);
                if (m.Position.Y > ground - depth + Tol) neverAboveCeiling = false;
                if (m.Position.Y <= ground - depth + Tol) submerged = true;
                if (m.Position.X > p.X + 1e-5f) horizontalProgress = true;
                // Native gravity acts after our placement; the next Tick observes this position.
                // Even when the observed Y is below desired, the next command still advances X/Z
                // and rises toward the destination ceiling in the same update.
                p = m.Position;
                p.Y -= sag;
                if (m.State == TerrainMoveState.Arrived)
                {
                    // Arrived only with the final command at the exact anchor altitude.
                    lastCommandY = m.Position.Y;
                    arrived = p.X == target.X && p.Z == target.Z && lastCommandY == ground - depth;
                    break;
                }
            }
            check(submerged && neverAboveCeiling && horizontalProgress && arrived && ticks < 1800 &&
                TerrainFollower.AscentSpeed * dt > sag &&
                p.Y <= ground - depth + Tol && p.Y >= ground - depth - sag - Tol,
                $"地形: 每帧有向下重力残留 {sag:F3}m 时仍保持目标深度以下并持续推进 [ticks={ticks}, x={p.X:F2}, y={p.Y:F3}]");
        }

        // Worst observed case: gravity keeps terminal downward speed and the native velocity reset
        // is delayed. Upward correction must out-pace the sag, and the allowance must let horizontal
        // progress continue instead of oscillating at a fixed spot. Also verify anchored hold.
        {
            const float ground = 100f, depth = 40f, dt = 1f / 60f, sag = 0.235f;
            var f = new TerrainFollower(depth);
            bool Probe(float x, float z, out float y) { y = ground; return true; }
            var p = new Vector3(0, ground - depth, 0);
            var target = new Vector3(12, 0, 0);
            bool commandSafe = true, alwaysUnderground = true;
            int ticks = 0;
            for (; ticks < 3600 && (MathF.Abs(p.X - target.X) > 0.001f || MathF.Abs(p.Z - target.Z) > 0.001f); ticks++)
            {
                var m = f.Step(p, target, false, dt, Probe);
                if (m.Position.Y > ground - depth + Tol) commandSafe = false;
                p = m.Position;
                p.Y -= sag;
                if (p.Y >= ground) alwaysUnderground = false;
            }
            check(commandSafe && alwaysUnderground && ticks < 3600 && p.X == target.X && p.Z == target.Z,
                $"地形: 即使每帧向下拉 {sag:F3}m 也不会卡在原地或越过设定深度 [ticks={ticks}, x={p.X:F2}]");
            bool anchored = false;
            for (int i = 0; i < 10; i++)
            {
                var hold = f.Step(p, target, true, dt, Probe);
                if (hold.State == TerrainMoveState.Arrived && hold.Position.Y == ground - depth &&
                    hold.Position.X == target.X && hold.Position.Z == target.Z) anchored = true;
                p = hold.Position;
                p.Y -= sag;
            }
            check(anchored && p.Y <= ground - depth + Tol && p.Y >= ground - depth - sag - Tol,
                "地形: 重力残留后锚定仍回到准确深度并确认抵达");
            // The observed terminal pull is covered by one frame of the slower ascent budget;
            // continuous per-frame placement, not a tolerance band, keeps the anchor pinned.
            check(TerrainFollower.AscentSpeed * dt > sag, "地形: 单帧上浮预算覆盖原生终端下落速度");
        }

        // Closed-loop hills with native gravity. This exercises rising ground, falling ground and
        // anchored arrival while the game pulls down after every command. The controller must
        // track the rolling surface without bouncing between "sink first" and "rise again" enough
        // for the independent oscillation guard to stop a real patrol.
        {
            static float RollingGravity(float x, float z) =>
                30f + 12f * MathF.Sin(x * 0.065f) + 8f * MathF.Cos(z * 0.09f) + 0.11f * x - 0.06f * z
                + 0.0008f * x * x;
            const float depth = 40f, dt = 1f / 60f, sag = 0.235f;
            var follower = new TerrainFollower(depth);
            var target = new Vector3(155, -5000, -85);
            var p = new Vector3(0, RollingGravity(0, 0), 0);
            var guard = new OscillationGuard();
            bool Probe(float x, float z, out float y)
            {
                y = RollingGravity(x, z);
                return float.IsFinite(y);
            }
            bool safe = true, submerged = false, arrived = false;
            long now = 0;
            string? stopped = null;
            int ticks = 0;
            for (; ticks < 3000; ticks++)
            {
                var m = follower.Step(p, target, false, dt, Probe);
                if (m.State == TerrainMoveState.WaitingForGround) { safe = false; break; }
                float clearance = RollingGravity(m.Position.X, m.Position.Z) - m.Position.Y;
                if (m.Position.Y <= RollingGravity(p.X, p.Z) - depth + Tol) submerged = true;
                if (submerged && clearance < depth - Tol) safe = false;
                p = m.Position;
                p.Y -= sag; // native gravity after our placement
                now += 17;
                stopped ??= guard.Check(now, p);
                if (m.State == TerrainMoveState.Arrived) { arrived = true; break; }
            }
            float desired = RollingGravity(target.X, target.Z) - depth;
            check(safe && submerged && arrived && stopped == null && ticks < 3000 &&
                MathF.Abs(p.X - target.X) <= TerrainFollower.ArrivalRadius + Tol &&
                MathF.Abs(p.Z - target.Z) <= TerrainFollower.ArrivalRadius + Tol &&
                p.Y >= desired - sag - Tol && p.Y <= desired + Tol,
                $"地形: 重力持续下拉时上下坡仍连续跟随到终点，震荡保护不误停 [ticks={ticks}, guard={stopped ?? "clear"}]");
        }

        // Live regression (trace ending 2027-01-02 00:14:09): near the top of a high plateau the
        // current column's ceiling is slightly higher than the ceiling of the next column. Native
        // gravity leaves us a few centimetres below the live ceiling. The old 0.30 m allowance made
        // the follower wait, rise at the old column, then be pushed down again by the lower ceiling
        // ahead, without advancing horizontally; OscillationGuard stopped the patrol after 12 s.
        // With simultaneous advance/rise the character progresses every frame and never exceeds the
        // destination column's ceiling. The guard is fed native-sagged observations and stays quiet.
        {
            static float PlateauEdge(float x) => x < 0.1f ? 53.914f : 53.609f;
            const float depth = 40f, dt = 1f / 60f, sag = 0.201f;
            var follower = new TerrainFollower(depth);
            var target = new Vector3(18, -999, 0);
            var p = new Vector3(0, 13.604f, 0);
            var guard = new OscillationGuard();
            bool Probe(float x, float z, out float y) { y = PlateauEdge(x); return true; }
            bool everyTickAdvanced = true, neverAboveAhead = true, arrived = false;
            long now = 0;
            string? stopped = null;
            int ticks = 0;
            for (; ticks < 240; ticks++)
            {
                var m = follower.Step(p, target, false, dt, Probe);
                if (m.State != TerrainMoveState.Moving && m.State != TerrainMoveState.Arrived)
                    everyTickAdvanced = false;
                if (m.State == TerrainMoveState.Moving && m.Position.X <= p.X) everyTickAdvanced = false;
                if (m.Position.Y > PlateauEdge(m.Position.X) - depth + Tol) neverAboveAhead = false;
                if (m.Position.Y > PlateauEdge(p.X) - depth + Tol) everyTickAdvanced = false;
                p = m.Position;
                p.Y -= sag;
                now += 17;
                stopped ??= guard.Check(now, p);
                if (m.State == TerrainMoveState.Arrived)
                {
                    arrived = true;
                    break;
                }
            }
            check(everyTickAdvanced && neverAboveAhead && arrived && stopped == null && ticks < 200 &&
                p.X == target.X && p.Z == target.Z && p.Y >= PlateauEdge(target.X) - depth - sag - Tol,
                $"地形: 高台下坡前缘不再原地反弹，每帧水平前进且震荡保护不误停 [ticks={ticks}, guard={stopped ?? "clear"}]");
        }

        // A new dive is seeded from the real surface Y. Starting under a wide canopy must not turn
        // that canopy into the initial "ground": the follower goes down to the true surface ceiling
        // set by the seed and cruises underneath the whole roof at the configured depth.
        {
            const float depth = 40f;
            var memory = new TerrainMemory();
            var f = memory.Enter(depth, 0f);
            var p = new Vector3(0, 0, 0);
            var target = new Vector3(10, 999, 0);
            bool submerged = false, neverShallow = false, arrived = false;
            int ticks = 0;
            for (; ticks < 600; ticks++)
            {
                var move = f.Step(p, target, false, 1f / 60f, (float x, float z, out float y) =>
                { y = 50f; return true; }); // canopy covers the whole start and path
                if (move.Position.Y <= -depth + Tol) submerged = true;
                if (submerged && move.Position.Y > -depth + Tol) { neverShallow = true; break; }
                p = move.Position;
                if (move.State == TerrainMoveState.Arrived) { arrived = true; break; }
            }
            check(!neverShallow && submerged && arrived && p == new Vector3(10, -40, 0) && f.TrustedGround == 0f,
                $"地形: 新下潜以出发地表为基线，开局头顶的屋顶不被当作地面 [ticks={ticks}, y={p.Y:F3}]");
        }

        // Ascend is direct flight and does not call the follower. If it is interrupted by an enemy
        // or loaded player, Retreat must reuse the exact same history. The first downward ray after
        // turning back may hit the roof of the tower we were rising through; it must send us down,
        // never let a freshly-created follower trust that roof and continue rising through it.
        {
            static float Roof(float x) => x >= 5f && x <= 15f ? 50f : 0f;
            const float depth = 40f, dt = 1f / 60f;
            var memory = new TerrainMemory();
            var f = memory.Enter(depth, 0f);
            var p = new Vector3(0, 0, 0);
            bool Probe(float x, float z, out float y) { y = Roof(x); return true; }
            var travel = new Vector3(24, 999, 0);
            for (int i = 0; i < 1000 && p.X < 8f; i++) p = f.Step(p, travel, false, dt, Probe).Position;
            check(p.X >= 8f && p.X <= 15f && p.Y <= -depth + Tol,
                $"地形: 折返回归测试先来到塔内地下深处 [x={p.X:F2}, y={p.Y:F3}]");
            // Simulate the direct ascent moving horizontally under the roof and then rising; the
            // terrain follower is intentionally not ticked during these frames.
            var ascended = new Vector3(p.X, -20f, p.Z);
            var same = memory.Enter(depth, 0f);
            check(ReferenceEquals(f, same) && same.TrustedGround == 0f,
                "地形: 上浮折返沿用同一跟随器和可信地面历史");
            var back = f.Step(ascended, new Vector3(0, 0, 0), false, dt, Probe);
            check(back.State == TerrainMoveState.Adjusting && back.Position.Y < ascended.Y &&
                back.Position.Y >= ascended.Y - TerrainFollower.Speed * dt - Tol,
                $"地形: 上浮中途折返时首先向下回潜而不是沿屋顶继续上升 [y={back.Position.Y:F3}]");
            bool remainedHidden = true;
            for (int i = 0; i < 1000; i++)
            {
                var m = f.Step(ascended, new Vector3(0, 0, 0), false, dt, Probe);
                if (m.State == TerrainMoveState.WaitingForGround) { remainedHidden = false; break; }
                if (ascended.Y > -depth + Tol && m.Position.Y > ascended.Y + Tol) { remainedHidden = false; break; }
                if (ascended.Y <= -depth + Tol && m.Position.Y > -depth + Tol) { remainedHidden = false; break; }
                ascended = m.Position;
                if (m.State == TerrainMoveState.Arrived) break;
            }
            check(remainedHidden && ascended.Y <= -depth + Tol && f.TrustedGround <= 0f,
                $"地形: 折返后持续回潜到原可信深度以下，不把中途上浮高度当作新地面 [y={ascended.Y:F3}, trusted={f.TrustedGround:F2}]");

            // Only a real new native-control session resets the memory and receives a fresh seed.
            memory.Reset();
            var fresh = memory.Enter(depth, 12f);
            check(!ReferenceEquals(f, fresh) && fresh.TrustedGround == 12f,
                "地形: 仅新的下潜会话重建跟随器并以新的出发地表为基线");
        }

        // 0.1.5.3: no emergency teleport. Every native command, including recovery, is one small
        // frame step. Return climbs only upward at the normal continuous ascent speed.
        {
            var origin = new Vector3(10, -40, 10);
            check(DiveMotionGuard.WithinStep(origin, origin + new Vector3(1.2f, 1.2f, 0.5f)) &&
                DiveMotionGuard.WithinStep(origin, origin + new Vector3(0, 2.4f, 0)) &&
                !DiveMotionGuard.WithinStep(origin, origin + new Vector3(3.01f, 0, 0)) &&
                !DiveMotionGuard.WithinStep(origin, new Vector3(500, 250, 900)) &&
                !DiveMotionGuard.WithinStep(origin, origin with { Y = float.NaN }),
                "无传送护栏: 仅允许单帧小位移，远处安全地面或超限垂直跳变一律拒绝");
            float y = origin.Y;
            float maxFrame = 0;
            for (int i = 0; i < 100; i++)
            {
                float next = DiveMotionGuard.NextAscentY(y, 250f, 1f / 60f);
                maxFrame = MathF.Max(maxFrame, next - y);
                if (next < y) maxFrame = float.PositiveInfinity;
                y = next;
            }
            check(MathF.Abs(maxFrame - 0.4f) < 1e-4f && MathF.Abs(y - 0f) < 0.001f,
                $"无传送护栏: 返回地面只能连续向上，每帧至多0.4米且不会越过目标 [after100={y:F2}m]");
            check(DiveMotionGuard.NextAscentY(249.9f, 250f, 1f) == 250f &&
                DiveMotionGuard.NextAscentY(10f, 10.1f, 1f / 60f) <= 10.1f,
                "无传送护栏: 上浮在目标高度封顶，即使帧间隔异常也不会跳过头");
        }

        // Missing ground during patrol: keep the last underground Y and continue along the same
        // straight horizontal line. This is deliberately different from manual hover/wait, which
        // stays pinned. The instant ground is visible again the normal follower is authoritative.
        {
            const float depth = 40f, ground = 100f, dt = 1f / 60f;
            var memory = new TerrainMemory();
            var f = memory.Enter(depth, ground);
            var p = new Vector3(0, ground, 0);
            var target = new Vector3(90, -999, 30);
            bool Probe(float x, float z, out float y)
            {
                y = ground;
                // A wide stretch where the downward material ray sees nothing at all.
                return x < 12f || x > 42f;
            }
            int coastFrames = 0, normalFrames = 0, recoveryFrame = -1;
            bool coastYStable = true, coastStraight = true, stepsBounded = true, hidden = true;
            bool submerged = false;
            float lastX = p.X, lastZ = p.Z;
            for (int i = 0; i < 2000; i++)
            {
                var m = f.Step(p, target, false, dt, Probe);
                if (m.State == TerrainMoveState.WaitingForGround)
                {
                    var c = DiveCoast.Next(p, target, dt);
                    if (Vector3.DistanceSquared(c.Position, p) > 1e-7f)
                    {
                        float moved = Vector3.Distance(p, c.Position);
                        if (moved > DiveCoast.Speed * dt + 1e-4f) stepsBounded = false;
                        if (MathF.Abs(c.Position.Y - p.Y) > 1e-6f) coastYStable = false;
                        float dx = target.X - lastX, dz = target.Z - lastZ;
                        float cx = c.Position.X - lastX, cz = c.Position.Z - lastZ;
                        if (MathF.Abs(dx * cz - dz * cx) > 1e-3f || dx * cx + dz * cz <= 0) coastStraight = false;
                        if (c.Position.Y > ground - depth + Tol) hidden = false;
                        lastX = c.Position.X;
                        lastZ = c.Position.Z;
                        p = c.Position;
                        coastFrames++;
                        continue;
                    }
                }
                else
                {
                    if (coastFrames > 0 && recoveryFrame < 0) recoveryFrame = i;
                    normalFrames++;
                    if (submerged && p.Y > ground - depth + Tol) hidden = false;
                }
                if (!submerged && p.Y <= ground - depth + Tol) submerged = true;
                p = m.Position;
                lastX = p.X;
                lastZ = p.Z;
                if (m.State == TerrainMoveState.Arrived) break;
            }
            check(coastFrames > 50 && coastYStable && coastStraight && stepsBounded && hidden,
                $"地下续飞: 探不到地面时保持高度、沿候选点直线小步前进，不原地卡到掉线 [coastFrames={coastFrames}]");
            check(recoveryFrame > 0 && normalFrames > 50 &&
                MathF.Abs(lastX - target.X) < 1e-4f && MathF.Abs(lastZ - target.Z) < 1e-4f &&
                MathF.Abs(p.Y - (ground - depth)) <= Tol,
                $"地下续飞: 重新探到地面当帧即恢复地形跟随并继续抵达，保持设定深度 [recoveryFrame={recoveryFrame}, normalFrames={normalFrames}, x={lastX:F2}]");
        }

        // Manual hover/stop is not patrol coasting: no target, so a miss keeps the position pinned.
        // Coast also must never overshoot the candidate or jump across it on a large frame.
        {
            var p = new Vector3(0, -37.5f, 0);
            var goal = new Vector3(3, 500, 0);
            var c = DiveCoast.Next(p, goal, 1f);
            check(c.Position == new Vector3(2.4f, p.Y, 0) && MathF.Abs(c.Remaining - 0.6f) < 1e-4f &&
                c.Position.Y == p.Y && DiveMotionGuard.WithinStep(p, c.Position),
                "地下续飞: 异常长帧仍受时间钳制最多前进2.4米，不猜高度且符合位移护栏");
            var atGoal = new Vector3(2.8f, p.Y, 0);
            var last = DiveCoast.Next(atGoal, goal, 1f / 60f);
            check(last.Remaining == 0f && last.Position == new Vector3(goal.X, atGoal.Y, goal.Z) &&
                DiveCoast.Next(last.Position, goal, deltaSeconds: 1f / 60f).Position == last.Position,
                "地下续飞: 最后一小步落到候选点同一水平列后停住，绝不越过或振荡");
        }
    }
}
