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
