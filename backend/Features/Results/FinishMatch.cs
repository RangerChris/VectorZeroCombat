using Dapper;
using FastEndpoints;
using System.Text.Json;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Results;

/// <summary>§11.4: writes the queryable result row at match end the backend
/// actually parses: enums here are validated, unlike the snapshot blob.</summary>
public sealed class FinishMatchEndpoint(NpgsqlDbConnectionFactory db) : Endpoint<FinishMatchRequest, FinishMatchResponse>
// the FinishMatchValidator is discovered automatically (convention-based)
{
    public override void Configure()
    {
        Post("/matches/{matchId}/result");
        AllowAnonymous();
    }

    public override async Task HandleAsync(FinishMatchRequest req, CancellationToken ct)
    {
        if (!Guid.TryParse(req.MatchId, out var matchId))
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await using var conn = await db.CreateConnectionAsync(ct);
        var inserted = await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO results (match_id, winner, end_condition, duration_seconds, tick_count, difficulty, stats)
            SELECT @matchId, @winner, @endCondition, @durationSeconds, @tickCount, @difficulty, @stats::jsonb
              FROM matches WHERE id = @matchId
            """, new
        {
            matchId,
            // camelCase policy matches the DB's check constraints ("airfieldDestroyed" not "Airfielddestroyed")
            winner = JsonNamingPolicy.CamelCase.ConvertName(req.Winner.ToString()),
            endCondition = JsonNamingPolicy.CamelCase.ConvertName(req.EndCondition.ToString()),
            durationSeconds = req.DurationSeconds,
            tickCount = req.TickCount,
            difficulty = JsonNamingPolicy.CamelCase.ConvertName(req.Difficulty.ToString()),
            stats = req.Stats.GetRawText(),
        }, cancellationToken: ct));
        if (inserted == 0)
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await Send.ResponseAsync(new FinishMatchResponse { MatchId = matchId }, StatusCodes.Status201Created);
    }
}

public sealed class FinishMatchRequest
{
    public string MatchId { get; init; } = string.Empty;
    public MatchWinner Winner { get; init; }
    public MatchEndCondition EndCondition { get; init; }
    public double DurationSeconds { get; init; }
    public int TickCount { get; init; }
    public MatchDifficulty Difficulty { get; init; }
    public JsonElement Stats { get; init; }
}

public sealed class FinishMatchResponse
{
    public Guid MatchId { get; init; }
}

public enum MatchWinner { Player = 1, Ai, Draw }

public enum MatchEndCondition { AirfieldDestroyed = 1, Annihilation, Surrender }

public enum MatchDifficulty { Easy = 1, Medium, Hard }
