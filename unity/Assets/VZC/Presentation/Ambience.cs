// 1:1 port of frontend/src/render/ambience.ts — pure cosmetic animation math
// for the render layer (design.md §11.5: rendering must never feed back into
// sim state). Everything here is deterministic — same input, same screen —
// so tests and screenshots stay reproducible. Engine-agnostic: no UnityEngine.

using System;
using System.Collections.Generic;
using VZC.Sim;

namespace VZC.Presentation
{
    /// <summary>Twilight-tactical palette: zenith deep-blue → warm horizon glow band.</summary>
    public struct Rgb
    {
        public double R;
        public double G;
        public double B;
    }

    public static class Palette
    {
        public static readonly Rgb Zenith = new Rgb { R = 0.012, G = 0.031, B = 0.075 };
        public static readonly Rgb Horizon = new Rgb { R = 0.247, G = 0.137, B = 0.188 };
        // below-horizon dome (never seen directly, darkens the apron)
        public static readonly Rgb Underworld = new Rgb { R = 0.024, G = 0.039, B = 0.067 };
    }

    public sealed class HillFx
    {
        public double X;
        public double Z;
        public double R;
        public double H;
    }

    public struct BurstFx
    {
        /// <summary>1 = final shockwave radius.</summary>
        public double Scale;
        public double Opacity;
    }

    public static class Ambience
    {
        /// <summary>Gentle positional bob: 11 units sine per 5 s at mid-altitude, scaled by alt/450.</summary>
        public static double BobY(double tS, double alt)
        {
            return Math.Sin(2 * Math.PI * tS / 5) * (alt / 450) * 22;
        }

        /// <summary>0…1 cosine pulse for contested-zone rings (tS seconds, periodS cycle).</summary>
        public static double Pulse(double tS, double periodS)
        {
            return (1 - Math.Cos(2 * Math.PI * tS / periodS)) / 2;
        }

        /// <summary>Cloud layer drifts on +X and wraps inside the map (MAP_BOUNDS).</summary>
        public static Vec2 Drift(Vec2 c, double tS)
        {
            const double half = 3000; // map X span / 2
            var x = c.X + tS;
            var wrapped = (x + half) % (2 * half);
            if (wrapped < 0) wrapped += 2 * half;
            wrapped -= half;
            return new Vec2(wrapped, c.Z);
        }

        /// <summary>Explosion flash/shockwave: flash fades hard, ring expands with an ease-out.</summary>
        public const double BurstSeconds = 0.8;

        public static BurstFx Burst(double tS)
        {
            if (tS <= 0) return new BurstFx { Scale = 0, Opacity = 1 };
            if (tS >= BurstSeconds) return new BurstFx { Scale = 1, Opacity = 0 };
            var k = tS / BurstSeconds;
            var ease = 1 - (1 - k) * (1 - k); // quadratic ease-out
            return new BurstFx { Scale = ease, Opacity = 1 - k * k };
        }

        /// <summary>Static foothills skirted around each terrain ridge (render-only dressing).</summary>
        public static List<HillFx> RidgeDecor(World.Circle[] ridges)
        {
            var hills = new List<HillFx>();
            foreach (var t in ridges)
            {
                var rand = Prng(SeedFor(t));
                const int n = 6;
                for (var i = 0; i < n; i++)
                {
                    var angle = (i / (double)n) * 2 * Math.PI + rand() * 0.5;
                    var r = t.R * (0.42 + rand() * 0.2);
                    hills.Add(new HillFx
                    {
                        X = t.X + Math.Cos(angle) * r * 1.35,
                        Z = t.Z + Math.Sin(angle) * r * 1.35,
                        R = t.R * (0.18 + rand() * 0.14),
                        H = 140 + rand() * 260, // parent TERRAIN_HEIGHT is 800; foothills stay low
                    });
                }
            }
            return hills;
        }

        /// <summary>(round(x) * 73856093) ^ (round(z) * 19349663) with TS's ToInt32 wrap.</summary>
        private static uint SeedFor(World.Circle t)
        {
            var ax = (long)Math.Round(t.X) * 73856093L;
            var az = (long)Math.Round(t.Z) * 19349663L;
            return unchecked((uint)(unchecked((int)ax) ^ unchecked((int)az)));
        }

        /// <summary>Deterministic PRNG (mulberry32) — ridges must not re-roll between renders.</summary>
        private static Func<double> Prng(uint seed)
        {
            uint a = seed;
            return () =>
            {
                unchecked
                {
                    a = a + 0x6d2b79f5;
                    var t = (a ^ (a >> 15)) * (1u | a); // TS Math.imul bit pattern via uint wraparound
                    t = (t + (t ^ (t >> 7)) * (61u | t)) ^ t;
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            };
        }

        /// <summary>Vertical sky gradient mix: 0 = zenith, 1 = horizon glow (clamped);
        /// `below` fades into the dark underworld past the horizon line.</summary>
        public static Rgb SkyMix(double k, double below = 0)
        {
            var t = Math.Min(Math.Max(k, 0), 1);
            var z = Palette.Zenith;
            var h = Palette.Horizon;
            var baseR = z.R + (h.R - z.R) * t;
            var baseG = z.G + (h.G - z.G) * t;
            var baseB = z.B + (h.B - z.B) * t;
            // below ≥ 1 keeps the seam from pinching: horizon → underworld, no snap
            var u = Math.Min(Math.Max(below, 0), 1);
            var uw = Palette.Underworld;
            return new Rgb
            {
                R = baseR + (uw.R - baseR) * u,
                G = baseG + (uw.G - baseG) * u,
                B = baseB + (uw.B - baseB) * u,
            };
        }
    }
}
