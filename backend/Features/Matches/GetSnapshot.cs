using System.Text.Json;
using Dapper;
using FastEndpoints;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Matches;

/// <summary>§11.4 load: the latest stored snapshot blob (the sim resumes from it).</summary>
public sealed class GetSnapshotEndpoint(NpgsqlDbConnectionFactory db) : EndpointWithoutRequest<GetSnapshotResponse>
{
    public override void Configure()
    {
        Get("/matches/{matchId}/snapshot");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(Route<string>("matchId"), out var matchId))
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await using var conn = await db.CreateConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<(Guid match_id, int seq, int schema_version, DateTimeOffset created_at, string content)>(new CommandDefinition("""
            SELECT match_id, seq, schema_version, created_at, content::text
              FROM snapshots WHERE match_id = @matchId ORDER BY seq DESC LIMIT 1
            """, new { matchId }, cancellationToken: ct));
        if (row.seq == 0) // default tuple → no row
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await Send.OkAsync(new GetSnapshotResponse
        {
            MatchId = row.match_id,
            Seq = row.seq,
            SchemaVersion = row.schema_version,
            CreatedAt = row.created_at,
            Content = JsonSerializer.Deserialize<JsonElement>(row.content),
        });
    }
}

public sealed class GetSnapshotResponse
{
    public Guid MatchId { get; init; }
    public int Seq { get; init; }
    public int SchemaVersion { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public JsonElement Content { get; init; }
}
