using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// HTTP API for sensor metadata registry and health management.
/// Allows registering sensors, tracking calibration, and monitoring health.
/// </summary>
public static class SensorEndpoints
{
    public static void MapSensorEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/sensors").WithTags("Sensors");

        // POST /api/sensors/{id}/register — register new sensor
        group.MapPost("/{id}/register", RegisterSensorAsync)
            .WithName("RegisterSensor")
            .WithDescription("Register a new sensor device in the system")
            .WithSummary("Register sensor")
            .Produces(201, typeof(object), "application/json")
            .Produces(400, typeof(ValidationErrorResponse), "application/json")
            .WithOpenApi();

        // GET /api/sensors/{id} — fetch sensor metadata
        group.MapGet("/{id}", GetSensorAsync)
            .WithName("GetSensor")
            .WithDescription("Retrieve metadata and status for a specific sensor")
            .WithSummary("Get sensor details")
            .Produces(200, typeof(object), "application/json")
            .Produces(404, typeof(ApiError), "application/json")
            .WithOpenApi();

        // GET /api/sensors/cultivation/{cultivationId} — list sensors for cultivation
        group.MapGet("/cultivation/{cultivationId}", ListSensorsByCultivationAsync)
            .WithName("ListSensorsByCultivation")
            .WithDescription("List all sensors deployed in a specific cultivation")
            .WithSummary("List sensors by cultivation")
            .Produces(200, typeof(IEnumerable<object>), "application/json")
            .WithOpenApi();

        // GET /api/sensors/type/{type} — list sensors by type
        group.MapGet("/type/{type}", ListSensorsByTypeAsync)
            .WithName("ListSensorsByType")
            .WithDescription("List all sensors of a specific type (e.g., 'temperature', 'humidity')")
            .WithSummary("List sensors by type")
            .Produces(200, typeof(IEnumerable<object>), "application/json")
            .WithOpenApi();

        // POST /api/sensors/{id}/assign — assign sensor to cultivation
        group.MapPost("/{id}/assign", AssignToCultivationAsync)
            .WithName("AssignSensorToCultivation")
            .WithDescription("Assign a sensor to a specific cultivation/greenhouse")
            .WithSummary("Assign sensor to cultivation")
            .Produces(200, typeof(object), "application/json")
            .Produces(404, typeof(ApiError), "application/json")
            .WithOpenApi();

        // PUT /api/sensors/{id}/calibration — update calibration
        group.MapPut("/{id}/calibration", UpdateCalibrationAsync)
            .WithName("UpdateCalibration")
            .WithDescription("Update sensor calibration offset and timestamp")
            .WithSummary("Update calibration")
            .Produces(200, typeof(object), "application/json")
            .Produces(404, typeof(ApiError), "application/json")
            .WithOpenApi();

        // PUT /api/sensors/{id}/health — update health status
        group.MapPut("/{id}/health", SetHealthStatusAsync)
            .WithName("SetHealthStatus")
            .WithDescription("Set sensor health status (ok, degraded, failed)")
            .WithSummary("Update health status")
            .Produces(200, typeof(object), "application/json")
            .Produces(404, typeof(string), "application/json")
            .WithOpenApi();

        // GET /api/sensors/stale — list stale sensors (not reporting for N seconds)
        group.MapGet("/stale", GetStaleSensorsAsync)
            .WithName("GetStaleSensors")
            .WithDescription("List sensors that have not reported readings recently (likely offline)")
            .WithSummary("Get stale sensors")
            .Produces(200, typeof(IEnumerable<object>), "application/json")
            .WithOpenApi();

        // GET /api/sensors/cultivation/{cultivationId}/unhealthy — list unhealthy sensors
        group.MapGet("/cultivation/{cultivationId}/unhealthy", GetUnhealthySensorsAsync)
            .WithName("GetUnhealthySensors")
            .WithDescription("List sensors in a cultivation that are not healthy")
            .WithSummary("Get unhealthy sensors")
            .Produces(200, typeof(IEnumerable<object>), "application/json")
            .WithOpenApi();

        // POST /api/sensors/batch-register — register multiple sensors
        group.MapPost("/batch-register", BatchRegisterAsync)
            .WithName("BatchRegisterSensors")
            .WithOpenApi();
    }

    private static async Task<IResult> RegisterSensorAsync(
        string id,
        RegisterSensorRequest request,
        SensorRegistryService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("SensorEndpoints");
        try
        {
            var errors = ValidateRegisterSensor(id, request);
            if (errors.Count > 0)
            {
                logger.LogWarning("RegisterSensor rejected with validation errors for {SensorId}: {@Errors}", id, errors);
                return ApiResults.Validation(errors);
            }

            var sensor = await service.RegisterSensorAsync(
                id,
                request.Name,
                request.SensorType,
                request.MinRange,
                request.MaxRange,
                request.Model,
                request.Unit,
                request.Notes);

            logger.LogInformation("Sensor registered: {id} ({type})", id, request.SensorType);
            return Results.Created($"/api/sensors/{sensor.SensorId}", SensorSummary.FromDomain(sensor));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "RegisterSensor failed for {SensorId}", id);
            return ApiResults.Conflict("SENSOR_REGISTER_FAILED", ex.Message);
        }
    }

    private static async Task<IResult> GetSensorAsync(
        string id,
        SensorRegistryService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("SensorEndpoints");
        var sensor = await service.GetSensorAsync(id);
        if (sensor is null)
        {
            logger.LogWarning("GetSensor: sensor {id} not found", id);
            return ApiResults.NotFound("SENSOR_NOT_FOUND", $"Sensor {id} not found");
        }

        return Results.Ok(SensorSummary.FromDomain(sensor));
    }

    private static async Task<IResult> ListSensorsByCultivationAsync(
        string cultivationId,
        SensorRegistryService service)
    {
        var sensors = await service.ListSensorsByCultivationAsync(cultivationId);
        var summaries = sensors.Select(s => SensorSummary.FromDomain(s)).ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> ListSensorsByTypeAsync(
        string type,
        SensorRegistryService service)
    {
        var sensors = await service.ListSensorsByTypeAsync(type);
        var summaries = sensors.Select(s => SensorSummary.FromDomain(s)).ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> AssignToCultivationAsync(
        string id,
        AssignToCultivationRequest request,
        SensorRegistryService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("SensorEndpoints");
        try
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, "id", id);
            ValidationHelpers.AddLength(errors, "id", id, maxLength: 128);
            ValidationHelpers.AddRequired(errors, nameof(request.CultivationId), request.CultivationId);
            ValidationHelpers.AddLength(errors, nameof(request.CultivationId), request.CultivationId, maxLength: 128);
            if (errors.Count > 0)
            {
                logger.LogWarning("AssignSensor rejected with validation errors for {SensorId}: {@Errors}", id, errors);
                return ApiResults.Validation(errors);
            }

            await service.AssignToCultivationAsync(id, request.CultivationId);
            return Results.Ok(new { message = $"Sensor {id} assigned to cultivation {request.CultivationId}" });
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "AssignSensor failed for {SensorId}", id);
            return ApiResults.NotFound("SENSOR_NOT_FOUND", ex.Message);
        }
    }

    private static async Task<IResult> UpdateCalibrationAsync(
        string id,
        UpdateCalibrationRequest request,
        SensorRegistryService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("SensorEndpoints");
        try
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, "id", id);
            ValidationHelpers.AddLength(errors, "id", id, maxLength: 128);
            if (request.CalibratedAt.HasValue && request.CalibratedAt.Value > DateTimeOffset.UtcNow.AddMinutes(5))
                errors[nameof(request.CalibratedAt)] = ["CalibratedAt cannot be in the future"];
            if (errors.Count > 0)
            {
                logger.LogWarning("UpdateCalibration rejected with validation errors for {SensorId}: {@Errors}", id, errors);
                return ApiResults.Validation(errors);
            }

            await service.UpdateCalibrationAsync(id, request.CalibratedAt ?? DateTimeOffset.UtcNow);
            return Results.Ok(new { message = $"Sensor {id} calibration updated" });
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "UpdateCalibration failed for {SensorId}", id);
            return ApiResults.NotFound("SENSOR_NOT_FOUND", ex.Message);
        }
    }

    private static async Task<IResult> SetHealthStatusAsync(
        string id,
        SetHealthStatusRequest request,
        SensorRegistryService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("SensorEndpoints");
        var errors = new Dictionary<string, string[]>();
        ValidationHelpers.AddRequired(errors, "id", id);
        ValidationHelpers.AddLength(errors, "id", id, maxLength: 128);
        if (request.LastReadingUtc.HasValue && request.LastReadingUtc.Value > DateTimeOffset.UtcNow.AddMinutes(5))
            errors[nameof(request.LastReadingUtc)] = ["LastReadingUtc cannot be in the future"];
        if (errors.Count > 0)
        {
            logger.LogWarning("SetHealthStatus rejected with validation errors for {SensorId}: {@Errors}", id, errors);
            return ApiResults.Validation(errors);
        }

        try
        {
            await service.SetHealthStatusAsync(id, request.IsHealthy, request.LastReadingUtc);
            return Results.Ok(new { message = $"Sensor {id} health updated to {request.IsHealthy}" });
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "SetHealthStatus failed for {SensorId}", id);
            return ApiResults.NotFound("SENSOR_NOT_FOUND", ex.Message);
        }
    }

    private static async Task<IResult> GetStaleSensorsAsync(
        int? staleAfterSeconds,
        SensorRegistryService service)
    {
        if (staleAfterSeconds is <= 0 or > 86400)
            return ApiResults.BadRequest("INVALID_STALE_WINDOW", "staleAfterSeconds must be between 1 and 86400 seconds");

        var duration = TimeSpan.FromSeconds(staleAfterSeconds ?? 300); // default 5 mins
        var sensors = await service.GetStaleSensorsAsync(duration);
        var summaries = sensors.Select(s => SensorSummary.FromDomain(s)).ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> GetUnhealthySensorsAsync(
        string cultivationId,
        SensorRegistryService service)
    {
        var sensors = await service.GetUnhealthySensorsInCultivationAsync(cultivationId);
        var summaries = sensors.Select(s => SensorSummary.FromDomain(s)).ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> BatchRegisterAsync(
        BatchRegisterRequest request,
        SensorRegistryService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("SensorEndpoints");
        try
        {
            var errors = ValidateBatchRegister(request);
            if (errors.Count > 0)
            {
                logger.LogWarning("BatchRegister rejected with validation errors: {@Errors}", errors);
                return ApiResults.Validation(errors);
            }

            var sensors = await service.BatchRegisterAsync(request.Sensors);
            var summaries = sensors.Select(s => SensorSummary.FromDomain(s)).ToList();
            return Results.Ok(new { registered = summaries.Count, sensors = summaries });
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "BatchRegister failed");
            return ApiResults.Conflict("SENSOR_REGISTER_FAILED", ex.Message);
        }
    }

    private static Dictionary<string, string[]> ValidateRegisterSensor(string id, RegisterSensorRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AddSensorMetadataErrors(errors, id, request.Name, request.SensorType, request.MinRange, request.MaxRange, "id");
        ValidationHelpers.AddLength(errors, nameof(request.Model), request.Model, maxLength: 100);
        ValidationHelpers.AddLength(errors, nameof(request.Unit), request.Unit, maxLength: 50);
        ValidationHelpers.AddLength(errors, nameof(request.Notes), request.Notes, maxLength: 1000);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateBatchRegister(BatchRegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Sensors is null || request.Sensors.Count == 0)
        {
            errors[nameof(request.Sensors)] = ["Sensors cannot be empty"];
            return errors;
        }

        if (request.Sensors.Count > 100)
            errors[nameof(request.Sensors)] = ["At most 100 sensors can be registered at once"];

        for (var i = 0; i < request.Sensors.Count; i++)
        {
            var sensor = request.Sensors[i];
            AddSensorMetadataErrors(errors, sensor.SensorId, sensor.Name, sensor.SensorType, sensor.MinRange, sensor.MaxRange, $"Sensors[{i}].SensorId");
        }

        return errors;
    }

    private static void AddSensorMetadataErrors(
        Dictionary<string, string[]> errors,
        string sensorId,
        string name,
        string sensorType,
        double minRange,
        double maxRange,
        string sensorIdField)
    {
        ValidationHelpers.AddRequired(errors, sensorIdField, sensorId);
        ValidationHelpers.AddLength(errors, sensorIdField, sensorId, maxLength: 128);
        ValidationHelpers.AddRequired(errors, nameof(RegisterSensorRequest.Name), name);
        ValidationHelpers.AddLength(errors, nameof(RegisterSensorRequest.Name), name, maxLength: 200);
        ValidationHelpers.AddRequired(errors, nameof(RegisterSensorRequest.SensorType), sensorType);
        ValidationHelpers.AddLength(errors, nameof(RegisterSensorRequest.SensorType), sensorType, maxLength: 100);

        if (double.IsNaN(minRange) || double.IsInfinity(minRange))
            errors[nameof(RegisterSensorRequest.MinRange)] = ["MinRange must be a finite number"];
        if (double.IsNaN(maxRange) || double.IsInfinity(maxRange))
            errors[nameof(RegisterSensorRequest.MaxRange)] = ["MaxRange must be a finite number"];
        if (minRange >= maxRange)
            errors[nameof(RegisterSensorRequest.MaxRange)] = ["MaxRange must be greater than MinRange"];
    }
}

// ===== DTOs =====

public record RegisterSensorRequest(
    string Name,
    string SensorType,
    double MinRange,
    double MaxRange,
    string? Model = null,
    string? Unit = null,
    string? Notes = null);

public record AssignToCultivationRequest(string CultivationId);

public record UpdateCalibrationRequest(DateTimeOffset? CalibratedAt = null);

public record SetHealthStatusRequest(bool IsHealthy, DateTimeOffset? LastReadingUtc = null);

public record BatchRegisterRequest(List<SensorRegistrationRequest> Sensors);

/// <summary>
/// Response DTO summarizing a sensor.
/// </summary>
public record SensorSummary(
    string SensorId,
    string Name,
    string SensorType,
    string? Model,
    double MinRange,
    double MaxRange,
    string? Unit,
    string? LocationCultivationId,
    DateTimeOffset? LastCalibratedUtc,
    bool IsHealthy,
    DateTimeOffset? LastReadingUtc,
    DateTimeOffset RegisteredAtUtc)
{
    // Factory (not a second constructor) so the record stays single-constructor and
    // unambiguously deserializable by System.Text.Json on the dashboard side.
    public static SensorSummary FromDomain(SSGreenhouse.Server.Domain.SensorMetadata s) => new(
        s.SensorId, s.Name, s.SensorType, s.Model, s.MinRange, s.MaxRange,
        s.Unit, s.LocationCultivationId, s.LastCalibratedUtc, s.IsHealthy,
        s.LastReadingUtc, s.RegisteredAtUtc);
}
