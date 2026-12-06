// 1:1 port of frontend/src/combat/units.ts — entity helpers, spawning, damage,
// and order-queue precedence (§4.3, §5.6, §8.8).

using System.Collections.Generic;

namespace VZC.Sim
{
    /// <summary>Weapon for the immediate-damage model (§4.1: dps over instant ticks).</summary>
    public readonly struct Weapon
    {
        public double Dps { get; }
        public double Range { get; }

        public Weapon(double dps, double range)
        {
            Dps = dps;
            Range = range;
        }
    }

    public sealed class SpawnOptions
    {
        public int Owner;
        public string Kind;
        public Vec2 Pos;
        public double? Heading;
    }

    public static class Units
    {
        /// <summary>§8.8: hold/retreat abort the in-progress order instead of waiting.</summary>
        public static readonly HashSet<string> InterruptingOrders = new HashSet<string> { "hold", "retreat" };

        /// <summary>§8.8: AUTO orders enter only while AUTO entries are below this (else dropped, re-offered).</summary>
        public const int AutoQueueCap = 4;

        /// <summary>§8.8: queue length caps here — only reachable via manual front-insertion.</summary>
        public const int QueueMax = 5;

        /// <summary>§5.6: a discovered structure's wreck marker lingers 60 s.</summary>
        public const int WreckTicks = 600;

        /// <summary>§11.1: entity ids ascending — the only permitted dictionary traversal.</summary>
        public static List<int> SortedIds(MatchState state)
        {
            var ids = new List<int>(state.Entities.Keys);
            ids.Sort();
            return ids;
        }

        /// <summary>cruise altitude lane (§7.1); 0 for structures — the §5.2 LOS endpoint height.</summary>
        public static double AltitudeOf(Entity entity)
        {
            return IsStructure(entity.Kind) ? 0 : Airframes.Get(entity.Kind).CruiseAlt;
        }

        public static bool IsStructure(string kind)
        {
            return kind == Kinds.Airfield || kind == Kinds.AaBattery ||
                   kind == Kinds.RadarStation || kind == Kinds.SupplyDepot;
        }

        /// <summary>A drone squadron is one entity (§8.4): 12 slots of 20 HP behind the leader.</summary>
        public static bool IsSquadron(Entity entity)
        {
            return entity.Kind == Kinds.Drone;
        }

        public static bool Alive(Entity entity)
        {
            return IsSquadron(entity) ? (entity.AliveCount ?? 0) > 0 : entity.Hp > 0;
        }

        /// <summary>§2.2/§6.2/§8.7: on the pad — build dock (3 s) or a retreat dock (indefinite).</summary>
        public static bool IsDocked(Entity entity, int tick)
        {
            return (entity.DockedUntilTick.HasValue && entity.DockedUntilTick.Value > tick) ||
                   (entity.RetreatDocked ?? false);
        }

        public static double BaseHp(string kind)
        {
            // the IsStructure guard above already proved which record we're in
            return IsStructure(kind)
                ? World.StructureStatsOf(kind).Hp
                : Airframes.Get(kind).Hp;
        }

        /// <summary>Weapon for the immediate-damage model (§4.1); null = cannot shoot.</summary>
        public static Weapon? WeaponOf(Entity entity)
        {
            double dps, range;
            if (IsStructure(entity.Kind))
            {
                var s = World.StructureStatsOf(entity.Kind);
                dps = s.WeaponDps;
                range = s.WeaponRange;
            }
            else
            {
                var s = Airframes.Get(entity.Kind);
                dps = s.WeaponDps;
                range = s.WeaponRange;
            }
            return dps > 0 ? new Weapon(dps, range) : (Weapon?)null;
        }

        public static Entity SpawnEntity(MatchState state, SpawnOptions opts)
        {
            var maxHp = BaseHp(opts.Kind);
            var entity = new Entity
            {
                Id = state.NextEntityId++,
                Owner = opts.Owner,
                Kind = opts.Kind,
                Pos = new Vec2(opts.Pos.X, opts.Pos.Z),
                Heading = opts.Heading ?? System.Math.Atan2(-opts.Pos.Z, -opts.Pos.X), // face the map middle
                Speed = 0,
                Hp = maxHp,
                MaxHp = maxHp,
                OrderState = "IDLE",
            };
            if (IsSquadron(entity))
            {
                entity.AliveCount = 12;
                entity.CarryDamage = 0;
                entity.Formation = Kinds.Wedge;
                JsonOrder.Define(entity.OptionalKeys, "aliveCount");
                JsonOrder.Define(entity.OptionalKeys, "carryDamage");
                JsonOrder.Define(entity.OptionalKeys, "formation");
            }
            if (IsStructure(entity.Kind))
            {
                entity.Heading = 0;
                entity.Speed = 0;
            }
            state.Entities.Add(entity.Id, entity);
            return entity;
        }

        /// <summary>§8.8: an interrupting order arriving mid released-bomb egress waits behind it.</summary>
        private static bool EgressInFlight(Entity entity)
        {
            return entity.OrderQueue.Count > 0 && entity.OrderQueue[0].Order.Kind == "strikeRun" &&
                   entity.OrderState == "STRIKE_EGRESS";
        }

        /// <summary>§8.8 order-queue precedence:
        /// - MANUAL non-interrupting: front-insert (position 0); the in-progress head is
        ///   pushed back to position 1 with its orderState retained and resumes on return.
        /// - MANUAL interrupting (hold/retreat): abort the in-progress order immediately
        ///   (unless it is a released-bomb egress — then slot in at position 1).
        /// - AUTO: append at the tail only while AUTO entries are below the cap, else dropped.
        /// A manual order also ends any docking (§6.2 "later orders supersede", §8.7).</summary>
        public static bool EnqueueOrder(Entity entity, Order order, string cls)
        {
            if (cls == OrderClassValues.Auto)
            {
                var autoEntries = 0;
                for (var i = 0; i < entity.OrderQueue.Count; i++)
                {
                    if (entity.OrderQueue[i].Cls == OrderClassValues.Auto) autoEntries++;
                }
                if (autoEntries >= AutoQueueCap) return false;
                entity.OrderQueue.Add(new OrderEntry { Order = order, Cls = cls });
                return true;
            }
            entity.RetreatDocked = null;
            entity.DockedUntilTick = null;
            JsonOrder.Define(entity.OptionalKeys, "retreatDocked");
            JsonOrder.Define(entity.OptionalKeys, "dockedUntilTick");
            if (InterruptingOrders.Contains(order.Kind))
            {
                if (EgressInFlight(entity))
                {
                    // §8.8/§4.5: a released bomb's egress cannot be aborted — the
                    // interrupt slots in behind the egress and takes effect the moment it completes
                    entity.OrderQueue.Insert(1, new OrderEntry { Order = order, Cls = cls });
                    while (entity.OrderQueue.Count > QueueMax) entity.OrderQueue.RemoveAt(entity.OrderQueue.Count - 1);
                    return true;
                }
                if (entity.OrderQueue.Count > 0) entity.OrderQueue.RemoveAt(0); // discarded, not pushed back (§8.8); TS shift() is a no-op on empty
                entity.StrikeImpact = null;
                JsonOrder.Define(entity.OptionalKeys, "strikeImpact");
                entity.OrderQueue.Insert(0, new OrderEntry { Order = order, Cls = cls });
                entity.OrderState = "IDLE";
                entity.EngageAnchor = null;
                entity.LostTargetSinceTick = null;
                return true;
            }
            if (entity.OrderQueue.Count > 0)
            {
                entity.OrderQueue[0].State = entity.OrderState;
                entity.OrderQueue[0].LostTargetSinceTick = entity.LostTargetSinceTick;
                JsonOrder.Define(entity.OrderQueue[0].OptionalKeys, "state");
                JsonOrder.Define(entity.OrderQueue[0].OptionalKeys, "lostTargetSinceTick");
            }
            entity.OrderQueue.Insert(0, new OrderEntry { Order = order, Cls = cls });
            entity.OrderState = "IDLE"; // the new order takes over at once
            entity.EngageAnchor = null;
            entity.LostTargetSinceTick = null;
            while (entity.OrderQueue.Count > QueueMax) entity.OrderQueue.RemoveAt(entity.OrderQueue.Count - 1); // overflow: oldest tail drops
            return true;
        }

        /// <summary>Shift the head entry (completed/abandoned order) and resume the next entry's
        /// retained state, if any (§8.8); an empty queue parks the unit.</summary>
        public static void PopOrderEntry(Entity entity)
        {
            if (entity.OrderQueue.Count > 0) entity.OrderQueue.RemoveAt(0); // TS shift() is a no-op on empty
            entity.EngageAnchor = null;
            entity.StrikeImpact = null;
            JsonOrder.Define(entity.OptionalKeys, "engageAnchor");
            JsonOrder.Define(entity.OptionalKeys, "strikeImpact");
            if (entity.OrderQueue.Count == 0)
            {
                entity.OrderState = "IDLE";
                entity.LostTargetSinceTick = null;
                return;
            }
            var next = entity.OrderQueue[0];
            if (next.State != null)
            {
                entity.OrderState = next.State;
                entity.LostTargetSinceTick = next.LostTargetSinceTick;
                next.State = null;
                next.LostTargetSinceTick = null;
                JsonOrder.Define(next.OptionalKeys, "state");
                JsonOrder.Define(next.OptionalKeys, "lostTargetSinceTick");
            }
        }

        /// <summary>§4.3 damage: HP subtraction, no shields/armor. Squadrons fill CarryDamage first.</summary>
        public static bool ApplyDamage(MatchState state, Entity target, double dmg, int attackerId)
        {
            target.LastDamagedBy = new DamagedBy { Id = attackerId, Tick = state.Tick };
            JsonOrder.Define(target.OptionalKeys, "lastDamagedBy");
            if (IsSquadron(target))
            {
                target.CarryDamage = (target.CarryDamage ?? 0) + dmg;
                while ((target.CarryDamage ?? 0) >= target.Hp && (target.AliveCount ?? 0) > 0)
                {
                    target.CarryDamage -= target.Hp;
                    target.AliveCount -= 1;
                }
                return (target.AliveCount ?? 0) <= 0;
            }
            target.Hp -= dmg;
            return target.Hp <= 0;
        }

        /// <summary>§4.3: resolve deaths — removal + kill-log event (+ §5.6 wreck for discovered structures).</summary>
        public static void PruneDead(MatchState state)
        {
            var ids = SortedIds(state); // snapshot: deletion-safe, ascending id
            foreach (var id in ids)
            {
                if (!state.Entities.TryGetValue(id, out var e) || Alive(e)) continue;
                state.Entities.Remove(id);
                state.Events.Add(new SimEvent { Type = "entityDestroyed", Tick = state.Tick, Id = id, Kind = e.Kind, Owner = e.Owner });
                if (IsStructure(e.Kind))
                {
                    state.Wrecks.Add(new Wreck
                    {
                        Id = id,
                        Owner = e.Owner,
                        Kind = e.Kind,
                        Pos = new Vec2(e.Pos.X, e.Pos.Z),
                        UntilTick = state.Tick + WreckTicks,
                        // the owner always knows its own loss; the other side only if it had detected the structure
                        SeenBy = new[]
                        {
                            e.Owner == 0 || e.DetectedBy?.For0 != null,
                            e.Owner == 1 || e.DetectedBy?.For1 != null,
                        },
                    });
                }
            }
        }
    }
}
