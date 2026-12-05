using Dapper;

namespace VectorZeroCombat.Api.Persistence;

/// <summary>Idempotent schema bootstrap — the whole PoC schema is one script;
/// richer versioned migrations arrive with an actual migration need.</summary>
public sealed class DbMigrations(NpgsqlDbConnectionFactory factory)
{
    /// <summary>The full v1 store per design.md §11.4: match roots, opaque snapshot
    /// blobs, ordered command-log batches, and the queryable result rows.</summary>
    private const string MigrationSql = """
        CREATE TABLE IF NOT EXISTS matches (
          id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
          created_at timestamptz NOT NULL DEFAULT now()
        );

        CREATE TABLE IF NOT EXISTS snapshots (
          match_id       uuid NOT NULL REFERENCES matches(id) ON DELETE CASCADE,
          seq            int  NOT NULL,
          schema_version int  NOT NULL,
          created_at     timestamptz NOT NULL DEFAULT now(),
          content        jsonb NOT NULL,
          PRIMARY KEY (match_id, seq)
        );

        CREATE TABLE IF NOT EXISTS command_batches (
          match_id   uuid NOT NULL REFERENCES matches(id) ON DELETE CASCADE,
          seq        int  NOT NULL,
          tick       int  NOT NULL,
          commands   jsonb NOT NULL,
          created_at timestamptz NOT NULL DEFAULT now(),
          PRIMARY KEY (match_id, seq)
        );

        CREATE TABLE IF NOT EXISTS results (
          match_id         uuid PRIMARY KEY REFERENCES matches(id) ON DELETE CASCADE,
          finished_at      timestamptz NOT NULL DEFAULT now(),
          winner           text NOT NULL CHECK (winner IN ('player', 'ai', 'draw')),
          end_condition    text NOT NULL CHECK (end_condition IN ('airfieldDestroyed', 'annihilation', 'surrender')),
          duration_seconds double precision NOT NULL,
          tick_count       int NOT NULL,
          difficulty       text NOT NULL CHECK (difficulty IN ('easy', 'medium', 'hard')),
          stats            jsonb NOT NULL
        );
        """;

    public async Task ApplyAsync(CancellationToken ct = default)
    {
        await using var conn = await factory.CreateConnectionAsync(ct);
        foreach (var stmt in SplitStatements(MigrationSql))
        {
            await conn.ExecuteAsync(new CommandDefinition(stmt, cancellationToken: ct));
        }
    }

    /// <summary>Sanity query used by tests to prove the schema is live.</summary>
    public async Task<string> CheckAsync(CancellationToken ct = default)
    {
        await using var conn = await factory.CreateConnectionAsync(ct);
        var tables = await conn.ExecuteScalarAsync<string>(
            new CommandDefinition("SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.tables WHERE table_schema = 'public'", cancellationToken: ct));
        return tables is not null && tables.Contains("matches") && tables.Contains("snapshots")
            && tables.Contains("command_batches") && tables.Contains("results")
            ? "done"
            : throw new InvalidOperationException($"migration check failed: {tables}");
    }

    /// <summary>Npgsql batches DDL in one command, but statement-at-a-time keeps
    /// the runner dumb: no batch semantics to reason about (low complexity rule).</summary>
    private static IEnumerable<string> SplitStatements(string sql)
    {
        // semicolons only end statements in this schema (no strings/functions used)
        foreach (var s in sql.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (s.Length > 0) yield return s;
        }
    }
}
