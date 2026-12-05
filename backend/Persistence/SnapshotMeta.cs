using System.Text.Json;

namespace VectorZeroCombat.Api.Persistence;

/// <summary>§11.4 envelope metadata the backend cares about. The schema version is
/// stored so the sim can reject unknown versions on load — the backend itself
/// never interprets sim semantics (it stays a dumb blob store).</summary>
public static class SnapshotMeta
{
    /// <summary>0 = undeclared in the blob.</summary>
    public static int FromContent(JsonElement content) =>
        content.ValueKind == JsonValueKind.Object
            && content.TryGetProperty("schemaVersion", out var v)
            && v.ValueKind == JsonValueKind.Number
            && v.TryGetInt32(out var i)
            ? i
            : 0;
}
