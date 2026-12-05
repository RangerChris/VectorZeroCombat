using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using VectorZeroCombat.Api.Persistence;

namespace VectorZeroCombat.Api.Tests.Infra;

/// <summary>Integration fixture: real Postgres via Testcontainers, migrations applied on startup.</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder()
        .WithImage("postgres:18-alpine")
        .Build();

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public NpgsqlDbConnectionFactory Db { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("ConnectionStrings:Postgres", _db.GetConnectionString()));
        Client = Factory.CreateClient();
        Db = new NpgsqlDbConnectionFactory(_db.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _db.DisposeAsync();
    }
}

[CollectionDefinition(nameof(ApiCollection))]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;
