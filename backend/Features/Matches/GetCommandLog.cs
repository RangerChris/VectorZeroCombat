using System.Text.Json;
using Dapper;
using FastEndpoints;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Matches;

/// <summary>§11.4 replay contract: the full ordered command log of a match.</summary>
public sealed class GetCommandLogEndpoint(NpgsqlDbConnectionFactory db) : EndpointWithoutRequest<GetCommandLogResponse>
{
    public override void Configure()
    {
        Get("/matches/{matchId}/commands");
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
        var rows = (await conn.QueryAsync<(int seq, int tick, DateTimeOffset created_at, string commands)>(new CommandDefinition("""
            SELECT seq, tick, created_at, commands::text
              FROM command_batches WHERE match_id = @matchId ORDER BY seq
            """, new { matchId }, cancellationToken: ct))).ToList();
        if (rows.Count == 0 && await conn.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT 1 FROM matches WHERE id = @matchId", new { matchId }, cancellationToken: ct)) is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await Send.OkAsync(new GetCommandLogResponse
        {
            Batches = rows.Select(r => new CommandLogBatch
            {
                Seq = r.seq,
                Tick = r.tick,
                CreatedAt = r.created_at,
                Commands = JsonSerializer.Deserialize<JsonElement>(r.commands),
            }),
        });
    }
}

public sealed class CommandLogBatch
{
    public int Seq { get; init; }
    public int Tick { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public JsonElement Commands { get; init; }
}

public sealed class GetCommandLogResponse
{
    public IEnumerable<CommandLogBatch> Batches { get; init; } = [];
}
