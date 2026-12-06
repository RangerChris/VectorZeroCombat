// 1:1 port of frontend/src/combat/bombing.ts — §4.5 bombing strike-run: bomb
// entities (spawn at release 300 m from the target, 60 u/s along the run
// heading, 160 m blast) and the bomber's STRIKE_INGRESS/STRIKE_EGRESS order
// state machine. §4.1 step 7 runs the bombs after the fire phase (§4.6 note:
// a blast may kill a unit that already fired).

using System;

namespace VZC.Sim
{
    public static class Bombing
    {
        /// <summary>§4.5: bomb velocity = bomber heading × 60 u/s.</summary>
        public const double BombSpeed = 60;

        /// <summary>§4.5: release point along the ingress line.</summary>
        public const double ReleaseDist = 300;

        /// <summary>§4.5 shallow-dive marker (cosmetic only).</summary>
        public const double StrikeDiveDist = 1200;

        /// <summary>Egress length: the run continues 1200 m along the release heading past
        /// the target, then reverts to the next order (§4.5 leaves egress unbounded; this
        /// mirrors the dive marker to keep the run bounded and readable).</summary>
        public const double EgressDist = 1200;

        /// <summary>§4.5: min 10 s between releases, per bomber.</summary>
        public const int BombCooldownTicks = 100;

        /// <summary>§4.5.</summary>
        public const double BombBlastRadius = 160;

        /// <summary>§4.5/§5.2: firing exposes the bomber 15 s.</summary>
        public const int BombExposeTicks = 150;

        /// <summary>§8.5: the run aborts to egress if its structure target dies en route.</summary>
        private static bool TargetGone(MatchState state, Order order)
        {
            return order.TargetId.HasValue && !state.Entities.ContainsKey(order.TargetId.Value);
        }

        /// <summary>§4.5/§8.5 strike-run step for a bomber whose queue head is a strikeRun.</summary>
        public static void StrikeRunStep(MatchState state, Entity e, AirframeStats stats)
        {
            var head = e.OrderQueue.Count > 0 ? e.OrderQueue[0] : null;
            var order = head?.Order;
            if (order == null || order.Kind != "strikeRun") return;
            if (!e.StrikeImpact.HasValue)
            {
                var impact = order.Point ?? ResolveTarget(state, order.TargetId);
                e.StrikeImpact = impact ?? new Vec2(e.Pos.X, e.Pos.Z);
                JsonOrder.Define(e.OptionalKeys, "strikeImpact");
                e.OrderState = "STRIKE_INGRESS";
            }
            var ip = e.StrikeImpact.Value;

            if (e.OrderState == "STRIKE_EGRESS")
            {
                if (World.Distance(e.Pos, ip) >= EgressDist)
                {
                    Units.PopOrderEntry(e); // §4.5: revert to (or execute) the next order
                    return;
                }
                // continue along the run heading: no steering, cruise ahead
                e.Speed = Math.Min(e.Speed + stats.Acceleration * World.Dt, stats.MaxSpeed);
                Motion.Integrate(e);
                return;
            }

            if (TargetGone(state, order))
            {
                e.OrderState = "STRIKE_EGRESS"; // §8.5: abort to egress, run heading preserved
                return;
            }

            var d = World.Distance(e.Pos, ip);
            if (d <= ReleaseDist)
            {
                // §4.5 cooldown floor: hold the release point until 10 s have passed since
                // the previous release (prevents bomb-pongs from one aircraft)
                var cooling = e.LastBombTick.HasValue && state.Tick - e.LastBombTick.Value < BombCooldownTicks;
                if (cooling)
                {
                    Motion.Brake(e, stats);
                    return;
                }
                ReleaseBomb(state, e, e.StrikeImpact.Value);
                e.OrderState = "STRIKE_EGRESS";
                return;
            }

            // §4.5 ingress: steer at the target past the 1200 m dive marker (cosmetic alt)
            SteerAt(e, ip, stats);
        }

        private static Vec2? ResolveTarget(MatchState state, int? targetId)
        {
            if (!targetId.HasValue) return null;
            return state.Entities.TryGetValue(targetId.Value, out var t) ? (Vec2?)t.Pos : null;
        }

        private static void SteerAt(Entity e, Vec2 point, AirframeStats stats)
        {
            var dx = point.X - e.Pos.X;
            var dz = point.Z - e.Pos.Z;
            if (dx * dx + dz * dz > 1e-6)
            {
                e.Heading = Motion.TurnToward(e.Heading, Math.Atan2(dz, dx), stats.TurnRate * Motion.Deg2Rad * World.Dt);
            }
            var diff = stats.MaxSpeed - e.Speed;
            e.Speed += diff > 0
                ? Math.Min(diff, stats.Acceleration * World.Dt)
                : Math.Max(diff, -stats.Acceleration * World.Dt);
            Motion.Integrate(e);
        }

        /// <summary>§4.5 release step: bomb entity at the bomber's position, aimed at the
        /// impact; the bomber is exposed 15 s at 0.6 signature starting this tick.</summary>
        public static Bomb ReleaseBomb(MatchState state, Entity bomber, Vec2 impact)
        {
            var dx = impact.X - bomber.Pos.X;
            var dz = impact.Z - bomber.Pos.Z;
            var bomb = new Bomb
            {
                Owner = bomber.Owner,
                Pos = new Vec2(bomber.Pos.X, bomber.Pos.Z),
                Heading = Math.Atan2(dz, dx),
                Impact = new Vec2(impact.X, impact.Z),
                BomberId = bomber.Id,
                VisibleTo = new[]
                {
                    bomber.Owner == 0 || Detection.VisibilityOf(bomber, 0, state.Tick) == Detection.Visible,
                    bomber.Owner == 1 || Detection.VisibilityOf(bomber, 1, state.Tick) == Detection.Visible,
                },
            };
            state.Bombs.Add(bomb);
            bomber.LastBombTick = state.Tick;
            bomber.ExposedUntilTick = state.Tick + BombExposeTicks;
            JsonOrder.Define(bomber.OptionalKeys, "lastBombTick");
            JsonOrder.Define(bomber.OptionalKeys, "exposedUntilTick");
            return bomb;
        }

        /// <summary>§4.1 step 7: fly the bombs, detonate on arrival, apply the blast (§4.5).</summary>
        public static void TickBombs(MatchState state)
        {
            if (state.Bombs.Count == 0) return;
            var flown = new System.Collections.Generic.List<Bomb>();
            foreach (var bomb in state.Bombs)
            {
                UpdateBombVisibility(state, bomb);
                bomb.Pos = new Vec2(
                    bomb.Pos.X + Math.Cos(bomb.Heading) * BombSpeed * World.Dt,
                    bomb.Pos.Z + Math.Sin(bomb.Heading) * BombSpeed * World.Dt);
                if (World.Distance(bomb.Pos, bomb.Impact) <= BombSpeed * World.Dt) Detonate(state, bomb);
                else flown.Add(bomb);
            }
            state.Bombs = flown;
        }

        /// <summary>A bomb stays visible to a player while its launcher is being tracked;
        /// once the bomber leaves live detection the stamp freezes at its last state (§5.6
        /// applies to entities — the bomb inherits its launcher's visibility).</summary>
        private static void UpdateBombVisibility(MatchState state, Bomb bomb)
        {
            if (state.Entities.TryGetValue(bomb.BomberId, out var bomber) && Units.Alive(bomber))
            {
                bomb.VisibleTo = new[]
                {
                    bomber.Owner == 0 || Detection.IsDetected(bomber, 0, state.Tick),
                    bomber.Owner == 1 || Detection.IsDetected(bomber, 1, state.Tick),
                };
            }
        }

        /// <summary>§4.5: blast on arrival — every live entity within 160 m of the impact
        /// takes bomb damage from the §3 matrix row. Friendly fire is applied.</summary>
        private static void Detonate(MatchState state, Bomb bomb)
        {
            foreach (var id in Units.SortedIds(state))
            {
                var t = state.Entities[id];
                if (!Units.Alive(t)) continue;
                if (World.Distance(t.Pos, bomb.Impact) > BombBlastRadius) continue;
                Units.ApplyDamage(state, t, Effectiveness.BombDamage(Effectiveness.TargetClassOf(t.Kind)), bomb.Owner);
            }
            Units.PruneDead(state); // §4.1 step 7: deaths resolve right after the bombs
        }
    }
}
