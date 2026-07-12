using System.Text.Json;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// Simulates realistic sensor readings for development/testing.
/// Runs in background, posting events to the telemetry store every 30 seconds.
/// Only active in Development mode.
/// </summary>
public class SensorSimulator : BackgroundService
{
    private readonly ILogger<SensorSimulator> _logger;
    private readonly IServiceProvider _serviceProvider;
    private Random _random = new();

    public SensorSimulator(ILogger<SensorSimulator> logger, IServiceProvider serviceProvider)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("SensorSimulator started");

        // Start after 5 seconds, then every 30 seconds
        await Task.Delay(5000, stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await GenerateSensorReadingsAsync();
                await Task.Delay(30000, stoppingToken); // 30 seconds
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating sensor readings");
            }
        }

        _logger.LogInformation("SensorSimulator stopped");
    }

    private async Task GenerateSensorReadingsAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TwinDbContext>();

        var cultivationId = "test-greenhouse-01";
        var now = DateTimeOffset.UtcNow;

        // Simulate sensor readings with realistic variation
        var tempValue = 20 + _random.Next(-2, 8); // 20-27°C
        var humidityValue = 65 + _random.Next(-5, 10); // 60-75% RH
        var co2Value = 600 + _random.Next(-100, 200); // 500-800 ppm

        // Contract shape (docs/twin-schema.md): type "reading", payload.sensor = metric
        // name from the registry, canonical units, quality tag. The simulator must speak
        // the same dialect as the real edge, or the dashboard gets trained on fiction.
        var events = new List<TwinEvent>
        {
            Reading(now, cultivationId, "air_temperature", tempValue, "C"),
            Reading(now, cultivationId, "air_humidity", humidityValue, "%"),
            Reading(now, cultivationId, "co2", co2Value, "ppm")
        };

        // Simulate an occasional command (1 in 10 chance) — contract command payload.
        if (_random.Next(0, 10) == 0)
        {
            var open = _random.Next(2) == 0;
            events.Add(new TwinEvent
            {
                Ts = now.ToString("O"),
                CultivationId = cultivationId,
                Type = "command",
                Payload = JsonSerializer.Serialize(new
                {
                    domain = "irrigation",
                    command_type = open ? "valve.open" : "valve.close",
                    actuator = "water_valve",
                    command = open ? "open" : "close"
                }),
                ReceivedAtUtc = now
            });
        }

        db.Events.AddRange(events);
        await db.SaveChangesAsync();

        _logger.LogDebug("Generated {count} sensor readings", events.Count);
    }

    private static TwinEvent Reading(DateTimeOffset now, string cultivationId, string metric, int value, string unit) =>
        new()
        {
            Ts = now.ToString("O"),
            CultivationId = cultivationId,
            Type = "reading",
            Payload = JsonSerializer.Serialize(new { sensor = metric, value, unit, quality = "ok" }),
            ReceivedAtUtc = now
        };
}
