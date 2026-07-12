using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// Error-branch and feature tests for the server path real hardware will hit:
/// ingest validation, Guardian vetoes, the fixed summary, the series endpoint,
/// and the DEC-006 spatial model (greenhouses, cultivations, profile pinning).
/// Everything goes through the real HTTP pipeline (DashboardFactory: throwaway
/// SQLite, Production environment — no seed, no simulator).
/// </summary>
public class ServerPathTests : IClassFixture<DashboardFactory>
{
    private readonly HttpClient _client;

    public ServerPathTests(DashboardFactory factory) => _client = factory.CreateClient();

    /// <summary>Unique id per test so tests never see each other's events.</summary>
    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private Task<HttpResponseMessage> PostEventsAsync(string json) =>
        _client.PostAsync("/api/telemetry/events",
            new StringContent(json, Encoding.UTF8, "application/json"));

    private static string ReadingEvent(string cid, string metric, double value, string ts = "2026-07-01T06:00:00") =>
        $$$"""{"ts":"{{{ts}}}","cultivationId":"{{{cid}}}","type":"reading","payload":{"sensor":"{{{metric}}}","value":{{{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}}},"unit":"%","quality":"ok"}}""";

    private static string CommandEvent(string cid, string domain, string commandType, string extraPayload = "") =>
        $$$"""{"ts":"2026-07-01T06:00:00","cultivationId":"{{{cid}}}","type":"command","payload":{"domain":"{{{domain}}}","command_type":"{{{commandType}}}"{{{extraPayload}}}}}""";

    // ---------- ingest validation branches ----------

    [Fact]
    public async Task Empty_batch_is_a_400()
    {
        var response = await PostEventsAsync("[]");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_timestamp_is_rejected_and_not_stored()
    {
        var cid = NewId("bad-ts");
        var response = await PostEventsAsync(
            $$$"""[{"ts":"not-a-date","cultivationId":"{{{cid}}}","type":"reading","payload":{"sensor":"soil_moisture","value":1,"unit":"%","quality":"ok"}}]""");

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, result.GetProperty("accepted").GetInt32());
        Assert.Equal(1, result.GetProperty("vetoed").GetInt32());
        Assert.True(result.GetProperty("errors").GetArrayLength() > 0);

        // Nothing persisted: the cultivation does not exist.
        var events = await _client.GetAsync($"/api/cultivations/{cid}/summary");
        Assert.Equal(HttpStatusCode.NotFound, events.StatusCode);
    }

    [Fact]
    public async Task Command_without_domain_is_rejected()
    {
        var cid = NewId("no-domain");
        var response = await PostEventsAsync(
            $$$"""[{"ts":"2026-07-01T06:00:00","cultivationId":"{{{cid}}}","type":"command","payload":{"command_type":"valve.open"}}]""");

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, result.GetProperty("vetoed").GetInt32());
        Assert.Contains("domain", result.GetProperty("errors")[0].GetProperty("error").GetString());
    }

    // ---------- Guardian rule branches ----------

    [Theory]
    [InlineData("nutrient", "dose_nutrient", ",\"target_ec\":3.0", "EC_CAP")]
    [InlineData("nutrient", "adjust_ph", ",\"target_ph\":9.0", "PH_BOUNDS")]
    [InlineData("irrigation", "valve_open", ",\"duration_seconds\":25200", "DURATION_LIMIT")]
    [InlineData("irrigation", "pump_start", ",\"volume_ml\":0", "DRY_RUN")]
    public async Task Dangerous_commands_are_vetoed_with_a_reason(
        string domain, string commandType, string extra, string expectedCode)
    {
        var cid = NewId("veto");
        var response = await PostEventsAsync($"[{CommandEvent(cid, domain, commandType, extra)}]");

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, result.GetProperty("vetoed").GetInt32());

        // The command IS stored (history is truth) — annotated as disallowed.
        var events = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/cultivations/{cid}/events?type=command");
        var verdict = events[0].GetProperty("payload").GetProperty("_verdict");
        Assert.False(verdict.GetProperty("allowed").GetBoolean());
        Assert.Contains(expectedCode, verdict.GetProperty("reasons")[0].GetString());
    }

    [Fact]
    public async Task Safe_commands_pass_the_guardian()
    {
        var cid = NewId("allow");
        var response = await PostEventsAsync(
            $"[{CommandEvent(cid, "nutrient", "adjust_ph", ",\"target_ph\":6.2")}]");

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, result.GetProperty("accepted").GetInt32());
        Assert.Equal(0, result.GetProperty("vetoed").GetInt32());
    }

    // ---------- summary fixes (old task 10) ----------

    [Fact]
    public async Task Summary_moisture_is_moisture_not_the_newest_reading()
    {
        var cid = NewId("summary");
        // Moisture first, then a NEWER pH reading — the old code returned 6.5 here.
        await PostEventsAsync($"[{ReadingEvent(cid, "soil_moisture", 41.3, "2026-07-01T06:00:00")}," +
                              $"{ReadingEvent(cid, "soil_ph", 6.5, "2026-07-01T06:05:00")}]");

        var summary = await _client.GetFromJsonAsync<JsonElement>($"/api/cultivations/{cid}/summary");

        Assert.Equal(41.3, summary.GetProperty("latestMoisture").GetDouble());
    }

    [Fact]
    public async Task Summary_reads_the_guardians_reasons_array()
    {
        var cid = NewId("reasons");
        // A vetoed command makes the server log its own safety_event with "reasons":[...].
        await PostEventsAsync($"[{CommandEvent(cid, "nutrient", "dose_nutrient", ",\"target_ec\":9.9")}]");

        var summary = await _client.GetFromJsonAsync<JsonElement>($"/api/cultivations/{cid}/summary");

        var reason = summary.GetProperty("lastSafetyReason").GetString();
        Assert.False(string.IsNullOrWhiteSpace(reason), "reasons[] must surface, not null");
        Assert.Contains("EC_CAP", reason);
    }

    // ---------- series endpoint (new task 3) ----------

    [Fact]
    public async Task Series_buckets_have_correct_aggregates()
    {
        var cid = NewId("series");
        // Three readings in one hour bucket, one in the next.
        await PostEventsAsync(
            $"[{ReadingEvent(cid, "soil_moisture", 40, "2026-07-01T06:00:00")}," +
            $"{ReadingEvent(cid, "soil_moisture", 50, "2026-07-01T06:20:00")}," +
            $"{ReadingEvent(cid, "soil_moisture", 60, "2026-07-01T06:40:00")}," +
            $"{ReadingEvent(cid, "soil_moisture", 99, "2026-07-01T07:10:00")}," +
            $"{ReadingEvent(cid, "soil_ph", 6.5, "2026-07-01T06:10:00")}]");  // other metric: ignored

        var series = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/cultivations/{cid}/series?metric=soil_moisture" +
            "&from=2026-07-01T00:00:00Z&to=2026-07-02T00:00:00Z&bucketMinutes=60");

        Assert.Equal(2, series.GetArrayLength());
        var first = series[0];
        Assert.Equal(50, first.GetProperty("avg").GetDouble());
        Assert.Equal(40, first.GetProperty("min").GetDouble());
        Assert.Equal(60, first.GetProperty("max").GetDouble());
        Assert.Equal(3, first.GetProperty("count").GetInt32());
        Assert.Equal(99, series[1].GetProperty("avg").GetDouble());
    }

    [Fact]
    public async Task Series_requires_a_metric()
    {
        var response = await _client.GetAsync("/api/cultivations/whatever/series");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- greenhouses + cultivations + profile pinning (new tasks 8, 9) ----------

    [Fact]
    public async Task Greenhouse_roundtrip_create_list_get()
    {
        var id = NewId("gh");
        var created = await _client.PostAsJsonAsync("/api/greenhouses",
            new { id, name = "Szklarnia testowa", widthM = 3.0, lengthM = 8.0 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var duplicate = await _client.PostAsJsonAsync("/api/greenhouses", new { id, name = "x" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var fetched = await _client.GetFromJsonAsync<JsonElement>($"/api/greenhouses/{id}");
        Assert.Equal("Szklarnia testowa", fetched.GetProperty("greenhouse").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Cultivation_can_be_registered_in_a_greenhouse_and_pinned_to_a_profile()
    {
        var gh = NewId("gh");
        var cid = NewId("row");
        var profileId = NewId("profile");

        await _client.PostAsJsonAsync("/api/greenhouses", new { id = gh, name = "Szklarnia" });
        var created = await _client.PostAsJsonAsync("/api/cultivations",
            new { id = cid, name = "Rządek 1", crop = "tomato", greenhouseId = gh, rowIndex = 1 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Pinning needs a real profile.
        var profile = await _client.PostAsJsonAsync("/api/profiles",
            new { id = profileId, name = "Tomato Test", crop = "tomato", optimizationGoal = "yield", createdBy = "test" });
        Assert.Equal(HttpStatusCode.Created, profile.StatusCode);

        var pinned = await _client.PutAsJsonAsync($"/api/cultivations/{cid}/profile",
            new { profileId });
        pinned.EnsureSuccessStatusCode();

        var info = await _client.GetFromJsonAsync<JsonElement>($"/api/cultivations/{cid}");
        Assert.Equal(profileId, info.GetProperty("pinnedProfileId").GetString());
        Assert.Equal(1, info.GetProperty("pinnedProfileVersion").GetInt32());
        Assert.Equal(gh, info.GetProperty("greenhouseId").GetString());

        // The greenhouse detail lists its row.
        var detail = await _client.GetFromJsonAsync<JsonElement>($"/api/greenhouses/{gh}");
        Assert.Equal(cid, detail.GetProperty("rows")[0].GetProperty("cultivationId").GetString());
    }

    [Fact]
    public async Task Pinning_an_unknown_profile_is_a_404()
    {
        var cid = NewId("row");
        await _client.PostAsJsonAsync("/api/cultivations", new { id = cid, name = "R", crop = "basil" });

        var pinned = await _client.PutAsJsonAsync($"/api/cultivations/{cid}/profile",
            new { profileId = "ghost-profile" });

        Assert.Equal(HttpStatusCode.NotFound, pinned.StatusCode);
    }

    [Fact]
    public async Task Cultivation_list_merges_declared_metadata_with_event_only_ids()
    {
        var declared = NewId("declared");
        var eventOnly = NewId("event-only");
        await _client.PostAsJsonAsync("/api/cultivations", new { id = declared, name = "Rządek", crop = "mint" });
        await PostEventsAsync($"[{ReadingEvent(eventOnly, "soil_moisture", 33)}]");

        var list = await _client.GetFromJsonAsync<JsonElement>("/api/cultivations");
        var items = list.EnumerateArray().ToList();

        var d = items.Single(i => i.GetProperty("cultivationId").GetString() == declared);
        Assert.Equal("mint", d.GetProperty("crop").GetString());
        Assert.Equal(0, d.GetProperty("totalEvents").GetInt32());

        var e = items.Single(i => i.GetProperty("cultivationId").GetString() == eventOnly);
        Assert.Null(e.GetProperty("crop").GetString());
        Assert.Equal(1, e.GetProperty("totalEvents").GetInt32());
    }

    // ---------- sensor registry branches ----------

    [Fact]
    public async Task Sensor_registration_rejects_duplicates()
    {
        var sensorId = NewId("sensor");
        var body = new { name = "Test probe", sensorType = "moisture", minRange = 0.0, maxRange = 100.0 };

        var first = await _client.PostAsJsonAsync($"/api/sensors/{sensorId}/register", body);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await _client.PostAsJsonAsync($"/api/sensors/{sensorId}/register", body);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }
}
