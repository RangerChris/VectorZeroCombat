using System.Text.Json;
using Dapper;
using FastEndpoints;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Results;

/// <summary>The result row of one finished match (§11.4).</summary>
public sealed class GetResultEndpoint(NpgsqlDbConnectionFactory db) : EndpointWithoutRequest<GetResultResponse>
{
    public override void Configure()
    {
        Get("/matches/{matchId}/result");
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
        var row = await conn.QuerySingleOrDefaultAsync<(Guid match_id, DateTimeOffset finished_at, string winner, string end_condition, double duration_seconds, int tick_count, string difficulty, string stats)>(new CommandDefinition("""
            SELECT match_id, finished_at, winner, end_condition, duration_seconds, tick_count, difficulty, stats::text
              FROM results WHERE match_id = @matchId
            """, new { matchId }, cancellationToken: ct));
        if (row.winner is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await Send.OkAsync(new GetResultResponse
        {
            MatchId = row.match_id,
            FinishedAt = row.finished_at,
            Winner = row.winner,
            EndCondition = row.end_condition,
            DurationSeconds = row.duration_seconds,
            TickCount = row.tick_count,
            Difficulty = row.difficulty,
            Stats = JsonSerializer.Deserialize<JsonElement>(row.stats),
        });
    }
}

public sealed class GetResultResponse
{
    public Guid MatchId { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public string Winner { get; init; } = string.Empty;
    public string EndCondition { get; init; } = string.Empty;
    public double DurationSeconds { get; init; }
    public int TickCount { get; init; }
    public string Difficulty { get; init; } = string.Empty;
    public JsonElement Stats { get; init; }
}
