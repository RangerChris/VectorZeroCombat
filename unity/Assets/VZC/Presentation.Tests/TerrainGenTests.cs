// Terrain generator parity tests: the archipelago must read as the reference
// mocks — sea basins below 0, airfield islands with beach shelves around the
// two base points, the two §7.3 ridges as ~800 m mountains, deterministic.

using NUnit.Framework;
using VZC.Presentation;

namespace VZC.Presentation.Tests
{
    public class TerrainGenTests
    {
        [Test]
        public void Open_sea_is_below_water_level()
        {
            // far corners are ocean in every reference plate
            Assert.That(TerrainGen.Height(-2800, -800), Is.LessThan(-10));
            Assert.That(TerrainGen.Height(1400, 1600), Is.LessThan(-10));
        }

        [Test]
        public void Airfield_sites_are_dry_land()
        {
            var (ax, az) = TerrainGen.AirfieldSiteMinHeight;
            foreach (var (x, z) in new[] { (0.0, -1800.0), (0.0, 1800.0) })
            {
                Assert.That(TerrainGen.Height(x, z), Is.GreaterThanOrEqualTo(ax), "north/south base");
            }
            // a generous runway apron stays above sea level at both bases
            Assert.That(TerrainGen.Height(0, -1500), Is.GreaterThanOrEqualTo(az));
            Assert.That(TerrainGen.Height(0, 1500), Is.GreaterThanOrEqualTo(az));
        }

        [Test]
        public void Sim_ridges_peak_near_the_sim_height()
        {
            Assert.That(TerrainGen.Height(-850, 850), Is.EqualTo(750).Within(60));
            Assert.That(TerrainGen.Height(850, -850), Is.EqualTo(750).Within(60));
        }

        [Test]
        public void Beaches_sit_between_the_wet_dry_levels()
        {
            // somewhere on the beach shelf of the south island
            var foundSand = false;
            for (var z = -2000; z <= -1000; z += 20)
            {
                var h = TerrainGen.Height(0, z);
                if (h > 1 && h < 12) foundSand = true;
            }
            Assert.That(foundSand, Is.True, "no beach shelf between sea and island plateau");
        }

        [Test]
        public void Heights_are_deterministic() // same input, same screen
        {
            for (var i = 0; i < 50; i++)
            {
                var x = -3000 + i * 122.3;
                var z = -2000 + i * 71.7;
                Assert.That(TerrainGen.Height(x, z), Is.EqualTo(TerrainGen.Height(x, z)).Within(1e-9));
            }
        }

        [Test]
        public void Splat_weights_sum_at_most_one_and_pick_beaches()
        {
            // sea floor and beach shelf: pure sand
            var w = TerrainGen.SplatWeights(2, 0.0, 0.5);
            Assert.That(w[0], Is.EqualTo(1).Within(1e-6));
            // land plateau away from forest noise: grass dominant, no sand
            var g = TerrainGen.SplatWeights(180, 0.0, 0.2);
            Assert.That(g[0], Is.EqualTo(0).Within(1e-6));
            Assert.That(g[1], Is.EqualTo(1).Within(1e-6));
            // forest clumps land where the noise patch is dense
            var f = TerrainGen.SplatWeights(180, 0.0, 0.95);
            Assert.That(f[3], Is.EqualTo(1).Within(1e-6));
            // steep slopes become rock
            var r = TerrainGen.SplatWeights(180, 0.9, 0.0);
            Assert.That(r[2], Is.EqualTo(1).Within(1e-6));
            foreach (var v in new[] { w, g, f, r })
            {
                var sum = v[0] + v[1] + v[2] + v[3];
                Assert.That(sum, Is.EqualTo(1).Within(1e-6));
                foreach (var x in v) Assert.That(x, Is.InRange(0, 1));
            }
        }
    }
}
