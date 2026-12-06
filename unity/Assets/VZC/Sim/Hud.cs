// 1:1 port of frontend/src/combat/hud.ts — §8.6 HUD view models: pure
// MatchState→view-model functions; the Unity UI (S3) and command palette
// consume these. Nothing here renders or mutates.

using System;
using System.Collections.Generic;

namespace VZC.Sim
{
    public sealed class SelectionEntry
    {
        public int Id;
        public string Kind;
        public double HpFrac;
        /// <summary>squadrons only (§4.3)</summary>
        public int? AliveCount;
        public string Formation;
        public string OrderLabel;
        public bool Docked;
        /// <summary>§5.4: an AA battery inside an enemy jam circle (null for other kinds)</summary>
        public bool? Jammed;
    }

    public sealed class BuildQueueView
    {
        public int Items;
        /// <summary>null = queue empty</summary>
        public string CurrentKind;
        /// <summary>0..1 through the head item's build time (depot boost included, HUD-grade)</summary>
        public double CurrentProgress;
        /// <summary>remaining seconds on the head item at the current pace</summary>
        public double CurrentSeconds;
        /// <summary>§2.2: a standing supply depot speeds the queue ×1.25</summary>
        public bool DepotBoost;
    }

    public sealed class RosterStats
    {
        public double Dps; // base weapon dps vs the matrix baseline (0 = unarmed)
        public double Range;
        public double Speed;
        public double TurnRate;
        public bool Unarmed;
    }

    public sealed class RosterEntry
    {
        public int Id;
        public string Kind;
        public string Name;
        public double HpFrac;
        /// <summary>squadrons only (§4.3): drones alive of 12</summary>
        public int? AliveCount;
        public string OrderLabel;
        public bool Docked;
        /// <summary>§5.4 AA suppression</summary>
        public bool? Jammed;
        public RosterStats Stats = new RosterStats();
    }

    public sealed class HudView
    {
        public double Credits;
        public double Income;
        public BuildQueueView Queue = new BuildQueueView();
        public List<SelectionEntry> Selection = new List<SelectionEntry>();
        public List<RosterEntry> Roster = new List<RosterEntry>();
    }

    public sealed class MiniUnit
    {
        public int Id;
        public int Owner;
        public string Kind;
        public double X;
        public double Z;
        public bool Ghost;
        /// <summary>§11.2 ruling: the tick this view was captured — ghosts show last-seen age</summary>
        public int? LastSeenTick;
    }

    public sealed class MiniZone
    {
        public string Id;
        /// <summary>null = NEUTRAL (§7.4)</summary>
        public int? Owner;
        public bool Contested;
    }

    public sealed class AirfieldHp
    {
        public int Owner;
        public double Frac;
    }

    public sealed class MinimapView
    {
        public List<MiniUnit> Units = new List<MiniUnit>();
        public List<MiniZone> Zones = new List<MiniZone>();
        /// <summary>per-side airfield hp fraction, index = player</summary>
        public List<AirfieldHp> AirfieldHp = new List<AirfieldHp>();
    }

    public sealed class Alert
    {
        public int Tick;
        public string Text;
    }

    public static class Hud
    {
        private static readonly Dictionary<string, string> KindLabels = new Dictionary<string, string>
        {
            [Kinds.Drone] = "Drone squadron",
            [Kinds.FighterJet] = "Fighter jet",
            [Kinds.Helicopter] = "Helicopter",
            [Kinds.StealthBomber] = "Stealth bomber",
            [Kinds.Interceptor] = "Interceptor",
            [Kinds.Awacs] = "AWACS",
            [Kinds.EwJammer] = "EW jammer",
            [Kinds.Airfield] = "Airfield",
            [Kinds.AaBattery] = "AA battery",
            [Kinds.RadarStation] = "Radar station",
            [Kinds.SupplyDepot] = "Supply depot",
        };

        public static string KindLabel(string kind) => KindLabels[kind];

        private static bool HasDepotAlive(MatchState state, int player)
        {
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Owner == player && e.Kind == Kinds.SupplyDepot && Units.Alive(e)) return true;
            }
            return false;
        }

        private static double BuildSecondsOf(string kind)
        {
            return Units.IsStructure(kind) ? World.StructureStatsOf(kind).BuildSeconds : Airframes.Get(kind).BuildSeconds;
        }

        private static double BuildTicksOf(string kind)
        {
            return BuildSecondsOf(kind) * 10;
        }

        /// <summary>§8.6: the in-progress order of a unit, human-readable.</summary>
        public static string OrderLabel(MatchState state, Entity e)
        {
            if (e.RetreatDocked ?? false) return "retreat";
            var docking = e.DockedUntilTick.HasValue && e.DockedUntilTick.Value > state.Tick;
            var head = e.OrderQueue.Count > 0 ? e.OrderQueue[0].Order : null;
            if (head == null)
            {
                return docking ? "docked" : e.OrderState == "IDLE" ? "idle" : e.OrderState.ToLowerInvariant();
            }
            if (head.Kind == "move" || head.Kind == "attackMove")
            {
                return $"{head.Kind} → {jsRound(head.Point.Value.X)},{jsRound(head.Point.Value.Z)}";
            }
            if (head.Kind == "attack") return $"attack #{head.TargetId.Value}";
            if (head.Kind == "strikeRun") return "strike run";
            return head.Kind;
        }

        /// <summary>JS Math.round is half-up; C# Math.Round defaults to banker's rounding.</summary>
        private static long jsRound(double x) => (long)Math.Floor(x + 0.5);

        /// <summary>§8.6 selection panel + build bar data (own side: full truth is legitimate).</summary>
        public static HudView HudViewOf(MatchState state, int player, IReadOnlyCollection<int> selectedIds)
        {
            var view = new HudView();
            var named = new HashSet<int>(); // one selection names a unit once
            foreach (var id in selectedIds)
            {
                if (!named.Add(id)) continue;
                if (!state.Entities.TryGetValue(id, out var e)) continue;
                if (e.Owner != player || !Units.Alive(e)) continue;
                view.Selection.Add(new SelectionEntry
                {
                    Id = id,
                    Kind = e.Kind,
                    HpFrac = Math.Max(0, e.Hp / e.MaxHp),
                    AliveCount = Units.IsSquadron(e) ? e.AliveCount : null,
                    Formation = e.Formation,
                    OrderLabel = OrderLabel(state, e),
                    Docked = (e.RetreatDocked ?? false) || (e.DockedUntilTick.HasValue && e.DockedUntilTick.Value > state.Tick),
                    Jammed = e.Kind == Kinds.AaBattery ? Detection.IsAaSuppressed(state, e) : (bool?)null,
                });
            }
            var queue = state.Players[player].BuildQueue;
            var boost = queue.Count > 0 && HasDepotAlive(state, player);
            view.Credits = state.Players[player].Credits;
            view.Income = Economy.IncomeRate(state, player);
            view.Queue.Items = queue.Count;
            view.Queue.CurrentKind = queue.Count > 0 ? queue[0].Kind : null;
            view.Queue.CurrentProgress = queue.Count > 0 ? 1 - queue[0].RemainingTicks / BuildTicksOf(queue[0].Kind) : 0;
            view.Queue.CurrentSeconds = queue.Count > 0
                ? Math.Max(0, queue[0].RemainingTicks / (boost ? 1.25 : 1) / 10)
                : 0;
            view.Queue.DepotBoost = boost;
            view.Roster = RosterEntries(state, player);
            return view;
        }

        /// <summary>§8.6-style player unit strip: one card per own living unit (structures
        /// too — they can be jammed or struck; their pad state matters to the commander).</summary>
        private static List<RosterEntry> RosterEntries(MatchState state, int player)
        {
            var list = new List<RosterEntry>();
            foreach (var id in Units.SortedIds(state))
            {
                var e = state.Entities[id];
                if (e.Owner != player || !Units.Alive(e)) continue;
                double dps = 0, range = 0;
                Weapon? weapon;
                if (Units.IsStructure(e.Kind))
                {
                    var s = World.StructureStatsOf(e.Kind);
                    weapon = s.WeaponDps > 0 ? new Weapon(s.WeaponDps, s.WeaponRange) : (Weapon?)null;
                }
                else
                {
                    weapon = Units.WeaponOf(e);
                }
                var speed = Units.IsStructure(e.Kind) ? 0 : Airframes.Get(e.Kind).MaxSpeed;
                var turnRate = Units.IsStructure(e.Kind) ? 0 : Airframes.Get(e.Kind).TurnRate;
                list.Add(new RosterEntry
                {
                    Id = e.Id,
                    Kind = e.Kind,
                    Name = KindLabel(e.Kind),
                    HpFrac = Math.Max(0, e.Hp / e.MaxHp),
                    AliveCount = Units.IsSquadron(e) ? e.AliveCount : null,
                    OrderLabel = OrderLabel(state, e),
                    Docked = e.DockedUntilTick.HasValue && e.DockedUntilTick.Value > state.Tick,
                    Jammed = e.Kind == Kinds.AaBattery ? Detection.IsAaSuppressed(state, e) : (bool?)null,
                    Stats = new RosterStats
                    {
                        Dps = weapon?.Dps ?? 0,
                        Range = weapon?.Range ?? 0,
                        Speed = speed,
                        TurnRate = turnRate,
                        Unarmed = weapon == null,
                    },
                });
            }
            return list;
        }

        /// <summary>§8.6 minimap: own force always, enemies only through the §11.2 view,
        /// zones, bases.</summary>
        public static MinimapView MinimapViewOf(MatchState state, int player)
        {
            var view = Detection.VisibleStateFor(state, player);
            var result = new MinimapView();
            foreach (var e in view.Entities)
            {
                result.Units.Add(new MiniUnit
                {
                    Id = e.Id,
                    Owner = e.Owner,
                    Kind = e.Kind,
                    X = e.Pos.X,
                    Z = e.Pos.Z,
                    Ghost = e.Visibility == Detection.Ghost,
                    LastSeenTick = e.LastSeenTick,
                });
            }
            foreach (var z in state.Zones)
            {
                result.Zones.Add(new MiniZone { Id = z.Id, Owner = z.Owner, Contested = z.Contested });
            }
            for (var owner = 0; owner <= 1; owner++)
            {
                Entity airfield = null;
                foreach (var id in Units.SortedIds(state))
                {
                    var e = state.Entities[id];
                    if (e.Kind == Kinds.Airfield && e.Owner == owner) airfield = e;
                }
                result.AirfieldHp.Add(new AirfieldHp
                {
                    Owner = owner,
                    Frac = airfield != null ? Math.Max(0, airfield.Hp / airfield.MaxHp) : 0,
                });
            }
            return result;
        }

        /// <summary>§8.6 alerts, formatted from this tick's events (the UI accumulates).</summary>
        public static List<Alert> AlertView(MatchState state)
        {
            var alerts = new List<Alert>();
            foreach (var e in state.Events)
            {
                if (e.Type == "entityDestroyed") alerts.Add(new Alert { Tick = e.Tick, Text = $"{KindLabel(e.Kind)} down" });
                else alerts.Add(new Alert { Tick = e.Tick, Text = $"Zone {e.Zone} captured" });
            }
            return alerts;
        }

        /// <summary>§8.6 minimap helper: own airfield pad anchor.</summary>
        public static Vec2 HomePad(int player)
        {
            return World.AirfieldPos[player];
        }
    }
}
