// Canonical JSON for the §11.4 replay/snapshot format — 1:1 port of
// sim.ts serializeState/deserializeState. The writer emits TS JSON.stringify
// semantics: keys in mutation order (tracked by JsonOrder/OptionalKeys),
// null-valued optional keys omitted, no whitespace, shortest-round-trip
// doubles, ints printed without ".0". Shots/events are never serialized
// (§11.4: cosmetic fx never enters the replay hash).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VZC.Sim
{
    public static class CanonicalJson
    {
        public static string SerializeState(MatchState state)
        {
            var sb = new StringBuilder(1 << 16);
            sb.Append("{\"tick\":");
            Num(sb, state.Tick);
            sb.Append(",\"seed\":");
            WriteUintArray(sb, state.Seed);
            sb.Append(",\"players\":");
            WritePlayers(sb, state.Players);
            sb.Append(",\"ai\":{\"difficulty\":");
            WriteString(sb, state.Ai.Difficulty);
            sb.Append(",\"memory\":{\"strikeFailures\":");
            WriteCounts(sb, state.Ai.Memory.StrikeFailures);
            if (state.Ai.Memory.LastStrike != null)
            {
                var ls = state.Ai.Memory.LastStrike;
                sb.Append(",\"lastStrike\":{\"key\":");
                WriteString(sb, ls.Key);
                sb.Append(",\"tick\":");
                Num(sb, ls.Tick);
                sb.Append(",\"bomberIds\":");
                WriteIntArray(sb, ls.BomberIds);
                sb.Append('}');
            }
            sb.Append("}}");
            sb.Append(",\"zones\":");
            WriteZones(sb, state.Zones);
            sb.Append(",\"nextEntityId\":");
            Num(sb, state.NextEntityId);
            sb.Append(",\"winner\":");
            WriteWinner(sb, state.Winner);
            sb.Append(",\"bombs\":");
            WriteBombs(sb, state.Bombs);
            sb.Append(",\"wrecks\":");
            WriteWrecks(sb, state.Wrecks);
            // entities in ascending id (§11.1); shots deliberately omitted (§11.4)
            sb.Append(",\"entities\":[");
            var first = true;
            foreach (var id in Units.SortedIds(state))
            {
                if (!first) sb.Append(',');
                first = false;
                WriteEntity(sb, state.Entities[id]);
            }
            sb.Append("]}");
            return sb.ToString();
        }

        // --- writers ------------------------------------------------------------

        private static void WritePlayers(StringBuilder sb, IReadOnlyList<PlayerState> players)
        {
            sb.Append('[');
            for (var i = 0; i < players.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var p = players[i];
                sb.Append("{\"credits\":");
                Num(sb, p.Credits);
                sb.Append(",\"buildQueue\":[");
                for (var j = 0; j < p.BuildQueue.Count; j++)
                {
                    if (j > 0) sb.Append(',');
                    sb.Append("{\"kind\":");
                    WriteString(sb, p.BuildQueue[j].Kind);
                    sb.Append(",\"remainingTicks\":");
                    Num(sb, p.BuildQueue[j].RemainingTicks);
                    sb.Append('}');
                }
                sb.Append("],\"annihilationTicks\":");
                Num(sb, p.AnnihilationTicks);
                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void WriteCounts(StringBuilder sb, OrderedCounts counts)
        {
            // TS Record insertion order is part of the snapshot contract (§9.1)
            sb.Append('{');
            for (var i = 0; i < counts.Count; i++)
            {
                if (i > 0) sb.Append(',');
                WriteString(sb, counts.KeyAt(i));
                sb.Append(':');
                Num(sb, counts.ValueAt(i));
            }
            sb.Append('}');
        }

        private static void WriteZones(StringBuilder sb, IReadOnlyList<ZoneState> zones)
        {
            sb.Append('[');
            for (var i = 0; i < zones.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var z = zones[i];
                sb.Append("{\"id\":");
                WriteString(sb, z.Id);
                sb.Append(",\"owner\":");
                if (z.Owner.HasValue) Num(sb, z.Owner.Value); else sb.Append("null");
                sb.Append(",\"captureTicks\":");
                WriteIntArray(sb, z.CaptureTicks);
                sb.Append(",\"contested\":");
                sb.Append(z.Contested ? "true" : "false");
                sb.Append(",\"holds\":");
                WriteBoolArray(sb, z.Holds);
                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void WriteWinner(StringBuilder sb, WinnerState winner)
        {
            switch (winner)
            {
                case WinnerState.Player0: Num(sb, 0); break;
                case WinnerState.Player1: Num(sb, 1); break;
                case WinnerState.Draw: WriteString(sb, "draw"); break;
                default: sb.Append("null"); break; // TS null
            }
        }

        private static void WriteBombs(StringBuilder sb, IReadOnlyList<Bomb> bombs)
        {
            sb.Append('[');
            for (var i = 0; i < bombs.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var b = bombs[i];
                WriteVec(sb, b.Owner, b.Pos, b.Heading, b.Impact, b.BomberId, b.VisibleTo);
                // shape: {"owner":N,"pos":{x,z},"heading":N,"impact":{x,z},"bomberId":N,"visibleTo":[..]}
            }
            sb.Append(']');
        }

        private static void WriteVec(
            StringBuilder sb, int owner, Vec2 pos, double heading, Vec2 impact, int bomberId, bool[] visibleTo)
        {
            sb.Append("{\"owner\":");
            Num(sb, owner);
            sb.Append(",\"pos\":");
            WriteVec2(sb, pos);
            sb.Append(",\"heading\":");
            Num(sb, heading);
            sb.Append(",\"impact\":");
            WriteVec2(sb, impact);
            sb.Append(",\"bomberId\":");
            Num(sb, bomberId);
            sb.Append(",\"visibleTo\":");
            WriteBoolArray(sb, visibleTo);
            sb.Append('}');
        }

        private static void WriteWrecks(StringBuilder sb, IReadOnlyList<Wreck> wrecks)
        {
            sb.Append('[');
            for (var i = 0; i < wrecks.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var w = wrecks[i];
                sb.Append("{\"id\":");
                Num(sb, w.Id);
                sb.Append(",\"owner\":");
                Num(sb, w.Owner);
                sb.Append(",\"kind\":");
                WriteString(sb, w.Kind);
                sb.Append(",\"pos\":");
                WriteVec2(sb, w.Pos);
                sb.Append(",\"untilTick\":");
                Num(sb, w.UntilTick);
                sb.Append(",\"seenBy\":");
                WriteBoolArray(sb, w.SeenBy);
                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void WriteEntity(StringBuilder sb, Entity e)
        {
            // literal spawn keys, in spawnEntity's literal order
            sb.Append("{\"id\":");
            Num(sb, e.Id);
            sb.Append(",\"owner\":");
            Num(sb, e.Owner);
            sb.Append(",\"kind\":");
            WriteString(sb, e.Kind);
            sb.Append(",\"pos\":");
            WriteVec2(sb, e.Pos);
            sb.Append(",\"heading\":");
            Num(sb, e.Heading);
            sb.Append(",\"speed\":");
            Num(sb, e.Speed);
            sb.Append(",\"hp\":");
            Num(sb, e.Hp);
            sb.Append(",\"maxHp\":");
            Num(sb, e.MaxHp);
            sb.Append(",\"orderQueue\":[");
            for (var i = 0; i < e.OrderQueue.Count; i++)
            {
                if (i > 0) sb.Append(',');
                WriteOrderEntry(sb, e.OrderQueue[i]);
            }
            sb.Append("],\"orderState\":");
            WriteString(sb, e.OrderState);
            // optional fields in first-assignment (mutation) order; null → omitted.
            // orderState is already written, so the first optional needs a comma too.
            var first = false;
            for (var i = 0; i < e.OptionalKeys.Count; i++)
            {
                WriteOptional(sb, e, e.OptionalKeys[i], ref first);
            }
            sb.Append('}');
        }

        private static void WriteOptional(StringBuilder sb, Entity e, string key, ref bool first)
        {
            Action write = (Action)(() => { });
            bool writes;
            switch (key)
            {
                case "aliveCount":
                    writes = e.AliveCount.HasValue; write = () => Num(sb, e.AliveCount.Value); break;
                case "carryDamage":
                    writes = e.CarryDamage.HasValue; write = () => Num(sb, e.CarryDamage.Value); break;
                case "formation":
                    writes = e.Formation != null; write = () => WriteString(sb, e.Formation); break;
                case "targetId":
                    writes = e.TargetId.HasValue; write = () => Num(sb, e.TargetId.Value); break;
                case "lastDamagedBy":
                    writes = e.LastDamagedBy != null;
                    write = () =>
                    {
                        sb.Append("{\"id\":");
                        Num(sb, e.LastDamagedBy.Id);
                        sb.Append(",\"tick\":");
                        Num(sb, e.LastDamagedBy.Tick);
                        sb.Append('}');
                    };
                    break;
                case "lostTargetSinceTick":
                    writes = e.LostTargetSinceTick.HasValue; write = () => Num(sb, e.LostTargetSinceTick.Value); break;
                case "engageAnchor":
                    writes = e.EngageAnchor.HasValue; write = () => WriteVec2(sb, e.EngageAnchor.Value); break;
                case "dockedUntilTick":
                    writes = e.DockedUntilTick.HasValue; write = () => Num(sb, e.DockedUntilTick.Value); break;
                case "retreatDocked":
                    writes = e.RetreatDocked.HasValue; write = () => sb.Append(e.RetreatDocked.Value ? "true" : "false"); break;
                case "lastBombTick":
                    writes = e.LastBombTick.HasValue; write = () => Num(sb, e.LastBombTick.Value); break;
                case "exposedUntilTick":
                    writes = e.ExposedUntilTick.HasValue; write = () => Num(sb, e.ExposedUntilTick.Value); break;
                case "strikeImpact":
                    writes = e.StrikeImpact.HasValue; write = () => WriteVec2(sb, e.StrikeImpact.Value); break;
                case "detectedBy":
                    writes = e.DetectedBy != null; write = () => WriteDetectedBy(sb, e.DetectedBy); break;
                default:
                    throw new InvalidOperationException($"unknown optional entity key {key}");
            }
            if (!writes) return;
            if (!first) sb.Append(',');
            first = false;
            WriteString(sb, key);
            sb.Append(':');
            write();
        }

        private static void WriteDetectedBy(StringBuilder sb, DetectedBy d)
        {
            sb.Append('{');
            for (var i = 0; i < d.OptionalKeys.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var slot = d.OptionalKeys[i];
                var info = slot == "0" ? d.For0 : d.For1;
                WriteString(sb, slot);
                sb.Append(":{\"untilTick\":");
                Num(sb, info.UntilTick);
                sb.Append(",\"lastSeen\":{\"pos\":");
                WriteVec2(sb, info.LastSeen.Pos);
                sb.Append(",\"heading\":");
                Num(sb, info.LastSeen.Heading);
                sb.Append(",\"aliveCount\":");
                Num(sb, info.LastSeen.AliveCount);
                sb.Append("},\"lastSeenTick\":");
                Num(sb, info.LastSeenTick);
                sb.Append('}');
            }
            sb.Append('}');
        }

        private static void WriteOrderEntry(StringBuilder sb, OrderEntry entry)
        {
            // literal {order, cls} keys, then the optional state/latch in mutation order
            sb.Append("{\"order\":");
            WriteOrder(sb, entry.Order);
            sb.Append(",\"cls\":");
            WriteString(sb, entry.Cls);
            var first = false; // cls is already written
            for (var i = 0; i < entry.OptionalKeys.Count; i++)
            {
                var key = entry.OptionalKeys[i];
                bool writes;
                Action write;
                if (key == "state")
                {
                    writes = entry.State != null; write = () => WriteString(sb, entry.State);
                }
                else if (key == "lostTargetSinceTick")
                {
                    writes = entry.LostTargetSinceTick.HasValue; write = () => Num(sb, entry.LostTargetSinceTick.Value);
                }
                else
                {
                    continue;
                }
                if (!writes) continue;
                if (!first) sb.Append(',');
                first = false;
                WriteString(sb, key);
                sb.Append(':');
                write();
            }
            sb.Append('}');
        }

        private static void WriteOrder(StringBuilder sb, Order order)
        {
            // buildOrder always created {kind} + exactly one payload key (or none)
            sb.Append("{\"kind\":");
            WriteString(sb, order.Kind);
            if (order.Point.HasValue)
            {
                sb.Append(",\"point\":");
                WriteVec2(sb, order.Point.Value);
            }
            if (order.TargetId.HasValue)
            {
                sb.Append(",\"targetId\":");
                Num(sb, order.TargetId.Value);
            }
            sb.Append('}');
        }

        private static void WriteVec2(StringBuilder sb, Vec2 v)
        {
            sb.Append("{\"x\":");
            Num(sb, v.X);
            sb.Append(",\"z\":");
            Num(sb, v.Z);
            sb.Append('}');
        }

        private static void Pair(StringBuilder sb, string key, Action writeValue)
        {
            WriteString(sb, key);
            sb.Append(':');
            writeValue();
        }

        private static void WriteBoolArray(StringBuilder sb, bool[] values)
        {
            sb.Append('[');
            for (var i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(values[i] ? "true" : "false");
            }
            sb.Append(']');
        }

        private static void WriteIntArray(StringBuilder sb, IReadOnlyList<int> values)
        {
            sb.Append('[');
            for (var i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                Num(sb, values[i]);
            }
            sb.Append(']');
        }

        private static void WriteUintArray(StringBuilder sb, uint[] values)
        {
            sb.Append('[');
            for (var i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(',');
                Num(sb, values[i]);
            }
            sb.Append(']');
        }

        /// <summary>JSON.stringify number semantics: integral values print without ".0";
        /// otherwise the shortest round-trip decimal (Ryū, same digits as V8).</summary>
        internal static void Num(StringBuilder sb, double value)
        {
            if (double.IsInfinity(value) || double.IsNaN(value))
            {
                throw new InvalidOperationException("non-finite number cannot be serialized");
            }
            if (value == Math.Truncate(value) && Math.Abs(value) < 1e15)
            {
                sb.Append(((long)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            sb.Append(value.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string value)
        {
            sb.Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // --- parsing (conforming JSON; preserves key order for mutation-order fidelity) ---

        public static MatchState DeserializeState(string json)
        {
            var raw = JsonParser.Parse(json) as Dictionary<string, object>
                ?? throw new InvalidOperationException("root must be an object");
            var state = new MatchState
            {
                Tick = (int)(double)raw["tick"],
                Seed = Array.ConvertAll((object[])raw["seed"], v => (uint)(double)v),
                NextEntityId = (int)(double)raw["nextEntityId"],
            };
            var players = (object[])raw["players"];
            for (var i = 0; i < players.Length; i++) state.Players[i] = ReadPlayer((Dictionary<string, object>)players[i]);
            state.Ai = ReadAi((Dictionary<string, object>)raw["ai"]);
            foreach (var z in (object[])raw["zones"]) state.Zones.Add(ReadZone((Dictionary<string, object>)z));
            ReadWinner(raw["winner"], state);
            ReadAll(state.Bombs, (object[])raw["bombs"], ReadBomb);
            ReadAll(state.Wrecks, (object[])raw["wrecks"], ReadWreck);
            // TS: { ...raw, entities: Map } — the fx channel starts empty
            foreach (var obj in (object[])raw["entities"])
            {
                var e = ReadEntity((Dictionary<string, object>)obj);
                state.Entities.Add(e.Id, e);
            }
            return state;
        }

        private static void ReadAll<T>(List<T> target, object[] items, Func<Dictionary<string, object>, T> read)
        {
            if (items == null) return;
            foreach (var item in items) target.Add(read((Dictionary<string, object>)item));
        }

        // typed readers; the root key order is irrelevant on parse but each object's
        // optional-key order is captured into the matching OptionalKeys list.

        private static PlayerState ReadPlayer(Dictionary<string, object> o)
        {
            var p = new PlayerState { Credits = (double)o["credits"], AnnihilationTicks = (int)(double)o["annihilationTicks"] };
            foreach (var item in (object[])o["buildQueue"])
            {
                var qi = (Dictionary<string, object>)item;
                p.BuildQueue.Add(new BuildItem { Kind = (string)qi["kind"], RemainingTicks = (double)qi["remainingTicks"] });
            }
            return p;
        }

        private static AiState ReadAi(Dictionary<string, object> o)
        {
            var ai = new AiState { Difficulty = (string)o["difficulty"] };
            var mem = (Dictionary<string, object>)o["memory"];
            foreach (var kv in OrderedEntries((Dictionary<string, object>)mem["strikeFailures"]))
            {
                ai.Memory.StrikeFailures.Set(kv.Key, (int)(double)kv.Value);
            }
            if (mem.TryGetValue("lastStrike", out var last) && last != null)
            {
                var l = (Dictionary<string, object>)last;
                var ids = new List<int>();
                foreach (var id in (object[])l["bomberIds"]) ids.Add((int)(double)id);
                ai.Memory.LastStrike = new LastStrikeRef { Key = (string)l["key"], Tick = (int)(double)l["tick"], BomberIds = ids };
            }
            return ai;
        }

        private static ZoneState ReadZone(Dictionary<string, object> o)
        {
            var z = new ZoneState
            {
                Id = (string)o["id"],
                Contested = (bool)o["contested"],
            };
            if (o["owner"] != null) z.Owner = (int)(double)o["owner"];
            var ticks = (object[])o["captureTicks"];
            z.CaptureTicks = new[] { (int)(double)ticks[0], (int)(double)ticks[1] };
            var holds = (object[])o["holds"];
            z.Holds = new[] { (bool)holds[0], (bool)holds[1] };
            return z;
        }

        private static void ReadWinner(object raw, MatchState state)
        {
            if (raw == null) return;
            if (raw is double) state.Winner = (WinnerState)((int)(double)raw);
            else if ((string)raw == "draw") state.Winner = WinnerState.Draw;
        }

        private static Bomb ReadBomb(Dictionary<string, object> o)
        {
            return new Bomb
            {
                Owner = (int)(double)o["owner"],
                Pos = ReadVec2((Dictionary<string, object>)o["pos"]),
                Heading = (double)o["heading"],
                Impact = ReadVec2((Dictionary<string, object>)o["impact"]),
                BomberId = (int)(double)o["bomberId"],
                VisibleTo = ReadBools((object[])o["visibleTo"]),
            };
        }

        private static Wreck ReadWreck(Dictionary<string, object> o)
        {
            return new Wreck
            {
                Id = (int)(double)o["id"],
                Owner = (int)(double)o["owner"],
                Kind = (string)o["kind"],
                Pos = ReadVec2((Dictionary<string, object>)o["pos"]),
                UntilTick = (int)(double)o["untilTick"],
                SeenBy = ReadBools((object[])o["seenBy"]),
            };
        }

        private static readonly HashSet<string> LiteralKeys = new HashSet<string>
        {
            "id", "owner", "kind", "pos", "heading", "speed", "hp", "maxHp", "orderQueue", "orderState",
        };

        private static Entity ReadEntity(Dictionary<string, object> o)
        {
            var e = new Entity
            {
                Id = (int)(double)o["id"],
                Owner = (int)(double)o["owner"],
                Kind = (string)o["kind"],
                Pos = ReadVec2((Dictionary<string, object>)o["pos"]),
                Heading = (double)o["heading"],
                Speed = (double)o["speed"],
                Hp = (double)o["hp"],
                MaxHp = (double)o["maxHp"],
                OrderState = (string)o["orderState"],
            };
            foreach (var item in (object[])o["orderQueue"])
            {
                e.OrderQueue.Add(ReadOrderEntry((Dictionary<string, object>)item));
            }
            // keys beyond the spawn literal are optional fields — in TS the serialized
            // document only ever carries defined-and-non-null optionals; capture their
            // encounter order for reserialization fidelity
            foreach (var kv in OrderedEntries(o))
            {
                if (LiteralKeys.Contains(kv.Key)) continue;
                if (!e.OptionalKeys.Contains(kv.Key)) e.OptionalKeys.Add(kv.Key);
            }
            foreach (var kv in OrderedEntries(o))
            {
                switch (kv.Key)
                {
                    case "aliveCount": e.AliveCount = (int)(double)kv.Value; break;
                    case "carryDamage": e.CarryDamage = (double)kv.Value; break;
                    case "formation": e.Formation = (string)kv.Value; break;
                    case "targetId": e.TargetId = (int)(double)kv.Value; break;
                    case "lastDamagedBy": e.LastDamagedBy = ReadDamagedBy((Dictionary<string, object>)kv.Value); break;
                    case "lostTargetSinceTick": e.LostTargetSinceTick = (int)(double)kv.Value; break;
                    case "engageAnchor": e.EngageAnchor = ReadVec2((Dictionary<string, object>)kv.Value); break;
                    case "dockedUntilTick": e.DockedUntilTick = (int)(double)kv.Value; break;
                    case "retreatDocked": e.RetreatDocked = (bool)kv.Value; break;
                    case "lastBombTick": e.LastBombTick = (int)(double)kv.Value; break;
                    case "exposedUntilTick": e.ExposedUntilTick = (int)(double)kv.Value; break;
                    case "strikeImpact": e.StrikeImpact = ReadVec2((Dictionary<string, object>)kv.Value); break;
                    case "detectedBy": e.DetectedBy = ReadDetectedBy((Dictionary<string, object>)kv.Value); break;
                }
            }
            return e;
        }

        private static DetectedBy ReadDetectedBy(Dictionary<string, object> o)
        {
            var d = new DetectedBy();
            foreach (var kv in OrderedEntries(o))
            {
                if (!d.OptionalKeys.Contains(kv.Key)) d.OptionalKeys.Add(kv.Key);
                if (kv.Key == "0") d.For0 = ReadInfo((Dictionary<string, object>)kv.Value);
                else d.For1 = ReadInfo((Dictionary<string, object>)kv.Value);
            }
            return d;
        }

        private static DetectedInfo ReadInfo(Dictionary<string, object> o)
        {
            var seen = (Dictionary<string, object>)o["lastSeen"];
            return new DetectedInfo
            {
                UntilTick = (int)(double)o["untilTick"],
                LastSeen = new LastSeen
                {
                    Pos = ReadVec2((Dictionary<string, object>)seen["pos"]),
                    Heading = (double)seen["heading"],
                    AliveCount = (int)(double)seen["aliveCount"],
                },
                LastSeenTick = (int)(double)o["lastSeenTick"],
            };
        }

        private static DamagedBy ReadDamagedBy(Dictionary<string, object> o)
        {
            return new DamagedBy { Id = (int)(double)o["id"], Tick = (int)(double)o["tick"] };
        }

        private static OrderEntry ReadOrderEntry(Dictionary<string, object> o)
        {
            var entry = new OrderEntry
            {
                Order = ReadOrder((Dictionary<string, object>)o["order"]),
                Cls = (string)o["cls"],
            };
            foreach (var kv in OrderedEntries(o))
            {
                if (kv.Key == "order" || kv.Key == "cls") continue;
                if (!entry.OptionalKeys.Contains(kv.Key)) entry.OptionalKeys.Add(kv.Key);
                if (kv.Key == "state") entry.State = (string)kv.Value;
                else if (kv.Key == "lostTargetSinceTick") entry.LostTargetSinceTick = (int)(double)kv.Value;
            }
            return entry;
        }

        private static Order ReadOrder(Dictionary<string, object> o)
        {
            var order = new Order { Kind = (string)o["kind"] };
            if (o.TryGetValue("point", out var point)) order.Point = ReadVec2((Dictionary<string, object>)point);
            if (o.TryGetValue("targetId", out var target)) order.TargetId = (int)(double)target;
            return order;
        }

        private static Vec2 ReadVec2(Dictionary<string, object> o)
        {
            return new Vec2((double)o["x"], (double)o["z"]);
        }

        private static bool[] ReadBools(object[] raw) => new[] { (bool)raw[0], (bool)raw[1] };

        /// <summary>OrderedCounts has fixed internal storage; give the parser an
        /// insertion-order view (TS Record semantics).</summary>
        private static IEnumerable<KeyValuePair<string, object>> OrderedEntries(Dictionary<string, object> o)
        {
            foreach (var kv in o) yield return kv;
        }

        // --- conforming-JSON parser (order-preserving) --------------------------------

        private sealed class JsonParser
        {
            public static object Parse(string json)
            {
                var p = new JsonParser(json);
                var value = p.ParseValue();
                p.SkipWs();
                if (p.i < p.s.Length) throw new InvalidOperationException("trailing characters in JSON");
                return value;
            }

            private readonly string s;
            private int i;

            private JsonParser(string json)
            {
                s = json;
            }

            private void SkipWs()
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
            }

            private object ParseValue()
            {
                SkipWs();
                if (i >= s.Length) throw new InvalidOperationException("unexpected end of JSON");
                var c = s[i];
                if (c == '{') return ParseObject();
                if (c == '[') return ParseArray();
                if (c == '"') return ParseString();
                if (c == 't' || c == 'f') return ParseBool();
                if (c == 'n') return ParseNull();
                return ParseNumber();
            }

            private Dictionary<string, object> ParseObject()
            {
                var obj = new Dictionary<string, object>();
                i++; // {
                SkipWs();
                if (i < s.Length && s[i] == '}')
                {
                    i++;
                    return obj;
                }
                while (true)
                {
                    SkipWs();
                    var key = ParseString();
                    SkipWs();
                    i++; // :
                    var value = ParseValue();
                    obj[key] = value;
                    SkipWs();
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == '}')
                    {
                        i++;
                        return obj;
                    }
                    throw new InvalidOperationException($"expected ',' or '}}' at {i}");
                }
            }

            private object ParseArray()
            {
                var list = new List<object>();
                i++; // [
                SkipWs();
                if (i < s.Length && s[i] == ']')
                {
                    i++;
                    return list.ToArray(); // object[] keeps the (object[]) casts tidy
                }
                while (true)
                {
                    list.Add(ParseValue());
                    SkipWs();
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == ']')
                    {
                        i++;
                        return list.ToArray(); // object[] keeps the (object[]) casts tidy
                    }
                    throw new InvalidOperationException($"expected ',' or ']' at {i}");
                }
            }

            private string ParseString()
            {
                var sb = new StringBuilder();
                i++; // "
                while (s[i] != '"')
                {
                    var c = s[i];
                    if (c == '\\')
                    {
                        i++;
                        var esc = s[i];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'u':
                                sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16));
                                i += 4;
                                break;
                            default: throw new InvalidOperationException($"bad escape \\{esc}");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    i++;
                }
                i++; // closing "
                return sb.ToString();
            }

            private bool ParseBool()
            {
                if (s[i] == 't')
                {
                    i += 4;
                    return true;
                }
                i += 5;
                return false;
            }

            private object ParseNull()
            {
                i += 4; // "null"
                return null;
            }

            private double ParseNumber()
            {
                var start = i;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' ||
                                        s[i] == '.' || s[i] == 'e' || s[i] == 'E'))
                {
                    i++;
                }
                return double.Parse(s.Substring(start, i - start), CultureInfo.InvariantCulture);
            }
        }
    }
}
