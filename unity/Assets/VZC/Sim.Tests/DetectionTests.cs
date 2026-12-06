// Port of frontend/src/combat/detection.test.ts — §5 detection & fog-of-war:
// range/signature boundaries, cloud mods, jamming, AWACS aura + LOS wiring,
// ghost hysteresis, per-player filtered view.
// Note: the AA-suppression fire test and the two serialization round-trip tests
// are deferred (fire-phase gating pins in the sim port, round-trips in the
// serializer port); the suppression gate itself is pinned directly here.

using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Detection;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class DetectionTests
    {
        private static readonly uint[] Seed = { 3, 1, 4, 1 };

        private static Entity Jet(MatchState s, int owner, double x, double z)
        {
            return SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = FighterJet, Pos = new Vec2(x, z) });
        }

        // --- §5.1/§5.2 range & signature ---

        [Test]
        public void A_radar_emitter_spots_past_its_sight_boundary_at_exactly_the_radar_range()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(0, -350) }); // radar 1000, sight 600
            var target = Jet(s, 1, 1000, -350);
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Visible));
            target.Pos = new Vec2(1000.5, -350); // 0.5 past the gate
            s.Tick += 100; // lapse the earlier refresh
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Ghost));
        }

        [Test]
        public void Stealth_bomber_baseline_signature_0_3_gate_at_0_3_radar()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(0, -350) }); // 1000 × 0.3 = 300
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = StealthBomber, Pos = new Vec2(300, -350) });
            UpdateDetection(s);
            Assert.That(VisibilityOf(bomber, 0, s.Tick), Is.EqualTo(Visible));
            bomber.Pos = new Vec2(300.5, -350);
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(bomber, 0, s.Tick), Is.EqualTo(Ghost));
        }

        [Test]
        public void Stealth_0_6_while_within_15_s_of_firing()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(0, -350) }); // 1000 × 0.6 = 600
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = StealthBomber, Pos = new Vec2(600, -350) });
            UpdateDetection(s);
            Assert.That(VisibilityOf(bomber, 0, s.Tick), Is.EqualTo(Hidden)); // baseline 0.3 hides it at 600
            s.Tick += 100;
            bomber.ExposedUntilTick = s.Tick + 10; // "within 15 s of firing", relative to the lapsed tick
            UpdateDetection(s);
            Assert.That(VisibilityOf(bomber, 0, s.Tick), Is.EqualTo(Visible));
            bomber.Pos = new Vec2(600.5, -350);
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(bomber, 0, s.Tick), Is.EqualTo(Ghost));
        }

        [Test]
        public void Cloud_target_inside_0_5_boundary_450_of_a_900_fighter_radar()
        {
            var s = Arena(Seed);
            // detector at (-1750, -350) is 650 from cloud C1 — outside; target rides at 450
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(-1750, -350) });
            var target = Jet(s, 1, -1300, -350); // exactly inside C1 and exactly 450 away
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Visible));
            target.Pos = new Vec2(-1299.5, -350);
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Ghost));
        }

        [Test]
        public void Cloud_detector_inside_0_75_boundary_675()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(-1100, -350) }); // C1 center
            var target = Jet(s, 1, -425, -350); // 675 away, outside every cloud
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Visible));
            target.Pos = new Vec2(-424.5, -350);
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Ghost));
        }

        [Test]
        public void Clouds_stack_to_0_375_when_both_ends_sit_in_clouds()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(-1100, -350) }); // C1
            var target = Jet(s, 1, 0, 0); // C3 center: d ≈ 1154.3
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Hidden)); // 2400 × 0.75 × 0.5 = 900 < 1154.3
            target.Pos = new Vec2(0, -280.5); // outside C3 (280.5 > 280); d ≈ 1102
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Visible)); // 2400 × 0.75 = 1800
            // target-only reading: station parked outside every cloud, target in C3
            var s2 = Arena(Seed);
            SpawnEntity(s2, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(-1100, -700) }); // 350 from C1: outside
            var far = Jet(s2, 1, 0, 0); // d ≈ 1303.8
            UpdateDetection(s2);
            Assert.That(VisibilityOf(far, 0, s2.Tick), Is.EqualTo(Hidden)); // 2400 × 0.5 = 1200 < 1303.8
        }

        [Test]
        public void Squadron_signature_scales_with_aliveCount()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) }); // radar 2400
            var sq = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = Drone, Pos = new Vec2(1500, -350) });
            sq.AliveCount = 3; // 2400 × 0.625 = 1500
            UpdateDetection(s);
            Assert.That(VisibilityOf(sq, 0, s.Tick), Is.EqualTo(Visible));
            sq.Pos = new Vec2(1500.5, -350);
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(sq, 0, s.Tick), Is.EqualTo(Ghost));
            sq.Pos = new Vec2(1500, -350);
            sq.AliveCount = 12; // fresh squadron: sig 1.0
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(sq, 0, s.Tick), Is.EqualTo(Visible));
        }

        // --- §5.4 jamming (the fire-phase use of the gate pins in the sim port) ---

        [Test]
        public void The_suppression_gate_turns_an_AA_battery_off_inside_1400()
        {
            var s = Arena(Seed);
            var battery = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = AaBattery, Pos = new Vec2(0, -350) });
            var jam = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = EwJammer, Pos = new Vec2(1399.9, -350) });
            Assert.That(IsAaSuppressed(s, battery), Is.True);
            jam.Pos = new Vec2(1400.1, -350); // just outside the jam circle
            Assert.That(IsAaSuppressed(s, battery), Is.False);
        }

        [Test]
        public void A_jammer_halves_an_enemy_radar_emitter_to_1200()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = RadarStation, Pos = new Vec2(0, -350) });
            var jam = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = EwJammer, Pos = new Vec2(700, -350) });
            var target = Jet(s, 0, 1250, -350);
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 1, s.Tick), Is.EqualTo(Hidden)); // 2400 × 0.5 = 1200 < 1250
            s.Entities.Remove(jam.Id);
            s.Tick += 100;
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 1, s.Tick), Is.EqualTo(Visible)); // full 2400 back
        }

        [Test]
        public void The_AWACS_radar_is_jam_hardened_2600_holds_inside_a_jam_circle()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = Awacs, Pos = new Vec2(0, -350) });
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = EwJammer, Pos = new Vec2(1300, -350) }); // inside 1400
            var target = Jet(s, 0, 2600, -350); // exactly the hardened range
            UpdateDetection(s);
            Assert.That(VisibilityOf(target, 1, s.Tick), Is.EqualTo(Visible));
        }

        // --- §5.7 AWACS aura ---

        [Test]
        public void Aura_grants_radar_plus_500_within_1500_boundary_exact()
        {
            var s = Arena(Seed);
            var drone = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(0, -350) }); // sight 350, radar 0
            var awacs = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Awacs, Pos = new Vec2(1000, -350) });
            var target = Jet(s, 1, 500, -350);
            // the AWACS' own 2600 radar shadows any full-scene assertion, so the aura
            // boundary is pinned at the detector–target gate level (§5.7: radar + 500)
            Assert.That(DetectRange(s, drone, target, s.Tick), Is.EqualTo(500).Within(1e-9));
            awacs.Pos = new Vec2(1500, -350); // exactly 1500 from the drone: aura still on
            Assert.That(DetectRange(s, drone, target, s.Tick), Is.EqualTo(500).Within(1e-9));
            awacs.Pos = new Vec2(1500.5, -350); // outside the aura radius
            Assert.That(DetectRange(s, drone, target, s.Tick), Is.EqualTo(350).Within(1e-9));
        }

        [Test]
        public void Auras_never_stack_two_AWACS_in_radius_still_grant_only_500()
        {
            var s = Arena(Seed);
            var drone = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(0, -350) });
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Awacs, Pos = new Vec2(1000, -350) });
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Awacs, Pos = new Vec2(1400, -350) });
            var target = Jet(s, 1, 500, -350);
            Assert.That(DetectRange(s, drone, target, s.Tick), Is.EqualTo(500).Within(1e-9));
        }

        // --- §5.2 LOS wiring ---

        [Test]
        public void Terrain_blocks_detection_of_a_cruising_jet_but_not_two_over_flying_AWACS()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Awacs, Pos = new Vec2(-900, 0) });
            var jet1 = Jet(s, 1, -850, 1700); // cruise 450: segment crosses T1
            var awacs1 = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = Awacs, Pos = new Vec2(-850, 1700) }); // cruise 900: over-flies
            UpdateDetection(s);
            Assert.That(VisibilityOf(jet1, 0, s.Tick), Is.EqualTo(Hidden));
            Assert.That(VisibilityOf(awacs1, 0, s.Tick), Is.EqualTo(Visible));
        }

        // --- §5.6 ghost hysteresis ---

        [Test]
        public void Detection_persists_exactly_5_s_past_the_last_sighting_then_becomes_a_ghost()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) }); // 2400
            var target = Jet(s, 1, 2400, -350);
            RunDet(s, 1);
            Assert.That(DetectionHystTicks, Is.EqualTo(50));
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Visible)); // sighted at tick 0, live at tick 1
            target.Pos = new Vec2(3000, -500); // out of range forever after
            for (var t = 2; t <= 50; t++)
            {
                RunDet(s, 1);
                Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Visible));
            }
            // exactly 5 s = tick 50; tick 51 is the first ghost tick
            RunDet(s, 1);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Ghost));
            Assert.That(VisibilityOf(target, 0, 50), Is.EqualTo(Visible)); // the 5 s boundary itself
        }

        [Test]
        public void A_ghost_carries_last_known_position_and_heading_never_live_state()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) });
            var target = Jet(s, 1, 2400, -350);
            target.Heading = 1.25;
            UpdateDetection(s);
            target.Pos = new Vec2(3000, 0); // slip away
            target.Heading = 2.5;
            s.Tick += 100; // lapse the hysteresis
            UpdateDetection(s); // out of range: nothing refreshes
            Assert.That(IsDetected(target, 0, s.Tick), Is.False);
            Assert.That(VisibilityOf(target, 0, s.Tick), Is.EqualTo(Ghost));
            // the ghost still exists for the view with the last-seen snapshot
            var view = VisibleStateFor(s, 0);
            var ghost = view.Entities.Find(e => e.Id == target.Id);
            Assert.That(ghost.Visibility, Is.EqualTo(Ghost));
            Assert.That(ghost.Pos.X, Is.EqualTo(2400));
            Assert.That(ghost.Pos.Z, Is.EqualTo(-350));
            Assert.That(ghost.Heading, Is.EqualTo(1.25));
        }

        [Test]
        public void A_discovered_structure_leaves_a_60_s_wreck_an_undiscovered_one_leaves_nothing()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) });
            var aa = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = AaBattery, Pos = new Vec2(1000, -350) });
            UpdateDetection(s);
            ApplyDamage(s, aa, 999, 1);
            RunDet(s, 1);
            Assert.That(Alive(aa), Is.False);
            Assert.That(s.Wrecks.Exists(w => w.Id == aa.Id && w.SeenBy[0]), Is.True);
            Assert.That(VisibleStateFor(s, 0).Wrecks.Exists(w => w.Id == aa.Id), Is.True);
            Assert.That(VisibleStateFor(s, 1).Wrecks.Exists(w => w.Id == aa.Id), Is.True); // the owner mourns its own
            RunDet(s, 600);
            Assert.That(s.Wrecks.Count, Is.EqualTo(0)); // 60 s expiry
            Assert.That(VisibleStateFor(s, 0).Wrecks.Count, Is.EqualTo(0));

            var s2 = Arena(Seed);
            var quiet = SpawnEntity(s2, new SpawnOptions { Owner = 1, Kind = AaBattery, Pos = new Vec2(5000, 0) }); // never seen by player 0
            ApplyDamage(s2, quiet, 999, 1);
            RunDet(s2, 1);
            // the record exists for its owner (§5.6: the owner mourns its own loss) but
            // stays invisible in player 0's never-detecting view
            var wreck = s2.Wrecks.Find(w => w.Id == quiet.Id);
            Assert.That(wreck.SeenBy[0], Is.False);
            Assert.That(wreck.SeenBy[1], Is.True);
            Assert.That(VisibleStateFor(s2, 0).Wrecks.Count, Is.EqualTo(0));
        }

        // --- §11.2 filtered view ---

        [Test]
        public void Own_units_always_visible_undetected_enemies_omitted()
        {
            var s = Arena(Seed);
            var own = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 0) });
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, 1000) });
            var seen = Jet(s, 1, 1500, 1000); // station radar 2400 ≥ 1500
            var unseen = Jet(s, 1, 2900, 1000); // 2900 away: beyond every detector
            UpdateDetection(s);
            var view = VisibleStateFor(s, 0);
            var ownView = view.Entities.Find(e => e.Id == own.Id);
            Assert.That(ownView.Visibility, Is.EqualTo(Visible));
            Assert.That(ownView.Owner, Is.EqualTo(0));
            var seenView = view.Entities.Find(e => e.Id == seen.Id);
            Assert.That(seenView.Visibility, Is.EqualTo(Visible));
            Assert.That(seenView.Pos.X, Is.EqualTo(1500));
            Assert.That(seenView.Pos.Z, Is.EqualTo(1000));
            Assert.That(view.Entities.Exists(e => e.Id == unseen.Id), Is.False);
        }

        // --- §11.2 RULING lastSeenTick stamps ---

        [Test]
        public void Visible_view_entities_carry_lastSeenTick_of_the_view_tick()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(0, -500) });
            var target = Jet(s, 1, 300, -500);
            UpdateDetection(s);
            var view = VisibleStateFor(s, 0).Entities.Find(e => e.Id == target.Id);
            Assert.That(view.Visibility, Is.EqualTo(Visible));
            Assert.That(view.LastSeenTick, Is.EqualTo(s.Tick));
        }

        [Test]
        public void Ghost_view_entities_carry_the_last_refresh_tick()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(0, -500) });
            var target = Jet(s, 1, 300, -500);
            UpdateDetection(s); // refresh at tick 0 → untilTick 50
            s.Tick += 100; // lapsed hysteresis, ghost
            var info = InfoOf(target, 0);
            var view = VisibleStateFor(s, 0).Entities.Find(e => e.Id == target.Id);
            Assert.That(view.Visibility, Is.EqualTo(Ghost));
            Assert.That(view.LastSeenTick, Is.EqualTo(info.UntilTick - DetectionHystTicks));
            Assert.That(view.LastSeenTick, Is.EqualTo(0));
        }

        [Test]
        public void Re_detection_refreshes_the_stamp()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(0, -500) });
            var target = Jet(s, 1, 300, -500);
            s.Tick = 60;
            UpdateDetection(s); // fresh refresh at tick 60
            Assert.That(VisibleStateFor(s, 0).Entities.Find(e => e.Id == target.Id).LastSeenTick, Is.EqualTo(60));
        }

        // --- helpers ---

        [Test]
        public void SignatureMod_stealth_squadron_and_elsewhere()
        {
            var bomber = SpawnEntity(Arena(Seed), new SpawnOptions { Owner = 1, Kind = StealthBomber, Pos = new Vec2(0, 0) });
            Assert.That(SignatureMod(bomber, 0), Is.EqualTo(0.3));
            bomber.ExposedUntilTick = 10;
            Assert.That(SignatureMod(bomber, 9), Is.EqualTo(0.6));
            Assert.That(SignatureMod(bomber, 10), Is.EqualTo(0.3)); // exposure window ends at the tick
            var sq = SpawnEntity(Arena(Seed), new SpawnOptions { Owner = 1, Kind = Drone, Pos = new Vec2(0, 0) });
            sq.AliveCount = 3;
            Assert.That(SignatureMod(sq, 0), Is.EqualTo(0.5 + 0.5 * (3 / 12.0)).Within(1e-12));
            var f = SpawnEntity(Arena(Seed), new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(0, 0) });
            Assert.That(SignatureMod(f, 0), Is.EqualTo(1));
        }

        [Test]
        public void Spawned_kinds_still_sanity_checked_in_the_fog_era()
        {
            var s = Arena(Seed);
            Assert.That(IsStructure(SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, 0) }).Kind), Is.True);
            Assert.That(IsSquadron(SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Drone, Pos = new Vec2(0, 0) })), Is.True);
        }

        [Test]
        public void A_jammer_turns_an_AA_battery_off_inside_1400_just_outside_it_fires_again()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = AaBattery, Pos = new Vec2(0, -350) });
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(200, -350) });
            var jam = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = EwJammer, Pos = new Vec2(1399.9, -350) });
            RunStep(s, 30);
            Assert.That(bomber.Hp, Is.EqualTo(90)); // suppressed: the battery fires nothing
            jam.Pos = new Vec2(1400.1, -350); // just outside the jam circle
            RunStep(s, 30);
            Assert.That(bomber.Hp, Is.LessThan(90)); // battery live again (750 × 0.3 ≥ 200)
        }

        // DEFERRED: the fire-phase AA-suppression hp test above is now REACTIVATED
        // (step() ported); the only remaining deferrals from this file were the
        // detection round-trips, which the CanonicalJson port covered.
    }
}
