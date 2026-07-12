namespace SSGreenhouse.Server.Tests.Fakes;

/// <summary>
/// Real response bodies captured from the running API (camelCase wire format).
/// Keeping verbatim samples here is the point: if a server DTO changes shape or
/// stops being deserializable, the client contract tests fail.
/// </summary>
public static class ApiJson
{
    public const string SystemHealth = """
    {"status":"ok","timestamp":"2026-07-09T14:59:13.10+00:00",
     "database":{"connected":true,"totalEvents":13,"lastEventTimestamp":"2026-07-09T14:59:09.76+00:00","lastEventReceivedUtc":"2026-07-09T14:59:09.76+00:00"},
     "sensors":{"registered":3,"healthy":3,"unhealthy":0,"stale":0},
     "profiles":{"active":1},
     "safety":{"activeRules":1}}
    """;

    public const string CultivationSummary = """
    {"cultivationId":"test-greenhouse-01","totalEvents":50,
     "countsByType":{"command":1,"reading":49},
     "latestMoisture":null,"latestMoistureAt":null,
     "safetyEvents":0,"lastSafetyReason":null}
    """;

    public const string ProfileList = """
    [{"id":"tomato-heirloom-v1","name":"Tomato (Heirloom)","crop":"tomato","optimizationGoal":"yield",
      "version":1,"isActive":true,"createdAtUtc":"2026-07-09T14:59:04.34+00:00",
      "updatedBy":null,"updatedAtUtc":null}]
    """;

    public const string SensorList = """
    [{"sensorId":"co2-01","name":"CO2 Sensor","sensorType":"co2","model":null,"minRange":0,"maxRange":5000,
      "unit":"ppm","locationCultivationId":"test-greenhouse-01","lastCalibratedUtc":null,"isHealthy":true,
      "lastReadingUtc":"2026-07-09T14:59:04.34+00:00","registeredAtUtc":"2026-07-09T14:59:04.34+00:00"}]
    """;

    public const string SafetyRules = """
    [{"ruleId":"overheat-protect","name":"Overheat Protection","ruleType":"hard_bound","domain":"climate",
      "description":"Prevent greenhouse temp from exceeding 30C","violationAction":"veto",
      "severity":"critical","isActive":true}]
    """;

    public const string Events = """
    [{"id":9,"ts":"2026-07-09T14:59:09.76+00:00","cultivationId":"test-greenhouse-01","type":"reading",
      "payload":{"sensor":"air_temperature","value":21,"unit":"C","quality":"ok"}}]
    """;

    /// <summary>The server's standard error envelope (Contracts/Errors.cs).</summary>
    public const string NotFoundError = """
    {"code":"CULTIVATION_NOT_FOUND","message":"No events for cultivation 'ghost'",
     "detail":null,"validationErrors":null,"httpStatus":404}
    """;
}
