// 1:1 port of frontend/src/combat/world.ts — map data, world constants, geometry.

using System.Collections.Generic;

namespace VZC.Sim
{
    /// <summary>Fixed sim step (§11.1): 100 ms / 10 Hz.</summary>
    public static class World
    {
        public const double Dt = 0.1;
        public const int TicksPerSecond = 10;

        /// <summary>§7.1: X ∈ [−3000, +3000], Z ∈ [−2000, +2000]</summary>
        public readonly struct Bounds
        {
            public Bounds(double minX, double maxX, double minZ, double maxZ)
            {
                MinX = minX;
                MaxX = maxX;
                MinZ = minZ;
                MaxZ = maxZ;
            }

            public double MinX { get; }
            public double MaxX { get; }
            public double MinZ { get; }
            public double MaxZ { get; }
        }

        public static readonly Bounds MapBounds = new Bounds(-3000, 3000, -2000, 2000);

        public readonly struct Circle
        {
            public Circle(double x, double z, double r)
            {
                X = x;
                Z = z;
                R = r;
            }

            public double X { get; }
            public double Z { get; }
            public double R { get; }
        }

        /// <summary>§7.3 terrain ridges (LOS blocks + cosmetic mountaintops)</summary>
        public static readonly Circle[] Terrain =
        {
            new Circle(-850, 850, 350),
            new Circle(850, -850, 350),
        };
        public const double TerrainHeight = 800;

        /// <summary>§7.3 clouds — rendering decor in phase 1; detection mods arrived with fog</summary>
        public static readonly Circle[] Clouds =
        {
            new Circle(-1100, -350, 320),
            new Circle(1100, 350, 320),
            new Circle(0, 0, 280),
        };

        /// <summary>§7.3 no-fly zones — rendering decor + geometry; path steering is later-phase</summary>
        public static readonly Circle[] NoFlyZones =
        {
            new Circle(0, 1150, 380),
            new Circle(0, -1150, 380),
        };

        /// <summary>§2.2 static structures</summary>
        public sealed class StructureStats
        {
            public StructureStats(string kind, double hp, double radar, double sight,
                double weaponDps, double weaponRange, double cost, double buildSeconds)
            {
                Kind = kind;
                Hp = hp;
                Radar = radar;
                Sight = sight;
                WeaponDps = weaponDps;
                WeaponRange = weaponRange;
                Cost = cost;
                BuildSeconds = buildSeconds;
            }

            public string Kind { get; }
            public double Hp { get; }
            public double Radar { get; }
            public double Sight { get; }
            public double WeaponDps { get; }
            public double WeaponRange { get; }
            /// <summary>credits (§2.2); 0 = not purchasable (pre-built airfield)</summary>
            public double Cost { get; }
            /// <summary>build seconds (§2.2); 0 for the pre-built airfield</summary>
            public double BuildSeconds { get; }
        }

        private static readonly Dictionary<string, StructureStats> StructureStatsTable = new Dictionary
<string, StructureStats>
        {
            // weapon range 750 per §3's AA rationale ("at range 750")
            [Kinds.Airfield] = new StructureStats(Kinds.Airfield, 1800, 700, 700, 0, 0, 0, 0),
            [Kinds.AaBattery] = new StructureStats(Kinds.AaBattery, 260, 800, 500, 34, 750, 320, 25),
            [Kinds.RadarStation] = new StructureStats(Kinds.RadarStation, 150, 2400, 700, 0, 0, 280, 20),
            [Kinds.SupplyDepot] = new StructureStats(Kinds.SupplyDepot, 200, 0, 0, 0, 0, 240, 20),
        };

        public static StructureStats StructureStatsOf(string kind) => StructureStatsTable[kind];

        /// <summary>§7.5 base layout: airfield at (0, ±1800), starting AA 300 east of it</summary>
        public static readonly Vec2[] AirfieldPos =
        {
            new Vec2(0, -1800),
            new Vec2(0, 1800),
        };

        public static readonly Vec2[] AaPos =
        {
            new Vec2(300, -1800),
            new Vec2(-300, 1800),
        };

        /// <summary>§7.5 fixed build slots (per player, ruled): radar 300 m west, depot 150 m
        /// behind the airfield on the base row (Blue (0, −1950), Red (0, +1950)).</summary>
        private static readonly Dictionary<string, Vec2[]> StructureSlotsTable = new Dictionary<string, Vec2[]>
        {
            [Kinds.RadarStation] = new[]
            {
                new Vec2(-300, -1800),
                new Vec2(300, 1800),
            },
            [Kinds.SupplyDepot] = new[]
            {
                new Vec2(0, -1950),
                new Vec2(0, 1950),
            },
        };

        public static Vec2[] StructureSlots(string kind) => StructureSlotsTable[kind];

        /// <summary>§7.5 defines one AA slot (starting battery 300 m east of the pad); the two
        /// additional batteries line up east (player 0) / west (player 1) in fixed slots.</summary>
        public static Vec2 AaSlot(int player, int index)
        {
            var offset = 300 + 200 * index;
            return player == 0 ? new Vec2(offset, -1800) : new Vec2(-offset, 1800);
        }

        /// <summary>§7.2 capture objectives; MatchState.zones stays index-aligned with this table</summary>
        public sealed class ZoneSpec
        {
            public ZoneSpec(string id, double x, double z, double r, double income)
            {
                Id = id;
                X = x;
                Z = z;
                R = r;
                Income = income;
            }

            public string Id { get; }
            public double X { get; }
            public double Z { get; }
            public double R { get; }
            /// <summary>credits/s while the owner garrisons it (§6.1 garrison-to-earn, §7.4)</summary>
            public double Income { get; }
        }

        public static readonly ZoneSpec[] Zones =
        {
            new ZoneSpec("W", -1400, 0, 250, 6),
            new ZoneSpec("E", 1400, 0, 250, 6),
            new ZoneSpec("N", 0, 800, 250, 8),
            new ZoneSpec("S", 0, -800, 250, 8),
            new ZoneSpec("C", 0, 0, 300, 10),
        };

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        public static Vec2 ClampToMap(Vec2 p) =>
            new Vec2(Clamp(p.X, MapBounds.MinX, MapBounds.MaxX), Clamp(p.Z, MapBounds.MinZ, MapBounds.MaxZ));

        /// <summary>§11.1: explicit sqrt, never Math.hypot</summary>
        public static double Distance(Vec2 a, Vec2 b)
        {
            var dx = a.X - b.X;
            var dz = a.Z - b.Z;
            return System.Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Distance from circle center to segment ab stays within r</summary>
        public static bool SegmentCircleHit(Vec2 a, Vec2 b, Circle c)
        {
            var abx = b.X - a.X;
            var abz = b.Z - a.Z;
            var len2 = abx * abx + abz * abz;
            var t = len2 == 0 ? 0 : Clamp(((c.X - a.X) * abx + (c.Z - a.Z) * abz) / len2, 0, 1);
            var px = a.X + abx * t - c.X;
            var pz = a.Z + abz * t - c.Z;
            var d2 = px * px + pz * pz;
            return d2 <= c.R * c.R;
        }

        /// <summary>§5.2 LOS gate (weapon fire shares the rule): any terrain footprint
        /// intersecting the segment blocks, unless both endpoints cruise above the block.</summary>
        public static bool LosBlocked(Vec2 a, Vec2 b, double aAlt = 0, double bAlt = 0)
        {
            if (aAlt > TerrainHeight && bAlt > TerrainHeight) return false;
            foreach (var t in Terrain)
            {
                if (SegmentCircleHit(a, b, t)) return true;
            }
            return false;
        }
    }
}
