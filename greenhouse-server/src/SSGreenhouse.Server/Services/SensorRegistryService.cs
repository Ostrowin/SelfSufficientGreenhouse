using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// Manages sensor metadata registry: registration, health tracking, calibration history.
/// This is the authoritative "what hardware exists?" layer.
/// Every sensor MUST be registered before it can report telemetry.
/// </summary>
public class SensorRegistryService
{
    private readonly TwinDbContext _db;
    private readonly ILogger<SensorRegistryService> _logger;

    public SensorRegistryService(TwinDbContext db, ILogger<SensorRegistryService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Register a new sensor.
    /// Throws if sensor already exists (use UpdateSensor to modify).
    /// </summary>
    public async Task<SensorMetadata> RegisterSensorAsync(
        string sensorId,
        string name,
        string sensorType,
        double minRange,
        double maxRange,
        string? model = null,
        string? unit = null,
        string? notes = null)
    {
        var existing = await _db.SensorMetadata.FindAsync(sensorId);
        if (existing is not null)
            throw new InvalidOperationException($"Sensor {sensorId} already registered");

        var sensor = new SensorMetadata
        {
            SensorId = sensorId,
            Name = name,
            SensorType = sensorType,
            Model = model,
            MinRange = minRange,
            MaxRange = maxRange,
            Unit = unit,
            RegisteredAtUtc = DateTimeOffset.UtcNow,
            IsHealthy = true,
            Notes = notes
        };

        _db.SensorMetadata.Add(sensor);
        await _db.SaveChangesAsync();

        _logger.LogInformation("Registered sensor {SensorId} ({SensorType}) at range [{MinRange}, {MaxRange}]",
            sensorId, sensorType, minRange, maxRange);

        return sensor;
    }

    /// <summary>
    /// Assign a sensor to a cultivation location.
    /// </summary>
    public async Task AssignToCultivationAsync(string sensorId, string cultivationId)
    {
        var sensor = await _db.SensorMetadata.FindAsync(sensorId)
            ?? throw new InvalidOperationException($"Sensor {sensorId} not found");

        sensor.LocationCultivationId = cultivationId;
        await _db.SaveChangesAsync();

        _logger.LogInformation("Assigned sensor {SensorId} to cultivation {CultivationId}",
            sensorId, cultivationId);
    }

    /// <summary>
    /// Get metadata for a single sensor.
    /// </summary>
    public async Task<SensorMetadata?> GetSensorAsync(string sensorId)
    {
        return await _db.SensorMetadata.FindAsync(sensorId);
    }

    /// <summary>
    /// List all sensors assigned to a cultivation.
    /// </summary>
    public async Task<List<SensorMetadata>> ListSensorsByCultivationAsync(string cultivationId)
    {
        return await _db.SensorMetadata
            .Where(s => s.LocationCultivationId == cultivationId)
            .OrderBy(s => s.SensorId)
            .ToListAsync();
    }

    /// <summary>
    /// List all sensors of a specific type (e.g., all "temperature" sensors).
    /// </summary>
    public async Task<List<SensorMetadata>> ListSensorsByTypeAsync(string sensorType)
    {
        return await _db.SensorMetadata
            .Where(s => s.SensorType == sensorType && s.IsHealthy)
            .OrderBy(s => s.SensorId)
            .ToListAsync();
    }

    /// <summary>
    /// Update calibration timestamp for a sensor.
    /// Should be called whenever a sensor is field-calibrated or verified.
    /// </summary>
    public async Task UpdateCalibrationAsync(string sensorId, DateTimeOffset calibratedAt)
    {
        var sensor = await _db.SensorMetadata.FindAsync(sensorId)
            ?? throw new InvalidOperationException($"Sensor {sensorId} not found");

        sensor.LastCalibratedUtc = calibratedAt;
        await _db.SaveChangesAsync();

        _logger.LogInformation("Updated calibration for sensor {SensorId} to {CalibratedAt}",
            sensorId, calibratedAt);
    }

    /// <summary>
    /// Mark a sensor as healthy/unhealthy based on latest telemetry feedback.
    /// Called by telemetry ingest pipeline.
    /// </summary>
    public async Task SetHealthStatusAsync(string sensorId, bool isHealthy, DateTimeOffset? lastReading = null)
    {
        var sensor = await _db.SensorMetadata.FindAsync(sensorId);
        if (sensor is null)
            throw new InvalidOperationException($"Sensor {sensorId} not found");

        sensor.IsHealthy = isHealthy;
        if (lastReading.HasValue)
            sensor.LastReadingUtc = lastReading;

        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// Get sensors that haven't reported in more than the specified duration.
    /// Useful for detecting stale/dead sensors.
    /// </summary>
    public async Task<List<SensorMetadata>> GetStaleSensorsAsync(TimeSpan staleAfter)
    {
        var staleThreshold = DateTimeOffset.UtcNow - staleAfter;
        // SQLite's EF provider can't translate DateTimeOffset '<' comparisons, so
        // load the (small) registry and evaluate freshness in memory. Keeps the
        // Safety Guardian from throwing and vetoing every command.
        var sensors = await _db.SensorMetadata.ToListAsync();
        return sensors
            .Where(s => s.LastReadingUtc == null || s.LastReadingUtc < staleThreshold)
            .ToList();
    }

    /// <summary>
    /// Check if a reading is within the sensor's valid range.
    /// Returns true if valid, false if out-of-bounds.
    /// </summary>
    public async Task<bool> IsReadingValidAsync(string sensorId, double value)
    {
        var sensor = await _db.SensorMetadata.FindAsync(sensorId);
        if (sensor is null)
            return false;

        return value >= sensor.MinRange && value <= sensor.MaxRange;
    }

    /// <summary>
    /// Get all unhealthy sensors in a cultivation.
    /// </summary>
    public async Task<List<SensorMetadata>> GetUnhealthySensorsInCultivationAsync(string cultivationId)
    {
        return await _db.SensorMetadata
            .Where(s => s.LocationCultivationId == cultivationId && !s.IsHealthy)
            .ToListAsync();
    }

    /// <summary>
    /// Batch-register multiple sensors. Useful for initial setup.
    /// </summary>
    public async Task<List<SensorMetadata>> BatchRegisterAsync(List<SensorRegistrationRequest> requests)
    {
        var results = new List<SensorMetadata>();
        foreach (var req in requests)
        {
            var sensor = await RegisterSensorAsync(
                req.SensorId,
                req.Name,
                req.SensorType,
                req.MinRange,
                req.MaxRange,
                req.Model,
                req.Unit,
                req.Notes);
            results.Add(sensor);
        }

        return results;
    }
}

/// <summary>
/// DTO for batch sensor registration.
/// </summary>
public record SensorRegistrationRequest(
    string SensorId,
    string Name,
    string SensorType,
    double MinRange,
    double MaxRange,
    string? Model = null,
    string? Unit = null,
    string? Notes = null);
