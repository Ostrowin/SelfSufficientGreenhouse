using System.Net.Http.Json;
using System.Text.Json;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>The weather endpoint is mounted and always answers with a snapshot — the test
/// host disables weather (no network), so this proves the disabled/offline path serves 200.</summary>
public class WeatherEndpointTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public WeatherEndpointTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Weather_endpoint_answers_with_a_snapshot_when_disabled()
    {
        var response = await _factory.CreateClient().GetAsync("/api/weather");
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("available").GetBoolean());
    }
}
