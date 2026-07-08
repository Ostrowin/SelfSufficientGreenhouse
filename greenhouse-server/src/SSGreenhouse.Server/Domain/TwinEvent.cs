namespace SSGreenhouse.Server.Domain;

/// <summary>
/// The Digital Twin's atomic unit: one append-only event received from the edge.
/// Mirrors greenhouse-edge/greenhouse/twin/events.py so the edge log and the
/// server store share one schema. The store never mutates or deletes events —
/// history is immutable truth.
/// </summary>
public class TwinEvent
{
    public long Id { get; set; }

    /// <summary>The event's own timestamp (ISO-8601). May be simulated time in Slice 0.</summary>
    public string Ts { get; set; } = "";

    public string CultivationId { get; set; } = "";

    /// <summary>reading | decision | command | command_result | safety_event | cultivation_started</summary>
    public string Type { get; set; } = "";

    /// <summary>Type-specific JSON, opaque to the store.</summary>
    public string Payload { get; set; } = "{}";

    /// <summary>Server wall-clock arrival time — distinct from the event's own Ts.</summary>
    public DateTimeOffset ReceivedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A Crop Profile is an immutable recipe for cultivating a specific plant species.
/// Each profile can have multiple versions; a cultivation "pins" to one version.
/// Profiles define environmental targets, irrigation/nutrition strategies, and optimization goals.
/// </summary>
public class CropProfile
{
    /// <summary>Unique identifier, e.g., "tomato-max-yield-v1"</summary>
    public string Id { get; set; } = "";

    /// <summary>Human-readable name, e.g., "Tomato — Maximum Yield"</summary>
    public string Name { get; set; } = "";

    /// <summary>Plant species, e.g., "tomato", "lettuce", "basil"</summary>
    public string Crop { get; set; } = "";

    /// <summary>Optimization goal: yield | flavor | water_efficiency | energy_efficiency | organic</summary>
    public string OptimizationGoal { get; set; } = "yield";

    /// <summary>Version number; auto-incremented on update</summary>
    public int Version { get; set; } = 1;

    /// <summary>Creator/author identifier, e.g., "system" or "user@example.com"</summary>
    public string CreatedBy { get; set; } = "system";

    /// <summary>UTC timestamp when this version was created</summary>
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optional: who last updated this profile</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>UTC timestamp of last update</summary>
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    /// <summary>JSON-serialized environmental targets (temperature range, humidity, CO2, etc)</summary>
    public string EnvironmentalTargetsJson { get; set; } = "{}";

    /// <summary>JSON-serialized irrigation strategy (frequency, volume, timing zones)</summary>
    public string IrrigationStrategyJson { get; set; } = "{}";

    /// <summary>JSON-serialized nutrition strategy (EC target, pH, nutrient ratios)</summary>
    public string NutritionStrategyJson { get; set; } = "{}";

    /// <summary>JSON-serialized lighting strategy (spectrum, duration, intensity)</summary>
    public string LightingStrategyJson { get; set; } = "{}";

    /// <summary>JSON-serialized growth stages (seedling, veg, flower, etc.) with stage-specific overrides</summary>
    public string GrowthStagesJson { get; set; } = "[]";

    /// <summary>Free-form notes or metadata about this profile</summary>
    public string? Notes { get; set; }

    /// <summary>Foreign key: link to the latest version if this is archived</summary>
    public string? ReplacedByProfileId { get; set; }

    /// <summary>True if this profile is active/endorsed; false if archived or deprecated</summary>
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Sensor metadata registry: tracks every device's identity, type, calibration, and bounds.
/// This is the single source of truth for "what sensors exist and are they healthy?"
/// </summary>
public class SensorMetadata
{
    /// <summary>Unique identifier assigned by edge or system, e.g., "temp-01", "moisture-zone-3"</summary>
    public string SensorId { get; set; } = "";

    /// <summary>Human-readable name, e.g., "Main Climate Temp Probe"</summary>
    public string Name { get; set; } = "";

    /// <summary>Sensor type: temperature | humidity | moisture | ph | ec | light_intensity | co2 | flow_rate</summary>
    public string SensorType { get; set; } = "";

    /// <summary>Physical model/make, e.g., "DHT22" or "Capacitive Soil Moisture"</summary>
    public string? Model { get; set; }

    /// <summary>Minimum range for valid readings</summary>
    public double MinRange { get; set; }

    /// <summary>Maximum range for valid readings</summary>
    public double MaxRange { get; set; }

    /// <summary>Unit of measurement, e.g., "°C", "%RH", "µS/cm"</summary>
    public string? Unit { get; set; }

    /// <summary>Greenhouse/cultivation ID this sensor is deployed in; null if not yet assigned</summary>
    public string? LocationCultivationId { get; set; }

    /// <summary>Last known working calibration timestamp (UTC)</summary>
    public DateTimeOffset? LastCalibratedUtc { get; set; }

    /// <summary>UTC timestamp when this sensor record was registered</summary>
    public DateTimeOffset RegisteredAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>True if sensor is currently online/healthy; false if offline or failed</summary>
    public bool IsHealthy { get; set; } = true;

    /// <summary>Last received telemetry timestamp; helps detect stuck sensors</summary>
    public DateTimeOffset? LastReadingUtc { get; set; }

    /// <summary>Optional: free-form notes about sensor status or quirks</summary>
    public string? Notes { get; set; }
}

/// <summary>
/// Safety rule: a hard constraint enforced by the Safety Guardian before any command reaches the actuators.
/// These are immutable interlocks (e.g., "no dry-run pump", "no freeze risk").
/// Stored so they can be logged, versioned, and explained to users.
/// </summary>
public class SafetyRule
{
    /// <summary>Unique identifier, e.g., "no-dry-run-pump"</summary>
    public string RuleId { get; set; } = "";

    /// <summary>Human-readable name</summary>
    public string Name { get; set; } = "";

    /// <summary>Rule type: hard_bound | soft_alert | interlock | timeout</summary>
    public string RuleType { get; set; } = "hard_bound";

    /// <summary>Domain this rule applies to: climate | irrigation | nutrient | energy | system</summary>
    public string Domain { get; set; } = "";

    /// <summary>Brief description of what this rule prevents/enforces</summary>
    public string Description { get; set; } = "";

    /// <summary>JSON: condition parameters (min_temp, max_temp, dry_run_check, etc.)</summary>
    public string ConditionsJson { get; set; } = "{}";

    /// <summary>Action if violated: veto | warn | throttle | shutdown</summary>
    public string ViolationAction { get; set; } = "veto";

    /// <summary>Severity: critical | high | medium | low</summary>
    public string Severity { get; set; } = "high";

    /// <summary>True if this rule is currently enforced</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>UTC timestamp when rule was created</summary>
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Optional: link to documentation or rationale</summary>
    public string? RationaleUrl { get; set; }
}
