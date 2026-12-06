// Port of frontend/src/combat/bombing.test.ts — §4.5 bombing strike-run.
// The rig runs only the detection-independent paths (bomb flight, blast sweep,
// release stamps). The strike-run state-machine tests (release geometry,
// cooldown hold, dead-target abort, egress revert, retreat-wait §8.8, enemy
// visibility stamps, bomber-gone continuation) are DEFERRED to the sim port —
// they drive the run through step()'s updateEntity → StrikeRunStep wiring.

using System;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Bombing;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class BombingTests
    {
        private static readonly uint[] Seed = { 3, 1, 4, 1 };

        [Test]
        public void Constants_hold_the_4_5_geometry()
        {
            Assert.That(Effectiveness.BombBaseDamage, Is.EqualTo(380));
            Assert.That(BombBlastRadius, Is.EqualTo(160));
            Assert.That(BombSpeed, Is.EqualTo(60));
            Assert.That(ReleaseDist, Is.EqualTo(300));
            Assert.That(StrikeDiveDist, Is.EqualTo(1200));
            Assert.That(EgressDist, Is.EqualTo(1200));
            Assert.That(BombCooldownTicks, Is.EqualTo(100));
            Assert.That(BombExposeTicks, Is.EqualTo(150));
        }

        [Test]
        public void Dead_in_map_units_are_skipped_by_the_blast_sweep_no_posthumous_damage()
        {
            var s = Arena(Seed);
            var sq = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = Drone, Pos = new Vec2(0, -350) });
            sq.AliveCount = 0; // dead but not yet pruned
            s.Bombs.Add(new Bomb
            {
                Owner = 0,
                Pos = new Vec2(0, -350),
                Heading = 0,
                Impact = new Vec2(0, -350),
                BomberId = 999,
                VisibleTo = new[] { true, false },
            });
            TickBombs(s);
            Assert.That(sq.CarryDamage ?? 0, Is.EqualTo(0)); // the dead slot never ate blast damage
            Assert.That(s.Bombs.Count, Is.EqualTo(0));
        }

        [Test]
        public void The_in_flight_bomb_moves_at_60_u_per_s_and_detonates_on_schedule()
        {
            var s = Arena(Seed);
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = SupplyDepot, Pos = new Vec2(100, 100) }); // ~81 m from the impact: inside the blast
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, 0) });
            // impact 60 m out along the 45° heading: exactly one 10-tick flight
            s.Bombs.Add(new Bomb
            {
                Owner = 0,
                Pos = new Vec2(0, 0),
                Heading = Math.PI / 4,
                Impact = new Vec2(60 / Math.Sqrt(2), 60 / Math.Sqrt(2)),
                BomberId = bomber.Id,
                VisibleTo = new[] { true, false },
            });
            TickBombs(s);
            Assert.That(World.Distance(s.Bombs[0].Pos, new Vec2(0, 0)), Is.EqualTo(6).Within(1e-9)); // one 6 m step
            for (var t = 0; t < 12 && s.Bombs.Count > 0; t++) TickBombs(s); // 60 m ≈ 10 ticks (float edge safe)
            Assert.That(s.Bombs.Count, Is.EqualTo(0)); // detonated on schedule
            Assert.That(s.Entities.ContainsKey(target.Id), Is.False); // 760 into 200: the depot is gone
            Assert.That(s.Events.Exists(ev => ev.Type == "entityDestroyed" && ev.Id == target.Id), Is.True);
        }

        [Test]
        public void Detonates_at_the_impact_160_m_blast_edge_exact_friendly_fire_applied()
        {
            var s = Arena(Seed);
            var ownAirfield = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Airfield, Pos = new Vec2(1250, -350) }); // 150 m: caught in the blast
            var atEdge = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = AaBattery, Pos = new Vec2(1560, -350) }); // exactly 160
            var justOut = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = SupplyDepot, Pos = new Vec2(1560.5, -350) }); // 160.5: untouched
            s.Bombs.Add(new Bomb
            {
                Owner = 0,
                Pos = new Vec2(1400, -350),
                Heading = 0,
                Impact = new Vec2(1400, -350),
                BomberId = 999,
                VisibleTo = new[] { true, false },
            });
            TickBombs(s);
            Assert.That(ownAirfield.Hp, Is.EqualTo(1800 - 760)); // friendly fire is applied
            Assert.That(atEdge.Hp, Is.LessThanOrEqualTo(0)); // 760 kills a 260 HP battery at the blast edge
            Assert.That(justOut.Hp, Is.EqualTo(200)); // 0.5 m past the 160 m radius: no damage
        }

        [Test]
        public void Release_stamps_the_bomb_and_exposes_the_bomber_15_s()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            var bomb = ReleaseBomb(s, bomber, new Vec2(300, -350));
            Assert.That(s.Bombs.Count, Is.EqualTo(1));
            Assert.That(bomb.BomberId, Is.EqualTo(bomber.Id));
            Assert.That(bomb.Owner, Is.EqualTo(0));
            // aimed at the impact
            Assert.That(bomb.Heading, Is.EqualTo(Math.Atan2(0, 300)).Within(1e-12));
            // stamped at the bomber's position, both sides' initial views correct
            Assert.That(bomb.Pos.X, Is.EqualTo(0).Within(1e-9));
            Assert.That(bomb.Pos.Z, Is.EqualTo(-350).Within(1e-9));
            Assert.That(bomb.VisibleTo[0], Is.True); // the owner always sees its own bombs
            Assert.That(bomb.VisibleTo[1], Is.False); // undetected launcher → frozen hidden stamp
            Assert.That(bomber.LastBombTick, Is.EqualTo(s.Tick));
            Assert.That(bomber.ExposedUntilTick, Is.EqualTo(s.Tick + BombExposeTicks)); // 15 s exposure
        }

        // DEFERRED to the sim port (need step()'s updateEntity → StrikeRunStep wiring):
        // "releases one bomb at ~300 m from the target", "the in-flight bomb moves along
        // its heading (step-driven variant)", "min 10 s between releases", "release
        // exposes the bomber to a 2400-radar watcher", "a dead target aborts the run to
        // egress", "egress continues along the run heading then reverts", "a retreat
        // ordered mid-egress waits (§8.8)", "an enemy-side bomber stamps and re-stamps
        // bomb visibility", "a bomb keeps flying and detonates even after its bomber is
        // gone" (step-driven).
    }
}
