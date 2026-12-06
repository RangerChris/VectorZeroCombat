// Viz recipe tests: every kind has a silhouette, parts are sane, lanes match cruiseAlt.

using NUnit.Framework;
using VZC.Presentation;
using VZC.Sim;
using static VZC.Presentation.VizKinds;
using static VZC.Sim.Kinds;

namespace VZC.Presentation.Tests
{
    public class VizKindsTests
    {
        private static readonly string[] AllKinds =
        {
            Drone, FighterJet, Helicopter, StealthBomber, Interceptor, Awacs, EwJammer,
            Airfield, AaBattery, RadarStation, SupplyDepot,
        };

        [Test]
        public void Every_entity_kind_has_a_recipe([ValueSource(nameof(AllKinds))] string kind)
        {
            var r = Recipe(kind);
            Assert.That(r.Parts.Count, Is.GreaterThan(0), $"{kind} bare: no silhouette parts");
            foreach (var p in r.Parts)
            {
                Assert.That(p.Sx, Is.GreaterThan(0), $"{kind} part scale X");
                Assert.That(p.Sy, Is.GreaterThan(0), $"{kind} part scale Y");
                Assert.That(p.Sz, Is.GreaterThan(0), $"{kind} part scale Z");
            }
        }

        [Test]
        public void Lanes_match_the_cruise_alt_columns()
        {
            foreach (var kind in Airframes.All)
            {
                Assert.That(LaneOf(kind), Is.EqualTo(Airframes.Get(kind).CruiseAlt), $"{kind} lane");
            }
        }

        [Test]
        public void Airframes_point_down_the_flight_axis_structures_ride_the_ground()
        {
            // the fuselage of any jet is along X with a positive-length body; the airfield is flat
            var jetBody = Recipe(FighterJet).Parts[0];
            Assert.That(jetBody.Sx, Is.GreaterThan(jetBody.Sz), "flight axis is X");
            Assert.That(LaneOf(Airfield), Is.EqualTo(0));
        }

        [Test]
        public void Structures_spare_parts_carry_their_namesake()
        {
            Assert.That(Recipe(AaBattery).Parts.Count, Is.GreaterThanOrEqualTo(2), "turret + base");
            Assert.That(Recipe(RadarStation).Parts.Count, Is.GreaterThanOrEqualTo(2), "mast + panel");
            Assert.That(Recipe(Airfield).Parts.Count, Is.GreaterThanOrEqualTo(2), "pad + hangar");
        }
    }
}
