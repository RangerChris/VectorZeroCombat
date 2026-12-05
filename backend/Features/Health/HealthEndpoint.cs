using FastEndpoints;

namespace VectorZeroCombat.Api.Features.Health;

/// <summary>Liveness for compose orchestration; no DB round-trip (cheap always).</summary>
public sealed class HealthEndpoint : EndpointWithoutRequest<HealthResponse>
{
    public override void Configure()
    {
        Get("/health");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct) =>
        await Send.OkAsync(new HealthResponse { Status = "ok" }, ct);
}

public sealed class HealthResponse
{
    public string Status { get; init; } = "ok";
}
