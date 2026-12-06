// 1:1 port of frontend/src/combat/commands.ts — command validation and issuing
// (§8.1): build as a base action, per-unit order building, formation switching.

using System.Collections.Generic;

namespace VZC.Sim
{
    public static class Commands
    {
        /// <summary>§8.1 valid-for column: move/hold/retreat are universal, attack orders
        /// need a weapon, strikeRun is stealth-bomber-only, setFormation is drone-only.</summary>
        private static readonly HashSet<string> Unarmed = new HashSet<string> { Kinds.Awacs, Kinds.EwJammer };

        /// <summary>§8.4 formation keys — applied directly (a shape switch is not a queued route).</summary>
        private static readonly HashSet<string> Formations = new HashSet<string>
        {
            Kinds.Wedge, Kinds.Line, Kinds.Echelon, Kinds.Ball,
        };

        public static bool CanOrder(string kind, string order)
        {
            if (Units.IsStructure(kind)) return false; // §8.1: controllables only
            if (order == "move" || order == "hold" || order == "retreat") return true;
            if (order == "strikeRun") return kind == Kinds.StealthBomber; // §8.1
            if (order == "setFormation") return kind == Kinds.Drone; // §8.4
            return !Unarmed.Contains(kind);
        }

        private static bool Finite(Vec2 p)
        {
            return double.IsFinite(p.X) && double.IsFinite(p.Z);
        }

        /// <summary>§4.1 step 1 (input drain): validate + enqueue one command batch. `cls`
        /// defaults to MANUAL (player input); the AI issues its orders as AUTO
        /// (§8.8: "AI-issued orders" are sim-generated), which appends at the tail.</summary>
        public static bool ApplyCommand(MatchState state, Command cmd, string cls = OrderClassValues.Manual)
        {
            // §8.1: build is a base action through the airfield queue, not an entity order
            if (cmd.Kind == "build")
            {
                return cmd.BuildKind != null && Economy.EnqueueBuild(state, cmd.PlayerId, cmd.BuildKind);
            }
            var applied = false;
            var named = new HashSet<int>(); // D4: one selection names a unit once
            foreach (var unitId in cmd.UnitIds)
            {
                if (!named.Add(unitId)) continue;
                if (!state.Entities.TryGetValue(unitId, out var e)) continue;
                if (e.Owner != cmd.PlayerId || !CanOrder(e.Kind, cmd.Kind)) continue;
                if (cmd.Kind == "setFormation")
                {
                    if (cmd.Formation != null && Formations.Contains(cmd.Formation))
                    {
                        e.Formation = cmd.Formation; // §8.4: cosmetic geometry switch, immediate
                        applied = true;
                    }
                    continue;
                }
                var order = BuildOrder(state, cmd, cmd.PlayerId);
                if (order == null) continue;
                if (Units.EnqueueOrder(e, order, cls)) applied = true;
            }
            return applied;
        }

        private static Order BuildOrder(MatchState state, Command cmd, int owner)
        {
            if (cmd.Kind == "move" || cmd.Kind == "attackMove")
            {
                // D3: a non-finite point would survive clamping as NaN and never resolve
                return cmd.Point.HasValue && Finite(cmd.Point.Value)
                    ? new Order { Kind = cmd.Kind, Point = World.ClampToMap(cmd.Point.Value) }
                    : null;
            }
            if (cmd.Kind == "attack")
            {
                Entity target = null;
                if (cmd.TargetId.HasValue) state.Entities.TryGetValue(cmd.TargetId.Value, out target);
                if (target == null || target.Owner == owner) return null;
                if (Detection.IsDetected(target, owner, state.Tick))
                {
                    return new Order { Kind = "attack", TargetId = target.Id };
                }
                // §5.6: an attack against a ghost routes to the last-seen position; a
                // never-seen unit is un-orderable (also the AI-honesty gate for phase 4)
                var seen = Detection.InfoOf(target, owner);
                return seen != null
                    ? new Order { Kind = "attackMove", Point = World.ClampToMap(seen.LastSeen.Pos) }
                    : null;
            }
            if (cmd.Kind == "strikeRun")
            {
                // §4.5: the target is an enemy structure or a point (point strikes hit what they hit)
                if (cmd.TargetId.HasValue)
                {
                    if (!state.Entities.TryGetValue(cmd.TargetId.Value, out var target)) return null;
                    if (target.Owner == owner || !Units.IsStructure(target.Kind)) return null;
                    return new Order { Kind = "strikeRun", TargetId = target.Id };
                }
                return cmd.Point.HasValue && Finite(cmd.Point.Value)
                    ? new Order { Kind = "strikeRun", Point = World.ClampToMap(cmd.Point.Value) }
                    : null;
            }
            if (cmd.Kind == "retreat") return new Order { Kind = "retreat" }; // §8.7: fly home and dock
            return new Order { Kind = "hold" };
        }
    }
}
