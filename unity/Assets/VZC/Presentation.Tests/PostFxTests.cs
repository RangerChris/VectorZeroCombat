// Port of the TS twilight post-processing pass (App.tsx §506), re-tuned for the
// photoreal look (2026-12-07 screenshot pass): the TS darkness values read much
// harsher through the URP vignette, so intensity sits lower. Exact values
// pinned — tuning edits here, constants drive the URP volume in GameBootstrap.

using NUnit.Framework;
using VZC.Presentation;

namespace VZC.Presentation.Tests
{
    public class PostFxTests
    {
        [Test]
        public void Bloom_matches_the_twilight_pass()
        {
            Assert.That(PostFx.BloomThreshold, Is.EqualTo(0.22).Within(1e-9));
            Assert.That(PostFx.BloomIntensity, Is.EqualTo(0.9).Within(1e-9));
        }

        [Test]
        public void Vignette_frames_without_swallowing_the_plate()
        {
            Assert.That(PostFx.VignetteIntensity, Is.EqualTo(0.3).Within(1e-9));
            Assert.That(PostFx.VignetteSmoothness, Is.EqualTo(0.5).Within(1e-9));
        }
    }
}
