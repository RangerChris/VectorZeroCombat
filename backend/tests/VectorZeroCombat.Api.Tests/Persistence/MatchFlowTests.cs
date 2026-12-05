using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using VectorZeroCombat.Api.Persistence;
using VectorZeroCombat.Api.Tests.Infra;

namespace VectorZeroCombat.Api.Tests.Persistence;

/// <summary>The backend is persistence-only (design.md §11.4): opaque snapshot blobs,
/// ordered command logs and queryable result rows — it never interprets sim semantics.</summary>
[Collection(nameof(ApiCollection))]
public sealed class MatchFlowTests(ApiFixture fx)
{
    // §11.4-shaped snapshot the sim would hand over (schemaVersion 1, mid-match)
    private const string SnapshotV1 = """
        {
          "schemaVersion": 1,
          "createdAt": "2026-12-05T10:00:00Z",
          "tick": 450,
          "elapsedSeconds": 45.0,
          "seed": [1, 2, 3, 4],
          "config": { "difficulty": "medium", "mapVersion": 1 },
          "players": [ { "credits": 512.3, "buildQueue": [ { "kind": "drone", "remainingTicks": 120 } ] }, { "credits": 480, "buildQueue": [] } ],
          "entities": [ { "id": 1, "owner": 0, "kind": "airfield", "hp": 1800, "pos": { "x": 0, "z": -1800 }, "heading": 0, "speed": 0 } ],
          "zones": [ { "id": "C", "owner": 0, "captureTicks": [12, 0], "contested": false, "holds": [true, false] } ],
          "ai": { "difficulty": "medium", "memory": { "strikeFailures": { "radarStation:200:1150": 1 } } },
          "wrecks": [], "bombs": [], "winner": null
        }
        """;

    private const string SnapshotV2 = """
        { "schemaVersion": 1, "createdAt": "2026-12-05T10:05:00Z", "tick": 900, "elapsedSeconds": 90.0,
          "seed": [1, 2, 3, 4], "config": { "difficulty": "medium", "mapVersion": 1 },
          "players": [ { "credits": 700, "buildQueue": [] }, { "credits": 401.5, "buildQueue": [] } ],
          "entities": [], "zones": [], "ai": null, "wrecks": [], "bombs": [], "winner": null }
        """;

    private record Reply(HttpStatusCode Status, JsonElement Body)
    {
        public bool Is(HttpStatusCode code) => Status == code;
    }

    /// <summary>POSTs raw JSON and parses the reply body ("" → empty object).</summary>
    private async Task<Reply> PostAsync(string url, string json)
    {
        using var body = new StringContent(json, Encoding.UTF8, "application/json");
        var res = await fx.Client.PostAsync(url, body);
        var text = await res.Content.ReadAsStringAsync();
        try
        {
            return new Reply(res.StatusCode, JsonDocument.Parse(text == "" ? "{}" : text).RootElement.Clone());
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException($"POST {url} → {res.StatusCode}: '{text}'", e);
        }
    }

    private async Task<JsonElement> GetJsonAsync(string url)
    {
        var res = await fx.Client.GetAsync(url);
        res.EnsureSuccessStatusCode();
        var text = await res.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Health_reports_ok()
    {
        var res = await fx.Client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Create_match_stores_the_initial_snapshot_and_returns_it()
    {
        var created = await PostAsync("/matches", $$"""{ "content": {{SnapshotV1}} }""");
        Assert.True(created.Is(HttpStatusCode.Created), created.Body.GetRawText());
        var matchId = created.Body.GetProperty("matchId").GetString();
        Assert.False(string.IsNullOrEmpty(matchId));

        var res = await fx.Client.GetAsync($"/matches/{matchId}/snapshot");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var snap = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, snap.GetProperty("seq").GetInt32());
        Assert.Equal(1, snap.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(450, snap.GetProperty("content").GetProperty("tick").GetInt32());
        Assert.True(snap.GetProperty("createdAt").GetDateTime() != default);
    }

    [Fact]
    public async Task Saving_a_later_snapshot_advances_the_sequence_and_GET_returns_the_latest()
    {
        var created = await PostAsync("/matches", $$"""{ "content": {{SnapshotV1}} }""");
        var matchId = created.Body.GetProperty("matchId").GetString()!;

        var saved = await PostAsync($"/matches/{matchId}/snapshot", $$"""{ "content": {{SnapshotV2}} }""");
        Assert.True(saved.Is(HttpStatusCode.Created), saved.Body.GetRawText());
        Assert.Equal(2, saved.Body.GetProperty("seq").GetInt32());

        var res = await fx.Client.GetAsync($"/matches/{matchId}/snapshot");
        var snap = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(2, snap.GetProperty("seq").GetInt32());
        Assert.Equal(900, snap.GetProperty("content").GetProperty("tick").GetInt32());
        Assert.Equal(90.0, snap.GetProperty("content").GetProperty("elapsedSeconds").GetDouble());
    }

    [Fact]
    public async Task Snapshot_of_an_unknown_match_is_404()
    {
        var res = await fx.Client.GetAsync($"/matches/{Guid.NewGuid()}/snapshot");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Command_log_appends_in_order_and_is_queryable_for_replay()
    {
        var created = await PostAsync("/matches", $$"""{ "content": {{SnapshotV1}} }""");
        var matchId = created.Body.GetProperty("matchId").GetString()!;

        var res = await fx.Client.PostAsJsonAsync($"/matches/{matchId}/commands", new object[]
        {
            new { tick = 100, commands = new object[] { new { playerId = 0, kind = "attackMove", unitIds = new[] { 7 } } } },
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        res = await fx.Client.PostAsJsonAsync($"/matches/{matchId}/commands", new object[] { new { tick = 210, commands = Array.Empty<object>() } });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var log = await GetJsonAsync($"/matches/{matchId}/commands");
        var batches = log.GetProperty("batches");
        Assert.Equal(2, batches.GetArrayLength());
        Assert.Equal(100, batches[0].GetProperty("tick").GetInt32());
        Assert.Equal(1, batches[0].GetProperty("commands").GetArrayLength());
        Assert.Equal("attackMove", batches[0].GetProperty("commands")[0].GetProperty("kind").GetString());
        Assert.Equal(210, batches[1].GetProperty("tick").GetInt32());
    }

    [Fact]
    public async Task Result_row_round_trips_and_is_queryable_by_filters()
    {
        var created = await PostAsync("/matches", $$"""{ "content": {{SnapshotV1}} }""");
        var matchId = created.Body.GetProperty("matchId").GetString()!;

        const string result = """
            { "winner": "player", "endCondition": "airfieldDestroyed", "durationSeconds": 784.5,
              "tickCount": 7845, "difficulty": "hard",
              "stats": { "unitsBuiltA": 6, "unitsBuiltB": 3, "structuresLostA": 1, "structuresLostB": 2 } }
            """;
        var saved = await PostAsync($"/matches/{matchId}/result", result);
        Assert.True(saved.Is(HttpStatusCode.Created), saved.Body.GetRawText());

        var row = await GetJsonAsync($"/matches/{matchId}/result");
        Assert.Equal("player", row.GetProperty("winner").GetString());
        Assert.Equal("airfieldDestroyed", row.GetProperty("endCondition").GetString());
        Assert.Equal(784.5, row.GetProperty("durationSeconds").GetDouble());
        Assert.Equal(7845, row.GetProperty("tickCount").GetInt32());
        Assert.Equal("hard", row.GetProperty("difficulty").GetString());
        Assert.Equal(6, row.GetProperty("stats").GetProperty("unitsBuiltA").GetInt32());

        var list = await GetJsonAsync("/results?difficulty=hard");
        Assert.Contains(list.GetProperty("results").EnumerateArray(), r => r.GetProperty("matchId").GetString() == matchId);

        var empty = await GetJsonAsync("/results?difficulty=easy");
        Assert.DoesNotContain(empty.GetProperty("results").EnumerateArray(), r => r.GetProperty("matchId").GetString() == matchId);
    }

    [Fact]
    public async Task Result_row_rejects_unknown_enums_and_unknown_matches()
    {
        // a valid body on an unknown match id → the handler's own 404 (validation passes)
        const string valid = """
            { "winner": "draw", "endCondition": "annihilation", "durationSeconds": 1, "tickCount": 10, "difficulty": "hard", "stats": {} }
            """;
        var unknown = await PostAsync("/matches/nothing/result", valid);
        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);

        var created = await PostAsync("/matches", $$"""{ "content": {{SnapshotV1}} }""");
        var matchId = created.Body.GetProperty("matchId").GetString()!;

        var bad = await PostAsync($"/matches/{matchId}/result", """
            { "winner": "aliens", "endCondition": "airfieldDestroyed", "durationSeconds": 1, "tickCount": 10, "difficulty": "hard", "stats": {} }
            """);
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);

        var bad2 = await PostAsync($"/matches/{matchId}/result", """
            { "winner": "draw", "endCondition": "spontaneous", "durationSeconds": 1, "tickCount": 10, "difficulty": "hard", "stats": {} }
            """);
        Assert.Equal(HttpStatusCode.BadRequest, bad2.Status);
    }

    [Fact]
    public async Task Result_of_an_unknown_match_is_404()
    {
        var res = await fx.Client.GetAsync($"/matches/{Guid.NewGuid()}/result");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Migrations_are_idempotent_over_an_existing_database()
    {
        // compose restart parity: a second startup over the same DB must not break it
        var created = await PostAsync("/matches", $$"""{ "content": {{SnapshotV1}} }""");
        var matchId = created.Body.GetProperty("matchId").GetString()!;

        await using (var conn = await fx.Db.CreateConnectionAsync())
        {
            await new DbMigrations(fx.Db).ApplyAsync();
        }

        var res = await fx.Client.GetAsync($"/matches/{matchId}/snapshot");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }
}
