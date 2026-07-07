using System.Text.Json;

namespace SSGreenhouse.Server.Contracts;

/// <summary>Incoming telemetry event from the edge. Payload is arbitrary JSON.</summary>
public record EventDto(string Ts, string CultivationId, string Type, JsonElement Payload);

public record IngestResult(int Accepted);

public record EventView(long Id, string Ts, string CultivationId, string Type, JsonElement Payload);

public record CultivationSummary(
    string CultivationId,
    int TotalEvents,
    Dictionary<string, int> CountsByType,
    double? LatestMoisture,
    string? LatestMoistureAt,
    int SafetyEvents,
    string? LastSafetyReason);
