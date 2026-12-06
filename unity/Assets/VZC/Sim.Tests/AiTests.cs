// Port of frontend/src/combat/ai.test.ts — §9 enemy strategic AI: utility-scored
// decisions, difficulty deltas (§9.5), intel honesty (§9.4), determinism (§11.1).
// All tests call AiCommands(state) directly on hand-set-up state (no step needed).
// DEFERRED to the sim port: "the AI acts by itself inside step() with zero
// player input", "groups only for its own units using the AUTO order class"
// (applyCommand routing half is pinned here; the AUTO-class half needs step),
// and the two serialization/determinism economy tests.

using System.Collections.Generic;
using NUnit.Framework;
using VZC.Sim;
using static VZC.Sim.Ai;
using static VZC.Sim.Economy;
using static VZC.Sim.Kinds;
using static VZC.Sim.Tests.TestMatch;
using static VZC.Sim.Units;

namespace VZC.Sim.Tests
{
    public class AiTests
    {
        private static readonly uint[] Seed = { 17, 29, 3, 31 };

        private static Entity Own(MatchState s, string kind, double x, double z, int owner = 1)
        {
            return SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = kind, Pos = new Vec2(x, z) });
        }

        private static bool HasRetreat(List<Command> cmds, int id)
        {
            return cmds.Exists(c => c.Kind == "retreat" && c.UnitIds.Contains(id));
        }

        // --- setup (§9.1; serialization round-trip deferred) ---

        [Test]
        public void Defaults_to_medium_and_an_explicit_difficulty_is_stored()
        {
            var m = CreateMatch(Seed);
            Assert.That(m.Ai.Difficulty, Is.EqualTo("medium"));
            var e = CreateMatch(Seed, "easy");
            Assert.That(e.Ai.Difficulty, Is.EqualTo("easy"));
        }

        // --- build decisions (§9.3.1, §9.5) ---

        [Test]
        public void Queue_slot_cap_per_difficulty([Values("easy", "medium", "hard")] string difficulty)
        {
            var cap = difficulty == "easy" ? 2 : difficulty == "medium" ? 3 : 4;
            var cadence = AI_Cadence[difficulty];
            var s = Isolated(Seed, difficulty);
            s.Players[1].Credits = 10000;
            for (var d = 1; d <= 12; d++)
            {
                s.Tick = d * cadence;
                foreach (var c in AiCommands(s))
                {
                    if (c.Kind == "build") Assert.That(EnqueueBuild(s, c.PlayerId, c.BuildKind), Is.True);
                }
            }
            Assert.That(s.Players[1].BuildQueue.Count, Is.EqualTo(cap), difficulty);
        }

        [Test]
        public void Medium_builds_toward_the_ideal_mix_from_an_empty_force_fighters_first()
        {
            var s = Isolated(Seed, "medium");
            s.Players[1].Credits = 5000;
            s.Tick = 30;
            var cmds = AiCommands(s);
            var build = cmds.Find(c => c.Kind == "build");
            Assert.That(build, Is.Not.Null);
            Assert.That(build.BuildKind, Is.EqualTo(FighterJet)); // top ideal ratio 0.3, affordable
            Assert.That(build.PlayerId, Is.EqualTo(1));
        }

        [Test]
        public void Hard_counter_picks_detected_helicopters_spike_interceptor_weight()
        {
            var s = Isolated(Seed, "hard");
            s.Players[1].Credits = 5000;
            Own(s, Helicopter, 200, 1200, 0); // 632 m from red airfield radar 700 → detected
            Detection.UpdateDetection(s);
            var build = AiCommands(s).Find(c => c.Kind == "build");
            Assert.That(build.BuildKind, Is.EqualTo(Interceptor));
        }

        // --- intel honesty (§9.4) ---

        [Test]
        public void An_undetected_enemy_inside_the_threat_radius_triggers_no_defense()
        {
            var s = CreateMatch(Seed, "hard");
            // red's phase-1 AWACS (radar 2600) covers the whole half-map — remove it so
            // the intruder sits in a genuine blind spot 1100 m from the base (hard radius 1200)
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner == 1 && (e.Kind == Awacs || e.Kind == EwJammer)) s.Entities.Remove(id);
            }
            Own(s, Helicopter, 0, 700, 0);
            Detection.UpdateDetection(s);
            s.Tick = 60;
            var cmds = AiCommands(s);
            Assert.That(cmds.TrueForAll(c => c.Kind == "build"), Is.True); // builds ok, zero force orders
        }

        [Test]
        public void Once_detected_the_same_intruder_triggers_defendBase()
        {
            var s = CreateMatch(Seed, "hard");
            Own(s, Helicopter, 0, 1200, 0); // 600 from red base AND inside red airfield radar 700
            Detection.UpdateDetection(s);
            s.Tick = 60;
            var defend = AiCommands(s).Find(c => c.Kind == "attackMove" || c.Kind == "attack");
            Assert.That(defend, Is.Not.Null);
            Assert.That(defend.UnitIds.Count, Is.GreaterThan(0));
            foreach (var id in defend.UnitIds)
            {
                Assert.That(s.Entities[id].Owner, Is.EqualTo(1));
            }
        }

        [Test]
        public void Easy_only_reacts_inside_its_800_m_trigger_radius()
        {
            var s = CreateMatch(Seed, "easy");
            Own(s, Helicopter, 0, 950, 0); // 850 from red base: OUTSIDE easy's 800; detected via red AWACS radar 2600
            Detection.UpdateDetection(s);
            s.Tick = 40;
            Assert.That(AiCommands(s).Exists(c => c.Kind == "attackMove" || c.Kind == "attack"), Is.False);
        }

        // --- offense: zones & strikes (§9.3.2/§9.3.3) ---

        [Test]
        public void Past_the_grace_period_the_AI_commits_armed_units_to_the_nearest_zone()
        {
            var s = CreateMatch(Seed, "medium");
            s.Tick = 460; // past §10.2's 45 s build-up and medium's 45 s grace
            var fighter = Own(s, FighterJet, 0, 600);
            var capture = AiCommands(s).Find(c => c.Kind == "attackMove" && c.UnitIds.Contains(fighter.Id));
            Assert.That(capture, Is.Not.Null);
            Assert.That(capture.Point.Value.X, Is.EqualTo(0)); // zone N — nearest to the force
            Assert.That(capture.Point.Value.Z, Is.EqualTo(800));
        }

        [Test]
        public void The_AI_never_goes_offensive_before_its_grace_period_ends()
        {
            var s = CreateMatch(Seed, "easy"); // 90 s grace
            s.Tick = 600; // past §10.2's 45 s but inside easy's stacked 90 s
            Own(s, FighterJet, 0, 600);
            Assert.That(AiCommands(s).TrueForAll(c => c.Kind == "build" || c.Kind == "retreat"), Is.True);
        }

        [Test]
        public void Two_plus_known_bombers_strike_a_known_lightly_defended_structure()
        {
            var s = Isolated(Seed, "medium");
            s.Tick = 500;
            var a = Own(s, StealthBomber, 100, 1700);
            var b = Own(s, StealthBomber, -100, 1700);
            Own(s, RadarStation, 200, 1150, 0); // 663 m from red airfield radar 700 → detected
            Detection.UpdateDetection(s);
            var strike = AiCommands(s).Find(c => c.Kind == "strikeRun");
            Assert.That(strike, Is.Not.Null);
            Assert.That(new HashSet<int>(strike.UnitIds), Is.EqualTo(new HashSet<int> { a.Id, b.Id }));
        }

        [Test]
        public void The_strike_honesty_gate_plans_only_over_the_AI_view()
        {
            var s = Isolated(Seed, "medium");
            s.Tick = 500;
            Own(s, StealthBomber, 100, 1700);
            Own(s, StealthBomber, -100, 1700);
            Own(s, RadarStation, 600, 1100, 0); // 922 m from red airfield radar 700: never detected
            Detection.UpdateDetection(s);
            Assert.That(AiCommands(s).Exists(c => c.Kind == "strikeRun"), Is.False);
        }

        [Test]
        public void AA_cover_knocks_a_strike_toward_zero_unless_a_jammer_is_in_play()
        {
            var s = Isolated(Seed, "hard");
            s.Tick = 500;
            Own(s, StealthBomber, 100, 1700);
            Own(s, StealthBomber, -100, 1700);
            Own(s, RadarStation, 200, 1150, 0);
            Own(s, AaBattery, 260, 1400, 0); // near the radar → known cover
            Detection.UpdateDetection(s); // airfield radar reaches both
            Assert.That(AiCommands(s).Exists(c => c.Kind == "strikeRun"), Is.False); // covered, no jammer
            Own(s, EwJammer, 0, 1500);
            Assert.That(AiCommands(s).Exists(c => c.Kind == "strikeRun"), Is.True); // jammer flips it
        }

        [Test]
        public void Group_order_budget_per_decision_tick(
            [Values("easy", "medium", "hard")] string difficulty)
        {
            var budget = difficulty == "easy" ? 1 : difficulty == "medium" ? 2 : 3;
            var s = CreateMatch(Seed, difficulty);
            s.Tick = 960; // past every difficulty's grace period (easy offence starts at 900)
            // idle fighters near every open zone → many capture candidates
            double[,] spots = { { -1400, -100 }, { 1400, -100 }, { -300, 700 }, { 300, 700 }, { -800, 0 } };
            for (var i = 0; i < spots.GetLength(0); i++)
            {
                Own(s, FighterJet, spots[i, 0], spots[i, 1]);
            }
            var group = AiCommands(s).FindAll(c => c.Kind == "attackMove" || c.Kind == "strikeRun").Count;
            Assert.That(group, Is.LessThanOrEqualTo(budget), difficulty);
            Assert.That(group, Is.GreaterThan(0), difficulty);
        }

        // --- tactical retreat (§9.3.5, §9.5) ---

        [Test]
        public void Never_retreats_an_entity_above_80_percent_hp()
        {
            var s = CreateMatch(Seed, "hard");
            s.Tick = 60;
            var fit = Own(s, FighterJet, 0, 1700);
            ApplyDamage(s, fit, fit.MaxHp * 0.1, 0);
            fit.LastDamagedBy = new DamagedBy { Id = 1, Tick = s.Tick - 5 };
            Assert.That(AiCommands(s).Exists(c => c.Kind == "retreat" && c.UnitIds.Contains(fit.Id)), Is.False);
        }

        [Test]
        public void Medium_retreats_a_damaged_focused_unit_easy_never_does(
            [Values("easy", "medium")] string difficulty)
        {
            var retreats = difficulty == "medium";
            var s = CreateMatch(Seed, difficulty);
            s.Tick = 60;
            var fit = Own(s, FighterJet, 0, 1700);
            ApplyDamage(s, fit, fit.MaxHp * 0.7, 0); // 30% hp, being focused
            fit.LastDamagedBy = new DamagedBy { Id = 1, Tick = s.Tick - 5 };
            Assert.That(HasRetreat(AiCommands(s), fit.Id), Is.EqualTo(retreats), difficulty);
        }

        [Test]
        public void A_quiet_damaged_unit_is_not_focused_no_retreat_without_recent_damage()
        {
            var s = CreateMatch(Seed, "hard");
            s.Tick = 60;
            var fit = Own(s, FighterJet, 0, 1700);
            ApplyDamage(s, fit, fit.MaxHp * 0.7, 0);
            fit.LastDamagedBy = new DamagedBy { Id = 1, Tick = s.Tick - 200 }; // damage 20 s old
            Assert.That(AiCommands(s).Exists(c => c.Kind == "retreat"), Is.False);
        }

        [Test]
        public void Armed_units_only_an_unarmed_AWACS_never_retreats_off_its_station()
        {
            var s = CreateMatch(Seed, "hard");
            s.Tick = 60;
            var awacs = Own(s, Awacs, 0, 1500);
            ApplyDamage(s, awacs, awacs.MaxHp * 0.7, 0);
            awacs.LastDamagedBy = new DamagedBy { Id = 1, Tick = s.Tick - 5 };
            Assert.That(AiCommands(s).Exists(c => c.Kind == "retreat"), Is.False);
        }

        // --- hard-mode strike memory (§9.5) ---

        [Test]
        public void Intercepted_strikes_are_remembered_and_the_discounted_plan_is_dropped()
        {
            var s = Isolated(Seed, "hard");
            s.Tick = 310; // past hard's 300-tick offense gate
            Own(s, RadarStation, 200, 1150, 0); // red airfield radar picks it up
            Detection.UpdateDetection(s);
            var key = StrikeKey(RadarStation, new Vec2(200, 1150));
            for (var cycle = 1; cycle <= 5; cycle++)
            {
                Own(s, StealthBomber, 100, 1700);
                Own(s, StealthBomber, -100, 1700);
                var cmds = AiCommands(s);
                var strike = cmds.Find(c => c.Kind == "strikeRun");
                if (cycle <= 4)
                {
                    // failures 1..4 → discount 0.7/0.4/0.1 → still positive through cycle 4
                    Assert.That(strike, Is.Not.Null, $"cycle {cycle}");
                    foreach (var id in strike.UnitIds) ApplyDamage(s, s.Entities[id], 9999, 0);
                }
                else
                {
                    Assert.That(strike, Is.Null, "discounted to zero after 4 interceptions");
                    Assert.That(s.Ai.Memory.StrikeFailures.TryGet(key, out var failures) ? failures : 0, Is.EqualTo(4));
                }
                s.Tick += 60; // each judge needs ≥ 5 s since the strike was issued
            }
        }

        // --- determinism & economy sanity (§11.1) ---

        [Test]
        public void Group_orders_target_only_the_AIs_own_armed_units()
        {
            var s = CreateMatch(Seed, "hard");
            Own(s, Helicopter, 0, 1200, 0); // 600 from red base — detected by radar 700
            Detection.UpdateDetection(s);
            s.Tick = 60;
            var defend = AiCommands(s).Find(c => c.Kind == "attackMove" || c.Kind == "attack");
            Assert.That(defend, Is.Not.Null);
            foreach (var id in defend.UnitIds)
            {
                var e = s.Entities[id];
                Assert.That(e.Owner, Is.EqualTo(1));
                Assert.That(WeaponOf(e).HasValue, Is.True);
            }
        }

        [Test]
        public void Strike_keys_use_JS_half_up_rounding()
        {
            Assert.That(StrikeKey(RadarStation, new Vec2(200, 1150)), Is.EqualTo("radarStation:200:1150"));
            Assert.That(StrikeKey(AaBattery, new Vec2(-100.5, 2.4)), Is.EqualTo("aaBattery:-100:2"));
        }

        // --- reactivated: step-driven §9.2 cadence + §8.8 AUTO class ---

        [Test]
        public void The_AI_acts_by_itself_inside_step_with_zero_player_input()
        {
            var s = CreateMatch(Seed, "medium");
            s.Players[1].Credits = 5000;
            // decisions exactly at cadence boundaries; builds take ≥ 240 ticks so the
            // queue only ever grows inside this window
            var grew = new bool[25];
            for (var i = 0; i < 25; i++)
            {
                var before = s.Players[1].BuildQueue.Count;
                Sim.Step(s, new List<Command>());
                grew[i] = s.Players[1].BuildQueue.Count > before;
            }
            var decided = new List<int>();
            for (var i = 0; i < grew.Length; i++)
            {
                if (grew[i]) decided.Add(i);
            }
            Assert.That(decided, Is.EqualTo(new[] { 0, 10, 20 })); // decisions at t=0/10/20; the t=0 build is legal (idle economy)
        }

        [Test]
        public void Group_orders_enqueue_as_the_AUTO_order_class()
        {
            var s = CreateMatch(Seed, "hard");
            Own(s, Helicopter, 0, 1200, 0); // 600 from red base — detected by radar 700
            Detection.UpdateDetection(s);
            s.Tick = 60;
            Sim.Step(s, new List<Command>()); // the AI's defend group order applies as AUTO
            var sawAuto = false;
            foreach (var id in SortedIds(s))
            {
                var e = s.Entities[id];
                if (e.Owner != 1 || e.OrderQueue.Count == 0) continue;
                if (e.OrderQueue[0].Cls == OrderClassValues.Auto && e.OrderQueue[0].Order.Kind == "attackMove") sawAuto = true;
            }
            Assert.That(sawAuto, Is.True); // AI-issued orders enter the queue tail-first as AUTO (§8.8)
        }

        // DEFERRED: none — the AUTO-class test above and the §9.2 cadence test were
        // reactivated; the serialization/determinism economy tests moved to
        // CanonicalJsonTests.
    }
}
