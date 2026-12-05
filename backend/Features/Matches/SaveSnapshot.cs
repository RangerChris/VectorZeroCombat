using System.Text.Json;
using Dapper;
using FastEndpoints;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Matches;

/// <summary>§11.4 "save mid-match": appends the next snapshot blob for the match.</summary>
public sealed class SaveSnapshotEndpoint(NpgsqlDbConnectionFactory db) : Endpoint<SaveSnapshotRequest, SaveSnapshotResponse>
{
    public override void Configure()
    {
        Post("/matches/{matchId}/snapshot");
        AllowAnonymous();
    }

    public override async Task HandleAsync(SaveSnapshotRequest req, CancellationToken ct)
    {
        if (!Guid.TryParse(req.MatchId, out var matchId))
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await using var conn = await db.CreateConnectionAsync(ct);
        var schemaVersion = SnapshotMeta.FromContent(req.Content);
        var row = await conn.QuerySingleAsync<(Guid matchId, int seq)>(new CommandDefinition("""
            INSERT INTO snapshots (match_id, seq, schema_version, content)
            SELECT @matchId, COALESCE(MAX(seq), 0) + 1, @schemaVersion, @content::jsonb
              FROM snapshots WHERE match_id = @matchId
            RETURNING match_id, seq
            """, new { matchId, schemaVersion, content = req.Content.GetRawText() }, cancellationToken: ct));
        await Send.ResponseAsync(new SaveSnapshotResponse
        {
            MatchId = row.matchId,
            Seq = row.seq,
        }, StatusCodes.Status201Created);
    }
}

public sealed class SaveSnapshotRequest
{
    public string MatchId { get; init; } = string.Empty;
    public JsonElement Content { get; init; }
}

public sealed class SaveSnapshotResponse
{
    public Guid MatchId { get; init; }
    public int Seq { get; init; }
}
