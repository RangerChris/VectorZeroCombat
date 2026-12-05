using Npgsql;

namespace VectorZeroCombat.Api.Persistence;

/// <summary>Thread-safe factory: Npgsql connections are cheap to open per request ( pooling).</summary>
public sealed class NpgsqlDbConnectionFactory(string connectionString)
{
    private readonly string _connectionString = connectionString;

    public async Task<NpgsqlConnection> CreateConnectionAsync(CancellationToken ct = default)
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }
}
