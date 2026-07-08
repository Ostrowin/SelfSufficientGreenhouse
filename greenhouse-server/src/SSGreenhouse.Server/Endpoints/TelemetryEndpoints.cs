using System.Text.Json;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Edge -> server ingest. Slice 0 uses REST (simple, testable with curl). A later
/// slice adds an MQTT subscriber that funnels into the same persistence path, so
/// this endpoint and the broker are two adapters over one store.
/// 
/// All command-type events are validated by the Safety Guardian before persistence.
/// command events are stored with a "verdict" field indicating if they passed validation.
/// </summary>
public static class TelemetryEndpoints
{
    public static void MapTelemetryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/telemetry").WithTags("Telemetry");

        group.MapPost("/events", async (EventDto[] events, TwinDbContext db, SafetyGuardianService safety, ILoggerFactory loggerFactory) =>
        {
            var logger = loggerFactory.CreateLogger("TelemetryEndpoints");
            try
            {
                // Validate non-empty batch
                var (isValid, error) = ValidationHelpers.ValidateNotEmpty(events, "events");
                if (!isValid)
                {
                    logger.LogWarning("Empty event batch rejected");
                    return ApiResults.BadRequest("INVALID_REQUEST", error!);
                }

                var accepted = 0;
                var vetoed = 0;
                var ingestErrors = new List<IngestErrorDetail>();

                foreach (var e in events)
                {
                    try
                    {
                        // Validate event structure
                        var errors = ValidateEvent(e);
                        if (errors.Count > 0)
                        {
                            ingestErrors.AddRange(errors.Select(x => new IngestErrorDetail(e.Type, $"{x.Key}: {string.Join(", ", x.Value)}")));
                            vetoed++;
                            continue;
                        }

                        // === Command validation ===
                        if (e.Type == "command")
                        {
                            var payload = e.Payload;

                            // Extract domain, command_type from payload
                            var domain = TryGetJsonStringProperty(payload, "domain") ?? "";
                            var commandType = TryGetJsonStringProperty(payload, "command_type") ?? "";

                            // Validate via Safety Guardian
                            var verdict = await safety.ValidateCommandAsync(new SafetyCommandValidationRequest(
                                e.CultivationId,
                                domain,
                                commandType,
                                payload.GetRawText()));

                            // Add verdict to payload before storing
                            var payloadWithVerdict = AddVerdictToPayload(payload, verdict);

                            db.Events.Add(new TwinEvent
                            {
                                Ts = e.Ts,
                                CultivationId = e.CultivationId,
                                Type = e.Type,
                                Payload = payloadWithVerdict,
                            });

                            if (verdict.IsAllowed)
                            {
                                accepted++;
                                logger.LogInformation("Command accepted: {domain}/{commandType} for {cultivationId}", domain, commandType, e.CultivationId);
                            }
                            else
                            {
                                vetoed++;
                                logger.LogWarning("Command vetoed: {domain}/{commandType} - Reasons: {reasons}", domain, commandType, string.Join("; ", verdict.Reasons));
                            }
                        }
                        else
                        {
                            // Non-command events (reading, decision, etc.) pass through
                            db.Events.Add(new TwinEvent
                            {
                                Ts = e.Ts,
                                CultivationId = e.CultivationId,
                                Type = e.Type,
                                Payload = e.Payload.GetRawText(),
                            });

                            accepted++;
                        }
                    }
                    catch (Exception ex)
                    {
                        vetoed++;
                        logger.LogError(ex, "Error processing event of type {type}", e.Type);
                        ingestErrors.Add(new IngestErrorDetail(e.Type, ex.Message));
                    }
                }

                await db.SaveChangesAsync();

                var result = new IngestResultWithVerdicts(
                    Accepted: accepted,
                    Vetoed: vetoed,
                    Errors: ingestErrors);

                logger.LogInformation("Batch ingested: {accepted} accepted, {vetoed} vetoed, {errors} errors", accepted, vetoed, ingestErrors.Count);
                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error in event ingest endpoint");
                return ApiResults.InternalServerError(Guid.NewGuid().ToString("N"));
            }
        })
        .WithName("IngestEvents")
        .WithDescription("Ingest telemetry events from the edge. Commands are validated by SafetyGuardian before persistence.")
        .WithSummary("POST sensor readings, commands, and lifecycle events")
        .Produces(200, typeof(IngestResultWithVerdicts), "application/json")
        .Produces(400, typeof(ApiError), "application/json")
        .WithOpenApi();
    }

    private static Dictionary<string, string[]> ValidateEvent(EventDto e)
    {
        var errors = new Dictionary<string, string[]>();

        var (tsValid, tsError) = ValidationHelpers.ValidateTimestamp(e.Ts);
        if (!tsValid)
            errors[nameof(e.Ts)] = [tsError!];

        ValidationHelpers.AddRequired(errors, nameof(e.CultivationId), e.CultivationId);
        ValidationHelpers.AddLength(errors, nameof(e.CultivationId), e.CultivationId, maxLength: 128);
        ValidationHelpers.AddRequired(errors, nameof(e.Type), e.Type);
        ValidationHelpers.AddLength(errors, nameof(e.Type), e.Type, maxLength: 64);

        if (e.Payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            errors[nameof(e.Payload)] = ["Payload is required"];

        if (string.Equals(e.Type, "command", StringComparison.OrdinalIgnoreCase))
        {
            if (e.Payload.ValueKind != JsonValueKind.Object)
            {
                errors[nameof(e.Payload)] = ["Command payload must be a JSON object"];
            }
            else
            {
                ValidationHelpers.AddRequired(errors, "Payload.domain", TryGetJsonStringProperty(e.Payload, "domain"));
                ValidationHelpers.AddRequired(errors, "Payload.command_type", TryGetJsonStringProperty(e.Payload, "command_type"));
            }
        }

        return errors;
    }

    /// <summary>
    /// Extract a string property from a JsonElement.
    /// </summary>
    private static string? TryGetJsonStringProperty(JsonElement elem, string propertyName)
    {
        if (elem.TryGetProperty(propertyName, out var prop))
            return prop.GetString();
        return null;
    }

    /// <summary>
    /// Add a "verdict" field to the event payload JSON.
    /// </summary>
    private static string AddVerdictToPayload(JsonElement originalPayload, SafetyVerdict verdict)
    {
        using var ms = new System.IO.MemoryStream();
        using var writer = new Utf8JsonWriter(ms);

        writer.WriteStartObject();

        // Copy original properties
        foreach (var prop in originalPayload.EnumerateObject())
        {
            prop.WriteTo(writer);
        }

        // Add verdict
        writer.WritePropertyName("_verdict");
        writer.WriteStartObject();
        writer.WriteBoolean("allowed", verdict.IsAllowed);
        writer.WriteStartArray("reasons");
        foreach (var reason in verdict.Reasons)
        {
            writer.WriteStringValue(reason);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();

        writer.WriteEndObject();
        writer.Flush();

        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }
}

/// <summary>
/// Extended ingest result showing vetoed events.
/// </summary>
public record IngestResultWithVerdicts(
    int Accepted,
    int Vetoed,
    List<IngestErrorDetail> Errors);

/// <summary>
/// Detail of an ingest error.
/// </summary>
public record IngestErrorDetail(string EventType, string Error);
