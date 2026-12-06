// Port of frontend/src/combat/qa-phase1.test.ts — phase-1 QA edge cases,
// boundaries and characterization tests across §2–§4, §7, §8, §10, §11.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Commands;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;
using static VZC.Sim.World;

namespace VZC.Sim.Tests
{
    public class QaPhase1Tests
    {
        private static readonly uint[] Seed = { 7, 13, 29, 41 };

        private static MatchState Isolated() => Arena(Seed);

        private static Entity Spawn(MatchState s, int owner, string kind, double x, double z)
        {
            return SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = kind, Pos = new Vec2(x, z) });
        }

        private static Entity ByKind(MatchState s, int owner, string kind)
        {
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == kind) return e;
            }
            throw new System.InvalidOperationException($"no {kind} for owner {owner}");
        }

        // --- §4.3 edge cases ---

        [Test]
        public void Squadron_dies_to_exact_240_carryDamage_no_residue()
        {
            var s = Isolated();
            var sq = Spawn(s, 0, Drone, 0, 0);
            Assert.That(ApplyDamage(s, sq, 240, 1), Is.True);
            Assert.That(sq.AliveCount, Is.EqualTo(0));
            Assert.That(sq.CarryDamage ?? 0, Is.EqualTo(0).Within(1e-9));
            Assert.That(Alive(sq), Is.False);
        }

        [Test]
        public void Overkill_residue_after_the_last_drone_is_discarded()
        {
            var s = Isolated();
            var sq = Spawn(s, 0, Drone, 0, 0);
            ApplyDamage(s, sq, 245, 1);
            Assert.That(sq.AliveCount, Is.EqualTo(0));
            Assert.That(sq.CarryDamage ?? 0, Is.GreaterThanOrEqualTo(0)); // never negative: the 5 leftover damage is simply gone
        }

        [Test]
        public void Damage_on_an_already_destroyed_squadron_is_a_safe_no_op()
        {
            var s = Isolated();
            var sq = Spawn(s, 0, Drone, 0, 0);
            ApplyDamage(s, sq, 300, 1);
            Assert.That(ApplyDamage(s, sq, 123, 1), Is.True);
            Assert.That(sq.AliveCount, Is.EqualTo(0));
        }

        [Test]
        public void Last_drone_dies_from_carryDamage_exactly()
        {
            var s = Isolated();
            var sq = Spawn(s, 0, Drone, 0, 0);
            ApplyDamage(s, sq, 220, 1); // 11 drones down
            Assert.That(sq.AliveCount, Is.EqualTo(1));
            Assert.That(Alive(sq), Is.True);
            ApplyDamage(s, sq, 20, 1); // exactly the last slot
            Assert.That(sq.AliveCount, Is.EqualTo(0));
            Assert.That(Alive(sq), Is.False);
        }

        [Test]
        public void Fractional_per_tick_damage_never_drifts()
        {
            var s = Isolated();
            var sq = Spawn(s, 0, Drone, 0, 0);
            // 6.46 / tick is exactly what a healthy AA battery deals a drone squadron
            double[] ticksIn = { 6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46, 6.46 };
            double total = 0;
            foreach (var dmg in ticksIn)
            {
                ApplyDamage(s, sq, dmg, 1);
                total += dmg;
            }
            var killed = 12 - (sq.AliveCount ?? 0);
            Assert.That(killed * 20 + (sq.CarryDamage ?? 0), Is.EqualTo(total).Within(1e-9));
        }

        [Test]
        public void Squadron_combat_power_scales_with_aliveCount()
        {
            double Fight(int aliveAtStart)
            {
                var s = Isolated();
                // §5.7 aura assist: drones (sight 350, radar 0) only see the airfield
                // at 500 through a friendly AWACS within 1500
                Spawn(s, 0, Awacs, 1000, -1200);
                var airfield = Spawn(s, 1, Airfield, 1500, 0);
                var sq = Spawn(s, 0, Drone, 1000, 0);
                if (aliveAtStart < 12) ApplyDamage(s, sq, (12 - aliveAtStart) * 20, 1);
                Sim.Step(s, new List<Command>()); // fog: one detection pass so the fresh airfield is visible
                Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { sq.Id }, TargetId = airfield.Id }), Is.True);
                RunStep(s, 300);
                Assert.That(Alive(sq), Is.True, "squadron should survive the duel scene");
                return 1800 - airfield.Hp;
            }
            var full = Fight(12);
            var remnant = Fight(3);
            Assert.That(remnant, Is.GreaterThan(0));
            // full squadron is ~4× the 3-drone remnant; the buggy flat dps gives ~1×
            Assert.That(full, Is.GreaterThan(remnant * 2.5), $"full={full}, remnant={remnant}");
        }

        // --- §4.1/§4.2 combat boundaries ---

        [Test]
        public void AA_damages_a_target_standing_at_exactly_weapon_range()
        {
            var s = Isolated();
            Spawn(s, 0, AaBattery, 0, -350); // outside cloud C3 (its center (0,0) is inside)
            var f = Spawn(s, 1, FighterJet, 750, -350);
            RunStep(s, 30);
            Assert.That(f.Hp, Is.LessThan(130));
        }

        [Test]
        public void AA_cannot_reach_750_1_the_strict_range_boundary()
        {
            var s = Isolated();
            Spawn(s, 0, AaBattery, 0, -350);
            var f = Spawn(s, 1, FighterJet, 750.1, -350);
            RunStep(s, 100);
            Assert.That(f.Hp, Is.EqualTo(130));
        }

        [Test]
        public void AA_never_engages_a_structure_it_cannot_hurt()
        {
            var s = Isolated();
            Spawn(s, 0, AaBattery, 0, -350);
            var airfield = Spawn(s, 1, Airfield, 600, -350);
            RunStep(s, 100);
            Assert.That(airfield.Hp, Is.EqualTo(1800));
        }

        [Test]
        public void Auto_target_ties_resolve_to_the_lowest_entity_id()
        {
            var s = Isolated();
            var near = Spawn(s, 1, Interceptor, -740, -350);
            var far = Spawn(s, 1, Interceptor, 740, -350);
            Spawn(s, 0, AaBattery, 0, -350);
            RunStep(s, 30); // 30 ticks keeps the lower-id interceptor alive so the pairing stays 1:1
            Assert.That(near.Id, Is.LessThan(far.Id));
            Assert.That(near.Hp, Is.LessThan(120), $"near={near.Hp}"); // AA chose the lower id
            Assert.That(far.Hp, Is.EqualTo(120)); // untouched by AA
        }

        [Test]
        public void A_dying_unit_still_lands_its_own_last_shot()
        {
            var s = Isolated();
            var a = Spawn(s, 0, FighterJet, 0, -350);
            var b = Spawn(s, 1, FighterJet, 300, -350);
            ApplyDamage(s, a, 128, 1); // A is one tick from dead
            RunStep(s, 2); // targeting needs last-tick detection, so the exchange fires on tick 2
            Assert.That(s.Entities.ContainsKey(a.Id), Is.False); // A died this tick…
            Assert.That(b.Hp, Is.LessThan(130)); // …but its outgoing fire for that tick had already landed
        }

        [Test]
        public void Symmetric_duel_resolves_as_a_mutual_kill_on_the_same_tick()
        {
            var s = Isolated();
            var a = Spawn(s, 0, FighterJet, 0, -350);
            var b = Spawn(s, 1, FighterJet, 300, -350);
            var deathTick = -1;
            var deathEvents = 0;
            for (var t = 0; t < 200 && deathEvents == 0; t++)
            {
                Sim.Step(s, new List<Command>());
                var killed = s.Events.FindAll(ev => ev.Type == "entityDestroyed").Count;
                if (killed > 0)
                {
                    deathTick = s.Tick - 1;
                    deathEvents += killed;
                    Assert.That(killed, Is.EqualTo(2), "both fighters die in the same resolving tick");
                    Assert.That(s.Entities.ContainsKey(a.Id) && s.Entities.ContainsKey(b.Id), Is.False);
                }
            }
            Assert.That(deathEvents, Is.EqualTo(2), "both died before tick 200");
            Assert.That(s.Events.FindAll(ev => ev.Type == "entityDestroyed").TrueForAll(ev => ev.Tick == deathTick), Is.True);
        }

        [Test]
        public void Auto_target_scores_by_dps_mult_over_maxHp_preferring_the_squadron()
        {
            // AA faces a fighter (34/130 ≈ 0.26) and a drone squadron (64.6/20 = 3.23):
            // the squadron must eat the fire. 30 ticks: squadron not yet dead (240 HP at
            // 6.46/tick dies ~tick 38), so the fighter must be untouched.
            var s = Isolated();
            var fighter = Spawn(s, 1, FighterJet, 700, -350);
            var sq = Spawn(s, 1, Drone, -700, -350);
            Spawn(s, 0, AaBattery, 0, -350);
            RunStep(s, 30);
            Assert.That(sq.AliveCount ?? 0, Is.LessThan(12), "squadron was focused first");
            Assert.That(fighter.Hp, Is.EqualTo(130), $"fighter hp={fighter.Hp}");
        }

        // --- §8.2/§8.3 orders ---

        [Test]
        public void Empty_selection_and_absent_ids_are_rejected()
        {
            var s = Isolated();
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", Point = new Vec2(0, 0) }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { 12345, 54321 }, Point = new Vec2(0, 0) }), Is.False);
        }

        [Test]
        public void A_dead_unit_id_does_not_block_the_live_ones()
        {
            var s = Isolated();
            var dead = Spawn(s, 0, FighterJet, 0, 0);
            var live = Spawn(s, 0, FighterJet, 10, 0);
            ApplyDamage(s, dead, 999, 1);
            s.Entities.Remove(dead.Id);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { dead.Id, live.Id }, Point = new Vec2(500, 0) }), Is.True);
            Assert.That(live.OrderQueue.Count, Is.EqualTo(1));
        }

        [Test]
        public void Attack_order_resolved_by_a_kill_pops_without_a_stray_engagement()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 0, -350);
            var foe = Spawn(s, 1, FighterJet, 850, -350); // inside the 900 radar: a valid lock (§4.2)
            Sim.Step(s, new List<Command>()); // fog: one detection pass
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = foe.Id }), Is.True);
            ApplyDamage(s, foe, 999, 1);
            s.Entities.Remove(foe.Id);
            Sim.Step(s, new List<Command>());
            Assert.That(f.OrderQueue, Is.Empty);
            Assert.That(f.OrderState, Is.EqualTo("IDLE"));
        }

        [Test]
        public void Manual_front_insertion_retains_the_in_progress_order_overflow_drops_the_oldest_tail()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 0, -350);
            var foe = Spawn(s, 1, FighterJet, -760, -350); // inside the 900 radar, clear of cloud C1 (§4.2)
            Sim.Step(s, new List<Command>()); // fog: one detection pass
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = foe.Id }), Is.True);
            for (var i = 0; i < 4; i++)
            {
                Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(100 + i, 0) }), Is.True);
            }
            Assert.That(f.OrderQueue.Count, Is.EqualTo(5)); // attack pushed back to position 4, nothing dropped yet
            Assert.That(f.OrderQueue[0].Order.Kind, Is.EqualTo("move")); // the newest manual order runs first
            Assert.That(f.OrderQueue[4].Order.Kind, Is.EqualTo("attack")); // the live attack is retained, not evicted
            // the 5th additional manual order is the only way to overflow: oldest tail drops
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(200, 0) }), Is.True);
            Assert.That(f.OrderQueue.Count, Is.EqualTo(5), "overflow drops tail, never exceeds 5");
            Assert.That(f.OrderQueue.Exists(entry => entry.Order.Kind == "attack"), Is.False);
            Sim.Step(s, new List<Command>());
            Assert.That(f.OrderState, Is.EqualTo("MOVING"));
        }

        [Test]
        public void AttackMove_with_no_enemies_forever_simply_completes_its_route()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, -2000, -1500);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attackMove", UnitIds = { f.Id }, Point = new Vec2(2500, 1500) }), Is.True);
            RunStep(s, 600);
            Assert.That(World.Distance(f.Pos, new Vec2(2500, 1500)), Is.LessThan(15));
            Assert.That(f.OrderState, Is.EqualTo("IDLE"));
            Assert.That(f.OrderQueue, Is.Empty);
        }

        [Test]
        public void AttackMove_resumes_its_route_after_the_engagement_drops()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, -2000, 0);
            // parked stealth bomber: never auto-engages (§4.2), so the duel stays one-sided
            var foe = Spawn(s, 1, StealthBomber, 0, 0);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attackMove", UnitIds = { f.Id }, Point = new Vec2(2000, 0) }), Is.True);
            RunStep(s, 600);
            Assert.That(s.Entities.ContainsKey(foe.Id), Is.False, "the parked bomber dies on the way");
            Assert.That(World.Distance(f.Pos, new Vec2(2000, 0)), Is.LessThan(15));
            Assert.That(f.OrderState, Is.EqualTo("IDLE"));
        }

        [Test]
        public void Hold_engages_nearby_enemies_but_never_pursues_past_the_200_m_leash()
        {
            var s = Isolated();
            var holder = Spawn(s, 0, FighterJet, 0, -350);
            var runner = Spawn(s, 1, FighterJet, 400, -350);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "hold", UnitIds = { holder.Id } }), Is.True);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 1, Kind = "move", UnitIds = { runner.Id }, Point = new Vec2(-3000, -350) }), Is.True);
            RunStep(s, 240);
            Assert.That(World.Distance(holder.Pos, new Vec2(0, -350)), Is.LessThan(260));
            Assert.That(holder.OrderState, Is.EqualTo("IDLE")); // target fled beyond 1.5× range → dropped
        }

        [Test]
        public void An_idle_unit_engages_an_intruder_then_returns_to_IDLE()
        {
            var s = Isolated();
            // fog era: guard's detection shrinks to 450 inside C3, so the pass rides at 400
            var guard = Spawn(s, 0, FighterJet, 0, 0);
            var pass = Spawn(s, 1, FighterJet, 400, -5000);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 1, Kind = "move", UnitIds = { pass.Id }, Point = new Vec2(400, 5000) }), Is.True);
            RunStep(s, 400);
            Assert.That(s.Entities.ContainsKey(pass.Id) || guard.Hp < 130, Is.True); // it fought
            if (s.Entities.ContainsKey(pass.Id))
            {
                Assert.That(guard.OrderState, Is.EqualTo("IDLE")); // engagement ended, back to guard post
            }
        }

        [Test]
        public void Unarmed_types_auto_evade_an_armed_enemy_inside_600()
        {
            var s = Isolated();
            var jammer = Spawn(s, 0, EwJammer, 0, -350);
            // §4.2 + fog: the jammer flees only a DETECTED armed enemy — 570 is inside
            // its 400 sight yet outside the fighter's 540 idle-defense trigger
            var fighter = Spawn(s, 1, FighterJet, 570, -350);
            RunStep(s, 60);
            // phase-1: evasion replaces ordered movement entirely; it flees the threat axis
            Assert.That(World.Distance(jammer.Pos, new Vec2(570, -350)), Is.GreaterThan(570));
            Assert.That(jammer.Pos.X, Is.LessThan(0));
        }

        [Test]
        public void Duplicate_unitIds_enqueue_the_order_once()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 0, 0);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id, f.Id }, Point = new Vec2(10, 0) }), Is.True);
            Assert.That(f.OrderQueue.Count, Is.EqualTo(1));
        }

        // --- §7 world & borders ---

        [Test]
        public void Orders_are_clamped_to_the_map_rect_at_issue_time()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 0, 0);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(5000, 5000) }), Is.True);
            Assert.That(f.OrderQueue[0].Order.Kind, Is.EqualTo("move"), "order resolved to the clamped point at issue time");
            Assert.That(f.OrderQueue[0].Order.Point.Value.X, Is.EqualTo(3000));
            Assert.That(f.OrderQueue[0].Order.Point.Value.Z, Is.EqualTo(2000));
            RunStep(s, 500);
            Assert.That(World.Distance(f.Pos, new Vec2(3000, 2000)), Is.LessThan(15));
            Assert.That(f.OrderState, Is.EqualTo("IDLE"));
            Assert.That(f.OrderQueue, Is.Empty);
        }

        [Test]
        public void A_unit_pressed_against_the_north_edge_never_leaves_the_rect()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 1000, -1800);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(1000, 9999) }), Is.True);
            double maxZ = double.NegativeInfinity;
            for (var t = 0; t < 400; t++)
            {
                Sim.Step(s, new List<Command>());
                maxZ = System.Math.Max(maxZ, f.Pos.Z);
            }
            Assert.That(maxZ, Is.LessThanOrEqualTo(2000)); // hard border every tick
            Assert.That(f.Pos.Z, Is.GreaterThan(1990)); // parked at the clamp
        }

        [Test]
        public void A_unit_pressed_against_the_east_edge_never_leaves_the_rect()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 1000, -1800);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(9999, -1800) }), Is.True);
            double maxX = double.NegativeInfinity;
            for (var t = 0; t < 400; t++)
            {
                Sim.Step(s, new List<Command>());
                maxX = System.Math.Max(maxX, f.Pos.X);
            }
            Assert.That(maxX, Is.LessThanOrEqualTo(3000)); // hard border every tick
            Assert.That(f.Pos.X, Is.GreaterThan(2990)); // parked at the clamp
        }

        [Test]
        public void No_entity_ever_leaves_the_map_bounds_across_a_long_mixed_run()
        {
            var s = CreateMatch(Seed);
            var f0 = ByKind(s, 0, FighterJet);
            var f1 = ByKind(s, 1, Interceptor);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f0.Id }, Point = new Vec2(9999, -9999) }), Is.True);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 1, Kind = "attackMove", UnitIds = { f1.Id }, Point = new Vec2(-9999, 9999) }), Is.True);
            for (var t = 0; t < 1200; t++)
            {
                Sim.Step(s, new List<Command>());
                foreach (var id in SortedIds(s))
                {
                    var e = s.Entities[id];
                    Assert.That(e.Pos.X, Is.GreaterThanOrEqualTo(-3000), $"tick {t} entity {e.Id}");
                    Assert.That(e.Pos.X, Is.LessThanOrEqualTo(3000));
                    Assert.That(e.Pos.Z, Is.GreaterThanOrEqualTo(-2000));
                    Assert.That(e.Pos.Z, Is.LessThanOrEqualTo(2000));
                    Assert.That(double.IsFinite(e.Pos.X), Is.True, $"NaN position, tick {t}");
                }
            }
        }

        [Test]
        public void A_NaN_move_point_is_rejected_by_input_validation()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 0, 0);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(double.NaN, 0) }), Is.False);
            Assert.That(f.OrderQueue, Is.Empty, "no unresolvable order is enqueued");
            var start = f.Pos;
            RunStep(s, 100);
            Assert.That(double.IsFinite(f.Pos.X), Is.True);
            Assert.That(World.Distance(f.Pos, start), Is.EqualTo(0), "no phantom drift at full speed");
            Assert.That(f.OrderState, Is.EqualTo("IDLE"));
        }

        [Test]
        public void No_fly_zone_avoidance_is_cut_straight_lines_only()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, -2000, -1150);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(2000, -1150) }), Is.True);
            double minDistance = double.PositiveInfinity;
            for (var t = 0; t < 900; t++)
            {
                Sim.Step(s, new List<Command>());
                minDistance = System.Math.Min(minDistance, World.Distance(f.Pos, new Vec2(0, -1150)));
            }
            // §7.6 wants tangent-arc steering around r = 380; phase 1 cuts it entirely
            Assert.That(minDistance, Is.LessThan(100), "entered deep into the NFZ as pinned behavior");
        }

        // --- §11.1/§11.4 determinism & serialization ---

        private static Dictionary<int, List<Command>> MultiLog()
        {
            var probe = CreateMatch(Seed);
            var jets0 = new List<int>();
            foreach (var id in SortedIds(probe))
            {
                var e = probe.Entities[id];
                if (e.Owner == 0 && e.Kind == FighterJet) jets0.Add(id);
            }
            var jets1 = new List<int>();
            foreach (var id in SortedIds(probe))
            {
                var e = probe.Entities[id];
                if (e.Owner == 1 && e.Kind == Interceptor) jets1.Add(id);
            }
            var itc0 = new List<int> { ByKind(probe, 0, Interceptor).Id };
            var sq1 = new List<int> { ByKind(probe, 1, Drone).Id };
            var airfield1 = new List<int> { ByKind(probe, 1, Airfield).Id };
            return new Dictionary<int, List<Command>>
            {
                [10] = new List<Command> { new Command { PlayerId = 0, Kind = "attackMove", UnitIds = jets0, Point = new Vec2(0, 900) } },
                [20] = new List<Command> { new Command { PlayerId = 1, Kind = "attackMove", UnitIds = jets1, Point = new Vec2(0, -900) } },
                [150] = new List<Command> { new Command { PlayerId = 0, Kind = "attack", UnitIds = itc0, TargetId = airfield1[0] } },
                [300] = new List<Command> { new Command { PlayerId = 1, Kind = "hold", UnitIds = sq1 } },
                [400] = new List<Command> { new Command { PlayerId = 0, Kind = "move", UnitIds = itc0, Point = new Vec2(-2500, -500) } },
            };
        }

        private static void Run(MatchState s, int ticks, Dictionary<int, List<Command>> log)
        {
            for (var t = 0; t < ticks; t++) Sim.Step(s, log.TryGetValue(t, out var c) ? c : new List<Command>());
        }

        [Test]
        public void Byte_identical_state_after_3000_ticks_of_a_multi_command_log()
        {
            var log = MultiLog();
            var a = CreateMatch(Seed);
            var b = CreateMatch(Seed);
            Run(a, 3000, log);
            Run(b, 3000, log);
            Assert.That(CanonicalJson.SerializeState(b), Is.EqualTo(CanonicalJson.SerializeState(a)));
        }

        [Test]
        public void Save_load_round_trip_mid_run_resumes_byte_identically()
        {
            var log = MultiLog();
            var a = CreateMatch(Seed);
            Run(a, 600, log); // AA vs the drone squadron has accumulated fractional carryDamage
            var restored = CanonicalJson.DeserializeState(CanonicalJson.SerializeState(a));
            Run(a, 600, log);
            Run(restored, 600, log);
            Assert.That(CanonicalJson.SerializeState(restored), Is.EqualTo(CanonicalJson.SerializeState(a)));
        }

        [Test]
        public void Serialization_is_id_stable_and_carries_squadron_bookkeeping()
        {
            var s = CreateMatch(Seed);
            Run(s, 100, new Dictionary<int, List<Command>>());
            var restored = CanonicalJson.DeserializeState(CanonicalJson.SerializeState(s));
            var ids = new List<int>(restored.Entities.Keys);
            ids.Sort();
            var count = new List<int>(s.Entities.Keys).Count;
            Assert.That(ids.Count, Is.EqualTo(count));
            var sq = restored.Entities[ByKind(s, 0, Drone).Id];
            Assert.That(sq.AliveCount, Is.Not.Null);
            Assert.That(sq.Formation, Is.EqualTo(Wedge));
            Assert.That(restored.Tick, Is.EqualTo(100));
        }

        [Test]
        public void Command_order_within_and_across_ticks_is_honored_deterministically()
        {
            var a = CreateMatch(Seed);
            var b = CreateMatch(Seed);
            var f0 = ByKind(a, 0, FighterJet);
            var f0b = ByKind(b, 0, FighterJet);
            Assert.That(ApplyCommand(a, new Command { PlayerId = 0, Kind = "move", UnitIds = { f0.Id }, Point = new Vec2(500, 0) }), Is.True);
            Assert.That(ApplyCommand(a, new Command { PlayerId = 0, Kind = "move", UnitIds = { f0.Id }, Point = new Vec2(-500, 0) }), Is.True);
            Assert.That(ApplyCommand(b, new Command { PlayerId = 0, Kind = "move", UnitIds = { f0b.Id }, Point = new Vec2(500, 0) }), Is.True);
            Assert.That(ApplyCommand(b, new Command { PlayerId = 0, Kind = "move", UnitIds = { f0b.Id }, Point = new Vec2(-500, 0) }), Is.True);
            RunStep(a, 100);
            RunStep(b, 100);
            Assert.That(CanonicalJson.SerializeState(b), Is.EqualTo(CanonicalJson.SerializeState(a)));
        }

        // --- §10.1 win conditions ---

        [Test]
        public void The_winner_decision_latches_once_set()
        {
            var s = CreateMatch(Seed);
            Entity af1 = null;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Kind == Airfield && e.Owner == 1) af1 = e;
            }
            ApplyDamage(s, af1, 9999, 1);
            Sim.Step(s, new List<Command>());
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player0));
            RunStep(s, 100);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player0));
        }

        [Test]
        public void Kill_events_all_carry_the_tick_they_were_pruned_in()
        {
            var s = Isolated();
            var f = Spawn(s, 0, FighterJet, 0, 0);
            ApplyDamage(s, f, 999, 1);
            Sim.Step(s, new List<Command>());
            var ev = s.Events[0];
            Assert.That(ev.Type, Is.EqualTo("entityDestroyed"));
            Assert.That(ev.Tick, Is.LessThan(s.Tick));
        }

        [Test]
        public void Heavy_air_losses_alone_never_decide_the_winner()
        {
            var s = Isolated();
            // a pair of doomed fighters with both airfields still standing
            var f0 = Spawn(s, 0, FighterJet, 0, 0);
            Spawn(s, 0, Airfield, 0, -1800);
            Spawn(s, 1, Airfield, 0, 1800);
            ApplyDamage(s, f0, 130, 1);
            RunStep(s, 100);
            Assert.That(s.Entities.ContainsKey(f0.Id), Is.False);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.None));
        }
    }
}
