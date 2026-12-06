// Port of frontend/src/combat/airframes.test.ts (§2.1/§2.3 catalogue).

using System.Linq;
using NUnit.Framework;
using VZC.Sim;

namespace VZC.Sim.Tests
{
    public class AirframeTests
    {
        private static readonly string[] AllKinds =
        {
            Kinds.Drone, Kinds.FighterJet, Kinds.Helicopter, Kinds.StealthBomber,
        };

        [Test]
        public void Has_stats_for_every_airframe_kind([ValueSource(nameof(AllKinds))] string kind)
        {
            Assert.That(Airframes.Table[kind], Is.Not.Null, $"missing stats for {kind}");
        }

        [Test]
        public void GetAirframe_returns_the_matching_catalogue_entry()
        {
            Assert.That(Airframes.Get(Kinds.StealthBomber).Kind, Is.EqualTo(Kinds.StealthBomber));
        }

        [Test]
        public void Exposes_the_full_7_kind_roster()
        {
            Assert.That(Airframes.Table.Keys.OrderBy(k => k, System.StringComparer.Ordinal).ToArray(), Is.EqualTo(
                new[] { Kinds.Awacs, Kinds.Drone, Kinds.EwJammer, Kinds.FighterJet, Kinds.Helicopter, Kinds.Interceptor, Kinds.StealthBomber }));
        }

        // --- Phase 1 extensions (additive), docs/design/design.md §2.1/§2.3 ---

        [Test]
        public void Keeps_the_original_kinds_on_their_design_doc_cost_and_speed([ValueSource(nameof(AllKinds))] string kind)
        {
            var s = Airframes.Table[kind];
            var expectedCost = kind switch
            {
                Kinds.Drone => 140.0,
                Kinds.FighterJet => 260.0,
                Kinds.Helicopter => 220.0,
                _ => 520.0, // stealthBomber
            };
            var expectedSpeed = kind switch
            {
                Kinds.Drone => 55.0,
                Kinds.FighterJet => 110.0,
                Kinds.Helicopter => 45.0,
                _ => 80.0, // stealthBomber
            };
            Assert.That(s.Cost, Is.EqualTo(expectedCost));
            Assert.That(s.MaxSpeed, Is.EqualTo(expectedSpeed));
        }

        [Test]
        public void Carries_the_2_1_stat_columns_for_every_kind()
        {
            var kinds = new[]
            {
                new { Kind = Kinds.Drone, BuildSeconds = 24.0, Hp = 20.0, TurnRate = 240.0, WeaponDps = 5.0, WeaponRange = 300.0, Sight = 350.0, Radar = 0.0, CruiseAlt = 250.0 },
                new { Kind = Kinds.FighterJet, BuildSeconds = 30.0, Hp = 130.0, TurnRate = 90.0, WeaponDps = 30.0, WeaponRange = 450.0, Sight = 600.0, Radar = 900.0, CruiseAlt = 450.0 },
                new { Kind = Kinds.Helicopter, BuildSeconds = 26.0, Hp = 110.0, TurnRate = 120.0, WeaponDps = 20.0, WeaponRange = 400.0, Sight = 500.0, Radar = 0.0, CruiseAlt = 120.0 },
                new { Kind = Kinds.StealthBomber, BuildSeconds = 60.0, Hp = 90.0, TurnRate = 45.0, WeaponDps = 6.0, WeaponRange = 250.0, Sight = 600.0, Radar = 0.0, CruiseAlt = 500.0 },
                new { Kind = Kinds.Interceptor, BuildSeconds = 34.0, Hp = 120.0, TurnRate = 90.0, WeaponDps = 22.0, WeaponRange = 950.0, Sight = 600.0, Radar = 1000.0, CruiseAlt = 550.0 },
                new { Kind = Kinds.Awacs, BuildSeconds = 48.0, Hp = 160.0, TurnRate = 45.0, WeaponDps = 0.0, WeaponRange = 0.0, Sight = 800.0, Radar = 2600.0, CruiseAlt = 900.0 },
                new { Kind = Kinds.EwJammer, BuildSeconds = 32.0, Hp = 60.0, TurnRate = 240.0, WeaponDps = 0.0, WeaponRange = 0.0, Sight = 400.0, Radar = 600.0, CruiseAlt = 250.0 },
            };
            foreach (var e in kinds)
            {
                var s = Airframes.Table[e.Kind];
                Assert.That(s.BuildSeconds, Is.EqualTo(e.BuildSeconds), $"stat mismatch for {e.Kind}");
                Assert.That(s.Hp, Is.EqualTo(e.Hp));
                Assert.That(s.TurnRate, Is.EqualTo(e.TurnRate));
                Assert.That(s.WeaponDps, Is.EqualTo(e.WeaponDps));
                Assert.That(s.WeaponRange, Is.EqualTo(e.WeaponRange));
                Assert.That(s.Sight, Is.EqualTo(e.Sight));
                Assert.That(s.Radar, Is.EqualTo(e.Radar));
                Assert.That(s.CruiseAlt, Is.EqualTo(e.CruiseAlt));
            }
        }

        [Test]
        public void Has_positive_finite_numbers_everywhere_unarmed_types_carry_no_weapon()
        {
            foreach (var kind in Airframes.All)
            {
                var s = Airframes.Table[kind];
                foreach (var num in new[] { s.Cost, s.Hp, s.MaxSpeed, s.Acceleration, s.TurnRate, s.Sight })
                {
                    Assert.That(num, Is.GreaterThan(0), $"{kind}.{num}");
                    Assert.That(double.IsInfinity(num) || double.IsNaN(num), Is.False, $"{kind} finite");
                }
                Assert.That(s.CruiseAlt, Is.GreaterThanOrEqualTo(0));
                var unarmed = kind == Kinds.Awacs || kind == Kinds.EwJammer;
                Assert.That(s.WeaponDps, unarmed ? Is.EqualTo(0) : Is.GreaterThan(0));
            }
        }

        [Test]
        public void Interceptor_has_the_longest_weapon_range_among_airframes()
        {
            var range = Airframes.Table[Kinds.Interceptor].WeaponRange;
            foreach (var kind in Airframes.All)
            {
                if (kind == Kinds.Awacs || kind == Kinds.EwJammer) continue;
                Assert.That(range, Is.GreaterThanOrEqualTo(Airframes.Table[kind].WeaponRange));
            }
        }
    }
}
