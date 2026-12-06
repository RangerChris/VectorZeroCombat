// Port of frontend/src/render/navigation.test.ts — WASD camera panning,
// presentation-only math (no sim use). Displacement lives in the ground plane.

using NUnit.Framework;
using VZC.Presentation;
using VZC.Sim;
using static VZC.Presentation.Navigation;

namespace VZC.Presentation.Tests
{
    public class NavigationTests
    {
        private static KeyState Keys(bool f, bool b, bool l, bool r)
        {
            return new KeyState { Forward = f, Back = b, Left = l, Right = r };
        }

        [Test]
        public void Pure_forward_moves_along_the_heading()
        {
            var d = WasdDisplacement(Keys(true, false, false, false), new Vec2(1, 0), 10);
            Assert.That(d.X, Is.EqualTo(10).Within(1e-9));
            Assert.That(d.Z, Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void Diagonals_are_normalized() // W+D is not faster
        {
            var d = WasdDisplacement(Keys(true, false, false, true), new Vec2(1, 0), 10);
            var len = System.Math.Sqrt(d.X * d.X + d.Z * d.Z);
            Assert.That(len, Is.EqualTo(10).Within(1e-9));
        }

        [Test]
        public void Screen_right_is_a_quarter_turn_ccw_of_forward()
        {
            var d = WasdDisplacement(Keys(false, false, false, true), new Vec2(1, 0), 10);
            Assert.That(d.X, Is.EqualTo(0).Within(1e-12));
            Assert.That(d.Z, Is.EqualTo(10).Within(1e-9)); // +Z is screen-right for forward +X
        }

        [Test]
        public void All_keys_released_is_zero_displacement()
        {
            var d = WasdDisplacement(Keys(false, false, false, false), new Vec2(1, 0), 10);
            Assert.That(d.X, Is.EqualTo(0));
            Assert.That(d.Z, Is.EqualTo(0));
        }

        [Test]
        public void Opposing_keys_cancel()
        {
            var d = WasdDisplacement(Keys(true, true, false, false), new Vec2(1, 0), 10);
            Assert.That(d.X, Is.EqualTo(0).Within(1e-12));
            Assert.That(d.Z, Is.EqualTo(0).Within(1e-12));
        }
    }
}
