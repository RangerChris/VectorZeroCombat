// Port of frontend/src/combat/economy.test.ts — economy (§6), zone capture
// (§7.2/§7.4), builds (§2.2/§6.2), annihilation unit edges (§10.1).
// Tests needing the full step() pipeline (docking/fly-out movement, winner
// checks, the phase-4 AI) or serialization are DEFERRED to those module ports,
// listed in the DEFERRED comment at the bottom.

using System.Collections.Generic;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Economy;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;
using static VZC.Sim.World;

namespace VZC.Sim.Tests
{
    public class EconomyTests
    {
        private static readonly uint[] Seed = { 5, 17, 3, 29 };

        // --- §6.1 income ---

        [Test]
        public void Starts_both_players_at_400_credits_with_empty_queues()
        {
            var s = Isolated(Seed);
            Assert.That(s.Players[0].Credits, Is.EqualTo(400));
            Assert.That(s.Players[1].Credits, Is.EqualTo(400));
            Assert.That(s.Players[0].BuildQueue, Is.Empty);
        }

        [Test]
        public void Trickle_alone_accrues_12_credits_per_s()
        {
            var s = Isolated(Seed);
            Run(s, 1);
            Assert.That(s.Players[0].Credits, Is.EqualTo(400 + Trickle * World.Dt).Within(1e-9));
            Run(s, 9);
            Assert.That(s.Players[0].Credits, Is.EqualTo(412).Within(1e-6));
        }

        [Test]
        public void Zone_income_flows_to_the_uncontested_owner_only()
        {
            // differenced against an identical AI-less run so only the zone's income shows
            var baseline = Isolated(Seed);
            Run(baseline, 1);
            var s = Isolated(Seed);
            GrantZone(s, "C", 0);
            Run(s, 1);
            Assert.That(s.Players[0].Credits - baseline.Players[0].Credits, Is.EqualTo(10 * World.Dt).Within(1e-9));
            Assert.That(s.Players[1].Credits - baseline.Players[1].Credits, Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void A_contested_owned_zone_earns_nothing_even_for_a_holder()
        {
            var s = Isolated(Seed);
            GrantZone(s, "C", 0);
            ZoneOf(s, "C").Contested = true;
            Run(s, 1);
            Assert.That(s.Players[0].Credits, Is.EqualTo(400 + Trickle * World.Dt).Within(1e-9));
        }

        [Test]
        public void Enemy_solo_hold_denies_the_owner_income()
        {
            var s = Isolated(Seed);
            GrantZone(s, "C", 0);
            SpawnAt(s, 1, 0, 0); // Red solo-garrisons Blue's Center from tick 0
            Run(s, 450); // through the 45 s grace (§10.2)
            Run(s, 1); // let TickZones process the real presence (one-tick lag, §4.1)
            var c0 = s.Players[0].Credits;
            var c1 = s.Players[1].Credits;
            Run(s, 10); // a full second of Red's solo hold
            Assert.That(ZoneOf(s, "C").Owner, Is.EqualTo(0)); // income denied without a capture
            Assert.That(s.Players[0].Credits - c0, Is.EqualTo(Trickle * 1).Within(1e-6)); // trickle only, Red's hold denies
            Assert.That(s.Players[1].Credits - c1, Is.EqualTo(Trickle * 1).Within(1e-6)); // presence ≠ income, and not owner anyway
        }

        [Test]
        public void IncomeRate_mirrors_the_accrual()
        {
            var s = Isolated(Seed);
            Assert.That(IncomeRate(s, 0), Is.EqualTo(Trickle));
            Assert.That(IncomeRate(s, 1), Is.EqualTo(Trickle));
            GrantZone(s, "C", 0);
            Assert.That(IncomeRate(s, 0), Is.EqualTo(Trickle + 10)); // owner earning (granted hold)
            Assert.That(IncomeRate(s, 1), Is.EqualTo(Trickle)); // the other side earns nothing
            ZoneOf(s, "C").Contested = true;
            Assert.That(IncomeRate(s, 0), Is.EqualTo(Trickle)); // both-hold suppresses income
            GrantZone(s, "N", 1);
            Assert.That(IncomeRate(s, 1), Is.EqualTo(Trickle + 8)); // red's own zone
        }

        // --- §7.4 zone capture ---

        [Test]
        public void Exactly_50_contiguous_hold_ticks_capture_an_uncontested_zone()
        {
            var s = Isolated(Seed);
            Run(s, 450); // capture activates at tick 450 (§10.2 grace)
            SpawnAt(s, 0, -1600, 0);
            Run(s, 49);
            Assert.That(ZoneOf(s, "W").Owner, Is.Null);
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(49));
            Run(s, 1);
            Assert.That(ZoneOf(s, "W").Owner, Is.EqualTo(0));
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(0));
            Assert.That(s.Events.Exists(ev => ev.Type == "zoneCaptured" && ev.Zone == "W" && ev.Owner == 0), Is.True);
        }

        [Test]
        public void A_re_affirmed_hold_emits_no_second_capture_event()
        {
            var s = Isolated(Seed);
            Run(s, 450);
            SpawnAt(s, 0, -1600, 0);
            var captures = 0;
            for (var t = 0; t < 100; t++)
            {
                RigTick(s);
                captures += s.Events.FindAll(ev => ev.Type == "zoneCaptured").Count;
            }
            Assert.That(captures, Is.EqualTo(1)); // captured once, then held
        }

        [Test]
        public void Contested_state_scrubs_both_players_timers_to_zero()
        {
            var s = Isolated(Seed);
            Run(s, 450);
            var solo = SpawnAt(s, 0, -1600, 0);
            Run(s, 30); // 3 s of hold progress on A's own timer
            Assert.That(ZoneOf(s, "W").CaptureTicks[0], Is.EqualTo(30));
            SpawnAt(s, 1, -1200, 0); // second holder → contested
            Run(s, 1);
            Assert.That(ZoneOf(s, "W").Contested, Is.True);
            Assert.That(ZoneOf(s, "W").CaptureTicks, Is.EqualTo(new[] { 0, 0 }));
            s.Entities.Remove(solo.Id);
            Run(s, 1);
            Assert.That(ZoneOf(s, "W").Contested, Is.False);
            Assert.That(ZoneOf(s, "W").CaptureTicks[1], Is.EqualTo(1));
        }

        [Test]
        public void A_contested_zone_keeps_its_owner_but_earns_nothing()
        {
            var s = Isolated(Seed);
            GrantZone(s, "W", 1);
            SpawnAt(s, 1, -1600, 0);
            SpawnAt(s, 0, -1200, 0);
            Run(s, 450);
            Run(s, 60);
            var z = ZoneOf(s, "W");
            Assert.That(z.Owner, Is.EqualTo(1)); // still owned
            Assert.That(z.Contested, Is.True);
            Assert.That(z.CaptureTicks, Is.EqualTo(new[] { 0, 0 }));
        }

        [Test]
        public void Capture_is_disabled_during_the_45_s_grace_period()
        {
            var s = Isolated(Seed);
            SpawnAt(s, 0, -1600, 0);
            Run(s, 456); // 6 ticks past the grace window
            var z = ZoneOf(s, "W");
            Assert.That(z.Owner, Is.Null);
            Assert.That(z.CaptureTicks[0], Is.LessThanOrEqualTo(6));
            Run(s, 44); // 5 s of hold since tick 450 → captured
            Assert.That(z.Owner, Is.EqualTo(0));
        }

        // --- §6.2 build queue ---

        [Test]
        public void Debits_the_cost_exactly_and_queues_the_build_time_in_ticks()
        {
            var s = Isolated(Seed);
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            Assert.That(s.Players[0].Credits, Is.EqualTo(400 - 140));
            Assert.That(s.Players[0].BuildQueue[0].Kind, Is.EqualTo(Drone));
            Assert.That(s.Players[0].BuildQueue[0].RemainingTicks, Is.EqualTo(240));
        }

        [Test]
        public void Rejects_at_enqueue_when_credits_are_short()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 139;
            Assert.That(EnqueueBuild(s, 0, Drone), Is.False);
            Assert.That(s.Players[0].BuildQueue, Is.Empty);
            s.Players[0].Credits = 140;
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            Assert.That(s.Players[0].Credits, Is.EqualTo(0));
            Assert.That(EnqueueBuild(s, 0, Drone), Is.False);
        }

        [Test]
        public void The_airfield_itself_is_not_buildable()
        {
            var s = Isolated(Seed);
            Assert.That(EnqueueBuild(s, 0, Airfield), Is.False); // applyCommand routing is pinned in CommandsTests
        }

        [Test]
        public void Extra_AA_batteries_line_up_in_the_fixed_slots_east_west_of_the_starter()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 2000;
            EnqueueBuild(s, 0, AaBattery);
            Run(s, 250);
            var batteries = new List<Entity>();
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 0 && e.Kind == AaBattery) batteries.Add(e);
            }
            Assert.That(batteries.Count, Is.EqualTo(2));
            var built = batteries.Find(e => e.Hp == 260 && e.Pos.X != 300) ?? batteries[1];
            Assert.That(built.Pos.X, Is.EqualTo(500));
            Assert.That(built.Pos.Z, Is.EqualTo(-1800));
        }

        [Test]
        public void Drone_spawns_a_full_12_drone_squadron_at_the_pad_after_exactly_240_ticks()
        {
            var s = Isolated(Seed);
            EnqueueBuild(s, 0, Drone);
            Run(s, 239);
            Assert.That(CountAirframes(s, 0), Is.EqualTo(0));
            Run(s, 1);
            var sq = FindKind(s, 0, Drone);
            Assert.That(sq.AliveCount, Is.EqualTo(12));
            Assert.That(sq.Pos.X, Is.EqualTo(AirfieldPos[0].X));
            Assert.That(sq.Pos.Z, Is.EqualTo(AirfieldPos[0].Z));
            // spawned on the step whose sim tick was 239 → docked for 3 s (30 ticks, §6.2)
            Assert.That(sq.DockedUntilTick, Is.EqualTo(269));
        }

        [Test]
        public void The_queue_is_unlimited_length_FIFO_and_completes_in_enqueue_order()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 10_000;
            for (var i = 0; i < 6; i++) Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            Assert.That(s.Players[0].BuildQueue.Count, Is.EqualTo(6));
            Run(s, 480); // 2 × 240 ticks
            Assert.That(CountAirframes(s, 0), Is.EqualTo(2));
            Assert.That(s.Players[0].BuildQueue.Count, Is.EqualTo(4));
        }

        [Test]
        public void A_standing_supply_depot_speeds_the_queue()
        {
            var s = Isolated(Seed);
            EnqueueBuild(s, 0, SupplyDepot);
            Run(s, 200); // build completes on tick 200; trickle ran 20 s alongside
            Assert.That(FindKind(s, 0, SupplyDepot), Is.Not.Null);
            Assert.That(s.Players[0].Credits, Is.EqualTo(400 - 240 + 240).Within(1e-6));
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            Run(s, 191);
            Assert.That(CountAirframes(s, 0), Is.EqualTo(0));
            Run(s, 1);
            Assert.That(CountAirframes(s, 0), Is.EqualTo(1));
        }

        [Test]
        public void Depot_destruction_mid_build_slows_only_the_remainder()
        {
            var s = Isolated(Seed);
            EnqueueBuild(s, 0, SupplyDepot);
            Run(s, 200);
            EnqueueBuild(s, 0, Drone);
            Run(s, 96); // 120 of 240 progress done under the depot's ×1.25
            var depot = FindKind(s, 0, SupplyDepot);
            ApplyDamage(s, depot, 999, 1);
            Run(s, 119); // depot-only pace would have finished at 192 total
            Assert.That(CountAirframes(s, 0), Is.EqualTo(0));
            Run(s, 1); // remaining 120 progress at plain 1/tick → tick 216
            Assert.That(CountAirframes(s, 0), Is.EqualTo(1));
        }

        [Test]
        public void Structures_spawn_at_their_7_5_fixed_slots()
        {
            var s = Isolated(Seed);
            Assert.That(EnqueueBuild(s, 0, RadarStation), Is.True);
            Run(s, 200);
            var radar = FindKind(s, 0, RadarStation);
            Assert.That(radar.Pos.X, Is.EqualTo(StructureSlots(RadarStation)[0].X));
            Assert.That(radar.Pos.Z, Is.EqualTo(StructureSlots(RadarStation)[0].Z));
            Assert.That(radar.Hp, Is.EqualTo(150));
        }

        // §2.2 RULING (QA phase 3): the gate is a flat 2-STANDING budget per base,
        // counting the pre-built starter — the starter's slot sits inside the budget.

        [Test]
        public void AA_is_capped_at_2_standing_per_base_counting_the_starter()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 20_000;
            // starter alive: only ONE more battery enqueues, the 2nd extra is rejected
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.True);
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.False, "starter + 2 queued would overflow 2 standing");
            Assert.That(s.Players[0].Credits, Is.EqualTo(20_000 - 320));
            Run(s, 250); // the single queued battery completes → 2 standing
            Assert.That(StandingAa(s, 0).Count, Is.EqualTo(2), "2 standing total (starter + 1)");
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.False); // no 3rd standing, ever
            ApplyDamage(s, StandingAa(s, 0)[0], 999, 1);
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.True); // destroying one re-enables
        }

        [Test]
        public void With_the_starter_destroyed_2_batteries_build_but_3_standing_is_impossible()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 20_000;
            ApplyDamage(s, FindKind(s, 0, AaBattery), 999, 1);
            Run(s, 1); // prune the starter corpse
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.True);
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.True);
            Assert.That(EnqueueBuild(s, 0, AaBattery), Is.False, "3rd enqueue rejected while 2 stand queued");
            Run(s, 500); // both queued batteries complete
            Assert.That(StandingAa(s, 0).Count, Is.EqualTo(2));
        }

        [Test]
        public void Radar_station_and_supply_depot_are_capped_at_one_rebuildable_after_destruction()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 10_000;
            Assert.That(EnqueueBuild(s, 0, RadarStation), Is.True);
            s.Players[0].BuildQueue.Clear();
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = StructureSlots(RadarStation)[0] });
            Assert.That(EnqueueBuild(s, 0, RadarStation), Is.False);
            ApplyDamage(s, FindKind(s, 0, RadarStation), 999, 1);
            Assert.That(EnqueueBuild(s, 0, RadarStation), Is.True);
            Assert.That(EnqueueBuild(s, 1, SupplyDepot), Is.True);
            s.Players[1].BuildQueue.Clear();
            SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = SupplyDepot, Pos = StructureSlots(SupplyDepot)[1] });
            Assert.That(EnqueueBuild(s, 1, SupplyDepot), Is.False);
        }

        // --- §10.1 annihilation unit edges ---

        [Test]
        public void The_annihilation_counter_accrues_and_resets_irrespective_of_credits()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 500; // wallet is irrelevant under the two-condition rule
            Assert.That(TickAnnihilation(s, 0), Is.False);
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(1));
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            Assert.That(TickAnnihilation(s, 0), Is.False);
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(0));
            s.Entities.Remove(f.Id);
        }

        // --- helpers ---

        private static Entity FindKind(MatchState s, int owner, string kind)
        {
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == kind) return e;
            }
            throw new System.InvalidOperationException($"no {kind} owned by {owner}");
        }

        private static int CountAirframes(MatchState s, int owner)
        {
            var count = 0;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && !IsStructure(e.Kind)) count++;
            }
            return count;
        }

        private static List<Entity> StandingAa(MatchState s, int owner)
        {
            var list = new List<Entity>();
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == AaBattery && e.Hp > 0) list.Add(e);
            }
            return list;
        }

        // --- reactivated: step-driven §6.2/§10.1 tests (sim port complete) ---

        /// <summary>§10.1 tests need one side alive so the fallback fires for exactly the
        /// side under test (economy.test.ts keepAside).</summary>
        private static void KeepAside(MatchState s, int owner)
        {
            SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = FighterJet, Pos = new Vec2(owner == 0 ? 2000 : -2000, 0) });
        }

        [Test]
        public void Docked_for_3_s_then_flies_out_to_the_rally_point()
        {
            var s = Isolated(Seed);
            EnqueueBuild(s, 0, Drone);
            RunStep(s, 240 + 29); // still docked through tick 268
            var sq = FindKind(s, 0, Drone);
            sq.Speed = 0;
            RunStep(s, 1);
            Assert.That(sq.DockedUntilTick, Is.Null);
            Assert.That(sq.OrderQueue[0].Order.Kind, Is.EqualTo("move"));
            Assert.That(sq.OrderQueue[0].Order.Point.Value.X, Is.EqualTo(0));
            Assert.That(sq.OrderQueue[0].Order.Point.Value.Z, Is.EqualTo(-1550));
            RunStep(s, 60);
            Assert.That(sq.OrderQueue, Is.Empty);
            Assert.That(sq.OrderState, Is.EqualTo("IDLE"));
        }

        [Test]
        public void Thirty_s_of_zero_airframes_and_empty_queue_loses_regardless_of_credits()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            s.Players[0].Credits = 0; // trickle runs, wallet grows — irrelevant to (a)/(b)
            RunStep(s, 299);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.None));
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(299));
            RunStep(s, 1);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player1));
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(300));
        }

        [Test]
        public void The_annihilation_counter_resets_the_moment_either_condition_breaks()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            RunStep(s, 299);
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            RunStep(s, 50);
            s.Entities.Remove(f.Id);
            RunStep(s, 299); // full window restarts from zero
            RunStep(s, 1);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player1));
        }

        [Test]
        public void A_queued_build_item_breaks_b_and_a_spawned_docked_one_breaks_a()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            s.Players[0].Credits = 280;
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            RunStep(s, 239);
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(0)); // queue non-empty throughout
            RunStep(s, 161); // drone completes (240 ticks), docks: docked counts as alive (§10.1)
            Assert.That(s.Winner, Is.EqualTo(WinnerState.None));
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(0));
        }

        [Test]
        public void Airfield_destruction_takes_precedence_over_the_same_tick_fallback()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            RunStep(s, 299);
            ApplyDamage(s, FindKind(s, 0, Airfield), 9999, 1);
            RunStep(s, 1);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player1)); // player 0 lost by airfield, not player 1 by fallback
        }

        [Test]
        public void The_enemy_airfield_falling_the_same_tick_I_win_by_primary_precedence()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            RunStep(s, 299);
            ApplyDamage(s, FindKind(s, 1, Airfield), 9999, 0);
            RunStep(s, 1);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player0)); // annihilated on paper, but §10.1 primary decides first
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(299)); // the fallback never ran on the deciding tick
        }

        [Test]
        public void Both_sides_annihilated_on_the_same_tick_is_a_draw()
        {
            // an ACTIVE AI escapes annihilation by rebuilding, so the draw rule is
            // pinned with the rig 'off' (phase-4 note)
            var s = Isolated(Seed, "off");
            RunStep(s, 300);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Draw));
        }

        [Test]
        public void End_to_end_rebuild_inside_the_window_resets_the_counter_and_saves_the_player()
        {
            var s = Isolated(Seed);
            KeepAside(s, 1);
            RunStep(s, 299); // one tick from losing; trickle has accrued ~3600 → 4010 credits
            Assert.That(s.Winner, Is.EqualTo(WinnerState.None));
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True); // rebuild breaks (b) at the next step
            RunStep(s, 240); // the drone squadron completes and docks
            Assert.That(s.Winner, Is.EqualTo(WinnerState.None));
            Assert.That(s.Players[0].AnnihilationTicks, Is.EqualTo(0));
            RunStep(s, 400); // and the player is alive well past the original window
            Assert.That(s.Winner, Is.EqualTo(WinnerState.None));
        }

        [Test]
        public void A_captured_ownership_change_updates_the_income_stream_deterministically()
        {
            MatchState Scripted()
            {
                var s = CreateMatch(Seed);
                var sq = SpawnAt(s, 0, -1600, 0); // inside West, alone
                for (var t = 0; t < 560; t++)
                {
                    // holder deleted at 520: West is captured (~tick 499) and pays out 20+ ticks
                    if (t == 520) s.Entities.Remove(sq.Id);
                    Sim.Step(s, new List<Command>());
                }
                return s;
            }
            var a = Scripted();
            var b = Scripted();
            Assert.That(CanonicalJson.SerializeState(b), Is.EqualTo(CanonicalJson.SerializeState(a)));
            // contested but never recaptured — an empty owned zone keeps its owner (§7.4)
            Assert.That(ZoneOf(a, "W").Owner, Is.EqualTo(0));
            Assert.That(a.Players[0].Credits, Is.GreaterThan(a.Players[1].Credits)); // West paid out
        }
    }
}
