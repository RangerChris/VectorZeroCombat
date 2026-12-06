// Port of frontend/src/combat/shots.test.ts — cosmetic weapon-fire fx channel
// (§4.1: damage stays instant; shots are render data, excluded from
// serialization). Intel honesty (§9.4): a shot is visible only to players that
// see the SHOOTER.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Detection;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class ShotsTests
    {
        private static readonly uint[] Seed = { 13, 37, 19, 7 };

        /// <summary>blue jet in range of a red AWACS (unarmed → only blue fires)</summary>
        private static (MatchState S, Entity Shooter, Entity Target) Duel()
        {
            var s = Isolated(Seed);
            var shooter = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(100, 350) });
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = Awacs, Pos = new Vec2(200, 700) });
            return (s, shooter, target);
        }

        [Test]
        public void Each_fire_tick_records_one_shot()
        {
            var (s, shooter, target) = Duel();
            s.Tick = 60;
            UpdateDetection(s); // pre-refresh: the auto-engage gate reads detection before firePhase
            Sim.Step(s, new List<Command>());
            Assert.That(s.Shots.Count, Is.EqualTo(1));
            var shot = s.Shots[0];
            Assert.That(shot.AttackerKind, Is.EqualTo(FighterJet));
            Assert.That(shot.Owner, Is.EqualTo(0));
            Assert.That(shot.From.X, Is.EqualTo(shooter.Pos.X));
            Assert.That(shot.From.Z, Is.EqualTo(shooter.Pos.Z));
            Assert.That(shot.To.X, Is.EqualTo(target.Pos.X));
            Assert.That(shot.To.Z, Is.EqualTo(target.Pos.Z));
            Assert.That(shot.VisibleTo[0], Is.True); // blue sees its own...
            Assert.That(shot.VisibleTo[1], Is.True); // ...and red's AWACS watches the blue jet in return
        }

        [Test]
        public void No_shot_when_the_target_is_out_of_range_undetected_or_unarmed_foes_cannot_fire()
        {
            var s = Isolated(Seed);
            var far = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(100, 350) });
            SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(200, 1500) }); // 1150 away > range 450
            UpdateDetection(s);
            far.Pos = new Vec2(2000, -1500); // yank the watcher: target undetected now
            UpdateDetection(s);
            Sim.Step(s, new List<Command>());
            Assert.That(s.Shots, Is.Empty);
        }

        [Test]
        public void Shots_are_wiped_at_the_start_of_every_step()
        {
            var (s, _, _) = Duel();
            s.Tick = 60;
            UpdateDetection(s);
            Sim.Step(s, new List<Command>());
            Assert.That(s.Shots.Count, Is.EqualTo(1));
            Sim.Step(s, new List<Command>()); // hysteresis keeps the target detected — the fire continues
            Assert.That(s.Shots.Count, Is.EqualTo(1)); // new tick's shot, not 2
        }

        [Test]
        public void Serialization_excludes_the_fx_channel()
        {
            var a = Isolated(Seed);
            var b = Isolated(Seed);
            var (live, _, _) = Duel();
            live.Tick = 60;
            UpdateDetection(live);
            Sim.Step(live, new List<Command>());
            Assert.That(live.Shots.Count, Is.EqualTo(1));
            // same sim position, one with a populated fx buffer, one empty
            a.Tick = 60;
            b.Tick = 60;
            a.Shots = live.Shots;
            Assert.That(CanonicalJson.SerializeState(b), Is.EqualTo(CanonicalJson.SerializeState(a)));
            var restored = CanonicalJson.DeserializeState(CanonicalJson.SerializeState(a));
            Assert.That(restored.Shots, Is.Empty);
        }

        [Test]
        public void The_tail_gun_answers_undetected_attackers_and_tracers_never_betray_an_unseen_shooter()
        {
            var s = Isolated(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Awacs, Pos = new Vec2(0, -1500) }); // blue radar 2600 covers midfield
            var bomber = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = StealthBomber, Pos = new Vec2(500, -1000) });
            // a blue helicopter tails the bomber at 250 m — but stealth hides it: 0.3 × sight 500 = 150 < 212
            var chaser = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Helicopter, Pos = new Vec2(350, -1150) });
            bomber.LastDamagedBy = new DamagedBy { Id = chaser.Id, Tick = s.Tick - 1 }; // the chaser just shot the bomber
            UpdateDetection(s);
            Sim.Step(s, new List<Command>());
            // two tracers: the bomber's tail gun answers first (ascending ids), then the
            // chaser — it "sees" the bomber through the AWACS datalink (§5.7 shared detection)
            Assert.That(s.Shots.Count, Is.EqualTo(2));
            var shot = s.Shots[0];
            Assert.That(shot.Owner, Is.EqualTo(1));
            Assert.That(shot.AttackerKind, Is.EqualTo(StealthBomber));
            Assert.That(shot.To.X, Is.EqualTo(chaser.Pos.X));
            Assert.That(shot.To.Z, Is.EqualTo(chaser.Pos.Z));
            Assert.That(s.Shots[1].Owner, Is.EqualTo(0)); // datalink engagement
            Assert.That(s.Shots[1].AttackerKind, Is.EqualTo(Helicopter));
            // the AWACS sees the bomber (930 ≥ 707) → both tracers are honest to watch
            Assert.That(shot.VisibleTo[0], Is.True);

            // blue loses all radar coverage → the same tail-gun fire becomes invisible
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 0 && e.Kind == Awacs) s.Entities.Remove(id);
            }
            bomber.Pos = new Vec2(100, -1150); // still 250 m from the chaser, but past every blue radar now
            // jump past §5.6's 5 s hysteresis (the stale detection otherwise keeps the
            // chaser and the blue AA firing) and re-freshen the tail gun's 3 s window
            s.Tick = 60;
            bomber.LastDamagedBy = new DamagedBy { Id = chaser.Id, Tick = s.Tick - 1 };
            UpdateDetection(s);
            s.Shots.Clear();
            Sim.Step(s, new List<Command>());
            Assert.That(s.Shots.Count, Is.EqualTo(1)); // the tail gun keeps answering — it needs no detection
            var shot2 = s.Shots[0];
            Assert.That(shot2.Owner, Is.EqualTo(1));
            Assert.That(shot2.VisibleTo[0], Is.False); // nobody sees the shooter → nobody sees the tracer
            Assert.That(shot2.VisibleTo[1], Is.True); // red always sees its own fire
        }
    }
}
