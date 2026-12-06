// Port of frontend/src/render/ambience.test.ts — pure cosmetic animation math
// (design.md §11.5: rendering must never feed back into sim state). Deterministic.

using NUnit.Framework;
using VZC.Presentation;
using VZC.Sim;
using static VZC.Presentation.Ambience;
using static VZC.Sim.World;

namespace VZC.Presentation.Tests
{
    public class AmbienceTests
    {
        [Test]
        public void BobY_is_periodic_and_bounded()
        {
            for (var t = 0d; t < 60; t += 0.37)
            {
                var y = BobY(t, 450);
                Assert.That(System.Math.Abs(y), Is.LessThanOrEqualTo(22 + 1e-9));
            }
            Assert.That(BobY(0, 450), Is.EqualTo(0));
            Assert.That(BobY(5, 450), Is.EqualTo(BobY(0, 450)).Within(1e-9));
        }

        [Test]
        public void BobY_scales_amplitude_with_altitude()
        {
            var a = System.Math.Abs(BobY(System.Math.PI / 2, 900));
            var b = System.Math.Abs(BobY(System.Math.PI / 2, 450));
            Assert.That(a, Is.EqualTo(2 * b).Within(1e-6));
        }

        [Test]
        public void Pulse_stays_in_0_1_and_is_periodic()
        {
            for (var t = 0d; t < 3; t += 0.13)
            {
                Assert.That(Pulse(t, 1.6), Is.GreaterThanOrEqualTo(0));
                Assert.That(Pulse(t, 1.6), Is.LessThanOrEqualTo(1));
            }
            Assert.That(Pulse(1.6, 1.6), Is.EqualTo(Pulse(0, 1.6)).Within(1e-9));
        }

        [Test]
        public void Drift_wraps_the_cloud_inside_the_map_bounds()
        {
            var wrapped = Drift(new Vec2(2900, 350), 12 * 60); // 12 min at speed 1 u/s — way past -3000
            Assert.That(System.Math.Abs(wrapped.X), Is.LessThanOrEqualTo(3000));
            Assert.That(wrapped.Z, Is.EqualTo(350));
        }

        [Test]
        public void Drift_creeps_slowly_for_small_t()
        {
            var a = Drift(new Vec2(-1100, -350), 0);
            var b = Drift(new Vec2(-1100, -350), 10);
            Assert.That(System.Math.Abs(b.X - a.X), Is.GreaterThan(0));
            Assert.That(System.Math.Abs(b.X - a.X), Is.LessThan(30));
        }

        [Test]
        public void Burst_starts_dense_ends_at_zero_and_fades_monotonically()
        {
            var a = Burst(0);
            Assert.That(a.Opacity, Is.EqualTo(1).Within(1e-9));
            var mid = Burst(0.4);
            var end = Burst(0.8);
            Assert.That(end.Opacity, Is.EqualTo(0));
            Assert.That(mid.Opacity, Is.GreaterThan(end.Opacity));
            Assert.That(mid.Opacity, Is.LessThan(a.Opacity));
            // shockwave grows while it lives
            Assert.That(Burst(0.6).Scale, Is.GreaterThan(Burst(0.1).Scale));
        }

        [Test]
        public void Burst_stays_clamped_past_its_life()
        {
            var late = Burst(5);
            Assert.That(late.Opacity, Is.EqualTo(0));
            Assert.That(late.Scale, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void RidgeDecor_is_deterministic_for_identical_input()
        {
            var inA = new[] { new Circle(-850, 850, 350) };
            var a = RidgeDecor(inA);
            var b = RidgeDecor(inA);
            Assert.That(a.Count, Is.EqualTo(b.Count));
            for (var i = 0; i < a.Count; i++)
            {
                Assert.That(b[i].X, Is.EqualTo(a[i].X));
                Assert.That(b[i].Z, Is.EqualTo(a[i].Z));
                Assert.That(b[i].R, Is.EqualTo(a[i].R));
                Assert.That(b[i].H, Is.EqualTo(a[i].H));
            }
            var other = RidgeDecor(new[] { new Circle(851, 850, 350) });
            var differs = other.Count != a.Count;
            for (var i = 0; !differs && i < a.Count; i++)
            {
                differs = other[i].X != a[i].X || other[i].Z != a[i].Z ||
                          other[i].R != a[i].R || other[i].H != a[i].H;
            }
            Assert.That(differs, Is.True, "a different seed re-rolls the foothills");
        }

        [Test]
        public void RidgeDecor_sits_foothills_inside_the_parent_footprint()
        {
            var hills = RidgeDecor(new[] { new Circle(-850, 850, 350) });
            Assert.That(hills.Count, Is.GreaterThan(0));
            foreach (var h in hills)
            {
                Assert.That(System.Math.Abs(h.X + 850), Is.LessThan(350 + h.R));
                Assert.That(System.Math.Abs(h.Z - 850), Is.LessThan(350 + h.R));
                Assert.That(h.H, Is.LessThan(800)); // never taller than the parent ridge
            }
        }

        [Test]
        public void RidgeDecor_produces_nothing_for_empty_input()
        {
            Assert.That(RidgeDecor(new Circle[0]), Is.Empty);
        }

        [Test]
        public void SkyMix_darkens_from_horizon_glow_to_zenith()
        {
            var zen = SkyMix(0);
            var hor = SkyMix(1);
            Assert.That(zen.B, Is.LessThanOrEqualTo(hor.B)); // zenith is the deep end
            Assert.That(zen.R, Is.Not.EqualTo(hor.R));
        }

        [Test]
        public void SkyMix_is_clamped_outside_0_1()
        {
            var zero = SkyMix(0);
            var one = SkyMix(1);
            Assert.That(SkyMix(-3), Is.EqualTo(zero));
            Assert.That(SkyMix(9), Is.EqualTo(one));
        }

        [Test]
        public void SkyMix_fades_below_the_horizon_without_snapping_at_the_seam()
        {
            Assert.That(SkyMix(1, 0), Is.EqualTo(SkyMix(1)));
            Assert.That(SkyMix(1, 1).R, Is.LessThan(SkyMix(1).R));
            Assert.That(SkyMix(1, 5), Is.EqualTo(SkyMix(1, 1)));
        }
    }
}
