// Port of frontend/src/combat/world.test.ts (§7 map/world geometry).

using NUnit.Framework;
using static VZC.Sim.World;

namespace VZC.Sim.Tests
{
    public class WorldTests
    {
        private static Vec2 Mirror(Vec2 p) => new Vec2(-p.X, -p.Z);

        [Test]
        public void Uses_the_7_1_map_rectangle()
        {
            Assert.That(MapBounds.MinX, Is.EqualTo(-3000));
            Assert.That(MapBounds.MaxX, Is.EqualTo(3000));
            Assert.That(MapBounds.MinZ, Is.EqualTo(-2000));
            Assert.That(MapBounds.MaxZ, Is.EqualTo(2000));
            Assert.That(ClampToMap(new Vec2(99999, 0)), Is.EqualTo(new Vec2(3000, 0)));
            Assert.That(ClampToMap(new Vec2(0, -99999)), Is.EqualTo(new Vec2(0, -2000)));
            Assert.That(ClampToMap(new Vec2(42, -17)), Is.EqualTo(new Vec2(42, -17)));
        }

        [Test]
        public void Bases_are_point_mirror_symmetric()
        {
            foreach (var slots in new[] { AirfieldPos, AaPos })
            {
                Assert.That(slots[1].X, Is.EqualTo(Mirror(slots[0]).X).Within(0.05));
                Assert.That(slots[1].Z, Is.EqualTo(Mirror(slots[0]).Z).Within(0.05));
            }
            Assert.That(AirfieldPos[0], Is.EqualTo(new Vec2(0, -1800)));
        }

        [Test]
        public void Every_environmental_feature_has_its_point_mirror()
        {
            var all = new System.Collections.Generic.List<Circle>();
            all.AddRange(Terrain);
            all.AddRange(Clouds);
            all.AddRange(NoFlyZones);
            foreach (var c in all)
            {
                var hit = all.Find(o => o.X == -c.X && o.Z == -c.Z && o.R == c.R);
                Assert.That(hit, Is.Not.Null, $"no mirror for circle at ({c.X}, {c.Z})");
            }
        }

        [Test]
        public void Terrain_is_the_7_3_ridge_pair_at_height_800()
        {
            Assert.That(Terrain, Is.EqualTo(new[]
            {
                new Circle(-850, 850, 350),
                new Circle(850, -850, 350),
            }));
        }

        [Test]
        public void Segments_through_a_terrain_circle_hit_clear_segments_do_not()
        {
            Assert.That(SegmentCircleHit(new Vec2(-850, 0), new Vec2(-850, 1700), Terrain[0]), Is.True);
            Assert.That(SegmentCircleHit(new Vec2(0, 0), new Vec2(1000, 0), Terrain[0]), Is.False);
        }

        [Test]
        public void Blocks_LOS_across_ridges_but_AWACS_cruise_altitude_flies_over()
        {
            Assert.That(LosBlocked(new Vec2(600, -300), new Vec2(1100, -1000)), Is.True);
            Assert.That(LosBlocked(new Vec2(600, -300), new Vec2(1100, -1000), 900, 900), Is.False);
            Assert.That(LosBlocked(new Vec2(0, 0), new Vec2(500, 500)), Is.False);
        }

        [Test]
        public void Zones_match_the_7_2_table_exactly()
        {
            var expected = new[]
            {
                new ZoneSpec("W", -1400, 0, 250, 6),
                new ZoneSpec("E", 1400, 0, 250, 6),
                new ZoneSpec("N", 0, 800, 250, 8),
                new ZoneSpec("S", 0, -800, 250, 8),
                new ZoneSpec("C", 0, 0, 300, 10),
            };
            Assert.That(Zones.Length, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(Zones[i].Id, Is.EqualTo(expected[i].Id));
                Assert.That(Zones[i].X, Is.EqualTo(expected[i].X));
                Assert.That(Zones[i].Z, Is.EqualTo(expected[i].Z));
                Assert.That(Zones[i].R, Is.EqualTo(expected[i].R));
                Assert.That(Zones[i].Income, Is.EqualTo(expected[i].Income));
            }
        }

        [Test]
        public void Extra_AA_battery_slots_keep_the_line_up_point_mirror_symmetric()
        {
            for (int i = 0; i < 3; i++)
            {
                var blue = AaSlot(0, i);
                var red = AaSlot(1, i);
                Assert.That(blue.X, Is.EqualTo(-red.X).Within(0.05));
                Assert.That(blue.Z, Is.EqualTo(-red.Z).Within(0.05));
            }
            Assert.That(AaSlot(0, 0), Is.EqualTo(new Vec2(300, -1800))); // matches AaPos[0]
        }

        [Test]
        public void Every_zone_and_build_slot_is_point_mirror_symmetric()
        {
            foreach (var z in Zones)
            {
                var mirror = System.Array.Find(Zones, o => o.Id == z.Id || (o.X == -z.X && o.Z == -z.Z));
                Assert.That(mirror, Is.Not.Null, $"no mirror zone for {z.Id}");
                Assert.That(mirror.Income, Is.EqualTo(z.Income));
            }
            foreach (var kind in new[] { "radarStation", "supplyDepot" })
            {
                var slots = StructureSlots(kind);
                // summed to dodge Exact-distinguishing ±0 on the axis-aligned slots
                Assert.That(slots[1].X + slots[0].X, Is.EqualTo(0), $"{kind} slot mirror x");
                Assert.That(slots[1].Z + slots[0].Z, Is.EqualTo(0), $"{kind} slot mirror z");
            }
        }

        [Test]
        public void Structure_stats_carry_2_2_costs_and_build_times()
        {
            Assert.That(StructureStatsOf(Kinds.AaBattery).Cost, Is.EqualTo(320));
            Assert.That(StructureStatsOf(Kinds.AaBattery).BuildSeconds, Is.EqualTo(25));
            Assert.That(StructureStatsOf(Kinds.RadarStation).Cost, Is.EqualTo(280));
            Assert.That(StructureStatsOf(Kinds.RadarStation).BuildSeconds, Is.EqualTo(20));
            Assert.That(StructureStatsOf(Kinds.SupplyDepot).Cost, Is.EqualTo(240));
            Assert.That(StructureStatsOf(Kinds.SupplyDepot).BuildSeconds, Is.EqualTo(20));
            Assert.That(StructureStatsOf(Kinds.Airfield).Cost, Is.EqualTo(0)); // pre-built
            Assert.That(StructureStatsOf(Kinds.Airfield).BuildSeconds, Is.EqualTo(0));
        }
    }
}
