// 1:1 port of frontend/src/combat/detection.ts — §5 detection & fog-of-war: the
// per-tick detection graph, §5.4 jamming, §5.7 AWACS aura, §5.6 ghost
// bookkeeping and the §11.2 per-player filtered view.
// Pure: rendering and the phase-4 AI read only VisibleStateFor for the enemy side.

using System.Collections.Generic;

namespace VZC.Sim
{
    public static class Detection
    {
        public const double StealthBaseSig = 0.3;
        public const double StealthExposedSig = 0.6;

        /// <summary>§5.5 cloud multipliers.</summary>
        public const double CloudTargetMod = 0.5;
        public const double CloudDetectorMod = 0.75;

        /// <summary>§5.4 jam circle radius; radar degradation factor (sight never degrades).</summary>
        public const double JamRadius = 1400;
        public const double JamRadarMult = 0.5;

        public const double AwacsAuraRadius = 1500;
        public const double AwacsAuraRadar = 500;

        /// <summary>§5.6: detection stays live 5 s (50 ticks) past the last sighting.</summary>
        public const int DetectionHystTicks = 50;

        public const string Visible = "VISIBLE";
        public const string Ghost = "GHOST";
        public const string Hidden = "HIDDEN";

        private static DetectedInfo Info(DetectedBy d, int player)
        {
            return player == 0 ? d.For0 : d.For1;
        }

        private static void SetInfo(DetectedBy d, int player, DetectedInfo info)
        {
            if (player == 0) d.For0 = info;
            else d.For1 = info;
        }

        /// <summary>TS detectedBy[player] read as an optional lookup.</summary>
        public static DetectedInfo InfoOf(Entity target, int player)
        {
            return target.DetectedBy != null ? Info(target.DetectedBy, player) : null;
        }

        /// <summary>§5.4: true if pos sits inside any alive jammer circle of jamOwner's side.</summary>
        public static bool InJamCircle(MatchState state, Vec2 pos, int jamOwner)
        {
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Kind != Kinds.EwJammer || e.Owner != jamOwner || !Units.Alive(e)) continue;
                if (World.Distance(e.Pos, pos) <= JamRadius) return true;
            }
            return false;
        }

        /// <summary>§5.4 AA suppression: battery center inside ≥ 1 enemy jam circle ⇒ battery OFF.</summary>
        public static bool IsAaSuppressed(MatchState state, Entity battery)
        {
            return InJamCircle(state, battery.Pos, Rival(battery.Owner));
        }

        private static int Rival(int p) => p == 0 ? 1 : 0;

        private static double SightRange(Entity e)
        {
            return Units.IsStructure(e.Kind)
                ? World.StructureStatsOf(e.Kind).Sight
                : Airframes.Get(e.Kind).Sight;
        }

        private static double RadarRange(Entity e)
        {
            return Units.IsStructure(e.Kind)
                ? World.StructureStatsOf(e.Kind).Radar
                : Airframes.Get(e.Kind).Radar;
        }

        /// <summary>§5.7: the best (single) friendly AWACS within 1500 grants radar + 500; no stacking.</summary>
        private static double AuraBonus(MatchState state, int owner, Vec2 pos)
        {
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Kind == Kinds.Awacs && e.Owner == owner && Units.Alive(e) &&
                    World.Distance(e.Pos, pos) <= AwacsAuraRadius)
                {
                    return AwacsAuraRadar;
                }
            }
            return 0;
        }

        /// <summary>§5.2/§5.4: detector radar with jam halving (AWACS hardened) and aura folded in.</summary>
        private static double DetectorRadar(MatchState state, Entity detector)
        {
            var jammed = InJamCircle(state, detector.Pos, Rival(detector.Owner));
            var hardened = detector.Kind == Kinds.Awacs;
            var baseRange = RadarRange(detector) + AuraBonus(state, detector.Owner, detector.Pos);
            return jammed && !hardened ? baseRange * JamRadarMult : baseRange;
        }

        private static bool InCloud(Vec2 pos)
        {
            foreach (var c in World.Clouds)
            {
                if (World.Distance(pos, new Vec2(c.X, c.Z)) <= c.R) return true;
            }
            return false;
        }

        /// <summary>§5.2 §5.3: target signature multiplier (does not stack with clouds).</summary>
        public static double SignatureMod(Entity target, int tick)
        {
            if (Units.IsSquadron(target)) return 0.5 + 0.5 * ((target.AliveCount ?? 12) / 12.0);
            if (target.Kind == Kinds.StealthBomber)
            {
                var exposed = target.ExposedUntilTick.HasValue && tick < target.ExposedUntilTick.Value;
                return exposed ? StealthExposedSig : StealthBaseSig;
            }
            return 1;
        }

        private static void Refresh(Entity target, int watcher, int tick)
        {
            if (target.DetectedBy == null)
            {
                target.DetectedBy = new DetectedBy();
                JsonOrder.Define(target.OptionalKeys, "detectedBy");
            }
            var slotKey = watcher == 0 ? "0" : "1";
            JsonOrder.Define(target.DetectedBy.OptionalKeys, slotKey);
            SetInfo(target.DetectedBy, watcher, new DetectedInfo
            {
                UntilTick = tick + DetectionHystTicks,
                LastSeen = new LastSeen
                {
                    Pos = new Vec2(target.Pos.X, target.Pos.Z),
                    Heading = target.Heading,
                    AliveCount = target.AliveCount ?? 1,
                },
                LastSeenTick = tick,
            });
        }

        /// <summary>§5.2 effective range of one detector–target pair (base × clouds × signature).</summary>
        public static double DetectRange(MatchState state, Entity detector, Entity target, int tick)
        {
            var baseRange = System.Math.Max(SightRange(detector), DetectorRadar(state, detector));
            return baseRange * SignatureMod(target, tick)
                 * (InCloud(target.Pos) ? CloudTargetMod : 1)
                 * (InCloud(detector.Pos) ? CloudDetectorMod : 1);
        }

        /// <summary>§4.1 step 4: recompute the detection graph for both players.</summary>
        public static void UpdateDetection(MatchState state)
        {
            var tick = state.Tick;
            var targets = new List<Entity>();
            foreach (var id in Units.SortedIds(state)) targets.Add(state.Entities[id]);
            for (var watcher = 0; watcher <= 1; watcher++)
            {
                var detectors = new List<DetectorAlt>();
                foreach (var id in Units.SortedIds(state))
                {
                    var e = state.Entities[id];
                    if (e.Owner != watcher || !Units.Alive(e)) continue;
                    detectors.Add(new DetectorAlt(e, Units.AltitudeOf(e)));
                }
                foreach (var target in targets)
                {
                    if (target.Owner == watcher) continue;
                    var alt = Units.AltitudeOf(target);
                    foreach (var det in detectors)
                    {
                        if (World.Distance(det.Entity.Pos, target.Pos) > DetectRange(state, det.Entity, target, tick)) continue;
                        if (World.LosBlocked(det.Entity.Pos, target.Pos, det.Alt, alt)) continue;
                        Refresh(target, watcher, tick);
                        break;
                    }
                }
            }
        }

        private readonly struct DetectorAlt
        {
            public readonly Entity Entity;
            public readonly double Alt;

            public DetectorAlt(Entity entity, double alt)
            {
                Entity = entity;
                Alt = alt;
            }
        }

        /// <summary>§5.6: per-(player, entity) rendering/sim state.</summary>
        public static string VisibilityOf(Entity entity, int player, int tick)
        {
            if (entity.Owner == player) return Visible;
            var info = InfoOf(entity, player);
            if (info == null) return Hidden;
            return tick <= info.UntilTick ? Visible : Ghost;
        }

        /// <summary>targetability gate (§4.2): ghosts and hidden units are not detected.</summary>
        public static bool IsDetected(Entity entity, int player, int tick)
        {
            return VisibilityOf(entity, player, tick) == Visible;
        }

        /// <summary>§11.2: the filtered per-player view — enemy truth never leaves this module.</summary>
        public static View VisibleStateFor(MatchState state, int player)
        {
            var entities = new List<ViewEntity>();
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                var v = VisibilityOf(e, player, state.Tick);
                if (v == Hidden) continue;
                if (v == Visible)
                {
                    entities.Add(new ViewEntity
                    {
                        Id = e.Id,
                        Owner = e.Owner,
                        Kind = e.Kind,
                        Pos = new Vec2(e.Pos.X, e.Pos.Z),
                        Heading = e.Heading,
                        Hp = e.Hp,
                        AliveCount = e.AliveCount,
                        Formation = e.Formation,
                        LastSeenTick = state.Tick, // §11.2 ruling: a live view is age 0 at this tick
                        Visibility = v,
                    });
                }
                else
                {
                    var info = InfoOf(e, player);
                    if (info == null) continue; // GHOST implies a last-seen snapshot; the guard keeps the port honest
                    entities.Add(new ViewEntity
                    {
                        Id = e.Id,
                        Owner = e.Owner,
                        Kind = e.Kind,
                        Pos = new Vec2(info.LastSeen.Pos.X, info.LastSeen.Pos.Z),
                        Heading = info.LastSeen.Heading,
                        AliveCount = info.LastSeen.AliveCount,
                        LastSeenTick = info.LastSeenTick,
                        Visibility = Ghost,
                    });
                }
            }
            var wrecks = new List<WreckView>();
            foreach (var w in state.Wrecks)
            {
                if (w.SeenBy[player] && w.UntilTick > state.Tick)
                {
                    wrecks.Add(new WreckView
                    {
                        Id = w.Id,
                        Owner = w.Owner,
                        Kind = w.Kind,
                        Pos = new Vec2(w.Pos.X, w.Pos.Z),
                    });
                }
            }
            return new View(entities, wrecks);
        }

        /// <summary>TS visibleStateFor's { entities, wrecks } payload.</summary>
        public sealed class View
        {
            public readonly List<ViewEntity> Entities;
            public readonly List<WreckView> Wrecks;

            public View(List<ViewEntity> entities, List<WreckView> wrecks)
            {
                Entities = entities;
                Wrecks = wrecks;
            }
        }
    }
}
