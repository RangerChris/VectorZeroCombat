// Pure archipelago generator for the photoreal world (reference mockups: base
// islands under both airfields, the two §7.3 sim ridges as sea-rise mountains,
// scattered islets). Deterministic by construction (fixed blob table + hash
// noise) so renders stay reproducible. Consumed by WorldBuilder, which turns
// it into Unity Terrain heights and splat weights.

using VZC.Sim;
using static VZC.Sim.World;

namespace VZC.Presentation
{
    public static class TerrainGen
    {
        public const double SeaLevel = 0;
        public const double DeepSea = -55;
        public const double BeachLow = -6;
        public const double BeachHigh = 6;
        public const double Plateau = 260;
        public const double MaxNoise = 10;

        /// <summary>Min heights the two base sites (plateau) and their runway
        /// aprons (±1500) must reach — WorldBuilder asserts these hold.</summary>
        public static readonly (double Plateau, double Apron) AirfieldSiteMinHeight = (240, 60);

        /// <summary>Land blobs: (cx, cz, rx, rz) — elliptical footprint, 1 at
        /// center → sea at edge. Islands are the max of blobs (union).</summary>
        private static readonly (double X, double Z, double Rx, double Rz)[] Blobs =
        {
            (0, -1800, 1400, 1600),  // south airfield island
            (0, 1800, 1400, 1600),   // north airfield island
            (-850, 850, 750, 750),   // west §7.3 ridge island
            (850, -850, 750, 750),   // east §7.3 ridge island
            (-2450, 350, 380, 90),   // islets — reference plate: scattered coast islands
            (2550, -300, 300, 60),
            (-1650, -1350, 520, 110),
            (1800, 1200, 420, 90),
            (-1150, 1700, 480, 100),
            (1250, -1650, 450, 80),
            (-2400, -1500, 340, 70),
        };

        /// <summary>Meters above sea level; negative = sea floor under water.</summary>
        public static double Height(double x, double z)
        {
            var m = Mask(x, z);
            // coast profile: open sea → narrow beach shelf → a broad grassy rise
            // (gentler slopes keep the islands green with rock on cliffs only)
            var h = m <= 0.5 ? Mix(DeepSea, BeachLow, m / 0.5)
                : m <= 0.62 ? Mix(BeachLow, BeachHigh, (m - 0.5) / 0.12)
                : BeachHigh + (Plateau - BeachHigh) * Smooth(System.Math.Min(1.0, (m - 0.62) / 0.30));
            // §7.3 ridges override the plateau as big cones (sim LOS geometry)
            foreach (var t in Terrain)
            {
                var d = Distance(new Vec2(x, z), new Vec2(t.X, t.Z));
                if (d < t.R * 1.3)
                {
                    var k = 1 - d / (t.R * 1.3);
                    var cone = TerrainHeight * System.Math.Pow(k, 1.6);
                    if (cone > h) h = cone;
                }
            }
            return h + Noise(x, z);
        }

        /// <summary>Splat weights for layers [sand, grass, rock, forest]; sum 1.</summary>
        /// <param name="h">height in meters</param>
        /// <param name="slope">0 flat … 1 vertical</param>
        /// <param name="patch">value-noise patch 0…1 used to scatter forest clumps</param>
        public static double[] SplatWeights(double h, double slope, double patch)
        {
            var land = Clamp((h - 6) / 24, 0, 1); // wide sand/foreshore band reads as beaches
            var rock = Smooth(Clamp((slope - 0.7) / 0.2, 0, 1));
            var forest = Smooth(Clamp((patch - 0.62) / 0.2, 0, 1)) * (1 - rock);
            var grass = (1 - rock) * (1 - forest) * land;
            var sand = 1 - land;
            var sum = sand + grass + rock + forest;
            if (sum <= 0) return new double[] { 1, 0, 0, 0 };
            return new[] { sand / sum, grass / sum, rock / sum, forest / sum };
        }

        /// <summary>Forest-clump field 0…1 — the patch input for SplatWeights.</summary>
        public static double PatchNoise(double x, double z)
        {
            return ValueNoise(x / 700 + 11, z / 700 + 53) * 0.7 + ValueNoise(x / 220 + 91, z / 220 + 7) * 0.3;
        }

        /// <summary>Union of all blobs: 1 deep inside land, ≤ 0 in open sea.</summary>
        private static double Mask(double x, double z)
        {
            if (x < MapBounds.MinX || x > MapBounds.MaxX || z < MapBounds.MinZ || z > MapBounds.MaxZ) return -1;
            var m = -1.0;
            foreach (var b in Blobs)
            {
                var dx = (x - b.X) / b.Rx;
                var dz = (z - b.Z) / b.Rz;
                var e = System.Math.Sqrt(dx * dx + dz * dz);
                var t = 1 - e;
                if (t > m) m = t;
            }
            return m;
        }

        /// <summary>Value noise 0…1 (two octaves), land-weighted at the caller.</summary>
        private static double Noise(double x, double z)
        {
            var n = ValueNoise(x / 900, z / 900) * 0.65 + ValueNoise(x / 260 + 37, z / 260 + 91) * 0.35;
            return (n - 0.5) * 2 * MaxNoise;
        }

        /// <summary>Bilinear value noise from a fixed integer hash.</summary>
        private static double ValueNoise(double x, double z)
        {
            var ix = (int)System.Math.Floor(x);
            var iz = (int)System.Math.Floor(z);
            var fx = x - ix;
            var fz = z - iz;
            var a = Hash(ix, iz);
            var b = Hash(ix + 1, iz);
            var c = Hash(ix, iz + 1);
            var dd = Hash(ix + 1, iz + 1);
            var tx = Smooth(fx);
            var tz = Smooth(fz);
            return Mix(Mix(a, b, tx), Mix(c, dd, tx), tz);
        }

        private static double Hash(int x, int z)
        {
            unchecked
            {
                var h = (uint)(x * 73856093) ^ (uint)(z * 19349663);
                h += 0x6d2b79f5; // one mulberry32 round — same integer discipline as Ambience
                var t = (h ^ (h >> 15)) * (1 | h);
                h = (h ^ (h + (t ^ (t >> 7)) + 61)) ^ t;
                return ((h ^ (h >> 14)) & 0xFFFFFF) / (double)0xFFFFFF;
            }
        }

        private static double Smooth(double t) => t * t * (3 - 2 * t);

        private static double Mix(double a, double b, double t) => a + (b - a) * System.Math.Max(0, System.Math.Min(1, t));

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
