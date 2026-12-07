// Port of the TS twilight post-processing pass (App.tsx §506): bright emissives
// bloom, corners fall off into the dark. Exact values pinned — the S2 tuning
// flag ("bloom/vignette tuning") edits here, and the constants drive the URP
// volume in GameBootstrap.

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
        public void Vignette_matches_the_twilight_pass()
        {
            Assert.That(PostFx.VignetteIntensity, Is.EqualTo(0.55).Within(1e-9));
            Assert.That(PostFx.VignetteSmoothness, Is.EqualTo(0.75).Within(1e-9));
        }
    }
}
