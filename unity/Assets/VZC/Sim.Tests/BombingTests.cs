// Port of frontend/src/combat/bombing.test.ts — §4.5 bombing strike-run: bomb
// flight, blast sweep, release stamps, plus the reactivated strike-run state-
// machine tests (release geometry, cooldown hold, dead-target abort, egress
// revert, retreat-wait §8.8, enemy visibility stamps, bomber-gone).

using System;
using System.Collections.Generic;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Bombing;
using static VZC.Sim.Commands;
using static VZC.Sim.Effectiveness;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class BombingTests
    {
        private static readonly uint[] Seed = { 3, 1, 4, 1 };

        [Test]
        public void Constants_hold_the_4_5_geometry()
        {
            Assert.That(Effectiveness.BombBaseDamage, Is.EqualTo(380));
            Assert.That(BombBlastRadius, Is.EqualTo(160));
            Assert.That(BombSpeed, Is.EqualTo(60));
            Assert.That(ReleaseDist, Is.EqualTo(300));
            Assert.That(StrikeDiveDist, Is.EqualTo(1200));
            Assert.That(EgressDist, Is.EqualTo(1200));
            Assert.That(BombCooldownTicks, Is.EqualTo(100));
            Assert.That(BombExposeTicks, Is.EqualTo(150));
        }

        [Test]
        public void Dead_in_map_units_are_skipped_by_the_blast_sweep_no_posthumous_damage()
        {
            var s = Arena(Seed);
            var sq = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = Drone, Pos = new Vec2(0, -350) });
            sq.AliveCount = 0; // dead but not yet pruned
            s.Bombs.Add(new Bomb
            {
                Owner = 0,
                Pos = new Vec2(0, -350),
                Heading = 0,
                Impact = new Vec2(0, -350),
                BomberId = 999,
                VisibleTo = new[] { true, false },
            });
            TickBombs(s);
            Assert.That(sq.CarryDamage ?? 0, Is.EqualTo(0)); // the dead slot never ate blast damage
            Assert.That(s.Bombs.Count, Is.EqualTo(0));
        }

        [Test]
        public void The_in_flight_bomb_moves_at_60_u_per_s_and_detonates_on_schedule()
        {
            var s = Arena(Seed);
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = SupplyDepot, Pos = new Vec2(100, 100) }); // ~81 m from the impact: inside the blast
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, 0) });
            // impact 60 m out along the 45° heading: exactly one 10-tick flight
            s.Bombs.Add(new Bomb
            {
                Owner = 0,
                Pos = new Vec2(0, 0),
                Heading = Math.PI / 4,
                Impact = new Vec2(60 / Math.Sqrt(2), 60 / Math.Sqrt(2)),
                BomberId = bomber.Id,
                VisibleTo = new[] { true, false },
            });
            TickBombs(s);
            Assert.That(World.Distance(s.Bombs[0].Pos, new Vec2(0, 0)), Is.EqualTo(6).Within(1e-9)); // one 6 m step
            for (var t = 0; t < 12 && s.Bombs.Count > 0; t++) TickBombs(s); // 60 m ≈ 10 ticks (float edge safe)
            Assert.That(s.Bombs.Count, Is.EqualTo(0)); // detonated on schedule
            Assert.That(s.Entities.ContainsKey(target.Id), Is.False); // 760 into 200: the depot is gone
            Assert.That(s.Events.Exists(ev => ev.Type == "entityDestroyed" && ev.Id == target.Id), Is.True);
        }

        [Test]
        public void Detonates_at_the_impact_160_m_blast_edge_exact_friendly_fire_applied()
        {
            var s = Arena(Seed);
            var ownAirfield = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Airfield, Pos = new Vec2(1250, -350) }); // 150 m: caught in the blast
            var atEdge = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = AaBattery, Pos = new Vec2(1560, -350) }); // exactly 160
            var justOut = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = SupplyDepot, Pos = new Vec2(1560.5, -350) }); // 160.5: untouched
            s.Bombs.Add(new Bomb
            {
                Owner = 0,
                Pos = new Vec2(1400, -350),
                Heading = 0,
                Impact = new Vec2(1400, -350),
                BomberId = 999,
                VisibleTo = new[] { true, false },
            });
            TickBombs(s);
            Assert.That(ownAirfield.Hp, Is.EqualTo(1800 - 760)); // friendly fire is applied
            Assert.That(atEdge.Hp, Is.LessThanOrEqualTo(0)); // 760 kills a 260 HP battery at the blast edge
            Assert.That(justOut.Hp, Is.EqualTo(200)); // 0.5 m past the 160 m radius: no damage
        }

        [Test]
        public void Release_stamps_the_bomb_and_exposes_the_bomber_15_s()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            var bomb = ReleaseBomb(s, bomber, new Vec2(300, -350));
            Assert.That(s.Bombs.Count, Is.EqualTo(1));
            Assert.That(bomb.BomberId, Is.EqualTo(bomber.Id));
            Assert.That(bomb.Owner, Is.EqualTo(0));
            // aimed at the impact
            Assert.That(bomb.Heading, Is.EqualTo(Math.Atan2(0, 300)).Within(1e-12));
            // stamped at the bomber's position, both sides' initial views correct
            Assert.That(bomb.Pos.X, Is.EqualTo(0).Within(1e-9));
            Assert.That(bomb.Pos.Z, Is.EqualTo(-350).Within(1e-9));
            Assert.That(bomb.VisibleTo[0], Is.True); // the owner always sees its own bombs
            Assert.That(bomb.VisibleTo[1], Is.False); // undetected launcher → frozen hidden stamp
            Assert.That(bomber.LastBombTick, Is.EqualTo(s.Tick));
            Assert.That(bomber.ExposedUntilTick, Is.EqualTo(s.Tick + BombExposeTicks)); // 15 s exposure
        }

        // --- reactivated: strike-run state machine (step-driven) ---

        private static void Strike(MatchState s, int playerId, int bomberId, Vec2? point, int? targetId)
        {
            Assert.That(ApplyCommand(s, new Command
            {
                PlayerId = playerId,
                Kind = "strikeRun",
                UnitIds = { bomberId },
                Point = point,
                TargetId = targetId,
            }), Is.True);
        }

        private static int RunUntil(MatchState s, Func<bool> stop, int maxTicks)
        {
            for (var t = 0; t < maxTicks; t++)
            {
                Sim.Step(s, new List<Command>());
                if (stop()) return t;
            }
            return -1;
        }

        [Test]
        public void Releases_one_bomb_at_300_m_from_the_target_along_the_run_heading()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            var impact = new Vec2(1400, -350);
            Strike(s, 0, bomber.Id, impact, null);
            var releaseTick = -1;
            for (var t = 0; t < 300 && releaseTick < 0; t++)
            {
                Sim.Step(s, new List<Command>());
                if (s.Bombs.Count == 1) releaseTick = s.Tick - 1; // bombs move on their spawn tick (§4.1 step 7)
            }
            Assert.That(releaseTick, Is.GreaterThan(0));
            var bomb = s.Bombs[0];
            Assert.That(bomb.Impact.X, Is.EqualTo(impact.X)); // projected impact point
            Assert.That(bomb.Impact.Z, Is.EqualTo(impact.Z));
            Assert.That(World.Distance(bomber.Pos, impact), Is.LessThanOrEqualTo(300)); // released inside the 300 m window
            Assert.That(World.Distance(bomber.Pos, impact), Is.GreaterThan(290)); // ...but not on top of it
            Assert.That(World.Distance(bomb.Pos, bomber.Pos), Is.EqualTo(BombSpeed * 0.1).Within(1e-9)); // spawned at the bomber, moved its first tick
            var dx = impact.X - bomb.Pos.X;
            var dz = impact.Z - bomb.Pos.Z;
            Assert.That(bomb.Heading, Is.EqualTo(Math.Atan2(dz, dx)).Within(1e-12)); // aimed at the impact
            Assert.That(bomber.ExposedUntilTick, Is.EqualTo(releaseTick + BombExposeTicks)); // 15 s exposure
            Assert.That(bomber.LastBombTick, Is.EqualTo(releaseTick));
            Assert.That(bomber.OrderState, Is.EqualTo("STRIKE_EGRESS"));
            Assert.That(StrikeDiveDist, Is.EqualTo(1200)); // the §4.5 dive marker (cosmetic; release stays the only gate)
        }

        [Test]
        public void The_in_flight_bomb_moves_along_its_heading_per_step()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            Strike(s, 0, bomber.Id, new Vec2(1400, -350), null);
            RunUntil(s, () => s.Bombs.Count > 0, 300);
            var start = s.Bombs[0].Pos;
            Sim.Step(s, new List<Command>());
            Assert.That(World.Distance(s.Bombs[0].Pos, start), Is.EqualTo(BombSpeed * 0.1).Within(1e-9)); // 6 m per tick
        }

        [Test]
        public void Detonates_on_the_impact_point_160_m_blast_edge_exact_friendly_fire()
        {
            var s = Arena(Seed);
            var ownAirfield = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Airfield, Pos = new Vec2(1250, -350) }); // 150 m: caught in the blast
            var atEdge = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = AaBattery, Pos = new Vec2(1560, -350) }); // exactly 160
            var justOut = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = SupplyDepot, Pos = new Vec2(1560.5, -350) }); // 160.5: untouched
            Strike(s, 0, SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) }).Id, new Vec2(1400, -350), null);
            RunStep(s, 320); // ingress ~150 ticks + a 50-tick bomb flight, plus egress
            Assert.That(ownAirfield.Hp, Is.EqualTo(1800 - 760)); // friendly fire is applied
            Assert.That(atEdge.Hp, Is.LessThanOrEqualTo(0)); // 760 kills a 260 HP battery at the blast edge
            Assert.That(justOut.Hp, Is.EqualTo(200)); // 0.5 m past the 160 m radius: no damage
        }

        [Test]
        public void Min_10_s_between_releases_the_next_run_holds_at_the_release_point()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            Strike(s, 0, bomber.Id, new Vec2(1400, -350), null);
            var first = RunUntil(s, () => s.Bombs.Count == 1, 300);
            Assert.That(first, Is.GreaterThan(0));
            s.Bombs.Clear(); // the detonation already happened; clear the channel for the next run
            Strike(s, 0, bomber.Id, new Vec2(1400, -350), null); // next run ordered at once (§4.5)
            RunUntil(s, () => bomber.LastBombTick.HasValue && bomber.LastBombTick.Value != first, 300);
            Assert.That(bomber.LastBombTick, Is.Not.Null);
            Assert.That(bomber.LastBombTick.Value - first, Is.EqualTo(100)); // exactly the 10 s cooldown floor
        }

        [Test]
        public void Release_exposes_the_bomber_15_s_to_a_2400_radar_watcher()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = RadarStation, Pos = new Vec2(1700, -1150) });
            Strike(s, 0, bomber.Id, new Vec2(1400, -350), null);
            RunStep(s, 1);
            Assert.That(bomber.ExposedUntilTick, Is.Null); // dark while ingress is far (0.3 × 2400 = 720)
            Assert.That(Detection.VisibilityOf(bomber, 1, s.Tick), Is.EqualTo(Detection.Hidden));
            var release = -1;
            for (var t = 0; t < 300 && release < 0; t++)
            {
                Sim.Step(s, new List<Command>());
                if (s.Bombs.Count == 1) release = s.Tick - 1;
            }
            Assert.That(release, Is.GreaterThan(0));
            Assert.That(Detection.VisibilityOf(bomber, 1, s.Tick), Is.EqualTo(Detection.Visible)); // 0.6 × 2400 = 1440 ≥ the watcher distance (1000)
            // 15 s of exposure: every in-range tick re-freshens; the run ends at release+149
            RunStep(s, 148);
            Assert.That(Detection.VisibilityOf(bomber, 1, s.Tick), Is.EqualTo(Detection.Visible));
            // the final refresh set until = release+199: 5 s of hysteresis past the exposure
            RunStep(s, 50);
            Assert.That(Detection.VisibilityOf(bomber, 1, s.Tick), Is.EqualTo(Detection.Visible));
            RunStep(s, 1);
            Assert.That(Detection.VisibilityOf(bomber, 1, s.Tick), Is.EqualTo(Detection.Ghost));
        }

        [Test]
        public void A_dead_target_aborts_the_run_to_egress_without_a_release()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = RadarStation, Pos = new Vec2(1400, -350) });
            Strike(s, 0, bomber.Id, null, target.Id);
            RunStep(s, 50); // mid-ingress
            s.Entities.Remove(target.Id);
            Sim.Step(s, new List<Command>());
            Assert.That(s.Bombs, Is.Empty);
            Assert.That(bomber.ExposedUntilTick, Is.Null);
            Assert.That(bomber.OrderState, Is.EqualTo("STRIKE_EGRESS"));
            RunStep(s, 400); // egress (1200 from the frozen impact) completes the run
            Assert.That(bomber.OrderQueue, Is.Empty);
            Assert.That(bomber.OrderState, Is.EqualTo("IDLE"));
        }

        [Test]
        public void Egress_continues_along_the_run_heading_then_reverts_to_the_next_order()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "move", UnitIds = { bomber.Id }, Point = new Vec2(2500, -350) }), Is.True); // ordered first: the next order
            Strike(s, 0, bomber.Id, new Vec2(1400, -350), null); // queued after it: becomes the head
            Assert.That(bomber.OrderQueue[0].Order.Kind, Is.EqualTo("strikeRun"));
            Assert.That(bomber.OrderQueue[1].Order.Kind, Is.EqualTo("move"));
            for (var t = 0; t < 800 && bomber.OrderQueue.Count > 1; t++) Sim.Step(s, new List<Command>());
            Assert.That(bomber.OrderQueue.Count, Is.EqualTo(1)); // the run completed and popped, nothing left early
            for (var t = 0; t < 600 && bomber.OrderQueue.Count > 0; t++) Sim.Step(s, new List<Command>());
            Assert.That(World.Distance(bomber.Pos, new Vec2(2500, -350)), Is.LessThan(15));
            Assert.That(bomber.OrderState, Is.EqualTo("IDLE"));
        }

        [Test]
        public void A_retreat_ordered_mid_egress_waits_released_bomb_egress_cannot_be_aborted()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            Strike(s, 0, bomber.Id, new Vec2(1400, -350), null);
            var release = -1;
            for (var t = 0; t < 300 && release < 0; t++)
            {
                Sim.Step(s, new List<Command>());
                if (s.Bombs.Count == 1) release = s.Tick - 1;
            }
            Assert.That(release, Is.GreaterThan(0));
            var egressHeading = bomber.Heading;
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "retreat", UnitIds = { bomber.Id } }), Is.True);
            Assert.That(bomber.OrderQueue[0].Order.Kind, Is.EqualTo("strikeRun")); // egress keeps the controls
            Assert.That(bomber.OrderQueue[1].Order.Kind, Is.EqualTo("retreat")); // the retreat waits behind it
            Assert.That(bomber.OrderState, Is.EqualTo("STRIKE_EGRESS"));
            // egress flies the run heading away from the impact, not toward the pad
            for (var t = 0; t < 300 && bomber.OrderQueue.Count > 1; t++)
            {
                Sim.Step(s, new List<Command>());
                if (bomber.OrderQueue.Count > 1)
                {
                    Assert.That(bomber.RetreatDocked, Is.Null);
                    Assert.That(bomber.OrderState, Is.EqualTo("STRIKE_EGRESS"));
                }
            }
            Assert.That(bomber.Heading, Is.EqualTo(egressHeading).Within(1e-9)); // straight through the egress
            // the waiting retreat now takes over and docks the bomber at its pad
            for (var t = 0; t < 700 && !(bomber.RetreatDocked ?? false); t++) Sim.Step(s, new List<Command>());
            Assert.That(bomber.RetreatDocked, Is.True);
            Assert.That(bomber.OrderState, Is.EqualTo("DOCKED"));
        }

        [Test]
        public void An_enemy_side_bomber_stamps_and_re_stamps_bomb_visibility()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = StealthBomber, Pos = new Vec2(1400, -350) });
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) });
            bomber.ExposedUntilTick = s.Tick + 150; // rig: 0.6 signature inside the station's reach (1440)
            Strike(s, 1, bomber.Id, new Vec2(0, -350), null);
            var release = -1;
            for (var t = 0; t < 300 && release < 0; t++)
            {
                Sim.Step(s, new List<Command>());
                if (s.Bombs.Count == 1) release = s.Tick - 1;
            }
            Assert.That(release, Is.GreaterThan(0));
            // the exposure rig was up from tick 0, so the station tracked the bomber on
            // both sides of the release: the bomb is visible to player 0 throughout
            Assert.That(s.Bombs[0].VisibleTo[0], Is.True);
            Assert.That(s.Bombs[0].VisibleTo[1], Is.True);
            bomber.Pos = new Vec2(3000, 0); // slip away: the stamp rides the 5 s hysteresis
            Sim.Step(s, new List<Command>());
            Assert.That(s.Bombs[0].VisibleTo[0], Is.True);
            Assert.That(s.Bombs[0].VisibleTo[1], Is.True);
            for (var t = 0; t < 100; t++) Sim.Step(s, new List<Command>());
            Assert.That(s.Bombs, Is.Empty); // the bomb still flew its course to the impact
        }

        [Test]
        public void A_bomb_keeps_flying_and_detonates_even_after_its_bomber_is_gone()
        {
            var s = Arena(Seed);
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -350) });
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = RadarStation, Pos = new Vec2(1400, -350) });
            Strike(s, 0, bomber.Id, new Vec2(1400, -350), null);
            RunUntil(s, () => s.Bombs.Count > 0, 300);
            s.Entities.Remove(bomber.Id); // the launch platform is shot down mid-flight
            Sim.Step(s, new List<Command>());
            Assert.That(s.Bombs.Count, Is.EqualTo(1)); // the stamp is frozen, the flight is not cancelled
            for (var t = 0; t < 100 && s.Bombs.Count > 0; t++) Sim.Step(s, new List<Command>());
            Assert.That(s.Bombs, Is.Empty); // detonated on schedule
            Assert.That(target.Hp, Is.EqualTo(150 - 760)); // ...and the blast landed
        }
    }
}
