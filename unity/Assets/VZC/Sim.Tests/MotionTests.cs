// Port of frontend/src/combat/motion.test.ts — motion integrator edges
// (§4.1 step 3): stopped units and the §7.1 border flip.

using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Kinds;
using static VZC.Sim.Motion;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class MotionTests
    {
        private static MatchState Arena()
        {
            var s = CreateMatch(new uint[] { 2, 4, 6, 8 });
            s.Entities.Clear();
            return s;
        }

        [Test]
        public void Integrate_on_a_stopped_unit_is_a_no_op_settled_units_do_not_drift()
        {
            var s = Arena();
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(100, 100) });
            f.Speed = 0;
            Integrate(f);
            Assert.That(f.Pos.X, Is.EqualTo(100));
            Assert.That(f.Pos.Z, Is.EqualTo(100));
            Assert.That(f.Speed, Is.EqualTo(0));
        }

        [Test]
        public void Border_clamp_flips_the_heading_to_the_inward_cardinal_per_axis()
        {
            var s = Arena();
            var east = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(10, 0) });
            east.Pos = new Vec2(3001, 0); // past the +X edge
            ClampToBorders(east);
            Assert.That(east.Pos.X, Is.EqualTo(3000));
            Assert.That(east.Heading, Is.EqualTo(System.Math.PI)); // flipped west
            var south = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 10) });
            south.Pos = new Vec2(0, 2001);
            ClampToBorders(south);
            Assert.That(south.Pos.Z, Is.EqualTo(2000));
            Assert.That(south.Heading, Is.EqualTo(-System.Math.PI / 2)); // flipped south
            var north = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, -10) });
            north.Pos = new Vec2(0, -2001);
            ClampToBorders(north);
            Assert.That(north.Pos.Z, Is.EqualTo(-2000));
            Assert.That(north.Heading, Is.EqualTo(System.Math.PI / 2)); // flipped north
        }

        [Test]
        public void TurnToward_caps_at_the_per_turn_allowance_in_either_direction()
        {
            var stats = Airframes.Get(FighterJet); // 90°/s
            var maxTurn = stats.TurnRate * (System.Math.PI / 180) * 0.1;
            Assert.That(TurnToward(0, 2, maxTurn), Is.EqualTo(maxTurn).Within(1e-9));
            Assert.That(TurnToward(0, -2, maxTurn), Is.EqualTo(-maxTurn).Within(1e-9));
            Assert.That(TurnToward(0, 0.01, maxTurn), Is.EqualTo(0.01).Within(1e-9));
        }
    }
}
