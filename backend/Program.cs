using System.Text.Json;
using System.Text.Json.Serialization;
using FastEndpoints;
using FastEndpoints.OpenApi;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Scalar.AspNetCore;
using VectorZeroCombat.Api.Persistence;

var builder = WebApplication.CreateBuilder(args);

// FastEndpoints only (project rule) — no minimal API / controllers
builder.Services
    .AddFastEndpoints()
    .OpenApiDocument(o =>
    {
        o.DocumentName = "v1";
        o.Title = "Vector Zero Combat API";
        o.Version = "v1";
    });

// persistence-only backend (§11.4): Postgres via Dapper
builder.Services.AddSingleton<NpgsqlDbConnectionFactory>(sp =>
    new NpgsqlDbConnectionFactory(
        sp.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured")));
builder.Services.AddSingleton<DbMigrations>();

// observability: OpenTelemetry where useful — request tracing only, OTLP export
// only when a collector is configured, so the default overhead stays negligible
var otelBuilder = builder.Services
    .AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("VectorZeroCombat.Api"))
    .WithTracing(t => t.AddAspNetCoreInstrumentation());
if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    otelBuilder.WithTracing(t => t.AddOtlpExporter());
}

// the sim frontend in the dev server (vite) writes snapshots/results directly
const string frontendOrigin = "http://localhost:5173";
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p
    .WithOrigins(frontendOrigin, "https://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

// migrations are idempotent — safe on every boot (compose parity)
await app.Services.GetRequiredService<DbMigrations>().ApplyAsync();

app.UseCors("frontend");
app.UseFastEndpoints(c =>
{
    // §8.6-style camelCase payloads; enums read/emit camelCase ("player", "airfieldDestroyed")
    c.Serializer.Options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});
app.MapOpenApi();
app.MapScalarApiReference(o =>
{
    o.AddDocuments("v1");
    o.OperationTitleSource = OperationTitleSource.Path; // route paths read better than method names here
});
await app.RunAsync();

/// <summary>Required by WebApplicationFactory in tests.</summary>
public partial class Program;
