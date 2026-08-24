using System.Net.Http.Json;
using System.Text.Json;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// The yield analysis (Phase-4 Tier-2): it must join soil readings to harvests, rank by
/// yield-per-plant, expose median conditions, and line the winners up against the reference
/// bands — while honestly reporting how little data it stands on.
/// </summary>
public class InsightEndpointTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public InsightEndpointTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task It_joins_conditions_to_yield_and_compares_against_the_reference()
    {
        var client = _factory.CreateClient();

        // A tomato row with 10 plants.
        (await client.PostAsJsonAsync("/api/cultivations",
            new { id = "yield-t1", name = "Row A", crop = "tomato", plantCount = 10 })).EnsureSuccessStatusCode();

        // Soil readings: moisture median 65, plus pH and EC.
        (await client.PostAsJsonAsync("/api/telemetry/events", new[]
        {
            Reading("yield-t1", "soil_moisture", 60),
            Reading("yield-t1", "soil_moisture", 70),
            Reading("yield-t1", "soil_ph", 6.2),
            Reading("yield-t1", "soil_ec", 2.8),
        })).EnsureSuccessStatusCode();

        // 30 kg over 10 plants → 3.0 kg/plant.
        (await client.PostAsJsonAsync("/api/cultivations/yield-t1/harvests",
            new { quantityKg = 30.0 })).EnsureSuccessStatusCode();

        var root = await client.GetFromJsonAsync<JsonElement>("/api/insights/yield/tomato");

        Assert.Equal(1, root.GetProperty("sampleCount").GetInt32());
        Assert.False(root.GetProperty("enoughData").GetBoolean()); // one row is anecdotal
        Assert.Equal("yield-t1", root.GetProperty("bestCultivationId").GetString());

        var row = root.GetProperty("cultivations")[0];
        Assert.Equal(3.0, row.GetProperty("yieldPerPlantKg").GetDouble());
        Assert.Equal(65, row.GetProperty("conditions").GetProperty("soil_moisture").GetDouble());

        // The moisture metric: top band == the single winner's median, reference from the profile.
        var moisture = root.GetProperty("metrics").EnumerateArray()
            .Single(m => m.GetProperty("metric").GetString() == "soil_moisture");
        Assert.Equal(65, moisture.GetProperty("topMin").GetDouble());
        Assert.Equal(65, moisture.GetProperty("topMax").GetDouble());
        Assert.Equal(60, moisture.GetProperty("refMin").GetDouble());  // tomato reference: 60–80 %
        Assert.Equal(80, moisture.GetProperty("refMax").GetDouble());
    }

    [Fact]
    public async Task A_crop_with_no_harvests_reports_zero_samples()
    {
        var root = await _factory.CreateClient().GetFromJsonAsync<JsonElement>("/api/insights/yield/watermelon");

        Assert.Equal(0, root.GetProperty("sampleCount").GetInt32());
        Assert.False(root.GetProperty("enoughData").GetBoolean());
        Assert.Empty(root.GetProperty("cultivations").EnumerateArray());
    }

    private static object Reading(string cid, string sensor, double value) => new
    {
        ts = "2026-07-01T06:00:00Z",
        cultivationId = cid,
        type = "reading",
        payload = new { sensor, value, unit = "%", quality = "ok" },
    };
}
