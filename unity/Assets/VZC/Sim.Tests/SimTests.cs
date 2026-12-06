// Port of frontend/src/combat/sim.test.ts — the §4.1 tick pipeline, §8.3 order
// machine, §4.2 targeting, §10.1 win conditions. DEFERRED to the CanonicalJson
// port: the two serialization tests ("same seed + same command log → identical
// serialized state" and the round-trip resume test) — they need serializeState.

using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Commands;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class SimTests
    {
        private static readonly uint[] Seed = { 9, 9, 9, 9 };

        [Test]
        public void Builds_the_map_layout_bases_AA_and_symmetric_starting_forces()
        {
            var s = CreateMatch(Seed);
            Entity airfield0 = null, airfield1 = null;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Kind != Airfield) continue;
                if (e.Owner == 0) airfield0 = e;
                else airfield1 = e;
            }
            Assert.That(airfield0.Pos.X, Is.EqualTo(0));
            Assert.That(airfield0.Pos.Z, Is.EqualTo(-1800));
            Assert.That(airfield1.Pos.X, Is.EqualTo(0));
            Assert.That(airfield1.Pos.Z, Is.EqualTo(1800));
            Assert.That(airfield0.Hp, Is.EqualTo(1800));
            string[] roster = { FighterJet, Interceptor, Helicopter, Drone, Awacs, EwJammer, StealthBomber };
            foreach (var kind in roster)
            {
                Assert.That(CountKind(s, 0, kind), Is.GreaterThanOrEqualTo(1), $"player0 {kind}");
                Assert.That(CountKind(s, 1, kind), Is.GreaterThanOrEqualTo(1), $"player1 {kind}");
            }
        }

        [Test]
        public void Moves_a_unit_to_its_ordered_point_and_idles_out()
        {
            var s = CreateMatch(Seed);
            Entity itc = null;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 0 && e.Kind == Interceptor) itc = e;
            }
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { itc.Id }, Point = new Vec2(1000, -800) }), Is.True);
            for (var i = 0; i < 700; i++) Sim.Step(s, new System.Collections.Generic.List<Command>());
            Assert.That(World.Distance(itc.Pos, new Vec2(1000, -800)), Is.LessThan(15));
            Assert.That(itc.OrderState, Is.EqualTo("IDLE"));
            Assert.That(itc.OrderQueue, Is.Empty);
        }

        [Test]
        public void Engages_a_declared_target_only_inside_weapon_range()
        {
            // Isolated duel so idle neighbors of the map layout can't join in. Fog era
            // (phase 3): a manual attack requires a detected target, so the foe rides
            // inside the fighter's 900 radar at 800 — still outside the 450 weapon.
            var duel = CreateMatch(Seed);
            var f = SpawnEntity(duel, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, -350) });
            var foe = SpawnEntity(duel, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(800, -350) });
            Sim.Step(duel, new System.Collections.Generic.List<Command>()); // fog: one detection pass
            Assert.That(ApplyCommand(duel, new Command { PlayerId = 0, Kind = "attack", UnitIds = { f.Id }, TargetId = foe.Id }), Is.True);
            for (var i = 0; i < 25; i++) Sim.Step(duel, new System.Collections.Generic.List<Command>()); // closing, no hits from 800 m
            Assert.That(foe.Hp, Is.EqualTo(130));
            for (var i = 25; i < 500; i++) Sim.Step(duel, new System.Collections.Generic.List<Command>());
            Assert.That(duel.Entities.ContainsKey(foe.Id), Is.False);
            // the target is resolved: either the order popped, or §4.6's mutual kill
            // took the attacker down on the very same tick
            Assert.That(f.OrderQueue.Count == 0 || !duel.Entities.ContainsKey(f.Id), Is.True);
        }

        [Test]
        public void Stealth_bombers_never_auto_engage()
        {
            var s = CreateMatch(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(460, -350) });
            var aa = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = AaBattery, Pos = new Vec2(0, -350) });
            // §5.2 exposure-rig: at the 0.3 baseline the AA only sees a bomber at 240,
            // so park it inside the 0.6 exposure row (480) but outside tail-gun reach
            bomber.ExposedUntilTick = s.Tick + 150; // "within 15 s of firing"
            for (var i = 0; i < 100; i++) Sim.Step(s, new System.Collections.Generic.List<Command>());
            Assert.That(bomber.Hp, Is.LessThan(90)); // AA auto-targeted the exposed bomber
            Assert.That(aa.Hp, Is.EqualTo(260)); // ...and the bomber never fired back (no auto-engage, no tail gun at 460)
        }

        [Test]
        public void The_tail_gun_returns_fire_at_recent_attackers_within_250_m()
        {
            var s = CreateMatch(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            var foe = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(200, -350) });
            for (var i = 0; i < 50; i++) Sim.Step(s, new System.Collections.Generic.List<Command>());
            Assert.That(bomber.Hp, Is.LessThan(90)); // foe engaged it (900 × 0.3 = 270 ≥ 200)
            Assert.That(foe.Hp, Is.LessThan(130)); // tail gun answered (6 dps × 1.0)
            Assert.That(World.Distance(bomber.Pos, foe.Pos), Is.LessThan(300)); // nobody left the neighborhood
        }

        [Test]
        public void Weapons_cannot_fire_through_terrain()
        {
            var s = CreateMatch(Seed);
            var shooter = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(600, -300) });
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(1100, -1000) }); // 860 m: in range, behind ridge T2
            // Detection rig: LOS is blocked both ways on this axis, so the fog can never
            // legitimately see the target — the fire-phase LOS gate is what is under test.
            target.DetectedBy = new DetectedBy
            {
                For0 = new DetectedInfo
                {
                    UntilTick = s.Tick + 50,
                    LastSeen = new LastSeen { Pos = new Vec2(1100, -1000), Heading = 0, AliveCount = 1 },
                    LastSeenTick = s.Tick,
                },
            };
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "attack", UnitIds = { shooter.Id }, TargetId = target.Id }), Is.True);
            for (var i = 0; i < 60; i++) Sim.Step(s, new System.Collections.Generic.List<Command>());
            Assert.That(target.Hp, Is.EqualTo(130));
            Assert.That(shooter.Hp, Is.EqualTo(120));
            Assert.That(shooter.OrderState, Is.EqualTo("ENGAGING"));
        }

        [Test]
        public void Idle_airframes_auto_engage_intruders_and_hold_position()
        {
            var s = CreateMatch(Seed);
            var f0 = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            var f1 = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(520, 0) }); // inside 1.2 × 450 trigger
            var anchor = f1.Pos;
            for (var i = 0; i < 100; i++) Sim.Step(s, new System.Collections.Generic.List<Command>());
            Assert.That(f1.Hp, Is.LessThan(130));
            Assert.That(f0.Hp, Is.LessThan(130));
            Assert.That(World.Distance(f1.Pos, anchor), Is.LessThan(250)); // engages from idle, never strays far (leash)
        }

        [Test]
        public void Airfield_destruction_decides_the_match()
        {
            var s = CreateMatch(Seed);
            Assert.That(s.Winner, Is.EqualTo(WinnerState.None));
            Entity af0 = null, af1 = null;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Kind != Airfield) continue;
                if (e.Owner == 0) af0 = e; else af1 = e;
            }
            ApplyDamage(s, af0, 9999, 1);
            Sim.Step(s, new System.Collections.Generic.List<Command>());
            Assert.That(s.Winner, Is.EqualTo(WinnerState.Player1));

            var s2 = CreateMatch(Seed);
            Entity af2 = null;
            foreach (var id in SortedIds(s2))
            {
                var e = s2.Entities[id];
                if (e.Kind == Airfield && e.Owner == 1) af2 = e;
            }
            ApplyDamage(s2, af2, 9999, 1);
            Sim.Step(s2, new System.Collections.Generic.List<Command>());
            Assert.That(s2.Winner, Is.EqualTo(WinnerState.Player0));

            var s3 = CreateMatch(Seed);
            foreach (var id in SortedIds(s3))
            {
                var e = s3.Entities[id];
                if (e.Kind == Airfield) ApplyDamage(s3, e, 9999, 1);
            }
            Sim.Step(s3, new System.Collections.Generic.List<Command>());
            Assert.That(s3.Winner, Is.EqualTo(WinnerState.Draw));
        }

        [Test]
        public void Entities_die_and_are_removed_with_an_event_when_destroyed_in_sim()
        {
            var s = CreateMatch(Seed);
            Entity sq = null;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Kind == Drone && e.Owner == 0) sq = e;
            }
            ApplyDamage(s, sq, 240, 1); // wipe the squadron outright
            Assert.That(Alive(sq), Is.False);
            Sim.Step(s, new System.Collections.Generic.List<Command>());
            Assert.That(s.Entities.ContainsKey(sq.Id), Is.False);
            Assert.That(s.Events.Exists(ev => ev.Type == "entityDestroyed" && ev.Id == sq.Id), Is.True);
        }

        private static int CountKind(MatchState s, int owner, string kind)
        {
            var count = 0;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == kind) count++;
            }
            return count;
        }
    }
}
