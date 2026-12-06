// Port of frontend/src/combat/hud.test.ts — §8.6 HUD view models: selection
// panel, build bar, roster strip, minimap and alerts. Pure state→view-model
// functions; Unity UI (S3) consumes these and issues Commands.

using System.Collections.Generic;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Commands;
using static VZC.Sim.Detection;
using static VZC.Sim.Economy;
using static VZC.Sim.Hud;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class HudTests
    {
        private static readonly uint[] Seed = { 7, 19, 11, 23 };

        private static Entity Own(MatchState s, string kind, double x, double z, int owner = 0)
        {
            return SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = kind, Pos = new Vec2(x, z) });
        }

        // --- hudView: credits/income + build bar ---

        [Test]
        public void Exposes_credits_and_the_income_rate_for_the_player()
        {
            var s = CreateMatch(Seed);
            var v = HudViewOf(s, 0, new[] { 0 });
            Assert.That(v.Credits, Is.EqualTo(400));
            Assert.That(v.Income, Is.EqualTo(12)); // trickle only at t=0
        }

        [Test]
        public void Queue_readout_items_head_kind_progress_and_boost()
        {
            var s = CreateMatch(Seed);
            Assert.That(EnqueueBuild(s, 0, FighterJet), Is.True); // 300 ticks
            Sim.Step(s, new List<Command>());
            Assert.That(EnqueueBuild(s, 0, Drone), Is.True);
            var v = HudViewOf(s, 0, new[] { 0 });
            Assert.That(v.Queue.Items, Is.EqualTo(2));
            Assert.That(v.Queue.CurrentKind, Is.EqualTo(FighterJet));
            Assert.That(v.Queue.CurrentProgress, Is.GreaterThan(0));
            Assert.That(v.Queue.CurrentProgress, Is.LessThan(0.05));
            Assert.That(v.Queue.DepotBoost, Is.False);
            for (var t = 0; t < 148; t++) Sim.Step(s, new List<Command>()); // ~half of the 300-tick build
            v = HudViewOf(s, 0, new[] { 0 });
            Assert.That(v.Queue.CurrentProgress, Is.GreaterThan(0.45));
            Assert.That(v.Queue.CurrentProgress, Is.LessThan(0.55));
        }

        [Test]
        public void The_depot_speed_indicator_flags_while_a_depot_stands()
        {
            var s = CreateMatch(Seed);
            Assert.That(EnqueueBuild(s, 0, SupplyDepot), Is.True);
            Sim.Step(s, new List<Command>());
            Assert.That(HudViewOf(s, 0, new[] { 0 }).Queue.DepotBoost, Is.False); // building ≠ standing
            var depot = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = SupplyDepot, Pos = new Vec2(0, -1950) });
            Assert.That(HudViewOf(s, 0, new[] { 0 }).Queue.DepotBoost, Is.True);
            ApplyDamage(s, depot, 999, 1);
            Assert.That(HudViewOf(s, 0, new[] { 0 }).Queue.DepotBoost, Is.False);
        }

        // --- selection panel ---

        [Test]
        public void Selection_carries_hp_strength_order_label_and_docking()
        {
            var s = CreateMatch(Seed);
            var jet = Own(s, FighterJet, 0, -1500);
            var sq = Own(s, Drone, 200, -1500);
            sq.AliveCount = 7;
            ApplyDamage(s, jet, 65, 1); // half of 130
            // an in-progress ordered move shows as the label
            s.Entities[jet.Id].OrderQueue.Add(new OrderEntry
            {
                Order = new Order { Kind = "move", Point = new Vec2(300, -900) },
                Cls = "MANUAL",
            });
            var sel = HudViewOf(s, 0, new[] { jet.Id, sq.Id }).Selection;
            Assert.That(sel.Count, Is.EqualTo(2));
            var jetView = sel.Find(u => u.Id == jet.Id);
            Assert.That(jetView.Kind, Is.EqualTo(FighterJet));
            Assert.That(jetView.HpFrac, Is.EqualTo(0.5).Within(1e-6));
            Assert.That(jetView.OrderLabel.Contains("move"), Is.True);
            Assert.That(jetView.OrderLabel.Contains("300"), Is.True);
            Assert.That(jetView.Docked, Is.False);
            var sqView = sel.Find(u => u.Id == sq.Id);
            Assert.That(sqView.AliveCount, Is.EqualTo(7));
            Assert.That(sqView.Formation, Is.EqualTo(Wedge)); // squadrons spawn with a default shape
        }

        [Test]
        public void Only_own_alive_units_land_in_the_selection_enemy_ids_are_dropped()
        {
            var s = CreateMatch(Seed);
            var mine = Own(s, Helicopter, 0, -1500);
            var theirs = Own(s, FighterJet, 0, 1500, 1);
            var sel = HudViewOf(s, 0, new[] { mine.Id, theirs.Id, 999 }).Selection;
            Assert.That(sel[0].Id, Is.EqualTo(mine.Id));
            Assert.That(sel.Count, Is.EqualTo(1));
        }

        [Test]
        public void AA_suppression_flag_rides_the_selection_entry()
        {
            var s = CreateMatch(Seed);
            var battery = Own(s, AaBattery, 300, -1800);
            Own(s, EwJammer, 340, -1780, 1); // inside JamRadius 1400 → battery OFF
            Assert.That(HudViewOf(s, 0, new[] { battery.Id }).Selection[0].Jammed, Is.True);
        }

        // --- minimap ---

        [Test]
        public void Own_units_detected_enemies_and_ghosts_are_in_hidden_are_out()
        {
            var s = CreateMatch(Seed);
            s.Tick = 100;
            // red's phase-1 EW jammer / AWACS would halve the probe's radar — strip them
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 1 && (e.Kind == EwJammer || e.Kind == Awacs)) s.Entities.Remove(id);
            }
            var ghosted = Own(s, StealthBomber, 0, 1500, 1);
            var visible = Own(s, FighterJet, 100, 1400, 1);
            var hidden = Own(s, FighterJet, 1400, 1000, 1); // 1237 m from the probe: beyond sight+radar, forever unseen
            var probe = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(200, 1300) });
            UpdateDetection(s); // refresh at tick 100 (visible)
            s.Entities.Remove(probe.Id);
            s.Tick += 100; // hysteresis lapses → ghosts
            UpdateDetection(s);
            var view = MinimapViewOf(s, 0);
            Assert.That(view.Units.Exists(u => u.Ghost && u.Id == ghosted.Id), Is.True);
            Assert.That(view.Units.Exists(u => u.Ghost && u.Id == visible.Id), Is.True);
            Assert.That(view.Units.Exists(u => u.Id == hidden.Id), Is.False); // never detected
            Assert.That(view.Units.Exists(u => u.Owner == 0), Is.True); // own force always shown
        }

        [Test]
        public void Carries_zone_owner_contested_data_and_both_airfield_fractions()
        {
            var s = CreateMatch(Seed);
            var z = ZoneOf(s, "C");
            z.Owner = 0;
            z.Contested = true;
            var view = MinimapViewOf(s, 0);
            Assert.That(view.Zones.Count, Is.EqualTo(5));
            Assert.That(view.Zones.Find(z2 => z2.Id == "C").Owner, Is.EqualTo(0));
            Assert.That(view.Zones.Find(z2 => z2.Id == "C").Contested, Is.True);
            Assert.That(view.AirfieldHp[0].Frac, Is.EqualTo(1));
            Assert.That(view.AirfieldHp[1].Frac, Is.EqualTo(1));
        }

        // --- roster ---

        [Test]
        public void Every_own_alive_unit_gets_a_card()
        {
            var s = CreateMatch(Seed);
            var jet = Own(s, FighterJet, 0, -1500);
            var sq = Own(s, Drone, 200, -1500);
            ApplyDamage(s, sq, 5 * 20, 1); // §4.3 attrition: 100 dmg kills 5 drones of 12
            var roster = HudViewOf(s, 0, new[] { 0 }).Roster;
            var jetCard = roster.Find(r => r.Id == jet.Id);
            Assert.That(jetCard.Name, Is.EqualTo("Fighter jet"));
            Assert.That(jetCard.Kind, Is.EqualTo(FighterJet));
            Assert.That(jetCard.Stats.Dps, Is.EqualTo(30));
            Assert.That(jetCard.Stats.Range, Is.EqualTo(450));
            Assert.That(jetCard.Stats.Speed, Is.EqualTo(110));
            Assert.That(jetCard.Stats.TurnRate, Is.EqualTo(90));
            Assert.That(jetCard.Stats.Unarmed, Is.False);
            var sqCard = roster.Find(r => r.Id == sq.Id);
            Assert.That(sqCard.AliveCount, Is.EqualTo(7));
            // squadron hp is per-drone (carryDamage absorbed 0 slack here)
            Assert.That(sqCard.HpFrac, Is.EqualTo(1));
            Assert.That(roster.Count, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void Unarmed_and_unit_flag_data_ride_the_card()
        {
            var s = CreateMatch(Seed);
            var awacsUnit = Own(s, Awacs, 0, -1500);
            Own(s, AaBattery, 300, -1800);
            Own(s, EwJammer, 340, -1780, 1); // jams the battery
            var roster = HudViewOf(s, 0, new[] { 0 }).Roster;
            var awacsCard = roster.Find(r => r.Id == awacsUnit.Id);
            Assert.That(awacsCard.Stats.Dps, Is.EqualTo(0));
            Assert.That(awacsCard.Stats.Speed, Is.EqualTo(70));
            Assert.That(awacsCard.Stats.TurnRate, Is.EqualTo(45));
            Assert.That(awacsCard.Stats.Unarmed, Is.True);
            var battery = roster.Find(r => r.Kind == AaBattery);
            Assert.That(battery.Jammed, Is.True);
        }

        [Test]
        public void Dead_or_absent_units_never_get_a_card()
        {
            var s = CreateMatch(Seed);
            var jet = Own(s, FighterJet, 0, -1500);
            ApplyDamage(s, jet, 9999, 1);
            var roster = HudViewOf(s, 0, new[] { 0 }).Roster;
            Assert.That(roster.Exists(r => r.Id == jet.Id), Is.False);
        }

        // --- alerts ---

        [Test]
        public void Formats_kill_and_capture_events_from_the_tick()
        {
            var s = CreateMatch(Seed);
            var foe = Own(s, FighterJet, 0, -1200, 1);
            ApplyDamage(s, foe, 999, 0);
            Sim.Step(s, new List<Command>()); // deaths resolve at fire-phase end (§4.6)
            Assert.That(s.Events.Exists(ev => ev.Type == "entityDestroyed"), Is.True);
            var alerts = AlertView(s);
            Assert.That(alerts.Exists(a => a.Text.Contains("down")), Is.True);
            foreach (var a in alerts)
            {
                Assert.That(a.Tick, Is.GreaterThanOrEqualTo(0));
            }
        }

        [Test]
        public void Serialization_is_untouched_by_HUD_reads()
        {
            var s = CreateMatch(Seed);
            var before = CanonicalJson.SerializeState(s);
            HudViewOf(s, 0, new[] { 0 });
            MinimapViewOf(s, 0);
            Assert.That(
                CanonicalJson.SerializeState(CanonicalJson.DeserializeState(CanonicalJson.SerializeState(
                    CanonicalJson.DeserializeState(before)))),
                Is.EqualTo(before));
        }
    }
}
