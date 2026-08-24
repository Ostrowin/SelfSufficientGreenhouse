using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SSGreenhouse.Server.Services;
using SSGreenhouse.Server.Tests.Fakes;

namespace SSGreenhouse.Server.Tests;

/// <summary>
/// The weather service must parse Open-Meteo, cache, and — crucially for an offline-first
/// system — never throw: a dead network or a disabled config degrades to an unavailable
/// snapshot, it does not break the page that shows it.
/// </summary>
public class WeatherServiceTests
{
    private const string OpenMeteoJson = """
        {
          "latitude": 52.2, "longitude": 21.0,
          "current": {
            "temperature_2m": 18.4, "relative_humidity_2m": 72,
            "precipitation": 0.0, "weather_code": 3, "wind_speed_10m": 11.2
          },
          "daily": {
            "time": ["2026-08-14", "2026-08-15", "2026-08-16"],
            "temperature_2m_max": [24.1, 25.0, 22.3],
            "temperature_2m_min": [13.2, 14.0, 12.1],
            "precipitation_sum": [0.0, 2.4, 5.1]
          }
        }
        """;

    private sealed class OneClient(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler) { BaseAddress = new Uri("https://api.open-meteo.com") };
    }

    private static IConfiguration Config(bool enabled) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Weather:Enabled"] = enabled ? "true" : "false",
            ["Weather:Latitude"] = "52.2",
            ["Weather:Longitude"] = "21.0",
        }).Build();

    private static WeatherService Service(HttpMessageHandler handler, bool enabled = true) =>
        new(new OneClient(handler), Config(enabled), NullLogger<WeatherService>.Instance);

    [Fact]
    public async Task Parses_current_conditions_and_the_forecast()
    {
        var service = Service(StubHttpMessageHandler.Returning(OpenMeteoJson));

        var snap = await service.GetCurrentAsync();

        Assert.True(snap.Available);
        Assert.Equal(18.4, snap.TemperatureC);
        Assert.Equal(72, snap.Humidity);
        Assert.Equal(11.2, snap.WindSpeed);
        Assert.Equal(3, snap.Forecast.Count);
        Assert.Equal("2026-08-14", snap.Forecast[0].Date);
        Assert.Equal(24.1, snap.Forecast[0].TempMax);
        Assert.Equal(13.2, snap.Forecast[0].TempMin);
    }

    [Fact]
    public async Task A_dead_network_degrades_to_unavailable_without_throwing()
    {
        var service = Service(StubHttpMessageHandler.Unreachable());

        var snap = await service.GetCurrentAsync();

        Assert.False(snap.Available);
    }

    [Fact]
    public async Task Disabled_config_short_circuits_before_any_http_call()
    {
        var handler = StubHttpMessageHandler.Returning(OpenMeteoJson);
        var service = Service(handler, enabled: false);

        var snap = await service.GetCurrentAsync();

        Assert.False(snap.Available);
        Assert.Empty(handler.Requests); // never hit the network
    }
}
