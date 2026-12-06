// 1:1 port of frontend/src/combat/sim.ts — the §4.1 tick pipeline, §8.3 order
// state machine + movement, §4.2 targeting/damage, §4.6 fire phase, §10.1 win
// conditions. Serialization lives in CanonicalJson (§11.4).

using System;
using System.Collections.Generic;

namespace VZC.Sim
{
    public static class Sim
    {
        private const double IdleTrigger = 1.2; // §8.3: idle auto-defense trigger = 1.2 × weapon range
        private const double EngageDrop = 1.5; // engagement kept while a target stays within 1.5 × range
        private const int EngageDropTicks = 30; // ...and only dropped after it has been gone for 3 s
        private const double IdleLeash = 200; // §8.3: idle engagements never pursue past their hold spot
        private const double AutoEvade = 600; // §4.2: unarmed types flee armed enemies inside this
        private const double TailGunRange = 250; // §4.2: bomber tail gun
        private const int TailGunTicks = 30; // ...only at enemies that hit it within the last 3 s
        private const double RetreatPadR = 250; // §8.7: dock inside the airfield pad radius

        /// <summary>Player-0 starting row behind the airfield; player 1 gets the point mirror.</summary>
        private static readonly (string Kind, double X, double Z)[] Phase1Start =
        {
            (Kinds.Awacs, -1200, -1900),
            (Kinds.EwJammer, -900, -1900),
            (Kinds.FighterJet, -600, -1900),
            (Kinds.FighterJet, -300, -1900),
            (Kinds.Drone, 0, -1950),
            (Kinds.Helicopter, 300, -1900),
            (Kinds.Interceptor, 600, -1900),
            (Kinds.StealthBomber, 900, -1900),
        };

        /// <summary>§11.1: u32×4 per §9.1. The sim consumes no randomness (AI tie-breaks
        /// resolve by enum index); the seed is carried for snapshot fidelity.</summary>
        public static MatchState CreateMatch(uint[] seed, string difficulty = "medium")
        {
            var state = new MatchState
            {
                Seed = seed,
                Players = new[]
                {
                    new PlayerState { Credits = 400 },
                    new PlayerState { Credits = 400 },
                },
                NextEntityId = 1,
                Ai = new AiState { Difficulty = difficulty },
            };
            foreach (var z in World.Zones) state.Zones.Add(new ZoneState { Id = z.Id });
            for (var player = 0; player <= 1; player++)
            {
                Units.SpawnEntity(state, new SpawnOptions { Owner = player, Kind = Kinds.Airfield, Pos = World.AirfieldPos[player] });
                Units.SpawnEntity(state, new SpawnOptions { Owner = player, Kind = Kinds.AaBattery, Pos = World.AaPos[player] });
                foreach (var (kind, x, z) in Phase1Start)
                {
                    var side = player == 0 ? 1 : -1; // point-mirror through the origin (§7.1)
                    Units.SpawnEntity(state, new SpawnOptions
                    {
                        Owner = player,
                        Kind = kind,
                        Pos = new Vec2(x * side, z * side),
                    });
                }
            }
            return state;
        }

        /// <summary>§4.1 fixed tick order: input → economy → orders/movement → detection →
        /// damage → bombs → zones → win check (§4.1 steps 1–9).</summary>
        public static MatchState Step(MatchState state, IReadOnlyList<Command> commands)
        {
            state.Events.Clear();
            state.Shots.Clear(); // cosmetic fx channel is per-tick, never accumulates
            // §9.4: the AI decides over the PRE-tick view and never sees player input
            var ai = Ai.AiCommands(state);
            foreach (var cmd in commands) Commands.ApplyCommand(state, cmd);
            foreach (var cmd in ai) Commands.ApplyCommand(state, cmd, OrderClassValues.Auto); // §8.8: AI-issued = AUTO

            // §4.1 step 2: income, build queues, completions
            Economy.TickEconomy(state);

            // §11.1: entity update order = ascending immutable id
            var ids = Units.SortedIds(state);

            foreach (var id in ids)
            {
                if (state.Entities.TryGetValue(id, out var e) && Units.Alive(e)) UpdateEntity(state, e);
            }

            // §4.1 step 4: detection before the fire phase, so §4.2's "among detected
            // enemies" and §5's gates read this tick's fresh graph
            Detection.UpdateDetection(state);

            FirePhase(state, ids);

            // §4.1 step 7: bombs detonate after the fire phase (§4.6 note)
            Bombing.TickBombs(state);

            Economy.TickZones(state);
            state.Wrecks.RemoveAll(w => !(w.UntilTick > state.Tick)); // §5.6 expiry
            CheckWinner(state);
            foreach (var id in ids)
            {
                if (state.Entities.TryGetValue(id, out var e))
                {
                    e.TargetId = null; // transient per tick; serialized for replay stability
                }
            }
            state.Tick++;
            return state;
        }

        // --- order state machine + movement (§4.1 step 3, §8.3) --------------------

        private static void UpdateEntity(MatchState state, Entity e)
        {
            e.TargetId = null;
            JsonOrder.Define(e.OptionalKeys, "targetId");
            if (Units.IsStructure(e.Kind))
            {
                // §4.2: AA batteries always auto-target; §5.4: a jammed battery fires nothing
                var weapon = Units.WeaponOf(e);
                var best = weapon.HasValue && !Detection.IsAaSuppressed(state, e)
                    ? BestTarget(state, e, weapon.Value, weapon.Value.Range)
                    : null;
                e.TargetId = best?.Id;
                return;
            }

            // §6.2/§8.7: docked at the pad — build dock until the delay expires (then a
            // rally fly-out), or a §8.7 retreat dock until a new order ends it
            if (e.RetreatDocked ?? false)
            {
                e.OrderState = "DOCKED";
                e.Speed = 0;
                return;
            }
            if (e.DockedUntilTick.HasValue)
            {
                if (e.DockedUntilTick.Value > state.Tick)
                {
                    e.OrderState = "DOCKED";
                    e.Speed = 0;
                    return;
                }
                e.DockedUntilTick = null;
            }

            var stats = Airframes.Get(e.Kind); // the structure branch returned above
            var airframeWeapon = Units.WeaponOf(e);
            var head = e.OrderQueue.Count > 0 ? e.OrderQueue[0] : null;
            var order = head?.Order; // §8.8: entries carry {order, cls, state}

            // §4.5/§8.5: the strike-run owns the bomber while its entry is the head
            if (order != null && order.Kind == "strikeRun")
            {
                Bombing.StrikeRunStep(state, e, stats);
                return;
            }

            // §8.7 retreat: fly the own pad, dock, remain until a new order
            if (order != null && order.Kind == "retreat")
            {
                e.OrderState = "RETREATING";
                Motion.MoveToPoint(e, World.AirfieldPos[e.Owner], stats);
                if (World.Distance(e.Pos, World.AirfieldPos[e.Owner]) <= RetreatPadR)
                {
                    e.RetreatDocked = true;
                    Units.PopOrderEntry(e);
                    e.OrderState = "DOCKED";
                }
                return;
            }

            // §4.2 unarmed auto-evade. Phase-1 simplification: evasion overrides ordered
            // movement outright (route blending comes with §8.6's full order model).
            if (!airframeWeapon.HasValue)
            {
                var threat = NearestArmedEnemy(state, e, AutoEvade);
                if (threat != null)
                {
                    Motion.Steer(e, e.Pos.X - threat.Pos.X, e.Pos.Z - threat.Pos.Z, stats.MaxSpeed, stats);
                    Motion.Integrate(e);
                    return;
                }
            }

            Entity engage = null;
            if (airframeWeapon.HasValue)
            {
                var noAuto = e.Kind == Kinds.StealthBomber; // §4.2: bombers never auto-engage
                // manual attack overrides auto-target while the target is live AND
                // detected; if the ordered target drops out of detection, fall back
                // to auto until re-acquired (§4.2 targeting)
                if (order != null && order.Kind == "attack")
                {
                    if (order.TargetId.HasValue && state.Entities.TryGetValue(order.TargetId.Value, out var t) && Units.Alive(t))
                    {
                        if (Detection.IsDetected(t, e.Owner, state.Tick)) engage = t;
                    }
                    else
                    {
                        Units.PopOrderEntry(e); // §8.3 target dead → pop; the next entry resumes its retained state
                    }
                    head = e.OrderQueue.Count > 0 ? e.OrderQueue[0] : null;
                    order = head?.Order;
                }
                if (engage == null && e.OrderState == "ENGAGING" && !noAuto)
                {
                    var t = BestTarget(state, e, airframeWeapon.Value, airframeWeapon.Value.Range * EngageDrop);
                    if (t != null)
                    {
                        engage = t;
                        e.LostTargetSinceTick = null;
                        JsonOrder.Define(e.OptionalKeys, "lostTargetSinceTick");
                    }
                    else if (!e.LostTargetSinceTick.HasValue)
                    {
                        e.LostTargetSinceTick = state.Tick; // start the disengage grace (§8.3: 3 s)
                        JsonOrder.Define(e.OptionalKeys, "lostTargetSinceTick");
                        Motion.Brake(e, stats); // hold the engagement; disengage only once the latch elapses
                        return;
                    }
                    else if (state.Tick - e.LostTargetSinceTick.Value < EngageDropTicks)
                    {
                        Motion.Brake(e, stats); // keep the engagement state, nothing to shoot at yet
                        return;
                    }
                    // else: drop through to disengage
                }
                if (engage == null && order != null && order.Kind == "attackMove" && e.OrderState == "MOVING" && !noAuto)
                {
                    engage = BestTarget(state, e, airframeWeapon.Value, airframeWeapon.Value.Range); // engage along the route
                }
                if (engage == null && (order == null || order.Kind == "hold") && e.OrderState == "IDLE" && !noAuto)
                {
                    var t = BestTarget(state, e, airframeWeapon.Value, airframeWeapon.Value.Range * IdleTrigger);
                    if (t != null)
                    {
                        engage = t;
                        e.EngageAnchor = new Vec2(e.Pos.X, e.Pos.Z); // leash origin (§8.3)
                        JsonOrder.Define(e.OptionalKeys, "engageAnchor");
                    }
                }
            }

            if (engage != null && airframeWeapon.HasValue)
            {
                e.OrderState = "ENGAGING";
                e.TargetId = engage.Id;
                var d = World.Distance(e.Pos, engage.Pos);
                var leashed = e.EngageAnchor.HasValue && World.Distance(e.Pos, e.EngageAnchor.Value) >= IdleLeash;
                if (d > airframeWeapon.Value.Range && !leashed) Motion.MoveToPoint(e, engage.Pos, stats);
                else Motion.Face(e, engage.Pos, stats);
                return;
            }

            if (e.OrderState == "ENGAGING")
            {
                e.OrderState = order != null && (order.Kind == "move" || order.Kind == "attackMove") ? "MOVING" : "IDLE";
                e.EngageAnchor = null;
                e.LostTargetSinceTick = null;
                JsonOrder.Define(e.OptionalKeys, "engageAnchor");
                JsonOrder.Define(e.OptionalKeys, "lostTargetSinceTick");
            }

            if (order != null && (order.Kind == "move" || order.Kind == "attackMove"))
            {
                e.OrderState = "MOVING";
                Motion.MoveToPoint(e, order.Point.Value, stats);
                if (World.Distance(e.Pos, order.Point.Value) <= Motion.ArriveEps) Units.PopOrderEntry(e);
                return;
            }

            // hold / nothing ordered: park
            if (e.OrderState != "IDLE") e.OrderState = "IDLE";
            Motion.Brake(e, stats);
        }

        // --- targeting & damage (§4.1 step 6, §4.2, §4.6) ---------------------------

        private sealed class PendingShot
        {
            public int ShooterId;
            public Entity Target;
            public double Dmg;
        }

        /// <summary>§4.1 cosmetic fx: the tracer blob for one real shot. Intel-honest like
        /// the bombs (§11.2): a viewer sees the tracer only if it sees the SHOOTER.</summary>
        private static void WeaponFx(MatchState state, Entity shooter, Entity target)
        {
            state.Shots.Add(new Shot
            {
                From = new Vec2(shooter.Pos.X, shooter.Pos.Z),
                To = new Vec2(target.Pos.X, target.Pos.Z),
                AttackerKind = shooter.Kind,
                TargetKind = target.Kind,
                Owner = shooter.Owner,
                VisibleTo = new[]
                {
                    shooter.Owner == 0 || Detection.IsDetected(shooter, 0, state.Tick),
                    shooter.Owner == 1 || Detection.IsDetected(shooter, 1, state.Tick),
                },
            });
        }

        /// <summary>§4.6 fire-phase resolution: snapshot → compute shots in ascending
        /// shooter id against the snapshot → apply all damage after every shot is
        /// computed, accumulated in the same ascending-id order (deterministic float
        /// rounding) → deaths resolve at phase end (pruneDead).</summary>
        private static void FirePhase(MatchState state, List<int> ids)
        {
            var pending = new List<PendingShot>();
            foreach (var id in ids)
            {
                if (!state.Entities.TryGetValue(id, out var e) || !Units.Alive(e)) continue; // snapshot-valid shooters only (§4.6 step 2)
                Entity target = null;
                if (e.TargetId.HasValue) state.Entities.TryGetValue(e.TargetId.Value, out target);
                RegisterShot(state, pending, e, target, Units.WeaponOf(e));
                if (e.Kind == Kinds.StealthBomber) TailGunShot(state, pending, e);
            }
            // §4.6 step 3: accumulate in ascending shooter-id order — shots were
            // registered ascending, so the array order IS the accumulation order.
            foreach (var shot in pending) Units.ApplyDamage(state, shot.Target, shot.Dmg, shot.ShooterId);
            Units.PruneDead(state); // §4.6 step 4: deaths resolve at phase end
        }

        /// <summary>§4.2 targeting gate against the (pre-phase) snapshot: detected, in
        /// range, unblocked LOS, and structures never fire at docked airframes (§2.2).</summary>
        private static void RegisterShot(
            MatchState state, List<PendingShot> shots, Entity e, Entity target, Weapon? weapon)
        {
            if (!weapon.HasValue || target == null || !Units.Alive(target) || target.Owner == e.Owner) return;
            if (!Detection.IsDetected(target, e.Owner, state.Tick)) return; // §4.2: among detected enemies
            if (Units.IsStructure(e.Kind) && Units.IsDocked(target, state.Tick)) return; // §2.2 AA: non-docked only
            if (World.Distance(e.Pos, target.Pos) > weapon.Value.Range) return;
            if (World.LosBlocked(e.Pos, target.Pos, Units.AltitudeOf(e), Units.AltitudeOf(target))) return;
            WeaponFx(state, e, target);
            // §4.3: a squadron's combat power is aliveCount × per-drone dps
            var dps = weapon.Value.Dps * (Units.IsSquadron(e) ? (e.AliveCount ?? 1) : 1);
            shots.Add(new PendingShot
            {
                ShooterId = e.Id,
                Target = target,
                Dmg = dps * Effectiveness.Multiplier(e.Kind, Effectiveness.TargetClassOf(target.Kind)) * World.Dt,
            });
        }

        /// <summary>§4.2: the tail gun — 250 m, only at whoever shot the bomber in the
        /// last 3 s; eligibility (lastDamagedBy) is read at snapshot time, before any
        /// damage applies.</summary>
        private static void TailGunShot(MatchState state, List<PendingShot> shots, Entity e)
        {
            var hit = e.LastDamagedBy;
            if (hit == null || state.Tick - hit.Tick > TailGunTicks || hit.Id >= state.NextEntityId) return;
            var shooter = state.Entities.TryGetValue(hit.Id, out var found) ? found : null;
            if (shooter == null || !Units.Alive(shooter) || shooter.Owner == e.Owner) return;
            if (World.Distance(e.Pos, shooter.Pos) > TailGunRange) return;
            if (World.LosBlocked(e.Pos, shooter.Pos, Units.AltitudeOf(e), Units.AltitudeOf(shooter))) return;
            WeaponFx(state, e, shooter);
            shots.Add(new PendingShot
            {
                ShooterId = e.Id,
                Target = shooter,
                Dmg = Airframes.Get(Kinds.StealthBomber).WeaponDps
                      * Effectiveness.Multiplier(Kinds.StealthBomber, Effectiveness.TargetClassOf(shooter.Kind))
                      * World.Dt,
            });
        }

        /// <summary>§4.2 auto-target: among DETECTED enemies, (dps × class mult) / targetHP,
        /// ties to lowest id. Structures additionally ignore docked airframes (§2.2).</summary>
        private static Entity BestTarget(MatchState state, Entity e, Weapon weapon, double radius)
        {
            Entity best = null;
            var bestScore = double.NegativeInfinity;
            // §4.3: score by the squadron's *current* effective output, not the per-drone figure
            var baseDps = weapon.Dps * (Units.IsSquadron(e) ? (e.AliveCount ?? 1) : 1);
            foreach (var id in Units.SortedIds(state))
            {
                var t = state.Entities[id];
                if (t.Owner == e.Owner || !Units.Alive(t)) continue;
                if (!Detection.IsDetected(t, e.Owner, state.Tick)) continue; // §4.2: detected enemies only
                if (Units.IsStructure(e.Kind) && Units.IsDocked(t, state.Tick)) continue;
                var mult = Effectiveness.Multiplier(e.Kind, Effectiveness.TargetClassOf(t.Kind));
                if (mult <= 0) continue; // never "engage" something we can't hurt
                if (World.Distance(e.Pos, t.Pos) > radius) continue;
                if (World.LosBlocked(e.Pos, t.Pos, Units.AltitudeOf(e), Units.AltitudeOf(t))) continue;
                var score = baseDps * mult / t.MaxHp;
                if (score > bestScore || (score == bestScore && (best == null || t.Id < best.Id)))
                {
                    best = t;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>§4.2 (phase-1 form): only a DETECTED armed enemy triggers the evasion.</summary>
        private static Entity NearestArmedEnemy(MatchState state, Entity e, double radius)
        {
            Entity best = null;
            var bestD = radius;
            foreach (var id in Units.SortedIds(state))
            {
                var t = state.Entities[id];
                if (t.Owner == e.Owner || !Units.Alive(t) || !Units.WeaponOf(t).HasValue) continue;
                if (!Detection.IsDetected(t, e.Owner, state.Tick)) continue;
                var d = World.Distance(e.Pos, t.Pos);
                if (d < bestD)
                {
                    best = t;
                    bestD = d;
                }
            }
            return best;
        }

        // --- win conditions (§10.1) --------------------------------------------------

        /// <summary>Primary: enemy airfield down = immediate loss. Fallback: annihilation
        /// (AnnihilationTicks reaching the window). Same-tick double loss = draw.</summary>
        private static void CheckWinner(MatchState state)
        {
            if (state.Winner != WinnerState.None) return;
            var standing = new bool[2];
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Kind == Kinds.Airfield) standing[e.Owner] = true;
            }
            var out0 = !standing[0];
            var out1 = !standing[1];
            // the fallback is only meaningful while both airfields still stand (precedence)
            if (!out0 && !out1)
            {
                out0 = Economy.TickAnnihilation(state, 0);
                out1 = Economy.TickAnnihilation(state, 1);
            }
            if (out0 && out1) state.Winner = WinnerState.Draw;
            else if (out0) state.Winner = WinnerState.Player1;
            else if (out1) state.Winner = WinnerState.Player0;
        }
    }
}
