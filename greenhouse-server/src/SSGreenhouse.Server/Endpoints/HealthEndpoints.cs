using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// System health and status endpoint.
/// Shows database state, sensor registration, recent events, and safety rule status.
/// Used by monitoring/observability systems and dashboards.
/// </summary>
public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/health").WithTags("Health");

        group.MapGet("/", GetHealthAsync)
            .WithName("GetHealth")
            .WithDescription("Quick health check: verifies database connectivity and basic system status")
            .WithSummary("System health check")
            .Produces(200, typeof(object), "application/json")
            .WithOpenApi();

        group.MapGet("/status", GetSystemStatusAsync)
            .WithName("GetSystemStatus")
            .WithDescription("Detailed system status: total events, sensor count, last ingest time")
            .WithSummary("Get system status")
            .Produces(200, typeof(object), "application/json")
            .WithOpenApi();

        group.MapGet("/sensors", GetSensorHealthAsync)
            .WithName("GetSensorHealth")
            .WithDescription("Aggregate sensor health: count by health status, stale sensor count")
            .WithSummary("Sensor health summary")
            .Produces(200, typeof(object), "application/json")
            .WithOpenApi();

        group.MapGet("/events", GetEventStatsAsync)
            .WithName("GetEventStats")
            .WithDescription("Event statistics: total events, breakdown by type, recent activity")
            .WithSummary("Event statistics")
            .Produces(200, typeof(object), "application/json")
            .WithOpenApi();
    }

    private static async Task<IResult> GetHealthAsync(TwinDbContext db, ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("HealthEndpoints");
        try
        {
            // Test database connectivity
            var dbOk = await db.Database.CanConnectAsync();
            if (!dbOk)
                return Results.Json(new { status = "unhealthy", reason = "database_offline" }, statusCode: StatusCodes.Status503ServiceUnavailable);

            return Results.Ok(new { status = "ok", timestamp = DateTimeOffset.UtcNow });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Health check failed");
            return Results.Json(new { status = "unhealthy", error = "database_error" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> GetSystemStatusAsync(
        TwinDbContext db,
        SensorRegistryService sensorRegistry,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("HealthEndpoints");
        try
        {
            // Count entities
            var sensorCount = await db.SensorMetadata.CountAsync();
            var healthySensorCount = await db.SensorMetadata.CountAsync(s => s.IsHealthy);
            var profileCount = await db.CropProfiles.CountAsync(p => p.IsActive);
            var eventCount = await db.Events.CountAsync();
            var safetyRuleCount = await db.SafetyRules.CountAsync(r => r.IsActive);

            // Last event timestamp
            var lastEvent = await db.Events
                .OrderByDescending(e => e.Id)
                .FirstOrDefaultAsync();

            // Stale sensors
            var staleSensors = await sensorRegistry.GetStaleSensorsAsync(TimeSpan.FromMinutes(5));

            var status = new SystemHealth
            {
                Status = "ok",
                Timestamp = DateTimeOffset.UtcNow,
                Database = new DatabaseHealth
                {
                    Connected = true,
                    TotalEvents = eventCount,
                    LastEventTimestamp = lastEvent?.Ts,
                    LastEventReceivedUtc = lastEvent?.ReceivedAtUtc
                },
                Sensors = new SensorHealth
                {
                    Registered = sensorCount,
                    Healthy = healthySensorCount,
                    Unhealthy = sensorCount - healthySensorCount,
                    Stale = staleSensors.Count
                },
                Profiles = new ProfileHealth
                {
                    Active = profileCount
                },
                Safety = new SafetyHealth
                {
                    ActiveRules = safetyRuleCount
                }
            };

            return Results.Ok(status);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "System status check failed");
            return ApiResults.InternalServerError(Guid.NewGuid().ToString("N"));
        }
    }

    private static async Task<IResult> GetSensorHealthAsync(
        TwinDbContext db,
        SensorRegistryService sensorRegistry,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("HealthEndpoints");
        try
        {
            var allSensors = await db.SensorMetadata.ToListAsync();
            var staleSensors = await sensorRegistry.GetStaleSensorsAsync(TimeSpan.FromMinutes(5));

            var sensorDetails = allSensors.Select(s => new SensorHealthDetail(
                s.SensorId,
                s.Name,
                s.SensorType,
                s.IsHealthy,
                staleSensors.Any(st => st.SensorId == s.SensorId),
                s.LastReadingUtc,
                s.LastCalibratedUtc
            )).ToList();

            return Results.Ok(new { sensors = sensorDetails, total = sensorDetails.Count });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Sensor health check failed");
            return ApiResults.InternalServerError(Guid.NewGuid().ToString("N"));
        }
    }

    private static async Task<IResult> GetEventStatsAsync(TwinDbContext db, ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("HealthEndpoints");
        try
        {
            var stats = await db.Events
                .GroupBy(e => e.Type)
                .Select(g => new { type = g.Key, count = g.Count() })
                .ToListAsync();

            var total = await db.Events.CountAsync();

            // Last 10 events
            var recent = await db.Events
                .OrderByDescending(e => e.Id)
                .Take(10)
                .Select(e => new { e.Id, e.Type, e.Ts, e.CultivationId })
                .ToListAsync();

            return Results.Ok(new
            {
                total,
                byType = stats,
                recent
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Event stats check failed");
            return ApiResults.InternalServerError(Guid.NewGuid().ToString("N"));
        }
    }
}

// ===== Health DTOs =====

public class SystemHealth
{
    public string Status { get; set; } = "ok";
    public DateTimeOffset Timestamp { get; set; }
    public DatabaseHealth? Database { get; set; }
    public SensorHealth? Sensors { get; set; }
    public ProfileHealth? Profiles { get; set; }
    public SafetyHealth? Safety { get; set; }
}

public class DatabaseHealth
{
    public bool Connected { get; set; }
    public int TotalEvents { get; set; }
    public string? LastEventTimestamp { get; set; }
    public DateTimeOffset? LastEventReceivedUtc { get; set; }
}

public class SensorHealth
{
    public int Registered { get; set; }
    public int Healthy { get; set; }
    public int Unhealthy { get; set; }
    public int Stale { get; set; }
}

public class ProfileHealth
{
    public int Active { get; set; }
}

public class SafetyHealth
{
    public int ActiveRules { get; set; }
}

public record SensorHealthDetail(
    string SensorId,
    string Name,
    string SensorType,
    bool IsHealthy,
    bool IsStale,
    DateTimeOffset? LastReadingUtc,
    DateTimeOffset? LastCalibratedUtc);
