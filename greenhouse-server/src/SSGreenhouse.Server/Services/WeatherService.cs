using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// Outdoor weather for the greenhouse, from Open-Meteo (free, no API key). Lives on the
/// SERVER (which has internet) — the Pi controls actuators offline and syncs later, so
/// weather never gates control. Singleton with a short in-memory cache; a failed fetch
/// (offline, rate-limited) degrades to the last cache or an "unavailable" snapshot and
/// never throws. Disabled entirely via <c>Weather:Enabled=false</c>.
/// </summary>
public sealed class WeatherService
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<WeatherService> _logger;
    private readonly TimeProvider _clock;

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private WeatherSnapshot? _cache;
    private DateTimeOffset _cachedAt;

    public WeatherService(
        IHttpClientFactory httpFactory,
        IConfiguration config,
        ILogger<WeatherService> logger,
        TimeProvider? clock = null)
    {
        _httpFactory = httpFactory;
        _config = config;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public bool Enabled => _config.GetValue("Weather:Enabled", true);

    public async Task<WeatherSnapshot> GetCurrentAsync(CancellationToken ct = default)
    {
        if (!Enabled)
            return WeatherSnapshot.Disabled;
        if (IsFresh())
            return _cache!;

        await _lock.WaitAsync(ct);
        try
        {
            if (IsFresh())
                return _cache!;

            var fresh = await FetchAsync(ct);
            if (fresh is not null)
            {
                _cache = fresh;
                _cachedAt = _clock.GetUtcNow();
                return fresh;
            }

            // Offline: last good reading is better than nothing; else say so.
            return _cache ?? WeatherSnapshot.Unavailable;
        }
        finally
        {
            _lock.Release();
        }
    }

    private bool IsFresh() => _cache is not null && _clock.GetUtcNow() - _cachedAt < CacheTtl;

    private async Task<WeatherSnapshot?> FetchAsync(CancellationToken ct)
    {
        var lat = _config.GetValue("Weather:Latitude", 52.23);
        var lon = _config.GetValue("Weather:Longitude", 21.01);
        var url =
            $"/v1/forecast?latitude={lat.ToString(CultureInfo.InvariantCulture)}" +
            $"&longitude={lon.ToString(CultureInfo.InvariantCulture)}" +
            "&current=temperature_2m,relative_humidity_2m,precipitation,weather_code,wind_speed_10m" +
            "&daily=temperature_2m_max,temperature_2m_min,precipitation_sum&forecast_days=3&timezone=auto";

        try
        {
            using var http = _httpFactory.CreateClient("open-meteo");
            using var response = await http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Open-Meteo returned {Status} — weather unavailable", (int)response.StatusCode);
                return null;
            }

            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return Parse(json, lat, lon, _clock.GetUtcNow());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Open-Meteo fetch failed — weather unavailable");
            return null;
        }
    }

    private static WeatherSnapshot Parse(JsonElement root, double lat, double lon, DateTimeOffset fetchedAt)
    {
        var current = root.TryGetProperty("current", out var c) ? c : default;

        var forecast = new List<WeatherDay>();
        if (root.TryGetProperty("daily", out var daily)
            && daily.TryGetProperty("time", out var times) && times.ValueKind == JsonValueKind.Array)
        {
            var max = daily.TryGetProperty("temperature_2m_max", out var mx) ? mx : default;
            var min = daily.TryGetProperty("temperature_2m_min", out var mn) ? mn : default;
            var precip = daily.TryGetProperty("precipitation_sum", out var pr) ? pr : default;
            for (var i = 0; i < times.GetArrayLength(); i++)
                forecast.Add(new WeatherDay(times[i].GetString() ?? "", At(max, i), At(min, i), At(precip, i)));
        }

        return new WeatherSnapshot(
            Available: true, Latitude: lat, Longitude: lon,
            TemperatureC: Num(current, "temperature_2m"),
            Humidity: Num(current, "relative_humidity_2m"),
            Precipitation: Num(current, "precipitation"),
            WindSpeed: Num(current, "wind_speed_10m"),
            WeatherCode: (int?)Num(current, "weather_code"),
            FetchedAtUtc: fetchedAt,
            Forecast: forecast);
    }

    private static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    private static double? At(JsonElement array, int i) =>
        array.ValueKind == JsonValueKind.Array && i < array.GetArrayLength()
        && array[i].ValueKind == JsonValueKind.Number && array[i].TryGetDouble(out var d) ? d : null;
}

/// <summary>Current outdoor conditions + short forecast (single constructor — dashboard-deserializable).
/// <c>Available=false</c> means disabled or offline; the UI shows an "unavailable" state.</summary>
public record WeatherSnapshot(
    bool Available,
    double? Latitude,
    double? Longitude,
    double? TemperatureC,
    double? Humidity,
    double? Precipitation,
    double? WindSpeed,
    int? WeatherCode,
    DateTimeOffset? FetchedAtUtc,
    IReadOnlyList<WeatherDay> Forecast)
{
    public static readonly WeatherSnapshot Disabled =
        new(false, null, null, null, null, null, null, null, null, []);
    public static readonly WeatherSnapshot Unavailable =
        new(false, null, null, null, null, null, null, null, null, []);
}

public record WeatherDay(string Date, double? TempMax, double? TempMin, double? PrecipSum);
