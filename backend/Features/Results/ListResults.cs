using System.Text.Json;
using Dapper;
using FastEndpoints;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Results;

/// <summary>The campaign seed rows (§11.6): filtered, latest-first result list.</summary>
public sealed class ListResultsEndpoint(NpgsqlDbConnectionFactory db) : Endpoint<ListResultsRequest, ListResultsResponse>
{
    public override void Configure()
    {
        Get("/results");
        AllowAnonymous();
    }

    /// <summary>enum → the checked camelCase label, or null when the filter is off.</summary>
    private static string? AsLabel<TEnum>(TEnum? value) where TEnum : struct, Enum =>
        value.HasValue ? JsonNamingPolicy.CamelCase.ConvertName(value.Value.ToString()) : null;
    public override async Task HandleAsync(ListResultsRequest req, CancellationToken ct)
    {
        await using var conn = await db.CreateConnectionAsync(ct);
        var rows = (await conn.QueryAsync<(Guid match_id, DateTimeOffset finished_at, string winner, string end_condition, double duration_seconds, int tick_count, string difficulty, string stats)>(new CommandDefinition("""
            SELECT match_id, finished_at, winner, end_condition, duration_seconds, tick_count, difficulty, stats::text
              FROM results
             WHERE (@winner::text IS NULL OR winner = @winner)
               AND (@endCondition::text IS NULL OR end_condition = @endCondition)
               AND (@difficulty::text IS NULL OR difficulty = @difficulty)
             ORDER BY finished_at DESC
             LIMIT @limit
            """, new
        {
            winner = AsLabel(req.Winner),
            endCondition = AsLabel(req.EndCondition),
            difficulty = AsLabel(req.Difficulty),
            limit = req.Limit,
        }, cancellationToken: ct))).ToList();
        await Send.OkAsync(new ListResultsResponse
        {
            Results = rows.Select(r => new ResultRow
            {
                MatchId = r.match_id,
                FinishedAt = r.finished_at,
                Winner = r.winner,
                EndCondition = r.end_condition,
                DurationSeconds = r.duration_seconds,
                TickCount = r.tick_count,
                Difficulty = r.difficulty,
                Stats = JsonSerializer.Deserialize<JsonElement>(r.stats),
            }),
        });
    }
}

public sealed class ListResultsRequest
{
    [QueryParam]
    public MatchWinner? Winner { get; init; }

    [QueryParam]
    public MatchEndCondition? EndCondition { get; init; }

    [QueryParam]
    public MatchDifficulty? Difficulty { get; init; }

    [QueryParam]
    public int Limit { get; init; } = 50;
}

public sealed class ResultRow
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

public sealed class ListResultsResponse
{
    public IEnumerable<ResultRow> Results { get; init; } = [];
}
