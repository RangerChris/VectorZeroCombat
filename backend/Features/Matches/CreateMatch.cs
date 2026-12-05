using System.Text.Json;
using Dapper;
using FastEndpoints;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Matches;

/// <summary>§11.4: registers a match with its initial (opaque) snapshot blob.
/// The backend never interprets sim semantics — content is stored as jsonb.</summary>
public sealed class CreateMatchEndpoint(NpgsqlDbConnectionFactory db) : Endpoint<CreateMatchRequest, CreateMatchResponse>
{
    public override void Configure()
    {
        Post("/matches");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CreateMatchRequest req, CancellationToken ct)
    {
        await using var conn = await db.CreateConnectionAsync(ct);
        var schemaVersion = SnapshotMeta.FromContent(req.Content);
        var row = await conn.QuerySingleAsync<(Guid matchId, int seq)>(new CommandDefinition("""
            WITH m AS (INSERT INTO matches DEFAULT VALUES RETURNING id)
            INSERT INTO snapshots (match_id, seq, schema_version, content)
            SELECT m.id, 1, @schemaVersion, @content::jsonb FROM m
            RETURNING match_id, seq
            """, new { schemaVersion, content = req.Content.GetRawText() }, cancellationToken: ct));
        await Send.ResponseAsync(new CreateMatchResponse
        {
            MatchId = row.matchId,
            SnapshotSeq = row.seq,
        }, StatusCodes.Status201Created);
    }
}

public sealed class CreateMatchRequest
{
    public JsonElement Content { get; init; }
}

public sealed class CreateMatchResponse
{
    public Guid MatchId { get; init; }
    public int SnapshotSeq { get; init; }
}
