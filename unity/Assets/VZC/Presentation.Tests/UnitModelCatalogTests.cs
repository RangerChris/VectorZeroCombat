// Unit-model catalog tests: every controllable airframe resolves to either a
// Resources model prefab path (imported asset, docs/assets.md) or the
// procedural VizKinds fallback. The catalog is the single mapping.

using NUnit.Framework;
using VZC.Presentation;
using static VZC.Sim.Kinds;

namespace VZC.Presentation.Tests
{
    public class UnitModelCatalogTests
    {
        [Test]
        public void All_buildable_kinds_have_a_catalog_entry()
        {
            foreach (var kind in new[] { Drone, Helicopter, FighterJet, EwJammer, Interceptor, Awacs, StealthBomber })
            {
                Assert.That(UnitModelCatalog.Has(kind), Is.True, kind);
            }
        }

        [Test]
        public void Kinds_with_imported_models_map_to_the_resources_glb()
        {
            Assert.That(UnitModelCatalog.ResourceOf(FighterJet), Is.EqualTo("Models/Aircraft/f16"));
            Assert.That(UnitModelCatalog.ResourceOf(Interceptor), Is.EqualTo("Models/Aircraft/f15"));
            Assert.That(UnitModelCatalog.ResourceOf(StealthBomber), Is.EqualTo("Models/Aircraft/f22"));
            Assert.That(UnitModelCatalog.ResourceOf(EwJammer), Is.EqualTo("Models/Aircraft/fa18"));
            Assert.That(UnitModelCatalog.ResourceOf(Awacs), Is.EqualTo("Models/Aircraft/a320"));
        }

        [Test]
        public void Drone_and_helicopter_use_the_procedural_fallback()
        {
            Assert.That(UnitModelCatalog.ResourceOf(Drone), Is.Null);
            Assert.That(UnitModelCatalog.ResourceOf(Helicopter), Is.Null);
            Assert.That(UnitModelCatalog.Has(Drone) && UnitModelCatalog.Has(Helicopter), Is.True);
        }

        [Test]
        public void Scales_put_jets_in_honest_meters()
        {
            // jets ~15-20 m length, the airliner-stand-in AWACS bigger than a fighter
            Assert.That(UnitModelCatalog.ScaleOf(FighterJet), Is.EqualTo(1.0).Within(0.7));
            Assert.That(UnitModelCatalog.ScaleOf(Awacs), Is.GreaterThan(UnitModelCatalog.ScaleOf(FighterJet)));
            foreach (var k in new[] { FighterJet, Interceptor, StealthBomber, EwJammer, Awacs })
            {
                Assert.That(UnitModelCatalog.ScaleOf(k), Is.InRange(0.2, 3.0), k);
            }
        }

        [Test]
        public void Unknown_kinds_fall_back_to_the_recipe()
        {
            Assert.That(UnitModelCatalog.Has("banana"), Is.False);
            Assert.That(UnitModelCatalog.ResourceOf("banana"), Is.Null);
        }
    }
}
