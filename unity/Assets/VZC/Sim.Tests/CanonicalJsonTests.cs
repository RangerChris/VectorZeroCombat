// Port of the §11.4 serialization tests deferred during the module ports —
// sim.test.ts (determinism + round-trip), the economy.test.ts scripted block,
// ai.test.ts setup block, the detection ghost/lastSeenTick round-trips, and the
// phase3-commands serialization block. Plus the golden-hash stability pin.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.CanonicalJson;
using static VZC.Sim.Commands;
using static VZC.Sim.Detection;
using static VZC.Sim.Economy;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class CanonicalJsonTests
    {
        private static readonly uint[] Seed = { 9, 9, 9, 9 };
        private static readonly uint[] Seed2 = { 5, 17, 3, 29 };

        private static void ScriptedRun(MatchState s, Dictionary<int, List<Command>> log, int ticks)
        {
            for (var t = 0; t < ticks; t++) Sim.Step(s, log.TryGetValue(t, out var c) ? c : new List<Command>());
        }

        private static Dictionary<int, List<Command>> ClashLog()
        {
            var probe = CreateMatch(Seed);
            var blue = new List<int>();
            var red = new List<int>();
            foreach (var id in SortedIds(probe))
            {
                var e = probe.Entities[id];
                if (e.Kind == FighterJet || e.Kind == Drone)
                {
                    if (e.Owner == 0) blue.Add(id); else red.Add(id);
                }
            }
            var log = new Dictionary<int, List<Command>>();
            log[10] = new List<Command>
            {
                new Command { PlayerId = 0, Kind = "attackMove", UnitIds = blue, Point = new Vec2(0, 900) },
                new Command { PlayerId = 1, Kind = "attackMove", UnitIds = red, Point = new Vec2(0, -900) },
            };
            return log;
        }

        // --- sim.test.ts ---

        [Test]
        public void Same_seed_and_same_command_log_gives_identical_serialized_state()
        {
            var a = CreateMatch(Seed);
            var b = CreateMatch(Seed);
            var log = ClashLog();
            ScriptedRun(a, log, 600);
            ScriptedRun(b, log, 600);
            Assert.That(SerializeState(b), Is.EqualTo(SerializeState(a)));
            // and the script actually left a mark: 60 s of frontal clash cost somebody something
            Assert.That(SerializeState(a), Is.Not.EqualTo(SerializeState(CreateMatch(Seed))));
        }

        [Test]
        public void Serialization_round_trips_and_resumes_identically()
        {
            var a = CreateMatch(Seed);
            ScriptedRun(a, ClashLog(), 300);
            var b = DeserializeState(SerializeState(a));
            ScriptedRun(a, ClashLog(), 300);
            ScriptedRun(b, ClashLog(), 300);
            Assert.That(SerializeState(b), Is.EqualTo(SerializeState(a)));
        }

        // --- economy.test.ts scripted block ---

        private static MatchState EconomyScript()
        {
            var s = CreateMatch(Seed2);
            var sq = SpawnAt(s, 0, -1600, 0); // inside West, alone
            EnqueueBuild(s, 1, Drone);
            for (var t = 0; t < 560; t++)
            {
                if (t == 300) s.Entities.Remove(sq.Id);
                Sim.Step(s, new List<Command>());
            }
            return s;
        }

        [Test]
        public void Byte_identical_double_run_across_capture_queue_and_credits_state()
        {
            Assert.That(SerializeState(EconomyScript()), Is.EqualTo(SerializeState(EconomyScript())));
        }

        [Test]
        public void Round_trip_through_serialize_deserialize_resumes_byte_identically()
        {
            var a = EconomyScript();
            var restored = DeserializeState(SerializeState(a));
            Assert.That(SerializeState(restored), Is.EqualTo(SerializeState(a)));
            ScriptedRun(a, new Dictionary<int, List<Command>>(), 100);
            ScriptedRun(restored, new Dictionary<int, List<Command>>(), 100);
            Assert.That(SerializeState(restored), Is.EqualTo(SerializeState(a)));
        }

        [Test]
        public void Zone_state_survives_the_round_trip_intact()
        {
            var s = EconomyScript();
            var restored = DeserializeState(SerializeState(s));
            foreach (var before in s.Zones)
            {
                foreach (var after in restored.Zones)
                {
                    if (after.Id != before.Id) continue;
                    Assert.That(after.Owner, Is.EqualTo(before.Owner), $"zone {before.Id} owner");
                    Assert.That(after.CaptureTicks, Is.EqualTo(before.CaptureTicks), $"zone {before.Id} ticks");
                    Assert.That(after.Contested, Is.EqualTo(before.Contested), $"zone {before.Id} contested");
                    Assert.That(after.Holds, Is.EqualTo(before.Holds), $"zone {before.Id} holds");
                }
            }
        }

        // --- detection round-trips (deferred from DetectionTests) ---

        [Test]
        public void Ghost_info_round_trips_through_serialization()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) });
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(2400, -350) });
            UpdateDetection(s);
            s.Tick = 60; // detection lapsed
            var snap = SerializeState(s);
            var restored = DeserializeState(snap);
            Assert.That(restored.Entities[target.Id].DetectedBy.For0, Is.Not.Null);
            Assert.That(VisibilityOf(restored.Entities[target.Id], 0, 60), Is.EqualTo(Ghost));
            // reserialize in lockstep
            Assert.That(SerializeState(restored), Is.EqualTo(snap));
        }

        [Test]
        public void The_lastSeenTick_stamp_round_trips()
        {
            var s = Arena(Seed);
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Interceptor, Pos = new Vec2(0, -500) });
            var target = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(300, -500) });
            s.Tick = 60;
            UpdateDetection(s); // fresh refresh at tick 60
            var restored = DeserializeState(SerializeState(s));
            Assert.That(restored.Entities[target.Id].DetectedBy.For0.LastSeenTick, Is.EqualTo(60));
        }

        // --- ai.test.ts setup block ---

        [Test]
        public void Ai_difficulty_and_memory_round_trip()
        {
            var m = CreateMatch(Seed);
            Assert.That(m.Ai.Difficulty, Is.EqualTo("medium"));
            var e = CreateMatch(Seed, "easy");
            Assert.That(e.Ai.Difficulty, Is.EqualTo("easy"));
            e.Ai.Memory.StrikeFailures.Set("radarStation:100:800", 2);
            var restored = DeserializeState(SerializeState(e));
            Assert.That(restored.Ai.Difficulty, Is.EqualTo("easy"));
            Assert.That(restored.Ai.Memory.StrikeFailures.TryGet("radarStation:100:800", out var failures) ? failures : -1, Is.EqualTo(2));
            Assert.That(SerializeState(m), Is.Not.EqualTo(SerializeState(e)));
        }

        // --- phase3-commands serialization block ---

        [Test]
        public void A_docked_and_retreating_state_round_trips()
        {
            var s = Arena(Seed);
            var f = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = FighterJet, Pos = new Vec2(0, 1400) });
            SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = Airfield, Pos = new Vec2(0, -1800) });
            Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "retreat", UnitIds = { f.Id } }), Is.True);
            for (var t = 0; t < 700 && !f.RetreatDocked.HasValue; t++) Sim.Step(s, new List<Command>());
            Assert.That(f.RetreatDocked, Is.True);
            var restored = DeserializeState(SerializeState(s));
            Assert.That(restored.Entities[f.Id].RetreatDocked, Is.True);
            ScriptedRun(s, new Dictionary<int, List<Command>>(), 100);
            ScriptedRun(restored, new Dictionary<int, List<Command>>(), 100);
            Assert.That(SerializeState(restored), Is.EqualTo(SerializeState(s)));
        }

        [Test]
        public void Ghost_timers_bombs_wrecks_and_exposure_round_trip_then_resume()
        {
            Func<MatchState> build = () =>
            {
                var s = Arena(Seed);
                // discovered-then-lost enemy → ghost info on the entity
                SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = RadarStation, Pos = new Vec2(0, -350) });
                var foe = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = FighterJet, Pos = new Vec2(2400, -350) });
                UpdateDetection(s);
                foe.Pos = new Vec2(3000, 900);
                s.Tick += 100;
                UpdateDetection(s);
                // discovered structure → then killed → wreck marker
                var aa = SpawnEntity(s, new SpawnOptions { Owner = 1, Kind = AaBattery, Pos = new Vec2(1000, -350) });
                UpdateDetection(s);
                ApplyDamage(s, aa, 999, 0);
                RunDet(s, 1);
                // a bomber mid-strike with a bomb in flight and exposure on the clock
                var bomber = SpawnEntity(s, new SpawnOptions { Owner = 0, Kind = StealthBomber, Pos = new Vec2(0, -1850) });
                Assert.That(ApplyCommand(s, new Command { PlayerId = 0, Kind = "strikeRun", UnitIds = { bomber.Id }, Point = new Vec2(2500, -1850) }), Is.True);
                for (var t = 0; t < 400 && s.Bombs.Count == 0; t++) Sim.Step(s, new List<Command>());
                return s;
            };
            var a = build();
            Assert.That(a.Bombs.Count, Is.EqualTo(1)); // mid-flight snapshot point
            var snap = SerializeState(a);
            var restored = DeserializeState(snap);
            Assert.That(SerializeState(restored), Is.EqualTo(snap));
            Assert.That(restored.Entities[FindFoe(a).Id].DetectedBy.For0, Is.Not.Null); // ghost info rides along
            Assert.That(restored.Bombs.Count, Is.EqualTo(a.Bombs.Count));
            Assert.That(restored.Wrecks.Count, Is.EqualTo(1));
            var bomberA = FindBomber(a);
            var bomberR = restored.Entities[bomberA.Id];
            Assert.That(bomberR.ExposedUntilTick, Is.EqualTo(bomberA.ExposedUntilTick));
            Assert.That(bomberR.LastBombTick, Is.EqualTo(bomberA.LastBombTick));
            ScriptedRun(a, new Dictionary<int, List<Command>>(), 120);
            ScriptedRun(restored, new Dictionary<int, List<Command>>(), 120);
            Assert.That(SerializeState(restored), Is.EqualTo(SerializeState(a)));
        }

        // --- golden hash (§11.4: the replay hash pinned against accidental format drift) ---

        [Test]
        public void Golden_hash_stays_stable()
        {
            var sb = new StringBuilder();
            string hash;
            var a = CreateMatch(Seed);
            ScriptedRun(a, ClashLog(), 300);
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(SerializeState(a)));
            sb.Clear();
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            hash = sb.ToString();
            // golden hash of the 9,9,9,9 match after 300 ticks of the clash script
            Assert.That(hash, Is.EqualTo("10fd0e8ba34fb3b7f13e25df482961be84ce9d3cbe530974409c10a149b7989a"), "canonical format drifted");
        }

        private static Entity FindFoe(MatchState s)
        {
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Kind == FighterJet && e.Owner == 1) return e;
            }
            throw new InvalidOperationException("no foe");
        }

        private static Entity FindBomber(MatchState s)
        {
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Kind == StealthBomber) return e;
            }
            throw new InvalidOperationException("no bomber");
        }
    }
}
