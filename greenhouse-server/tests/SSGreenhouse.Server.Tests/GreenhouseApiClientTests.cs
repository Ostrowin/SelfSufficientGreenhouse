using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SSGreenhouse.Server.Dashboard;
using SSGreenhouse.Server.Tests.Fakes;

namespace SSGreenhouse.Server.Tests;

/// <summary>
/// Contract tests for the dashboard's read-only API client: does it deserialize the
/// server's real response shapes, and does it map failures to the right state?
///
/// The deserialization tests are the guard rail for a bug that bit twice: a response
/// DTO gaining a second constructor makes System.Text.Json throw NotSupportedException,
/// which 500s the co-hosted dashboard on prerender.
/// </summary>
public class GreenhouseApiClientTests
{
    public GreenhouseApiClientTests() => TestLocalization.UseCulture("pl");

    private static GreenhouseApiClient Client(StubHttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://stub.local") },
            NullLogger<GreenhouseApiClient>.Instance, TestLocalization.Localizer);

    // ---------- deserialization of real wire shapes ----------

    [Fact]
    public async Task GetSystemHealth_deserializes_nested_health_object()
    {
        var client = Client(StubHttpMessageHandler.Returning(ApiJson.SystemHealth));

        var result = await client.GetSystemHealthAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal("ok", result.Data!.Status);
        Assert.Equal(13, result.Data.Database!.TotalEvents);
        Assert.Equal(3, result.Data.Sensors!.Healthy);
        Assert.Equal(1, result.Data.Profiles!.Active);
        Assert.Equal(1, result.Data.Safety!.ActiveRules);
        Assert.NotNull(result.Data.Database.LastEventReceivedUtc);
    }

    [Fact]
    public async Task GetCultivationSummary_handles_null_moisture_and_counts_map()
    {
        var client = Client(StubHttpMessageHandler.Returning(ApiJson.CultivationSummary));

        var result = await client.GetCultivationSummaryAsync("test-greenhouse-01");

        Assert.True(result.IsSuccess);
        Assert.Equal(50, result.Data!.TotalEvents);
        Assert.Null(result.Data.LatestMoisture);
        Assert.Equal(49, result.Data.CountsByType["sensor_reading"]);
    }

    [Fact]
    public async Task ListProfilesByCrop_deserializes_ProfileSummary()
    {
        // Regression: ProfileSummary once had a second (CropProfile) constructor,
        // which made System.Text.Json refuse to deserialize it.
        var client = Client(StubHttpMessageHandler.Returning(ApiJson.ProfileList));

        var result = await client.ListProfilesByCropAsync("tomato");

        Assert.True(result.IsSuccess);
        var profile = Assert.Single(result.Data!);
        Assert.Equal("tomato-heirloom-v1", profile.Id);
        Assert.Equal("yield", profile.OptimizationGoal);
        Assert.Equal(1, profile.Version);
        Assert.True(profile.IsActive);
        Assert.Null(profile.UpdatedBy);
    }

    [Fact]
    public async Task ListSensorsByCultivation_deserializes_SensorSummary()
    {
        // Same regression guard as ProfileSummary (SensorSummary had the same flaw).
        var client = Client(StubHttpMessageHandler.Returning(ApiJson.SensorList));

        var result = await client.ListSensorsByCultivationAsync("test-greenhouse-01");

        Assert.True(result.IsSuccess);
        var sensor = Assert.Single(result.Data!);
        Assert.Equal("co2-01", sensor.SensorId);
        Assert.Equal(5000, sensor.MaxRange);
        Assert.True(sensor.IsHealthy);
        Assert.Null(sensor.LastCalibratedUtc);
    }

    [Fact]
    public async Task GetSafetyRules_deserializes_SafetyRuleSummary()
    {
        var client = Client(StubHttpMessageHandler.Returning(ApiJson.SafetyRules));

        var result = await client.GetSafetyRulesAsync();

        Assert.True(result.IsSuccess);
        var rule = Assert.Single(result.Data!);
        Assert.Equal("overheat-protect", rule.RuleId);
        Assert.Equal("critical", rule.Severity);
        Assert.Equal("veto", rule.ViolationAction);
    }

    [Fact]
    public async Task GetEvents_keeps_payload_as_raw_json_element()
    {
        var client = Client(StubHttpMessageHandler.Returning(ApiJson.Events));

        var result = await client.GetEventsAsync("test-greenhouse-01");

        Assert.True(result.IsSuccess);
        var ev = Assert.Single(result.Data!);
        Assert.Equal("sensor_reading", ev.Type);
        Assert.Equal(JsonValueKind.Object, ev.Payload.ValueKind);
        Assert.Equal("temp-01", ev.Payload.GetProperty("sensorId").GetString());
    }

    // ---------- failure mapping ----------

    [Fact]
    public async Task Server_error_surfaces_the_ApiError_message_and_status()
    {
        var client = Client(StubHttpMessageHandler.Returning(ApiJson.NotFoundError, HttpStatusCode.NotFound));

        var result = await client.GetCultivationSummaryAsync("ghost");

        Assert.False(result.IsSuccess);
        Assert.False(result.IsConnectionError);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal("No events for cultivation 'ghost'", result.ErrorMessage);
    }

    [Fact]
    public async Task Non_json_error_body_falls_back_to_status_text()
    {
        var client = Client(StubHttpMessageHandler.Returning("<html>502 Bad Gateway</html>", HttpStatusCode.BadGateway));

        var result = await client.GetSystemHealthAsync();

        Assert.False(result.IsSuccess);
        Assert.Equal(502, result.StatusCode);
        Assert.Contains("502", result.ErrorMessage);
    }

    [Fact]
    public async Task Unreachable_server_is_reported_as_a_connection_error_not_a_crash()
    {
        var client = Client(StubHttpMessageHandler.Unreachable());

        var result = await client.GetSystemHealthAsync();

        Assert.False(result.IsSuccess);
        Assert.True(result.IsConnectionError);
        Assert.Null(result.Data);
    }

    [Fact]
    public async Task Timeout_is_reported_as_a_connection_error()
    {
        var client = Client(StubHttpMessageHandler.TimingOut());

        var result = await client.GetSystemHealthAsync();

        Assert.False(result.IsSuccess);
        Assert.True(result.IsConnectionError);
    }

    // ---------- request building ----------

    [Fact]
    public async Task GetEvents_clamps_limit_and_appends_type_filter()
    {
        var handler = StubHttpMessageHandler.Returning("[]");
        var client = Client(handler);

        await client.GetEventsAsync("c1", type: "safety_event", limit: 5000);

        var uri = handler.LastRequestUri!;
        Assert.Equal("/api/cultivations/c1/events", uri.AbsolutePath);
        Assert.Contains("limit=1000", uri.Query);          // clamped to the server's max
        Assert.Contains("type=safety_event", uri.Query);
    }

    [Fact]
    public async Task GetEvents_omits_type_filter_when_not_given()
    {
        var handler = StubHttpMessageHandler.Returning("[]");
        var client = Client(handler);

        await client.GetEventsAsync("c1");

        Assert.DoesNotContain("type=", handler.LastRequestUri!.Query);
    }

    [Fact]
    public async Task ListProfilesByCrop_appends_goal_only_when_provided()
    {
        var handler = StubHttpMessageHandler.Returning("[]");
        var client = Client(handler);

        await client.ListProfilesByCropAsync("tomato");
        Assert.Equal("", handler.LastRequestUri!.Query);

        await client.ListProfilesByCropAsync("tomato", "water_efficiency");
        Assert.Contains("goal=water_efficiency", handler.LastRequestUri!.Query);
    }

    [Fact]
    public async Task Cultivation_ids_are_url_escaped()
    {
        var handler = StubHttpMessageHandler.Returning(ApiJson.CultivationSummary);
        var client = Client(handler);

        await client.GetCultivationSummaryAsync("green house/01");

        // The slash must not create an extra path segment.
        Assert.Equal("/api/cultivations/green%20house%2F01/summary", handler.LastRequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task GetStaleSensors_passes_the_stale_window()
    {
        var handler = StubHttpMessageHandler.Returning("[]");
        var client = Client(handler);

        await client.GetStaleSensorsAsync(120);

        Assert.Contains("staleAfterSeconds=120", handler.LastRequestUri!.Query);
    }
}
