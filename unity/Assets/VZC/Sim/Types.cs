// 1:1 port of frontend/src/combat/types.ts — the shared state contract (§11.2).
// Sim stays engine-agnostic: no UnityEngine, doubles for TS Numbers, optional
// TS fields become nullable (undefined omitted at serialization, null kept).

using System.Collections.Generic;

namespace VZC.Sim
{
    /// <summary>Position on the map plane (TS: {x, z}).</summary>
    public struct Vec2
    {
        public double X;
        public double Z;

        public Vec2(double x, double z)
        {
            X = x;
            Z = z;
        }
    }

    /// <summary>Records an object's optional-field first-assignment order — TS JSON key
    /// order is mutation order, and the canonical writer reproduces it exactly.</summary>
    public static class JsonOrder
    {
        /// <summary>TS semantics: re-assignments keep the original insertion position.</summary>
        public static void Define(List<string> keys, string key)
        {
            if (!keys.Contains(key)) keys.Add(key);
        }
    }

    // TS string unions, kept as raw strings so canonical JSON matches byte-for-byte.
    public static class Kinds
    {
        public const string Airfield = "airfield";
        public const string AaBattery = "aaBattery";
        public const string RadarStation = "radarStation";
        public const string SupplyDepot = "supplyDepot";

        public const string Drone = "drone";
        public const string FighterJet = "fighterJet";
        public const string Interceptor = "interceptor";
        public const string Helicopter = "helicopter";
        public const string StealthBomber = "stealthBomber";
        public const string Awacs = "awacs";
        public const string EwJammer = "ewJammer";

        public const string Wedge = "wedge";
        public const string Line = "line";
        public const string Echelon = "echelon";
        public const string Ball = "ball";
    }

    /// <summary>§8.8: every order is player-issued (MANUAL) or sim-generated (AUTO).</summary>
    public static class OrderClassValues
    {
        public const string Manual = "MANUAL";
        public const string Auto = "AUTO";
    }

    /// <summary>The step: {kind, point?|targetId?} payloads live as nullable fields;
    /// the writer emits only the fields each kind actually carries.</summary>
    public sealed class Order
    {
        /// <summary>"move" | "attackMove" | "attack" | "hold" | "retreat" | "strikeRun"</summary>
        public string Kind;
        /// <summary>move / attackMove / strikeRun(§4.5 point variant)</summary>
        public Vec2? Point;
        /// <summary>attack / strikeRun(§4.5 structure target)</summary>
        public int? TargetId;
    }

    /// <summary>§11.2: orderQueue entries carry the order plus its per-entry state (§8.8).</summary>
    public sealed class OrderEntry
    {
        public Order Order;
        public string Cls;
        /// <summary>"state": in-progress orderState captured on a manual front-insert</summary>
        public string State;
        /// <summary>the 3 s disengage latch retained across a pause (§8.8 ENGAGING note)</summary>
        public int? LostTargetSinceTick;
        /// <summary>TS optional-field insertion order for state/lostTargetSinceTick</summary>
        public List<string> OptionalKeys = new List<string>();
    }

    /// <summary>§5.6 snapshot taken when detection lapsed; stale intel is kept.</summary>
    public sealed class LastSeen
    {
        public Vec2 Pos;
        public double Heading;
        public int AliveCount;
    }

    public sealed class DetectedInfo
    {
        public int UntilTick;
        public LastSeen LastSeen;
        /// <summary>§11.2 RULING (phase-4 pre-flight): tick the lastSeen was captured at.</summary>
        public int LastSeenTick;
    }

    /// <summary>TS detectedBy: { 0?: DetectedInfo; 1?: DetectedInfo } — keys "0"/"1".
    /// Insertion order is the refresh order (a blue unit on a red-only radar has key
    /// "1" first), so the canonical writer needs the mutation order tracked.</summary>
    public sealed class DetectedBy
    {
        public DetectedInfo For0;
        public DetectedInfo For1;
        public List<string> OptionalKeys = new List<string>();
    }

    /// <summary>Sim entity (§11.2). TS optional fields are null when never assigned;
    /// the canonical writer omits them exactly like JSON.stringify does.</summary>
    public sealed class Entity
    {
        public int Id;
        /// <summary>0 = user (Blue), 1 = AI (Red)</summary>
        public int Owner;
        public string Kind;
        public Vec2 Pos;
        /// <summary>radians; 0 = +X, growing toward +Z</summary>
        public double Heading;
        public double Speed;
        /// <summary>per drone for squadrons</summary>
        public double Hp;
        public double MaxHp;
        public List<OrderEntry> OrderQueue = new List<OrderEntry>();
        // TS literals create orderQueue before orderState (spawn-site order matters to serialization)
        public string OrderState;
        // squadron-only (§4.3)
        public int? AliveCount;
        public double? CarryDamage;
        public string Formation;
        // combat bookkeeping (phase 1)
        public int? TargetId;
        public DamagedBy LastDamagedBy;
        public int? LostTargetSinceTick;
        public Vec2? EngageAnchor;
        // §6.2: units dock at the airfield pad for 3 s before flying out
        public int? DockedUntilTick;
        // §8.7: docked indefinitely by a retreat until a new manual order arrives
        public bool? RetreatDocked;
        // bomber-only (§4.5)
        /// <summary>sim tick of the last bomb release (10 s cooldown floor)</summary>
        public int? LastBombTick;
        /// <summary>§4.5: firing the bomb exposes the bomber 15 s at 60 % signature</summary>
        public int? ExposedUntilTick;
        /// <summary>resolved impact point of the active strike run</summary>
        public Vec2? StrikeImpact;
        // §5: per-detecting-player view — entries exist only for players that
        // have detected this entity at least once
        public DetectedBy DetectedBy;
        /// <summary>TS optional-field first-assignment order (JSON.stringify emits
        /// string-object keys in mutation order); literal keys omit this list.</summary>
        public List<string> OptionalKeys = new List<string>();
    }

    /// <summary>TS lastDamagedBy: { id, tick }.</summary>
    public sealed class DamagedBy
    {
        public int Id;
        public int Tick;
    }

    /// <summary>§4.1 step 7 bomb entity: 60 u/s along the release heading toward impact.</summary>
    public sealed class Bomb
    {
        public int Owner;
        public Vec2 Pos;
        public double Heading;
        public Vec2 Impact;
        public int BomberId;
        /// <summary>per-player visibility, stamped from the bomber's live state</summary>
        public bool[] VisibleTo = new bool[2];
    }

    /// <summary>§5.6: a discovered structure leaves a dimmed wreck marker for 60 s.</summary>
    public sealed class Wreck
    {
        public int Id;
        public int Owner;
        public string Kind;
        public Vec2 Pos;
        public int UntilTick;
        public bool[] SeenBy = new bool[2];
    }

    /// <summary>One airfield queue entry (§6.2); progress in integer ticks for exactness.</summary>
    public sealed class BuildItem
    {
        public string Kind;
        /// <summary>fractional under the depot ×1.25 build speed (§2.2)</summary>
        public double RemainingTicks;
    }

    public sealed class PlayerState
    {
        public double Credits;
        public List<BuildItem> BuildQueue = new List<BuildItem>();
        /// <summary>§10.1 fallback: contiguous ticks with no alive-or-docked airframes + empty queue</summary>
        public int AnnihilationTicks;
    }

    /// <summary>§9.1: the AI's tiny persistent memory; serialized for replay stability.</summary>
    public sealed class AiMemory
    {
        /// <summary>§9.5 hard: intercepted-strike counts per key — TS Record insertion
        /// order matters for canonical JSON, hence the ordered wrapper.</summary>
        public OrderedCounts StrikeFailures = new OrderedCounts();
        /// <summary>the strike being judged: issued bombers watched for ≥ 5 s</summary>
        public LastStrikeRef LastStrike;
    }

    public sealed class LastStrikeRef
    {
        public string Key;
        public int Tick;
        public List<int> BomberIds = new List<int>();
    }

    /// <summary>Keeps string→int pairs in TS Record (insertion) order with update-in-place.</summary>
    public sealed class OrderedCounts
    {
        private readonly List<KeyValuePair<string, int>> _entries = new List<KeyValuePair<string, int>>();

        public int Count => _entries.Count;

        public string KeyAt(int index) => _entries[index].Key;

        public int ValueAt(int index) => _entries[index].Value;

        public bool TryGet(string key, out int value)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Key == key)
                {
                    value = _entries[i].Value;
                    return true;
                }
            }
            value = 0;
            return false;
        }

        public void Set(string key, int value)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Key == key)
                {
                    _entries[i] = new KeyValuePair<string, int>(key, value);
                    return;
                }
            }
            _entries.Add(new KeyValuePair<string, int>(key, value));
        }

        public void Remove(string key)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Key == key)
                {
                    _entries.RemoveAt(i);
                    return;
                }
            }
        }
    }

    public sealed class AiState
    {
        /// <summary>"easy" | "medium" | "hard" | "off"</summary>
        public string Difficulty;
        public AiMemory Memory = new AiMemory();
    }

    /// <summary>§7.2 capture objectives: 'W' | 'E' | 'N' | 'S' | 'C'.</summary>
    public sealed class ZoneState
    {
        public string Id;
        /// <summary>null = NEUTRAL (§7.4)</summary>
        public int? Owner;
        /// <summary>per-side capture timers, index = player; 50 (5 s) captures (§7.4 QA)</summary>
        public int[] CaptureTicks = new int[2];
        public bool Contested;
        /// <summary>per-side hold flags (§7.4 garrison-to-earn)</summary>
        public bool[] Holds = new bool[2];
    }

    /// <summary>§8.1 command envelope (unit order, build base-action, or setFormation).</summary>
    public sealed class Command
    {
        public int PlayerId;
        /// <summary>"move" | "attackMove" | "attack" | "hold" | "build" | "retreat" | "strikeRun" | "setFormation"</summary>
        public string Kind;
        public List<int> UnitIds = new List<int>();
        public Vec2? Point;
        public int? TargetId;
        /// <summary>build-only payload (§8.1: a base action, not an entity order)</summary>
        public string BuildKind;
        /// <summary>setFormation payload (§8.4)</summary>
        public string Formation;
    }

    /// <summary>this tick's kill/capture log — TS union flattened to one class;
    /// the writer emits only the fields each type carries.</summary>
    public sealed class SimEvent
    {
        /// <summary>"entityDestroyed" | "zoneCaptured"</summary>
        public string Type;
        public int Tick;
        public int Id;
        public string Kind;
        public int Owner;
        public string Zone;
    }

    /// <summary>§4.1 cosmetic weapon-fire fx: render data, not a projectile entity.
    /// Cleared every step; EXCLUDED from serialization.</summary>
    public sealed class Shot
    {
        public Vec2 From;
        public Vec2 To;
        public string AttackerKind;
        public string TargetKind;
        public int Owner;
        public bool[] VisibleTo = new bool[2];
    }

    /// <summary>TS winner: PlayerId | 'draw' | null.</summary>
    public enum WinnerState
    {
        None = 0, // TS null
        Player0 = 1,
        Player1 = 2,
        Draw = 3,
    }

    /// <summary>§11.2 root state. TS arrays → fixed arrays; Map → Dictionary (never
    /// foreach directly — iterate sorted ids, §11.1).</summary>
    public sealed class MatchState
    {
        public int Tick;
        /// <summary>[u32;4] carried for snapshot parity only — the sim consumes no RNG</summary>
        public uint[] Seed = new uint[4];
        public PlayerState[] Players = new PlayerState[2];
        public Dictionary<int, Entity> Entities = new Dictionary<int, Entity>();
        public List<ZoneState> Zones = new List<ZoneState>();
        public int NextEntityId;
        public List<SimEvent> Events = new List<SimEvent>();
        public List<Shot> Shots = new List<Shot>();
        public List<Bomb> Bombs = new List<Bomb>();
        public List<Wreck> Wrecks = new List<Wreck>();
        public AiState Ai = new AiState();
        public WinnerState Winner = WinnerState.None;
    }

    /// <summary>§11.2 filtered per-player view: VISIBLE = live, GHOST = last-seen, HIDDEN = omitted.</summary>
    public sealed class ViewEntity
    {
        public int Id;
        public int Owner;
        public string Kind;
        public Vec2 Pos;
        public double Heading;
        /// <summary>live only (ghosts carry position/strength, not hp, §5.6)</summary>
        public double? Hp;
        public int? AliveCount;
        /// <summary>live only (§8.4, for the squadron's slot geometry)</summary>
        public string Formation;
        /// <summary>VISIBLE = view tick (age 0); GHOST = tick detection last refreshed</summary>
        public int? LastSeenTick;
        /// <summary>"VISIBLE" | "GHOST"</summary>
        public string Visibility;
    }

    /// <summary>A discovered structure wreck in a player's view (§5.6).</summary>
    public sealed class WreckView
    {
        public int Id;
        public int Owner;
        public string Kind;
        public Vec2 Pos;
    }
}
