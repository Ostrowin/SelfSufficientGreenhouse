using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// The Safety Guardian: a hardcoded rule engine that validates every command before it reaches an actuator.
/// This is the highest-priority cross-cutting concern. Safety rules are immutable interlocks.
/// Every decision gets a verdict (Allow | Veto) with an explanation.
/// </summary>
public class SafetyGuardianService
{
    private readonly TwinDbContext _db;
    private readonly SensorRegistryService _sensorRegistry;
    private readonly ILogger<SafetyGuardianService> _logger;

    public SafetyGuardianService(
        TwinDbContext db,
        SensorRegistryService sensorRegistry,
        ILogger<SafetyGuardianService> logger)
    {
        _db = db;
        _sensorRegistry = sensorRegistry;
        _logger = logger;
    }

    /// <summary>
    /// Validate a command before it's sent to the edge. Returns (isAllowed, reason).
    /// If isAllowed=false, the command is vetoed and reason explains why.
    /// </summary>
    public async Task<SafetyVerdict> ValidateCommandAsync(SafetyCommandValidationRequest request)
    {
        var verdict = new SafetyVerdict { IsAllowed = true, Reasons = new() };

        try
        {
            _logger.LogInformation("Validating command: {domain}/{type} for cultivation {cultivationId}", 
                request.Domain, request.CommandType, request.CultivationId);

            // === RULE 1: No dry-run pump (check if pump actuator without water available) ===
            if (request.Domain == "irrigation" && request.CommandType == "pump_start")
            {
                var volumeRemaining = ExtractJsonValue<double?>(request.CommandPayload, "volume_ml");
                if (volumeRemaining == 0)
                {
                    verdict.IsAllowed = false;
                    verdict.Reasons.Add("DRY_RUN: Refusing to start pump with 0 ml volume (tank may be empty)");
                    _logger.LogWarning("Safety veto: dry-run pump prevented");
                }
            }

            // === RULE 2: Freeze protection (no environment action that lowers temp below 2°C) ===
            if (request.Domain == "climate" && request.CommandType == "heater_off")
            {
                var currentTemp = await GetLatestSensorReadingAsync(request.CultivationId, "temperature");
                if (currentTemp.HasValue && currentTemp.Value < 4.0)
                {
                    verdict.IsAllowed = false;
                    verdict.Reasons.Add($"FREEZE_RISK: Current temp {currentTemp:F1}°C is near freezing; refusing heater_off");
                    _logger.LogWarning("Safety veto: freeze protection engaged at {Temp}°C", currentTemp);
                }
            }

            // === RULE 3: Overheat protection (no action that pushes temp above threshold) ===
            if (request.Domain == "climate" && request.CommandType == "lights_on")
            {
                var currentTemp = await GetLatestSensorReadingAsync(request.CultivationId, "temperature");
                if (currentTemp.HasValue && currentTemp.Value > 40.0)
                {
                    verdict.IsAllowed = false;
                    verdict.Reasons.Add($"OVERHEAT_RISK: Current temp {currentTemp:F1}°C; refusing lights_on");
                    _logger.LogWarning("Safety veto: overheat protection engaged at {Temp}°C", currentTemp);
                }
            }

            // === RULE 4: Sensor data freshness (read < 5 min old) ===
            var staleSensors = await _sensorRegistry.GetStaleSensorsAsync(TimeSpan.FromMinutes(5));
            if (request.Domain == "irrigation" || request.Domain == "climate")
            {
                var cultivationSensors = await _sensorRegistry.ListSensorsByCultivationAsync(request.CultivationId);
                var staleInCultivation = staleSensors.Where(s => cultivationSensors.Any(cs => cs.SensorId == s.SensorId)).ToList();

                if (staleInCultivation.Any())
                {
                    verdict.IsAllowed = false;
                    var staleNames = string.Join(", ", staleInCultivation.Select(s => s.SensorId));
                    verdict.Reasons.Add($"STALE_SENSORS: {staleNames} haven't reported in >5 min; refusing command");
                    _logger.LogWarning("Safety veto: stale sensor data blocks command: {Sensors}", staleNames);
                }
            }

            // === RULE 5: Nutrient EC cap (don't exceed 2.0 EC) ===
            if (request.Domain == "nutrient" && request.CommandType == "dose_nutrient")
            {
                var targetEc = ExtractJsonValue<double?>(request.CommandPayload, "target_ec");
                if (targetEc.HasValue && targetEc.Value > 2.0)
                {
                    verdict.IsAllowed = false;
                    verdict.Reasons.Add($"EC_CAP: Refusing to dose to EC {targetEc:F2} (max is 2.0)");
                    _logger.LogWarning("Safety veto: nutrient EC cap violated at {EC}", targetEc);
                }
            }

            // === RULE 6: pH sanity bounds (6.0 - 7.5 for typical hydro) ===
            if (request.Domain == "nutrient" && request.CommandType == "adjust_ph")
            {
                var targetPh = ExtractJsonValue<double?>(request.CommandPayload, "target_ph");
                if (targetPh.HasValue && (targetPh.Value < 5.5 || targetPh.Value > 7.5))
                {
                    verdict.IsAllowed = false;
                    verdict.Reasons.Add($"PH_BOUNDS: Refusing pH {targetPh:F2} (acceptable range 5.5–7.5)");
                    _logger.LogWarning("Safety veto: pH out of bounds at {pH}", targetPh);
                }
            }

            // === RULE 7: Irrigation timeout (no valve for >6 hours continuously) ===
            if (request.Domain == "irrigation" && request.CommandType == "valve_open")
            {
                var durationSecs = ExtractJsonValue<int?>(request.CommandPayload, "duration_seconds");
                if (durationSecs.HasValue && durationSecs.Value > 6 * 3600)
                {
                    verdict.IsAllowed = false;
                    verdict.Reasons.Add($"DURATION_LIMIT: Refusing valve open for {durationSecs / 3600} hours (max 6 hours)");
                    _logger.LogWarning("Safety veto: irrigation duration limit exceeded at {Seconds}s", durationSecs);
                }
            }

            // === Load active rules from database and validate ===
            var activeRules = await _db.SafetyRules
                .Where(r => r.IsActive && r.Domain == request.Domain)
                .ToListAsync();

            foreach (var rule in activeRules)
            {
                if (!ValidateRuleCondition(rule, request))
                {
                    verdict.IsAllowed = false;
                    verdict.Reasons.Add($"{rule.RuleId}: {rule.Description}");
                    _logger.LogWarning("Safety rule veto: {RuleId}", rule.RuleId);
                }
            }

            if (!verdict.IsAllowed)
            {
                // Log the veto to the Twin as a safety_event
                await LogSafetyEventAsync(request.CultivationId, "command_vetoed", verdict);
                _logger.LogError("Command VETOED: {domain}/{type} - Reasons: {reasons}", 
                    request.Domain, request.CommandType, string.Join("; ", verdict.Reasons));
            }
            else
            {
                _logger.LogInformation("Command ALLOWED: {domain}/{type}", request.Domain, request.CommandType);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Safety Guardian validation error; defaulting to VETO");
            verdict.IsAllowed = false;
            verdict.Reasons.Add($"VALIDATION_ERROR: {ex.Message}");
        }

        return verdict;
    }

    /// <summary>
    /// Get the last known reading for a sensor type in a cultivation.
    /// </summary>
    private async Task<double?> GetLatestSensorReadingAsync(string cultivationId, string sensorType)
    {
        var sensors = await _sensorRegistry.ListSensorsByTypeAsync(sensorType);
        var sensorIds = sensors.Where(s => s.LocationCultivationId == cultivationId).Select(s => s.SensorId).ToHashSet();

        if (sensorIds.Count == 0)
            return null;

        // The sensor id lives INSIDE the reading payload JSON (payload.sensor), not
        // in the payload column itself. SQLite/EF can't translate that lookup, so we
        // scan recent readings newest-first and match in memory. (The previous
        // `sensorIds.Contains(e.Payload)` compared an id to the whole JSON blob and
        // never matched, so freeze/overheat rules never fired.)
        var candidatePayloads = await _db.Events
            .Where(e => e.CultivationId == cultivationId && e.Type == "reading")
            .OrderByDescending(e => e.Id)
            .Select(e => e.Payload)
            .Take(500)
            .ToListAsync();

        foreach (var payloadJson in candidatePayloads)
        {
            try
            {
                var payload = JsonSerializer.Deserialize<JsonElement>(payloadJson);
                if (payload.TryGetProperty("sensor", out var sensorProp)
                    && sensorIds.Contains(sensorProp.GetString() ?? string.Empty)
                    && payload.TryGetProperty("value", out var v) && v.TryGetDouble(out var d))
                {
                    return d;
                }
            }
            catch { }
        }

        return null;
    }

    /// <summary>
    /// Validate a rule's condition against the request.
    /// Rules are stored as JSON; this deserializes and checks.
    /// </summary>
    private bool ValidateRuleCondition(SafetyRule rule, SafetyCommandValidationRequest request)
    {
        try
        {
            var conditions = JsonSerializer.Deserialize<JsonElement>(rule.ConditionsJson);
            // Simplified: if rule has "allowed_commands" property, check if request.CommandType is in it
            if (conditions.TryGetProperty("allowed_commands", out var allowed))
            {
                var enumerable = allowed.EnumerateArray();
                return enumerable.Any(c => c.GetString() == request.CommandType);
            }
        }
        catch { }

        return true; // If no condition, allow
    }

    /// <summary>
    /// Extract a value from a JSON payload by key. Callers pass nullable types
    /// (double?, int?), so compare against the UNDERLYING type — comparing
    /// typeof(double?) == typeof(double) is false, and that exact mistake once
    /// made every payload-based rule (EC cap, pH bounds, duration, dry-run)
    /// silently pass. Caught by ServerPathTests.
    /// </summary>
    private static T? ExtractJsonValue<T>(string json, string key)
    {
        var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        try
        {
            var elem = JsonSerializer.Deserialize<JsonElement>(json);
            if (elem.TryGetProperty(key, out var prop))
            {
                if (type == typeof(double) && prop.TryGetDouble(out var d))
                    return (T?)(object)d;
                if (type == typeof(int) && prop.TryGetInt32(out var i))
                    return (T?)(object)i;
                if (type == typeof(string))
                    return (T?)(object)prop.GetString()!;
            }
        }
        catch (JsonException)
        {
            // Malformed payload — treated as "value absent"; the schema-level
            // validation upstream is responsible for rejecting garbage.
        }

        return default;
    }

    /// <summary>
    /// Log a safety event to the Twin event store.
    /// </summary>
    private async Task LogSafetyEventAsync(string cultivationId, string safetyEventType, SafetyVerdict verdict)
    {
        var eventPayload = JsonSerializer.Serialize(new
        {
            type = safetyEventType,
            reasons = verdict.Reasons,
            timestamp = DateTimeOffset.UtcNow.ToString("O")
        });

        var twinEvent = new TwinEvent
        {
            CultivationId = cultivationId,
            Type = "safety_event",
            Ts = DateTimeOffset.UtcNow.ToString("O"),
            Payload = eventPayload,
            ReceivedAtUtc = DateTimeOffset.UtcNow
        };

        _db.Events.Add(twinEvent);
        await _db.SaveChangesAsync();
    }
}

/// <summary>
/// Request to validate a command.
/// </summary>
public record SafetyCommandValidationRequest(
    string CultivationId,
    string Domain,
    string CommandType,
    string CommandPayload);

/// <summary>
/// Verdict from the Safety Guardian.
/// </summary>
public class SafetyVerdict
{
    public bool IsAllowed { get; set; }
    public List<string> Reasons { get; set; } = new();
}