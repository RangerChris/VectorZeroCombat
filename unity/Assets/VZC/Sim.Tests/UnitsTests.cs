// Port of frontend/src/combat/units.test.ts (§4.3).

using System.Collections.Generic;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class UnitsTests
    {
        private static MatchState FreshMatch() => CreateMatch(new uint[] { 11, 22, 33, 44 });

        private static Entity FirstKind(MatchState s, int owner, string kind)
        {
            var ids = new List<int>(s.Entities.Keys);
            ids.Sort();
            foreach (var id in ids)
            {
                var e = s.Entities[id];
                if (e.Owner == owner && e.Kind == kind) return e;
            }
            throw new System.InvalidOperationException($"no {kind} owned by {owner}");
        }

        [Test]
        public void Spawns_with_ascending_ids_and_sane_defaults()
        {
            var s = FreshMatch();
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            var g = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(10, 0) });
            Assert.That(g.Id, Is.GreaterThan(f.Id));
            Assert.That(f.Hp, Is.EqualTo(130));
            Assert.That(f.OrderState, Is.EqualTo("IDLE"));
            Assert.That(f.OrderQueue, Is.Empty);

            var sq = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(0, 0) });
            Assert.That(sq.AliveCount, Is.EqualTo(12));
            Assert.That(sq.Hp, Is.EqualTo(20)); // per-slot HP
            Assert.That(sq.Formation, Is.EqualTo(Wedge));

            var aa = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = AaBattery, Pos = new Vec2(0, 0) });
            Assert.That(aa.Hp, Is.EqualTo(260));
        }

        [Test]
        public void Kills_single_airframes_at_0_HP_and_overkill_damage_is_wasted()
        {
            var s = FreshMatch();
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            Assert.That(ApplyDamage(s, f, 500, 1), Is.True); // overkill: 500 into 130, remainder lost
            Assert.That(Alive(f), Is.False);
            PruneDead(s);
            Assert.That(s.Entities.ContainsKey(f.Id), Is.False);
            Assert.That(s.Events.Exists(ev => ev.Type == "entityDestroyed" && ev.Id == f.Id), Is.True);
        }

        [Test]
        public void Squadrons_take_damage_via_carryDamage_without_drift()
        {
            var s = FreshMatch();
            var sq = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(0, 0) });
            // 45 damage = 2 drones dead, 5 carried
            Assert.That(ApplyDamage(s, sq, 45, 1), Is.False);
            Assert.That(sq.AliveCount, Is.EqualTo(10));
            Assert.That(sq.CarryDamage ?? 0, Is.EqualTo(5).Within(1e-9));
            // 5 carried + 15 = exactly one more drone, no residue
            Assert.That(ApplyDamage(s, sq, 15, 1), Is.False);
            Assert.That(sq.AliveCount, Is.EqualTo(9));
            Assert.That(sq.CarryDamage ?? 0, Is.EqualTo(0).Within(1e-9));
            // annihilation
            Assert.That(ApplyDamage(s, sq, 400, 1), Is.True);
            PruneDead(s);
            Assert.That(s.Entities.ContainsKey(sq.Id), Is.False);
        }

        [Test]
        public void Exposes_the_right_weapons_per_kind()
        {
            var s = FreshMatch();
            var aaWeapon = WeaponOf(FirstKind(s, 0, AaBattery));
            Assert.That(aaWeapon.HasValue, Is.True);
            Assert.That(aaWeapon.Value.Dps, Is.EqualTo(34));
            Assert.That(aaWeapon.Value.Range, Is.EqualTo(750));
            Assert.That(WeaponOf(FirstKind(s, 0, Airfield)), Is.Null);
            Assert.That(WeaponOf(FirstKind(s, 0, Awacs)), Is.Null);
            var jetWeapon = WeaponOf(FirstKind(s, 0, FighterJet));
            Assert.That(jetWeapon.HasValue, Is.True);
            Assert.That(jetWeapon.Value.Dps, Is.EqualTo(30));
            Assert.That(jetWeapon.Value.Range, Is.EqualTo(450));
            // structures never inherit airframe movement
            Assert.That(FirstKind(s, 0, Airfield).Speed, Is.EqualTo(0));
        }
    }
}
