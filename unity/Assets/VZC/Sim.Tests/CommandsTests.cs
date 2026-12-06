// Port of frontend/src/combat/commands.test.ts + commands-validation.test.ts +
// the step-free tests of phase3-commands.test.ts — §8.1 order validation and
// issuing, D3/D4 defect fixes, §8.4 formations, §4.5 strikeRun gating, §5.6
// ghost interaction. DEFERRED to the sim port: the §8.8 retained-state /
// interrupt tests and §8.7 retreat state-machine tests (they drive the
// order machine through step()), and the §11.4 serialization block.
// Also moves in the two applyCommand build-routing tests deferred from the
// economy port ("the airfield itself is not buildable via applyCommand",
// "build routes through applyCommand").

using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Commands;
using static VZC.Sim.Detection;
using static VZC.Sim.Economy;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class CommandsTests
    {
        private static readonly uint[] Seed = { 11, 22, 33, 44 };

        private static Entity FirstKind(MatchState s, int owner, string kind)
        {
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == kind) return e;
            }
            throw new System.InvalidOperationException($"no {kind} owned by {owner}");
        }

        // --- D3: non-finite points are invalid orders, rejected at issue time ---

        [Test]
        public void Rejects_a_move_with_a_NaN_coordinate()
        {
            var s = CreateMatch(Seed);
            var f = FirstKind(s, 0, FighterJet);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(double.NaN, 0) }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(10, double.NaN) }), Is.False);
            Assert.That(f.OrderQueue, Is.Empty);
        }

        [Test]
        public void Rejects_a_point_containing_Infinity_on_either_axis()
        {
            var s = CreateMatch(Seed);
            var f = FirstKind(s, 0, FighterJet);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(double.PositiveInfinity, 0) }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attackMove", UnitIds = { f.Id }, Point = new Vec2(10, double.NegativeInfinity) }), Is.False);
            Assert.That(f.OrderQueue, Is.Empty);
        }

        [Test]
        public void Still_accepts_finite_out_of_bounds_points_clamping_stays_the_mechanism()
        {
            var s = CreateMatch(Seed);
            var f = FirstKind(s, 0, FighterJet);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(5000, -5000) }), Is.True);
        }

        // --- D4: duplicate ids in one batch ---

        [Test]
        public void Enqueues_the_order_once_for_a_batch_repeating_a_unitId()
        {
            var s = CreateMatch(Seed);
            var f = FirstKind(s, 0, FighterJet);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id, f.Id, f.Id }, Point = new Vec2(10, 0) }), Is.True);
            Assert.That(f.OrderQueue.Count, Is.EqualTo(1));
        }

        [Test]
        public void Treats_distinct_ids_in_one_batch_as_distinct_recipients()
        {
            var s = CreateMatch(Seed);
            var f = FirstKind(s, 0, FighterJet);
            var g = FirstKind(s, 0, Interceptor);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "hold", UnitIds = { f.Id, g.Id } }), Is.True);
            Assert.That(f.OrderQueue.Count, Is.EqualTo(1));
            Assert.That(g.OrderQueue.Count, Is.EqualTo(1));
        }

        // --- §8.1 issuing ---

        [Test]
        public void Manual_orders_front_insert_and_overflow_drops_the_oldest_tail_at_5()
        {
            var s = CreateMatch(Seed);
            var f = FirstKind(s, 0, FighterJet);
            for (var i = 0; i < 6; i++)
            {
                Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(100 + i, 0) }), Is.True);
            }
            Assert.That(f.OrderQueue.Count, Is.EqualTo(5), "the queue never grows past 5 (§8.8)");
            Assert.That(f.OrderQueue[0].Order.Kind, Is.EqualTo("move"), "the latest manual order is the in-progress one");
            Assert.That(f.OrderQueue[0].Order.Point.Value.X, Is.EqualTo(105));
            Assert.That(f.OrderQueue[4].Order.Kind, Is.EqualTo("move"), "the first-issued order was dropped as the oldest tail");
            Assert.That(f.OrderQueue[4].Order.Point.Value.X, Is.EqualTo(101));
            foreach (var entry in f.OrderQueue)
            {
                Assert.That(entry.Cls, Is.EqualTo("MANUAL"), "player commands are MANUAL");
            }
        }

        [Test]
        public void Rejects_attack_and_attackMove_for_unarmed_kinds()
        {
            var s = CreateMatch(Seed);
            var awacs = FirstKind(s, 0, Awacs);
            var ew = FirstKind(s, 0, EwJammer);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attackMove", UnitIds = { awacs.Id, ew.Id }, Point = new Vec2(0, 0) }), Is.False);
            Assert.That(awacs.OrderQueue, Is.Empty);
            Assert.That(ew.OrderQueue, Is.Empty);
        }

        [Test]
        public void Rejects_attack_orders_at_missing_or_friendly_targets()
        {
            var s = CreateMatch(Seed);
            var f = FirstKind(s, 0, FighterJet);
            var friendly = FirstKind(s, 0, Interceptor);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = friendly.Id }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = 999_999 }), Is.False);
            Assert.That(f.OrderQueue, Is.Empty);

            var foe = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = StealthBomber, Pos = new Vec2(-500, -1750) }); // 180 m from the fighter: inside the 0.3 gate (§5.2)
            UpdateDetection(s); // (TS used one step() here; the detection graph is the same one direct call)
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = foe.Id }), Is.True);
            Assert.That(f.OrderQueue[0].Order.Kind, Is.EqualTo("attack"));
            Assert.That(f.OrderQueue[0].Order.TargetId, Is.EqualTo(foe.Id));
        }

        [Test]
        public void Ignores_commands_pointed_at_other_players_units()
        {
            var s = CreateMatch(Seed);
            var foe = FirstKind(s, 1, FighterJet);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { foe.Id }, Point = new Vec2(0, 0) }), Is.False);
            Assert.That(foe.OrderQueue, Is.Empty);
        }

        [Test]
        public void Rejects_structure_orders_and_unknown_unit_ids()
        {
            var s = CreateMatch(Seed);
            var airfield = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Airfield, Pos = new Vec2(0, 0) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { airfield.Id }, Point = new Vec2(0, 0) }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { 777 }, Point = new Vec2(0, 0) }), Is.False);
        }

        // --- §8.8 queue caps (no step needed) ---

        [Test]
        public void AUTO_orders_append_at_the_tail_cap_at_4_and_are_dropped_when_the_cap_blocks()
        {
            var s = Arena(Seed);
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            for (var i = 0; i < 4; i++)
            {
                Assert.That(EnqueueOrder(f, new Order { Kind = "move", Point = new Vec2(10 * i, 0) }, "AUTO"), Is.True);
            }
            Assert.That(f.OrderQueue.Count, Is.EqualTo(4));
            Assert.That(
                EnqueueOrder(f, new Order { Kind = "move", Point = new Vec2(999, 0) }, "AUTO"),
                Is.False, "the 5th AUTO entry is dropped (re-offered next cycle)");
            Assert.That(f.OrderQueue.Count, Is.EqualTo(4));
            Assert.That(f.OrderQueue[3].Order.Kind, Is.EqualTo("move"), "the append-only tail is untouched by a drop");
            Assert.That(f.OrderQueue[3].Order.Point.Value.X, Is.EqualTo(30));
            // and MANUAL front-insertion onto the full AUTO queue reaches 5 (the only
            // way to reach 5); a further manual insert is the overflow that drops the
            // OLDEST TAIL entry (§8.8)
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(1, 1) }), Is.True);
            Assert.That(f.OrderQueue.Count, Is.EqualTo(5));
            Assert.That(f.OrderQueue[0].Order.Point.Value.X, Is.EqualTo(1));
            Assert.That(f.OrderQueue[4].Order.Point.Value.X, Is.EqualTo(30)); // oldest tail intact at 5
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { f.Id }, Point = new Vec2(2, 1) }), Is.True);
            Assert.That(f.OrderQueue.Count, Is.EqualTo(5), "overflow never exceeds 5");
            Assert.That(f.OrderQueue.Exists(e => e.Order.Kind == "move" && e.Order.Point.Value.X == 30), Is.False, "oldest tail entry dropped");
        }

        // --- §8.4 formation control ---

        [Test]
        public void SetFormation_accepts_the_four_keys_on_a_squadron_and_applies_at_once()
        {
            var s = Arena(Seed);
            var sq = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(0, -350) });
            string[] keys = { Wedge, Line, Echelon, Ball };
            foreach (var formation in keys)
            {
                Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "setFormation", UnitIds = { sq.Id }, Formation = formation }), Is.True);
                Assert.That(sq.Formation, Is.EqualTo(formation));
            }
        }

        [Test]
        public void Rejects_formations_off_the_key_list_unknown_payloads_and_non_squadrons()
        {
            var s = Arena(Seed);
            var sq = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(0, -350) });
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(100, -350) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "setFormation", UnitIds = { sq.Id } }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "setFormation", UnitIds = { sq.Id }, Formation = "phalanx" }), Is.False);
            Assert.That(sq.Formation, Is.EqualTo(Wedge)); // untouched by the invalid keys
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "setFormation", UnitIds = { f.Id }, Formation = Line }), Is.False);
            Assert.That(f.Formation, Is.Null);
        }

        // --- §8.1 phase-3 additions: strikeRun gating + universal retreat ---

        [Test]
        public void StrikeRun_is_stealth_bomber_only_taking_an_enemy_structure_or_a_point()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(10, -350) });
            var aa = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = AaBattery, Pos = new Vec2(1400, -350) });
            var foeJet = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(800, 1200) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "strikeRun", UnitIds = { f.Id }, TargetId = aa.Id }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "strikeRun", UnitIds = { bomber.Id }, TargetId = foeJet.Id }), Is.False, "air target: §4.5 wants structures");
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "strikeRun", UnitIds = { bomber.Id }, TargetId = aa.Id }), Is.True);
            Assert.That(bomber.OrderQueue[0].Order.Kind, Is.EqualTo("strikeRun"));
            Assert.That(bomber.OrderQueue[0].Order.TargetId, Is.EqualTo(aa.Id));
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "strikeRun", UnitIds = { bomber.Id }, Point = new Vec2(999, 123) }), Is.True);
            Assert.That(bomber.OrderQueue[0].Order.Kind, Is.EqualTo("strikeRun"));
            Assert.That(bomber.OrderQueue[0].Order.Point.Value.X, Is.EqualTo(999));
            Assert.That(bomber.OrderQueue[0].Order.Point.Value.Z, Is.EqualTo(123));
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "strikeRun", UnitIds = { bomber.Id }, TargetId = 12345 }), Is.False);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "strikeRun", UnitIds = { bomber.Id }, Point = new Vec2(10, double.NaN) }), Is.False);
        }

        [Test]
        public void Retreat_is_a_universal_controllable_order_even_for_the_unarmed()
        {
            var s = Arena(Seed);
            var awacs = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Awacs, Pos = new Vec2(0, -350) });
            var sq = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(10, -350) });
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(20, -350) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "retreat", UnitIds = { awacs.Id, sq.Id, bomber.Id } }), Is.True);
            Assert.That(awacs.OrderQueue[0].Order.Kind, Is.EqualTo("retreat"));
            Assert.That(sq.OrderQueue[0].Order.Kind, Is.EqualTo("retreat"));
            Assert.That(bomber.OrderQueue[0].Order.Kind, Is.EqualTo("retreat"));
        }

        // --- §5.6 ghost interaction ---

        [Test]
        public void An_attack_against_a_ghost_routes_to_its_last_seen_position_as_an_attackMove()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) });
            var foe = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(2400, -350) });
            UpdateDetection(s);
            foe.Pos = new Vec2(3000, 900); // slips away
            s.Tick += 100; // the 5 s hysteresis lapses: ghost
            UpdateDetection(s);
            Assert.That(VisibilityOf(foe, 0, s.Tick), Is.EqualTo(Ghost));
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = foe.Id }), Is.True);
            var order = f.OrderQueue[0].Order;
            Assert.That(order.Kind, Is.EqualTo("attackMove"), "§5.6: attack on a ghost routes as attackMove to the last-seen point");
            Assert.That(order.Point.Value.X, Is.EqualTo(2400));
            Assert.That(order.Point.Value.Z, Is.EqualTo(-350));
        }

        [Test]
        public void An_attack_against_a_never_detected_unit_is_rejected()
        {
            var s = Arena(Seed);
            var foe = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(2900, 1000) });
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = foe.Id }), Is.False);
            Assert.That(f.OrderQueue, Is.Empty);
        }

        // --- build routing (moved in from the economy port's deferrals) ---

        [Test]
        public void The_airfield_itself_is_not_buildable_via_applyCommand()
        {
            var s = Isolated(Seed);
            s.Players[0].Credits = 2000;
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "build", BuildKind = Airfield }), Is.False);
        }

        [Test]
        public void Build_command_routes_through_applyCommand()
        {
            var s = Isolated(Seed);
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "build", BuildKind = FighterJet }), Is.True);
            Assert.That(s.Players[0].BuildQueue[0].Kind, Is.EqualTo(FighterJet));
            Assert.That(s.Players[0].BuildQueue[0].RemainingTicks, Is.EqualTo(300));
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "build" }), Is.False); // no payload
        }

        // DEFERRED to the sim port (order state machine runs inside step()): §8.8
        // retained-state tests ("MOVING resumes its route", "the ENGAGING latch pauses
        // and resumes", "a locked target that died while paused"), "hold interrupts the
        // in-progress order immediately", and the §8.7 retreat state-machine tests of
        // phase3-commands.test.ts, plus its §11.4 serialization block.
    }
}
