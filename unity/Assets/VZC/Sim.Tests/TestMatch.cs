// Port of sim.ts createMatch — a test-local stand-in until the sim module lands
// (S1 port order put sim after units). When VZC.Sim.Sim arrives, delete this and
// its tests move to the sim module's own tests.

using System.Collections.Generic;
using VZC.Sim;
using static VZC.Sim.Units;
using static VZC.Sim.World;

namespace VZC.Sim.Tests
{
    internal static class TestMatch
    {
        public static MatchState CreateMatch(uint[] seed, string difficulty = "medium")
        {
            return Sim.CreateMatch(seed, difficulty); // the sim module's own CreateMatch now
        }

        /// <summary>Starter airframes removed, structures kept (economy.test.ts isolated()).</summary>
        public static MatchState Isolated(uint[] seed, string difficulty = "off")
        {
            var s = CreateMatch(seed, difficulty);
            foreach (var id in Units.SortedIds(s))
            {
                if (!Units.IsStructure(s.Entities[id].Kind)) s.Entities.Remove(id);
            }
            return s;
        }

        /// <summary>Full-tick run helper: step() N times with empty input.</summary>
        public static void RunStep(MatchState s, int ticks)
        {
            var none = new List<Command>();
            for (var t = 0; t < ticks; t++) Sim.Step(s, none);
        }

        /// <summary>Reduced tick for economy-level tests: events cleared, economy accrued,
        /// zones processed (at the pre-increment tick, matching step()'s order), tick advanced.
        /// The full pipeline (orders/movement/detection/fire/bombs/winner) lives in Sim.step.</summary>
        public static void RigTick(MatchState s)
        {
            s.Events.Clear();
            Economy.TickEconomy(s);
            Economy.TickZones(s);
            s.Tick++;
        }

        public static void Run(MatchState s, int ticks)
        {
            for (var t = 0; t < ticks; t++) RigTick(s);
        }

        public static ZoneState ZoneOf(MatchState s, string id)
        {
            foreach (var z in s.Zones)
            {
                if (z.Id == id) return z;
            }
            throw new KeyNotFoundException($"no zone {id}");
        }

        /// <summary>Grant includes the garrison (test rig shortcut, economy.test.ts grantZone()).</summary>
        public static void GrantZone(MatchState s, string id, int owner)
        {
            var z = ZoneOf(s, id);
            z.Owner = owner;
            z.Contested = false;
            z.Holds = new[] { owner == 0, owner == 1 };
        }

        /// <summary>Spawn an airframe directly at pos, bypassing the build queue (test rig).</summary>
        /// <summary>Reduced tick for detection-level tests: detection refreshed, deaths
        /// pruned, wreck expiry applied, tick advanced. The fire/economy pipeline lives in step().</summary>
        public static void DetectionTick(MatchState s)
        {
            Detection.UpdateDetection(s);
            Units.PruneDead(s);
            s.Wrecks.RemoveAll(w => !(w.UntilTick > s.Tick));
            s.Tick++;
        }

        public static void RunDet(MatchState s, int ticks)
        {
            for (var t = 0; t < ticks; t++) DetectionTick(s);
        }

        /// <summary>entities wiped (detection.test.ts/bombing.test.ts arena())</summary>
        public static MatchState Arena(uint[] seed)
        {
            var s = CreateMatch(seed);
            s.Entities.Clear();
            return s;
        }

        public static Entity SpawnAt(MatchState s, int owner, double x, double z)
        {
            return Units.SpawnEntity(s, new SpawnOptions { Owner = owner, Kind = Kinds.Drone, Pos = new Vec2(x, z) });
        }
    }
}
