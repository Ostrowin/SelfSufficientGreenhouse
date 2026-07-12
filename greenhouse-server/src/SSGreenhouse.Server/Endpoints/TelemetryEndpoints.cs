using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Edge -> server ingest over REST. A thin adapter: all real work (validation,
/// Guardian pre-check, persistence) lives in <see cref="TelemetryIngestService"/>,
/// which the MQTT subscriber shares — one path, two transports.
/// </summary>
public static class TelemetryEndpoints
{
    public static void MapTelemetryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/telemetry").WithTags("Telemetry");

        group.MapPost("/events", async (EventDto[] events, TelemetryIngestService ingest, ILoggerFactory loggerFactory) =>
        {
            var logger = loggerFactory.CreateLogger("TelemetryEndpoints");
            var (isValid, error) = ValidationHelpers.ValidateNotEmpty(events, "events");
            if (!isValid)
            {
                logger.LogWarning("Empty event batch rejected");
                return ApiResults.BadRequest("INVALID_REQUEST", error!);
            }

            var result = await ingest.IngestAsync(events);
            return Results.Ok(result);
        })
        .WithName("IngestEvents")
        .WithDescription("Ingest telemetry events from the edge. Commands are validated by SafetyGuardian before persistence.")
        .WithSummary("POST sensor readings, commands, and lifecycle events")
        .Produces(200, typeof(IngestResultWithVerdicts), "application/json")
        .Produces(400, typeof(ApiError), "application/json")
        .WithOpenApi();
    }
}
