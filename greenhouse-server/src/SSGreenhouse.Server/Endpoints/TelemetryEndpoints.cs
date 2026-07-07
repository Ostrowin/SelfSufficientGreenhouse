using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Edge -> server ingest. Slice 0 uses REST (simple, testable with curl). A later
/// slice adds an MQTT subscriber that funnels into the same persistence path, so
/// this endpoint and the broker are two adapters over one store.
/// </summary>
public static class TelemetryEndpoints
{
    public static void MapTelemetryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/telemetry").WithTags("Telemetry");

        group.MapPost("/events", async (EventDto[] events, TwinDbContext db) =>
        {
            if (events.Length == 0)
                return Results.BadRequest("empty event batch");

            foreach (var e in events)
            {
                db.Events.Add(new TwinEvent
                {
                    Ts = e.Ts,
                    CultivationId = e.CultivationId,
                    Type = e.Type,
                    Payload = e.Payload.GetRawText(),
                });
            }

            await db.SaveChangesAsync();
            return Results.Ok(new IngestResult(events.Length));
        })
        .WithName("IngestEvents");
    }
}
