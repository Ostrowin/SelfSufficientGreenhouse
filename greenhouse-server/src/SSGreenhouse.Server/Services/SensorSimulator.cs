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

        var events = new List<TwinEvent>
        {
            new()
            {
                Ts = now.ToString("O"),
                CultivationId = cultivationId,
                Type = "sensor_reading",
                Payload = $$"""{"sensorId":"temp-01","value":{{tempValue}},"unit":"celsius"}""",
                ReceivedAtUtc = now
            },
            new()
            {
                Ts = now.ToString("O"),
                CultivationId = cultivationId,
                Type = "sensor_reading",
                Payload = $$"""{"sensorId":"humidity-01","value":{{humidityValue}},"unit":"percent"}""",
                ReceivedAtUtc = now
            },
            new()
            {
                Ts = now.ToString("O"),
                CultivationId = cultivationId,
                Type = "sensor_reading",
                Payload = $$"""{"sensorId":"co2-01","value":{{co2Value}},"unit":"ppm"}""",
                ReceivedAtUtc = now
            }
        };

        // Simulate an occasional command (1 in 10 chance)
        if (_random.Next(0, 10) == 0)
        {
            var commandType = new[] { "start-irrigation", "increase-ventilation", "adjust-lighting" }[_random.Next(3)];
            events.Add(new TwinEvent
            {
                Ts = now.ToString("O"),
                CultivationId = cultivationId,
                Type = "command",
                Payload = $$"""{"domain":"climate","command_type":"{{commandType}}","parameter":"auto"}""",
                ReceivedAtUtc = now
            });
        }

        db.Events.AddRange(events);
        await db.SaveChangesAsync();

        _logger.LogDebug("Generated {count} sensor readings", events.Count);
    }
}
