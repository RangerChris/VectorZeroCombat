// 1:1 port of frontend/src/combat/ai.ts — §9 enemy strategic AI: utility-scored
// decisions on a fixed cadence that is the only global knob (§9.2). Intel
// honesty (§9.4): the enemy side is read ONLY through VisibleStateFor(…, 1) +
// wrecks; zone owner is PUBLIC knowledge (phase-4 pre-flight ruling) while
// holds/captureTicks stay unread. The AI never sees player commands. No RNG
// anywhere — ties resolve to the lower enum index (§11.1). AI-issued unit
// orders enqueue as AUTO class (§8.8).

using System;
using System.Collections.Generic;

namespace VZC.Sim
{
    public static class Ai
    {
        /// <summary>§9.5 exact deltas (only cadence is global, §9.2); 'off' short-circuits.</summary>
        public static readonly Dictionary<string, int> AI_Cadence = new Dictionary<string, int>
        {
            ["easy"] = 20, ["medium"] = 10, ["hard"] = 5,
        };
        public static readonly Dictionary<string, int> AI_BuildCap = new Dictionary<string, int>
        {
            ["easy"] = 2, ["medium"] = 3, ["hard"] = 4,
        };
        public static readonly Dictionary<string, int> AI_GroupBudget = new Dictionary<string, int>
        {
            ["easy"] = 1, ["medium"] = 2, ["hard"] = 3,
        };

        /// <summary>§9.5 grace before the FIRST aggressive action; §10.2's global 45 s
        /// build-up (cap off, AI passive) applies to everyone — easy stacks on top (§10.2).</summary>
        public static readonly Dictionary<string, int> AI_OffenseStart = new Dictionary<string, int>
        {
            ["easy"] = 900, ["medium"] = 450, ["hard"] = 300,
        };

        private static readonly Dictionary<string, double> BaseThreatRange = new Dictionary<string, double>
        {
            ["easy"] = 800, ["medium"] = 1200, ["hard"] = 1200,
        };
        private static readonly Dictionary<string, double> RetreatHp = new Dictionary<string, double>
        {
            ["easy"] = 0, ["medium"] = 0.35, ["hard"] = 0.45,
        };

        private const int FocusTicks = 50; // §9.3.5: damage taken within the last 5 s = "being focused"
        private const double RetreatHpCeiling = 0.8; // §9.3.5: never retreat an entity above 80% hp

        private static readonly Dictionary<string, double> IdealMix = new Dictionary<string, double>
        {
            [Kinds.FighterJet] = 0.3, [Kinds.Drone] = 0.25, [Kinds.Interceptor] = 0.2,
            [Kinds.Helicopter] = 0.1, [Kinds.StealthBomber] = 0.1, [Kinds.Awacs] = 0.03, [Kinds.EwJammer] = 0.02,
        };

        /// <summary>§9.3.1 hard counter-picking: detected threat kind ⇒ build weight spikes for the answer.</summary>
        private static readonly Dictionary<string, string> Answer = new Dictionary<string, string>
        {
            [Kinds.Drone] = Kinds.FighterJet, [Kinds.FighterJet] = Kinds.FighterJet,
            [Kinds.Interceptor] = Kinds.FighterJet, [Kinds.Helicopter] = Kinds.Interceptor,
            [Kinds.StealthBomber] = Kinds.Interceptor, [Kinds.Awacs] = Kinds.FighterJet,
            [Kinds.EwJammer] = Kinds.FighterJet,
        };
        private const double ThreatSpike = 0.8;

        /// <summary>§9.3.3 strike targets: structure value × (1 − aaCover) × jammer factor.</summary>
        private static readonly Dictionary<string, double> StructureValue = new Dictionary<string, double>
        {
            [Kinds.Airfield] = 100, [Kinds.RadarStation] = 70, [Kinds.AaBattery] = 55, [Kinds.SupplyDepot] = 40,
        };
        private const double AaDangerRadius = 1500;
        private const int ZoneUnits = 4; // per capture group
        private const int StrikeJudgeTicks = 50; // watch an issued strike ≥ 5 s before calling it failed
        private const double StrikeDiscount = 0.3; // §9.5 hard: score × max(0, 1 − 0.3 × failures)

        /// <summary>Candidate enum order for the §11.1 tie rule: §9.3 lists capture(0)
        /// before strike(1) before defend(2); retreat is a per-unit sub-decision, exempt.</summary>
        private const int EnumZone = 0;
        private const int EnumStrike = 1;

        /// <summary>JS Math.round is half-up; C# Math.Round defaults to banker's rounding.</summary>
        public static string StrikeKey(string kind, Vec2 pos)
        {
            return $"{kind}:{jsRound(pos.X)}:{jsRound(pos.Z)}";
        }

        private static long jsRound(double x) => (long)Math.Floor(x + 0.5);

        private class GroupCandidate
        {
            public int EnumIndex;
            public double Score;
            public Command Cmd;
            /// <summary>§9.5 hard: strike candidates carry their key so an executed strike is remembered.</summary>
            public string Key;
        }

        // --- available-force helpers (own side = full truth; enemy side = view only) ---

        /// <summary>§9.4: own units are never fogged, so internal state (docking, queue head)
        /// is legitimate to read; everything enemy comes from the view.</summary>
        private static List<Entity> OwnUnits(MatchState state)
        {
            var own = new List<Entity>();
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Owner == 1 && !Units.IsStructure(e.Kind) && Units.Alive(e)) own.Add(e);
            }
            return own;
        }

        /// <summary>orderable = not docked, not already retreating mid-flight, not mid strike-run.</summary>
        private static bool Orderable(MatchState state, Entity e)
        {
            if (e.RetreatDocked ?? false) return false;
            if (e.DockedUntilTick.HasValue && e.DockedUntilTick.Value > state.Tick) return false;
            var head = e.OrderQueue.Count > 0 ? e.OrderQueue[0] : null;
            return head == null || (head.Order.Kind != "retreat" && head.Order.Kind != "strikeRun");
        }

        private static bool Armed(Entity e) => Units.WeaponOf(e).HasValue;
        private static bool Bomber(Entity e) => e.Kind == Kinds.StealthBomber;

        /// <summary>§9.3.2 force centroid over orderable armed units (empty ⇒ own base).</summary>
        private static Vec2 CentroidOf(List<Entity> units)
        {
            if (units.Count == 0) return World.AirfieldPos[1];
            double x = 0, z = 0;
            foreach (var e in units)
            {
                x += e.Pos.X;
                z += e.Pos.Z;
            }
            return new Vec2(x / units.Count, z / units.Count);
        }

        private static List<Entity> NearestUnits(List<Entity> units, int take, Vec2 at, HashSet<int> exclude = null)
        {
            var picked = new List<Entity>();
            var scored = new List<(Entity E, double D)>();
            foreach (var e in units)
            {
                if (exclude != null && exclude.Contains(e.Id)) continue;
                scored.Add((e, World.Distance(e.Pos, at)));
            }
            scored.Sort((a, b) =>
            {
                var byDistance = a.D.CompareTo(b.D);
                return byDistance != 0 ? byDistance : a.E.Id.CompareTo(b.E.Id);
            });
            for (var i = 0; i < scored.Count && i < take; i++) picked.Add(scored[i].E);
            return picked;
        }

        // --- decisions ---------------------------------------------------------------

        /// <summary>§9.2/§9.3: the AI's decision tick output — at most 1 build + budget
        /// group orders, plus per-unit retreats (exempt from the budget, §9.3.5).</summary>
        public static List<Command> AiCommands(MatchState state)
        {
            var ai = state.Ai;
            if (state.Winner != WinnerState.None || ai == null || ai.Difficulty == "off") return new List<Command>();
            var d = ai.Difficulty; // the three §9.5 active levels
            if (state.Tick % AI_Cadence[d] != 0) return new List<Command>();

            var view = Detection.VisibleStateFor(state, 1);
            var own = OwnUnits(state);
            var enemyView = view.Entities.FindAll(e => e.Owner == 0);

            NoteStrikeOutcome(state, ai.Memory);

            var cmds = new List<Command>();

            // §9.3.5 retreat: per-unit sub-decision each tick — outside the group budget
            var retreating = RetreatCandidates(state, d, own);
            if (retreating.Count > 0)
            {
                var retreat = new Command { PlayerId = 1, Kind = "retreat" };
                retreat.UnitIds.AddRange(retreating);
                cmds.Add(retreat);
            }

            // §9.3.4 defendBase: a detected enemy (airframe) near the base spikes hard and
            // consumes the tick's forces — offense waits
            var threatPos = BaseThreatPos(d, enemyView);
            if (threatPos.HasValue)
            {
                var defenders = new List<int>();
                foreach (var e in own)
                {
                    if (Armed(e) && Orderable(state, e)) defenders.Add(e.Id);
                }
                if (defenders.Count > 0)
                {
                    cmds.Add(new Command { PlayerId = 1, Kind = "attackMove", UnitIds = defenders, Point = World.ClampToMap(threatPos.Value) });
                }
            }
            else if (state.Tick >= AI_OffenseStart[d])
            {
                var groups = OffenseCandidates(state, ai.Memory, own, enemyView);
                groups.Sort((a, b) =>
                {
                    var byScore = b.Score.CompareTo(a.Score);
                    return byScore != 0 ? byScore : a.EnumIndex.CompareTo(b.EnumIndex);
                });
                var assigned = new HashSet<int>();
                var budget = AI_GroupBudget[d];
                for (var i = 0; i < groups.Count && i < budget; i++)
                {
                    var g = groups[i];
                    var allAssigned = true;
                    foreach (var id in g.Cmd.UnitIds)
                    {
                        if (!assigned.Contains(id)) allAssigned = false;
                    }
                    if (allAssigned) continue;
                    foreach (var id in g.Cmd.UnitIds) assigned.Add(id);
                    cmds.Add(g.Cmd);
                    if (g.Cmd.Kind == "strikeRun" && g.Key != null)
                    {
                        RememberStrike(ai.Memory, d, g.Key, g.Cmd.UnitIds, state.Tick);
                    }
                }
            }

            // §9.3.1 build: at most 1 per decision tick
            var build = BuildCommand(state, d, enemyView);
            if (build != null) cmds.Add(build);

            return cmds;
        }

        // --- retreat (§9.3.5) ---------------------------------------------------------

        private static List<int> RetreatCandidates(MatchState state, string difficulty, List<Entity> own)
        {
            var ids = new List<int>();
            if (difficulty == "easy") return ids; // §9.5: off
            foreach (var e in own)
            {
                if (!Armed(e) || !Orderable(state, e)) continue;
                var frac = e.Hp / e.MaxHp;
                if (frac > RetreatHpCeiling) continue; // §9.3.5: never retreat above 80%
                if (frac > RetreatHp[difficulty]) continue;
                var focused = e.LastDamagedBy != null && state.Tick - e.LastDamagedBy.Tick <= FocusTicks;
                if (focused) ids.Add(e.Id);
            }
            return ids;
        }

        // --- defense (§9.3.4) ---------------------------------------------------------

        /// <summary>The centroid of detected (VISIBLE or GHOST) enemy airframes inside the
        /// trigger radius; structures never count as moving threats, null = no spike.</summary>
        private static Vec2? BaseThreatPos(string difficulty, List<ViewEntity> enemyView)
        {
            var pad = World.AirfieldPos[1];
            double x = 0, z = 0;
            var near = 0;
            foreach (var e in enemyView)
            {
                if (Units.IsStructure(e.Kind)) continue;
                if (World.Distance(e.Pos, pad) > BaseThreatRange[difficulty]) continue;
                x += e.Pos.X;
                z += e.Pos.Z;
                near++;
            }
            return near == 0 ? (Vec2?)null : new Vec2(x / near, z / near);
        }

        // --- offense (§9.3.2/§9.3.3) --------------------------------------------------

        private static List<GroupCandidate> OffenseCandidates(
            MatchState state, AiMemory memory, List<Entity> own, List<ViewEntity> enemyView)
        {
            var candidates = new List<GroupCandidate>();
            var capturable = new List<Entity>();
            foreach (var e in own)
            {
                if (Armed(e) && !Bomber(e) && Orderable(state, e)) capturable.Add(e); // bombers strike, don't garrison
            }
            var centroid = CentroidOf(capturable);
            var knownAA = enemyView.FindAll(e => e.Kind == Kinds.AaBattery);
            var jammers = new List<Entity>();
            foreach (var e in own)
            {
                if (e.Kind == Kinds.EwJammer) jammers.Add(e);
            }

            // §9.3.2 captureZone: income × proximity − danger, zones the AI doesn't own
            foreach (var z in World.Zones)
            {
                int? owner = null;
                foreach (var sz in state.Zones)
                {
                    if (sz.Id == z.Id) owner = sz.Owner;
                }
                if (owner == 1) continue; // public knowledge (ruling)
                var proximity = Math.Max(0, 1 - World.Distance(centroid, new Vec2(z.X, z.Z)) / 3000);
                var at = new Vec2(z.X, z.Z);
                var covered = knownAA.Exists(aa => World.Distance(aa.Pos, at) <= AaDangerRadius);
                var jammed = jammers.Exists(j => World.Distance(j.Pos, at) <= Detection.JamRadius);
                if (covered && !jammed) continue; // AA-covered without an answer scores ~0
                var danger = covered ? 0.1 : 0;
                var units = NearestUnits(capturable, ZoneUnits, at);
                if (units.Count == 0) continue;
                var cmd = new Command { PlayerId = 1, Kind = "attackMove", Point = at };
                foreach (var u in units) cmd.UnitIds.Add(u.Id);
                candidates.Add(new GroupCandidate { EnumIndex = EnumZone, Score = z.Income * proximity - danger, Cmd = cmd });
            }

            // §9.3.3 strikeTarget: bombers (2+) hit known lightly defended structures
            var strikeUnits = new List<Entity>();
            foreach (var e in own)
            {
                if (Bomber(e) && Orderable(state, e)) strikeUnits.Add(e);
            }
            if (strikeUnits.Count >= 2)
            {
                foreach (var t in enemyView.FindAll(e => Units.IsStructure(e.Kind)))
                {
                    var at = new Vec2(t.Pos.X, t.Pos.Z);
                    var covered = knownAA.Exists(aa => World.Distance(aa.Pos, at) <= AaDangerRadius);
                    var jammed = jammers.Exists(j => World.Distance(j.Pos, at) <= Detection.JamRadius);
                    var key = StrikeKey(t.Kind, at);
                    memory.StrikeFailures.TryGet(key, out var fails);
                    // §9.3.3: covered ⇒ (1 − aaCover) = 0 unless a jammer is in the plan
                    var score = StructureValue[t.Kind] * (covered ? (jammed ? 0.3 : 0) : 1) * (jammed ? 1.2 : 0.4);
                    score *= Math.Max(0, 1 - StrikeDiscount * fails); // §9.5 hard: discounts repeat failures
                    if (score <= 0) continue;
                    var cmd = new Command { PlayerId = 1, Kind = "strikeRun", TargetId = t.Id };
                    cmd.UnitIds.AddRange(strikeUnits.ConvertAll(e => e.Id));
                    candidates.Add(new GroupCandidate { EnumIndex = EnumStrike, Score = score, Key = key, Cmd = cmd });
                }
            }

            return candidates;
        }

        // --- build (§9.3.1) ------------------------------------------------------------

        private static Command BuildCommand(MatchState state, string difficulty, List<ViewEntity> enemyView)
        {
            var player = state.Players[1];
            if (player.BuildQueue.Count >= AI_BuildCap[difficulty]) return null;

            // current force composition ratios (squadrons count once each, §9.3.1)
            var counts = new Dictionary<string, int>();
            var total = 0;
            foreach (var e in OwnUnits(state))
            {
                counts.TryGetValue(e.Kind, out var current);
                counts[e.Kind] = current + 1;
                total++;
            }

            // hard counter-picking spikes on the detected threat kinds (§9.3.1/§9.5)
            var spikes = new Dictionary<string, double>();
            if (difficulty == "hard")
            {
                foreach (var e in enemyView)
                {
                    if (Units.IsStructure(e.Kind)) continue;
                    if (!Answer.TryGetValue(e.Kind, out var answer)) continue;
                    spikes.TryGetValue(answer, out var spike);
                    spikes[answer] = spike + ThreatSpike;
                }
            }

            string best = null;
            var bestScore = 0.0; // all-negative deficits → idle economy rather than waste, §9.3.1
            foreach (var kind in Airframes.All) // catalogue order keeps the §11.1 tie rule
            {
                var cost = Airframes.Get(kind).Cost;
                if (cost > player.Credits) continue;
                double score;
                if (difficulty == "easy")
                {
                    score = 1 - cost / 1000; // flat: fills the cheapest useful unit (§9.5)
                }
                else
                {
                    var ideal = IdealMix[kind];
                    var ratio = total == 0 ? 0 : (counts.TryGetValue(kind, out var c) ? c : 0) / (double)total;
                    spikes.TryGetValue(kind, out var spike);
                    score = ideal * (ideal - ratio) + spike;
                }
                if (score > bestScore)
                {
                    best = kind; // strict > keeps the lower enum index on ties (§11.1)
                    bestScore = score;
                }
            }
            return best != null ? new Command { PlayerId = 1, Kind = "build", BuildKind = best } : null;
        }

        // --- hard-mode strike memory (§9.5) --------------------------------------------

        /// <summary>Judge the pending strike once ≥ 5 s have passed: every tasked bomber
        /// dead while the key structure stands ⇒ the plan failed once (discount escalates).</summary>
        private static void NoteStrikeOutcome(MatchState state, AiMemory memory)
        {
            var pending = memory.LastStrike;
            if (pending == null || state.Tick - pending.Tick < StrikeJudgeTicks) return;
            memory.LastStrike = null;
            var allDead = true;
            foreach (var id in pending.BomberIds)
            {
                var e = state.Entities.TryGetValue(id, out var found) ? found : null;
                if (e != null && Units.Alive(e)) allDead = false;
            }
            if (allDead)
            {
                memory.StrikeFailures.TryGet(pending.Key, out var failures);
                memory.StrikeFailures.Set(pending.Key, failures + 1);
            }
        }

        /// <summary>Record a strike the AI just committed (hard memory only).</summary>
        private static void RememberStrike(AiMemory memory, string difficulty, string key, List<int> bomberIds, int tick)
        {
            if (difficulty != "hard") return;
            memory.LastStrike = new LastStrikeRef
            {
                Key = key,
                Tick = tick,
                BomberIds = new List<int>(bomberIds),
            };
        }
    }
}
