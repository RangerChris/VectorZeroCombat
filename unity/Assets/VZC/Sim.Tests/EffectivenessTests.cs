// Port of frontend/src/combat/effectiveness.test.ts (§3 damage matrix).

using System;
using System.Collections.Generic;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Effectiveness;
using static VZC.Sim.Kinds;
using static VZC.Sim.TargetClasses;
using static VZC.Sim.World;

namespace VZC.Sim.Tests
{
    public class EffectivenessTests
    {
        private static readonly string[] Classes =
        {
            Light, Fighter, Heli, Stealth, Itc, Support, Struct,
        };

        [Test]
        public void Classifies_every_entity_kind()
        {
            Assert.That(TargetClassOf(Drone), Is.EqualTo(Light));
            Assert.That(TargetClassOf(EwJammer), Is.EqualTo(Light));
            Assert.That(TargetClassOf(FighterJet), Is.EqualTo(Fighter));
            Assert.That(TargetClassOf(Helicopter), Is.EqualTo(Heli));
            Assert.That(TargetClassOf(StealthBomber), Is.EqualTo(Stealth));
            Assert.That(TargetClassOf(Interceptor), Is.EqualTo(Itc));
            Assert.That(TargetClassOf(Awacs), Is.EqualTo(Support));
            Assert.That(TargetClassOf(Airfield), Is.EqualTo(Struct));
            Assert.That(TargetClassOf(AaBattery), Is.EqualTo(Struct));
            Assert.That(TargetClassOf(RadarStation), Is.EqualTo(Struct));
            Assert.That(TargetClassOf(SupplyDepot), Is.EqualTo(Struct));
        }

        [Test]
        public void Is_total_for_every_armed_row_target_class_and_inside_the_sanity_bounds()
        {
            foreach (var attacker in WeaponRows)
            {
                foreach (var cls in Classes)
                {
                    var d = Damage(attacker, cls);
                    Assert.That(double.IsFinite(d), Is.True, $"{attacker} vs {cls}");
                    if (attacker == AaBattery && cls == Struct)
                    {
                        Assert.That(d, Is.EqualTo(0)); // §3: AA never shoots structures
                    }
                    else
                    {
                        Assert.That(d, Is.GreaterThan(0), $"{attacker} vs {cls}");
                        var mult = d / BaseDps[attacker];
                        Assert.That(mult, Is.GreaterThanOrEqualTo(0.2), $"{attacker} vs {cls}");
                        Assert.That(mult, Is.LessThanOrEqualTo(2.5), $"{attacker} vs {cls}");
                    }
                }
            }
        }

        [Test]
        public void Unarmed_support_types_cannot_deal_damage_at_all()
        {
            Assert.That(Damage(Awacs, Fighter), Is.EqualTo(0));
            Assert.That(Damage(EwJammer, Light), Is.EqualTo(0));
        }

        [Test]
        public void Agrees_with_the_catalogue_DPS_columns()
        {
            foreach (var kind in Airframes.All)
            {
                var dps = Airframes.Get(kind).WeaponDps;
                if (dps > 0) Assert.That(BaseDps[kind], Is.EqualTo(dps), $"row for {kind}");
            }
            Assert.That(BaseDps[AaBattery], Is.EqualTo(StructureStatsOf(AaBattery).WeaponDps));
        }

        [Test]
        public void Holds_the_counterplay_triangle_numerically()
        {
            // fighter shreds a 12-drone squadron in ~5 s: 30 × 1.6 × 5 = 240 = 12 × 20 HP
            Assert.That(Damage(FighterJet, Light), Is.EqualTo(48));
            Assert.That(Damage(FighterJet, Light) * 5, Is.EqualTo(12 * 20));
            // interceptor kills a 110 HP helicopter in ~2.3–2.5 s
            Assert.That(Damage(Interceptor, Heli), Is.EqualTo(48.4).Within(1e-9));
            Assert.That(Damage(Interceptor, Heli) * 2.5, Is.GreaterThan(110));
            // interceptors lose the straight fighter fight
            Assert.That(Damage(Interceptor, Fighter), Is.LessThan(Damage(FighterJet, Fighter) / 2));
            // drones are the best non-bomber structure damage; the bomber tail gun is near-useless into armor
            Assert.That(Multiplier(Drone, Struct), Is.EqualTo(1.4));
            Assert.That(Damage(StealthBomber, Struct), Is.EqualTo(6 * 0.2));
            // AA is roughly even vs jets but shreds lights/helis
            Assert.That(Multiplier(AaBattery, Fighter), Is.EqualTo(1.0));
            Assert.That(Multiplier(AaBattery, Light), Is.EqualTo(1.9));
            Assert.That(Multiplier(AaBattery, Stealth), Is.EqualTo(1.3));
        }

        [Test]
        public void Bomb_damage_uses_the_3_bomb_row()
        {
            Assert.That(BombDamage(Struct), Is.EqualTo(380 * 2.0));
            Assert.That(BombDamage(Stealth), Is.EqualTo(0)); // a blast never reaches its own launcher
            Assert.That(BombDamage(Support), Is.EqualTo(380 * 1.6));
        }
    }
}
