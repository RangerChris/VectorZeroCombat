// Camera-orbit parity tests for CameraMath (§8.6 rig shape): offset geometry and
// clamp-only behavior. The MonoBehaviour is verified by play-mode smoke checks;
// the pure math is checked here in EditMode.

using NUnit.Framework;
using VZC.Presentation;

namespace VZC.Presentation.Tests
{
    public class CameraMathTests
    {
        [Test]
        public void Zero_pitch_sits_on_the_ground_plane()
        {
            var o = CameraMath.Offset(0, 0, 100);
            Assert.That(o.X, Is.EqualTo(100).Within(1e-9));
            Assert.That(o.Y, Is.EqualTo(0).Within(1e-9));
            Assert.That(o.Z, Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void Max_pitch_is_straight_above()
        {
            var o = CameraMath.Offset(0, System.Math.PI / 2, 100);
            Assert.That(o.X, Is.EqualTo(0).Within(1e-9));
            Assert.That(o.Y, Is.EqualTo(100).Within(1e-9));
            Assert.That(o.Z, Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void Yaw_rotates_the_offset_on_the_ground_ring()
        {
            var o = CameraMath.Offset(System.Math.PI / 2, 0, 100);
            Assert.That(o.X, Is.EqualTo(0).Within(1e-9));
            Assert.That(o.Z, Is.EqualTo(100).Within(1e-9));
        }

        [Test]
        public void Offset_length_is_the_distance_at_any_angle()
        {
            var o = CameraMath.Offset(0.7, 0.9, 2200);
            var len = System.Math.Sqrt(o.X * o.X + o.Y * o.Y + o.Z * o.Z);
            Assert.That(len, Is.EqualTo(2200).Within(1e-6));
        }

        [Test]
        public void Pitch_is_clamped_to_the_rig_range()
        {
            Assert.That(CameraMath.ClampPitch(0.0), Is.EqualTo(CameraMath.MinPitch));
            Assert.That(CameraMath.ClampPitch(1.0), Is.EqualTo(1.0).Within(1e-12)); // mid-range passes through
            Assert.That(CameraMath.ClampPitch(5.0), Is.EqualTo(CameraMath.MaxPitch));
        }

        [Test]
        public void Distance_is_clamped_to_the_rig_range()
        {
            Assert.That(CameraMath.ClampDistance(10), Is.EqualTo(CameraMath.MinDistance));
            Assert.That(CameraMath.ClampDistance(1000), Is.EqualTo(1000).Within(1e-12));
            Assert.That(CameraMath.ClampDistance(10_000), Is.EqualTo(CameraMath.MaxDistance));
        }
    }
}
