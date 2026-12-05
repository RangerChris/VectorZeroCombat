using System.Text.Json;
using Dapper;
using FastEndpoints;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Features.Matches;

/// <summary>§11.4 replay contract: appends ordered command-log batches
 /// (POST body is a bare array of {tick, commands} rows).</summary>
public sealed class AppendCommandsEndpoint(NpgsqlDbConnectionFactory db) : Endpoint<List<CommandBatch>, AppendCommandsResponse>
{
    public override void Configure()
    {
        Post("/matches/{matchId}/commands");
        AllowAnonymous();
    }

    public override async Task HandleAsync(List<CommandBatch> req, CancellationToken ct)
    {
        if (!Guid.TryParse(Route<string>("matchId"), out var matchId))
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await using var conn = await db.CreateConnectionAsync(ct);
        if (await conn.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT 1 FROM matches WHERE id = @matchId", new { matchId }, cancellationToken: ct)) is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }
        await using var tx = await conn.BeginTransactionAsync(ct);
        var next = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COALESCE(MAX(seq), 0) FROM command_batches WHERE match_id = @matchId",
            new { matchId }, cancellationToken: ct)) + 1;
        for (var i = 0; i < req.Count; i++)
        {
            var batch = req[i];
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO command_batches (match_id, seq, tick, commands)
                VALUES (@matchId, @seq, @tick, @commands::jsonb)
                """, new { matchId, seq = next + i, tick = batch.Tick, commands = batch.Commands.GetRawText() },
                cancellationToken: ct));
        }
        await tx.CommitAsync(ct);
        await Send.ResponseAsync(new AppendCommandsResponse { Appended = req.Count }, StatusCodes.Status201Created);
    }
}

/// <summary>One §11.4 command-log row: the sim tick it applies to + the batch.</summary>
public sealed record CommandBatch(int Tick, JsonElement Commands);

public sealed class AppendCommandsResponse
{
    public int Appended { get; init; }
}
