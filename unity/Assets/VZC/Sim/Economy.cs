// 1:1 port of frontend/src/combat/economy.ts — §6 economy, §7.4 zone capture,
// §6.2 build queue & spawning, §10.1 annihilation fallback.

using System.Collections.Generic;

namespace VZC.Sim
{
    public static class Economy
    {
        public const double Trickle = 12; // §6.1 credits/s, always on

        /// <summary>§7.4: 5 contiguous hold-seconds at 10 Hz.</summary>
        public const int CaptureTicks = 50;

        /// <summary>§10.2: capture stays disabled during the 45 s build-up phase.</summary>
        public const int CaptureStartTick = 450;

        /// <summary>§6.2: completed airframes dock 3 s before flying out.</summary>
        public const int DockTicks = 30;

        /// <summary>§2.2: build queue speed ×1.25 while a supply depot stands.</summary>
        public const double DepotBuildMult = 1.25;

        /// <summary>§2.2 (RULING, QA phase 3): max 2 standing AA batteries per base, counting
        /// the pre-built starter — the starter's slot sits inside the budget.</summary>
        public const int MaxAaStanding = 2;

        /// <summary>§6.2: fly-out rally point, 250 m in front of the airfield.</summary>
        public const double RallyDistance = 250;

        /// <summary>§10.1: cheapest buildable — derived from the roster (min airframe cost).</summary>
        public static readonly double CheapestBuild = MinAirframeCost();

        /// <summary>§10.1: 30 contiguous sim-seconds (300 ticks) of annihilation state.</summary>
        public const int AnnihilationTicks = 300;

        /// <summary>Build time converted to integer ticks (exact progress, §11.1).</summary>
        private static double BuildTicks(string kind)
        {
            return Units.IsStructure(kind)
                ? World.StructureStatsOf(kind).BuildSeconds * 10
                : Airframes.Get(kind).BuildSeconds * 10;
        }

        private static double MinAirframeCost()
        {
            var min = double.MaxValue;
            foreach (var kind in Airframes.All)
            {
                if (Airframes.Get(kind).Cost < min) min = Airframes.Get(kind).Cost;
            }
            return min;
        }

        /// <summary>§7.5: structures occupy fixed slots; caps: AA 2 standing (incl. starter,
        /// §2.2 RULING QA phase 3), radar 1, depot 1. D-P2-1 (§6.2 model): the cap counts
        /// standing + in-queue items so it rejects at enqueue and a queue can never
        /// overflow the standing budget.</summary>
        private static bool StructureCapReached(MatchState state, int owner, string kind)
        {
            var standing = 0;
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Owner == owner && e.Kind == kind && e.Hp > 0) standing++;
            }
            var queued = 0;
            foreach (var q in state.Players[owner].BuildQueue)
            {
                if (q.Kind == kind) queued++;
            }
            var limit = kind == Kinds.AaBattery ? MaxAaStanding : 1; // radar / depot: max 1; rebuildable after destruction
            return standing + queued >= limit;
        }

        /// <summary>Not purchasable by anyone — runtime belt to match the BuildKind type.</summary>
        private static readonly HashSet<string> NonBuildable = new HashSet<string> { Kinds.Airfield };

        /// <summary>§8.1 build: pay up front, reject-at-enqueue on insufficient credits or structure caps.</summary>
        public static bool EnqueueBuild(MatchState state, int playerId, string kind)
        {
            if (NonBuildable.Contains(kind)) return false;
            if (Units.IsStructure(kind) && StructureCapReached(state, playerId, kind)) return false;
            var cost = Units.IsStructure(kind) ? World.StructureStatsOf(kind).Cost : Airframes.Get(kind).Cost;
            var player = state.Players[playerId];
            if (player.Credits < cost) return false;
            player.Credits -= cost;
            player.BuildQueue.Add(new BuildItem { Kind = kind, RemainingTicks = BuildTicks(kind) });
            return true;
        }

        private static bool HasDepot(MatchState state, int owner)
        {
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Owner == owner && e.Kind == Kinds.SupplyDepot && e.Hp > 0) return true;
            }
            return false;
        }

        /// <summary>§4.1 step 2 — economy: accrue income, advance queues, spawn completions.</summary>
        public static void TickEconomy(MatchState state)
        {
            for (var owner = 0; owner < state.Players.Length; owner++)
            {
                var player = state.Players[owner];
                var rate = Trickle;

                // §7.4 garrison-to-earn: income needs the owner's OWN hold (previous tick's
                // TickZones, per the documented one-tick lag); contested both-hold earns nobody
                foreach (var z in state.Zones)
                {
                    if (z.Owner == owner && z.Holds[owner] && !z.Contested) rate += ZoneIncome(z.Id);
                }
                player.Credits += rate * World.Dt;

                var queue = player.BuildQueue;
                if (queue.Count == 0) continue;
                queue[0].RemainingTicks -= HasDepot(state, owner) ? DepotBuildMult : 1;
                if (queue[0].RemainingTicks <= 0)
                {
                    var done = queue[0];
                    queue.RemoveAt(0);
                    SpawnCompleted(state, owner, done.Kind);
                }
            }
        }

        private static double ZoneIncome(string id)
        {
            foreach (var z in World.Zones)
            {
                if (z.Id == id) return z.Income;
            }
            throw new KeyNotFoundException($"no zone {id}");
        }

        /// <summary>§8.6 HUD: the player's current credits/s — mirrors TickEconomy's accrual
        /// (trickle + income of zones the player owns and holds, un-contested).</summary>
        public static double IncomeRate(MatchState state, int player)
        {
            var rate = Trickle;
            foreach (var z in state.Zones)
            {
                if (z.Owner == player && z.Holds[player] && !z.Contested) rate += ZoneIncome(z.Id);
            }
            return rate;
        }

        private static Vec2 RallyPoint(int owner)
        {
            var pad = World.AirfieldPos[owner];
            return new Vec2(pad.X, pad.Z + (owner == 0 ? RallyDistance : -RallyDistance));
        }

        /// <summary>Completions: structures at their fixed slot; airframes dock at the pad (§6.2).</summary>
        private static void SpawnCompleted(MatchState state, int owner, string kind)
        {
            if (Units.IsStructure(kind))
            {
                // the starting battery occupies AA slot 0; further batteries line up east/west
                Vec2 pos;
                if (kind == Kinds.AaBattery)
                {
                    var count = 0;
                    foreach (var id in Units.SortedIds(state))
                    {
                        var e = state.Entities[id];
                        if (e.Owner == owner && e.Kind == Kinds.AaBattery) count++;
                    }
                    pos = World.AaSlot(owner, count);
                }
                else
                {
                    pos = World.StructureSlots(kind)[owner];
                }
                Units.SpawnEntity(state, new SpawnOptions { Owner = owner, Kind = kind, Pos = pos });
                return;
            }
            var pad = World.AirfieldPos[owner];
            var built = Units.SpawnEntity(state,
                new SpawnOptions { Owner = owner, Kind = kind, Pos = new Vec2(pad.X, pad.Z) });
            built.DockedUntilTick = state.Tick + DockTicks;
            JsonOrder.Define(built.OptionalKeys, "dockedUntilTick");
            // fly out; the player's later orders supersede (§8.8 front-insertion)
            Units.EnqueueOrder(built,
                new Order { Kind = "move", Point = RallyPoint(owner) }, OrderClassValues.Auto);
        }

        /// <summary>Presence test (§7.4): ≥1 alive, airborne, non-docked, non-ghost unit inside
        /// the zone. Ghosts are a per-player *view* concept (visibility filtering in detection):
        /// a player's own units are never ghosts for that player, so the conservative reading —
        /// ghosts cannot hold zones — is true by construction here: only real, airborne,
        /// non-docked entities can satisfy the test.</summary>
        private static bool Holder(MatchState state, int owner, World.ZoneSpec spec)
        {
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Owner != owner || Units.IsStructure(e.Kind)) continue;
                if (e.DockedUntilTick.HasValue && e.DockedUntilTick.Value > state.Tick) continue;
                if (e.RetreatDocked ?? false) continue;
                if (World.Distance(e.Pos, new Vec2(spec.X, spec.Z)) <= spec.R) return true;
            }
            return false;
        }

        /// <summary>§4.1 step 8 — zones: hold flags, contested detection, per-side capture
        /// timers, ownership (§7.4). MatchState.Zones stays index-aligned with World.Zones.</summary>
        public static void TickZones(MatchState state)
        {
            if (state.Tick < CaptureStartTick) return;
            for (var i = 0; i < state.Zones.Count; i++)
            {
                var zone = state.Zones[i];
                var spec = World.Zones[i];
                var holdA = Holder(state, 0, spec);
                var holdB = Holder(state, 1, spec);
                zone.Holds = new[] { holdA, holdB }; // garrison-to-earn (§7.4): economy reads these next step
                if (holdA && holdB)
                {
                    // genuine both-hold ⇒ CONTESTED (§7.4 last ruling): nobody earns,
                    // BOTH side timers scrub to zero
                    zone.Contested = true;
                    zone.CaptureTicks = new[] { 0, 0 };
                    continue;
                }
                // empty / un-held: an income-gating contested flag is kept (§7.4's allowed
                // implementation shape) but timers must NOT scrub on these ticks — banked
                // progress survives an owner simply walking away
                zone.Contested = !holdA && !holdB;
                if (!holdA && !holdB) continue; // owner unchanged, timers frozen, nobody accrues
                // per-side timers (§7.4 QA phase-3 ruling): a holder swap never inherits the
                // previous holder's progress; a side resumes only its own accumulated value
                var side = holdA ? 0 : 1;
                if (zone.Owner == side) continue; // owner already holds: nothing to capture
                zone.CaptureTicks[side] += 1;
                if (zone.CaptureTicks[side] >= CaptureTicks)
                {
                    state.Events.Add(new SimEvent { Type = "zoneCaptured", Tick = state.Tick, Zone = zone.Id, Owner = side });
                    zone.Owner = side;
                    zone.CaptureTicks[side] = 0; // the window is consumed
                }
            }
        }

        /// <summary>§10.1 fallback check for one player; true = annihilated (30 contiguous s).</summary>
        public static bool TickAnnihilation(MatchState state, int player)
        {
            var p = state.Players[player];
            // §10.1 (QA phase-2 amendment): zero alive-or-docked airframes AND an empty
            // build queue — no credits condition. Any break resets the counter.
            var hasAirframe = false;
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Owner == player && !Units.IsStructure(e.Kind))
                {
                    hasAirframe = true;
                    break;
                }
            }
            var doomed = !hasAirframe && p.BuildQueue.Count == 0;
            p.AnnihilationTicks = doomed ? p.AnnihilationTicks + 1 : 0;
            return p.AnnihilationTicks >= AnnihilationTicks;
        }
    }
}
