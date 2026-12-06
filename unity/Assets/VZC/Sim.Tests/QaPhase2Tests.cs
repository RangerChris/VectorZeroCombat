// Port of frontend/src/combat/qa-phase2.test.ts + qa-phase2-DEFECTS.test.ts —
// phase-2 QA boundaries and races on §6 economy, §7.2/§7.4 zones, §7.5 slots,
// §10.1 fallback, plus the D-P2-1 structure-cap defect regression guards.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Commands;
using static VZC.Sim.Economy;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;
using static VZC.Sim.World;

namespace VZC.Sim.Tests
{
    public class QaPhase2Tests
    {
        private static readonly uint[] Seed = { 11, 23, 5, 31 };

        private static void KeepAside(MatchState s, int owner)
        {
            SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = FighterJet, Pos = new Vec2(owner == 0 ? 2000 : -2000, 0) });
        }

        private static void PastGrace(MatchState s)
        {
            RunStep(s, 450);
        }

        private static Entity SpawnAt(MatchState s, int owner, double x, double z)
        {
            return SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = Drone, Pos = new Vec2(x, z) });
        }

        // --- §7.4 zone capture races ---

        [Test]
        public void An_enemy_entering_on_the_exact_capture_tick_voids_the_capture()
        {
            var s = Isolated(Seed);
            PastGrace(s);
            var a = SpawnAt(s, 0, -1600, 0);
            RunStep(s, 49); // one tick short
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(49));
            SpawnAt(s, 1, -1400, 50); // inside W on the would-be capture tick
            Sim.Step(s, new List<Command>());
            Assert.That(ZoneOf(s, "W").Owner, Is.Null);
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(0), "contested scrubs BOTH side timers (§7.4)");
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(0));
            // A's presence resumes; enemy still inside → contested; enemy leaves → fresh 50-tick window
            s.Entities.Remove(a.Id);
            Sim.Step(s, new List<Command>());
            Assert.That(ZoneOf(s, "W").Contested, Is.False);
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(1)); // B's own window starts here
            RunStep(s, 48);
            Assert.That(ZoneOf(s, "W").Owner, Is.Null);
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(49));
            RunStep(s, 1);
            Assert.That(ZoneOf(s, "W").Owner, Is.EqualTo(1)); // exactly 50 of B's own ticks later
        }

        [Test]
        public void A_sole_holder_swap_does_not_inherit_the_previous_side_timer()
        {
            var s = Isolated(Seed);
            PastGrace(s);
            var a = SpawnAt(s, 0, -1600, 0);
            RunStep(s, 49);
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(49));
            s.Entities.Remove(a.Id);
            SpawnAt(s, 1, -1600, 0); // B inside exactly as A vanishes
            Sim.Step(s, new List<Command>());
            Assert.That(ZoneOf(s, "W").Owner, Is.Null);
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(49), "A's banked timer is frozen, not inherited");
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(1), "B starts from its own 0");
            RunStep(s, 48);
            Assert.That(ZoneOf(s, "W").Owner, Is.Null, "B still needs its own full 50");
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(49));
            RunStep(s, 1);
            Assert.That(ZoneOf(s, "W").Owner, Is.EqualTo(1));
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(0));
        }

        [Test]
        public void An_owned_zone_flips_to_the_enemy_through_one_uncontested_window()
        {
            var s = Isolated(Seed);
            ZoneOf(s, "W").Owner = 0;
            PastGrace(s);
            Sim.Step(s, new List<Command>()); // tickZones marks it contested (nobody present) — owner persists
            Assert.That(ZoneOf(s, "W").Owner, Is.EqualTo(0));
            SpawnAt(s, 1, -1600, 0);
            RunStep(s, 50);
            Assert.That(ZoneOf(s, "W").Owner, Is.EqualTo(1)); // flipped without passing through neutral
            Assert.That(s.Events.Exists(ev => ev.Type == "zoneCaptured" && ev.Zone == "W" && ev.Owner == 1), Is.True);
            // income flips over one tick later (documented one-tick lag, §4.1 step order)
            var c0 = s.Players[1].Credits;
            Sim.Step(s, new List<Command>());
            Assert.That(s.Players[1].Credits - c0, Is.EqualTo((12 + 6) * 0.1).Within(1e-9));
        }

        [Test]
        public void Structures_never_satisfy_the_presence_test()
        {
            var s = Isolated(Seed);
            PastGrace(s);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = AaBattery, Pos = new Vec2(-1400, 0) });
            SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = RadarStation, Pos = new Vec2(-1410, 10) });
            RunStep(s, 60);
            Assert.That(ZoneOf(s, "W").Owner, Is.Null);
            Assert.That(ZoneOf(s, "W").Contested, Is.True); // both "hold" nothing
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(0));
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(0));
        }

        [Test]
        public void Docked_airframes_do_not_hold_a_zone_until_the_3_s_dock_expires()
        {
            var s = Isolated(Seed);
            PastGrace(s);
            var sq = SpawnAt(s, 0, -1600, 0);
            sq.DockedUntilTick = s.Tick + 5;
            RunStep(s, 5);
            Assert.That(ZoneOf(s, "W").Contested, Is.True); // still docked → nobody holds
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(0));
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(0));
            Sim.Step(s, new List<Command>()); // dock expires → it holds
            Assert.That(ZoneOf(s, "W").Contested, Is.False);
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(1));
        }

        // --- §6.1 zone income boundaries ---

        [Test]
        public void Zone_values_6_and_8_accrue_per_tick_and_all_5_zones_give_the_50_per_s_ceiling()
        {
            var s = Isolated(Seed); // wallet math predates the acting phase-4 AI
            var zE = ZoneOf(s, "E");
            var zN = ZoneOf(s, "N");
            zE.Owner = 0;
            zE.Holds = new[] { true, false }; // grant includes the garrison (§7.4 garrison-to-earn)
            zN.Owner = 1;
            zN.Holds = new[] { false, true };
            var c0 = s.Players[0].Credits;
            var c1 = s.Players[1].Credits;
            Sim.Step(s, new List<Command>());
            Assert.That(s.Players[0].Credits - c0, Is.EqualTo((12 + 6) * 0.1).Within(1e-9));
            Assert.That(s.Players[1].Credits - c1, Is.EqualTo((12 + 8) * 0.1).Within(1e-9));
            foreach (var z in s.Zones)
            {
                z.Owner = 0;
                z.Holds = new[] { true, false };
            }
            s.Players[0].Credits = 0;
            s.Players[1].Credits = 0;
            Sim.Step(s, new List<Command>());
            Assert.That(s.Players[0].Credits, Is.EqualTo((12 + 6 + 6 + 8 + 8 + 10) * 0.1).Within(1e-9)); // = 5.0
        }

        [Test]
        public void Banked_49_tick_timer_survives_the_owner_walking_away_only_a_both_hold_tick_scrubs()
        {
            var s = Isolated(Seed);
            RunStep(s, 450); // past the grace period so tickZones actually runs
            var holder = SpawnAt(s, 0, -1600, 0);
            RunStep(s, 49); // A banks 49 ticks toward neutral W
            var z = ZoneOf(s, "W");
            Assert.That(z.CaptureTicks[0], Is.EqualTo(49));
            var c0 = s.Players[0].Credits;
            s.Entities.Remove(holder.Id);
            Sim.Step(s, new List<Command>()); // the walk-away tick: empty, un-held
            Assert.That(z.Contested, Is.True); // empty/un-held flag per §7.4's allowed shape
            Assert.That(z.Owner, Is.Null, "owner unchanged");
            Assert.That(z.CaptureTicks[0], Is.EqualTo(49), "banked timer NOT scrubbed on an empty tick");
            Assert.That(z.CaptureTicks[1], Is.EqualTo(0));
            Assert.That(s.Players[0].Credits - c0, Is.EqualTo(Trickle * 0.1).Within(1e-9), "un-held zone earns nothing (holds[0] = false)");
            // B walks in afterwards and captures with its OWN full 50 ticks
            SpawnAt(s, 1, -1600, 0);
            Sim.Step(s, new List<Command>());
            Assert.That(z.CaptureTicks[0], Is.EqualTo(49), "A's bank persists while B holds (frozen, not inherited)");
            Assert.That(z.CaptureTicks[1], Is.EqualTo(1), "B starts from its own 0");
            RunStep(s, 48);
            Assert.That(z.Owner, Is.Null, "B still needs its own full 50");
            Assert.That(z.CaptureTicks[0], Is.EqualTo(49));
            RunStep(s, 1);
            Assert.That(z.Owner, Is.EqualTo(1));
            Assert.That(z.CaptureTicks[1], Is.EqualTo(0)); // B's window consumed
        }

        // --- §6.2 build queue edges ---

        [Test]
        public void Exactly_enough_credits_fund_the_first_build_only()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 260;
            Assert.That(EnqueueBuild(s, 0, FighterJet), Is.True);
            Assert.That(EnqueueBuild(s, 0, Drone), Is.False);
            RunStep(s, 300); // fighter completes at 300 ticks; 30 s of trickle ran alongside
            Assert.That(s.Players[0].BuildQueue.Count, Is.EqualTo(0));
            // 260 spent, 360 earned — later rich enough for the drone, but it was
            // rejected at enqueue time and is never lazily re-queued (§6.2 pay-up-front)
            Assert.That(s.Players[0].Credits, Is.EqualTo(360).Within(1e-6));
            Assert.That(s.Players[0].BuildQueue.Count, Is.EqualTo(0));
        }

        [Test]
        public void Purchasing_during_the_grace_period_works_builds_ignore_the_capture_gate()
        {
            var s = Isolated(Seed);
            Assert.That(EnqueueBuild(s, 0, Helicopter), Is.True); // tick 0, well inside the 45 s grace
            RunStep(s, 260);
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 0 && e.Kind == Helicopter) return; // built
            }
            Assert.Fail("the helicopter never completed");
        }

        [Test]
        public void Player_1_depot_does_not_speed_player_0_queue()
        {
            var s = Isolated(Seed);
            s.Players[1].Credits = 10_000;
            Assert.That(EnqueueBuild(s, 1, SupplyDepot), Is.True);
            RunStep(s, 200);
            Assert.That(HasKind(s, 1, SupplyDepot), Is.True);
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            RunStep(s, 239);
            Assert.That(HasKind(s, 0, Drone), Is.False);
            Sim.Step(s, new List<Command>());
            Assert.That(HasKind(s, 0, Drone), Is.True);
        }

        [Test]
        public void A_rebuilt_starter_battery_respawns_on_the_starter_slot()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 2000;
            ApplyDamage(s, FirstKind(s, 0, AaBattery), 999, 1);
            RunStep(s, 1);
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.True);
            RunStep(s, 250);
            var batteries = new List<Entity>();
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Kind == AaBattery && e.Owner == 0) batteries.Add(e);
            }
            Assert.That(batteries.Count, Is.EqualTo(1));
            Assert.That(batteries[0].Pos.X, Is.EqualTo(300));
            Assert.That(batteries[0].Pos.Z, Is.EqualTo(-1800));
        }

        [Test]
        public void Depot_slots_sit_at_the_ruled_7_5_coordinates_inside_the_map()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 10_000;
            Assert.That(EnqueueBuild(s, 0, SupplyDepot), Is.True);
            RunStep(s, 200);
            var depot = FirstKind(s, 0, SupplyDepot);
            Assert.That(depot.Pos.X, Is.EqualTo(0));
            Assert.That(depot.Pos.Z, Is.EqualTo(-1950));
            Assert.That(depot.Pos.Z, Is.EqualTo(StructureSlots(SupplyDepot)[0].Z));
            Assert.That(depot.Pos.Z, Is.GreaterThan(-2000), "on the map rectangle (§7.1)"); // MapBounds.MinZ
            Assert.That(depot.Owner, Is.EqualTo(0));
            // red is the exact point-mirror of blue
            Assert.That(StructureSlots(SupplyDepot)[1].X, Is.EqualTo(0));
            Assert.That(StructureSlots(SupplyDepot)[1].Z, Is.EqualTo(1950));
        }

        [Test]
        public void A_player_issued_order_front_inserts_past_the_pending_rally_fly_out()
        {
            // §6.2 "the player's later orders supersede" + §8.8 manual priority entry.
            var s = Isolated(Seed);
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            RunStep(s, 246); // mid-dock (spawned at tick 239, dock ends at 269)
            var sq = FirstKind(s, 0, Drone);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { sq.Id }, Point = new Vec2(2000, 1000) }), Is.True);
            Assert.That(sq.OrderQueue[0].Order.Kind, Is.EqualTo("move"));
            Assert.That(sq.OrderQueue[0].Order.Point.Value.X, Is.EqualTo(2000));
            Assert.That(sq.OrderQueue[1].Order.Kind, Is.EqualTo("move"), "the rally fly-out is retained behind it");
            Assert.That(sq.OrderQueue[1].Order.Point.Value.Z, Is.EqualTo(-1800 + 250));
            Assert.That(sq.OrderQueue[1].Cls, Is.EqualTo("AUTO"));
        }

        // --- §10.1 annihilation fallback edges ---

        [Test]
        public void A_mid_progress_build_item_satisfies_b_counter_frozen_until_the_queue_drains()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            s.Players[0].BuildQueue.Add(new BuildItem { Kind = SupplyDepot, RemainingTicks = 400 });
            RunStep(s, 300);
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(0));
            s.Players[0].BuildQueue.Clear();
            RunStep(s, 3);
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(3)); // window starts on the first drained tick
        }

        [Test]
        public void Airfield_loss_on_the_same_tick_the_window_would_complete_primary_wins()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            RunStep(s, 299);
            ApplyDamage(s, FirstKind(s, 0, Airfield), 9999, 1);
            RunStep(s, 1);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player1));
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(299)); // fallback never got its 300th tick
        }

        [Test]
        public void The_enemy_airfield_falling_the_same_tick_my_window_completes_I_win()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            RunStep(s, 299);
            ApplyDamage(s, FirstKind(s, 1, Airfield), 9999, 0);
            RunStep(s, 1);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player0)); // annihilated on paper, but §10.1 primary decides first
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(299));
        }

        // --- §11.4 phase-2 serialization details ---

        [Test]
        public void Docked_ticks_fractional_credits_and_queue_round_trip_and_resume()
        {
            MatchState Build()
            {
                var s = Isolated(Seed);
                EnqueueBuild(s, 0, Drone);
                RunStep(s, 245); // mid-dock: spawned at 239, dockedUntilTick 269
                return s;
            }
            var a = Build();
            var snap = CanonicalJson.SerializeState(a);
            var restored = CanonicalJson.DeserializeState(snap);
            Assert.That(CanonicalJson.SerializeState(restored), Is.EqualTo(snap));
            RunStep(a, 120);
            RunStep(restored, 120);
            Assert.That(CanonicalJson.SerializeState(restored), Is.EqualTo(CanonicalJson.SerializeState(a)));
        }

        [Test]
        public void Zone_capture_mid_window_round_trips_the_timer_exactly()
        {
            var s = Isolated(Seed);
            RunStep(s, 450);
            SpawnAt(s, 0, -1600, 0);
            RunStep(s, 37); // W: A's per-side timer = 37
            var restored = CanonicalJson.DeserializeState(CanonicalJson.SerializeState(s));
            Assert.That(ZoneOf(restored, "W").CaptureTicks[0], Is.EqualTo(37));
            Assert.That(ZoneOf(restored, "W").CaptureTicks[1], Is.EqualTo(0));
            Assert.That(ZoneOf(restored, "W").Owner, Is.Null);
            RunStep(s, 13);
            RunStep(restored, 13);
            Assert.That(ZoneOf(restored, "W").Owner, Is.EqualTo(0));
            Assert.That(CanonicalJson.SerializeState(restored), Is.EqualTo(CanonicalJson.SerializeState(s)));
        }

        private static Entity FirstKind(MatchState s, int owner, string kind)
        {
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == kind) return e;
            }
            throw new System.InvalidOperationException($"no {kind} owned by {owner}");
        }

        private static bool HasKind(MatchState s, int owner, string kind)
        {
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == kind) return true;
            }
            return false;
        }
    }

    // DEFECT D-P2-1 regression guards: structure caps (§2.2) are enforced at enqueue
    // against standing + queued items of a kind, never standing alone. The AA gate
    // counts the starter's slot inside the 2-standing budget.
    public class QaPhase2DefectsTests
    {
        private static readonly uint[] Seed = { 11, 23, 5, 31 };

        [Test]
        public void Queueing_two_radar_stations_never_builds_two_max_is_1()
        {
            var s = Isolated(Seed, "medium"); // matches qa-phase2-DEFECTS isolated() (acting AI)
            s.Players[0].Credits = 10_000;
            Assert.That(EnqueueBuild(s, 0, RadarStation), Is.True);
            Assert.That(EnqueueBuild(s, 0, RadarStation), Is.False, "second radar must be rejected while the first is queued");
            RunStep(s, 400);
            var standing = new List<Entity>();
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 0 && e.Kind == RadarStation && e.Hp > 0) standing.Add(e);
            }
            Assert.That(standing.Count, Is.EqualTo(1), "max 1 radar standing (§2.2)");
        }

        [Test]
        public void An_AA_standing_budget_of_2_starter_included_cannot_be_overflowed_via_the_queue()
        {
            var s = Isolated(Seed, "medium");
            s.Players[0].Credits = 20_000;
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.True, "only ONE extra enqueues while the starter stands");
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.False, "2nd extra must be rejected at enqueue (D-P2-1 model)");
            RunStep(s, 400); // the single queued battery completes
            var total = new List<Entity>();
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 0 && e.Kind == AaBattery && e.Hp > 0) total.Add(e);
            }
            Assert.That(total.Count, Is.LessThanOrEqualTo(2), "max 2 standing incl. starter (§2.2)");
        }
    }
}
