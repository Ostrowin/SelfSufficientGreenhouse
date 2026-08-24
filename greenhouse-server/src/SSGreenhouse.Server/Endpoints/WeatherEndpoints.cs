using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>Outdoor weather (Open-Meteo). Read-only; the service caches and degrades offline.</summary>
public static class WeatherEndpoints
{
    public static void MapWeatherEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/weather", async (WeatherService weather, CancellationToken ct) =>
                Results.Ok(await weather.GetCurrentAsync(ct)))
            .WithName("GetWeather").WithTags("Weather");
    }
}
