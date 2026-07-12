using System.Text.Json;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// The single ingest path for Twin events. Both adapters — the REST endpoint
/// and the MQTT subscriber — funnel through here, so validation, the Guardian
/// pre-check and persistence stay identical no matter how events arrive.
/// </summary>
public class TelemetryIngestService(
    TwinDbContext db,
    SafetyGuardianService safety,
    ILogger<TelemetryIngestService> logger)
{
    public async Task<IngestResultWithVerdicts> IngestAsync(EventDto[] events)
    {
        var accepted = 0;
        var vetoed = 0;
        var errors = new List<IngestErrorDetail>();

        foreach (var e in events)
        {
            try
            {
                var validationErrors = ValidateEvent(e);
                if (validationErrors.Count > 0)
                {
                    errors.AddRange(validationErrors.Select(
                        x => new IngestErrorDetail(e.Type, $"{x.Key}: {string.Join(", ", x.Value)}")));
                    vetoed++;
                    continue;
                }

                if (e.Type == "command")
                {
                    // Commands get a Guardian pre-check; the verdict is stored so
                    // history explains itself. (Moving the verdict OUT of the
                    // payload is a tracked task — append-only means append-only.)
                    var domain = TryGetString(e.Payload, "domain") ?? "";
                    var commandType = TryGetString(e.Payload, "command_type") ?? "";

                    var verdict = await safety.ValidateCommandAsync(new SafetyCommandValidationRequest(
                        e.CultivationId, domain, commandType, e.Payload.GetRawText()));

                    db.Events.Add(new TwinEvent
                    {
                        Ts = e.Ts,
                        CultivationId = e.CultivationId,
                        Type = e.Type,
                        Payload = AddVerdictToPayload(e.Payload, verdict),
                    });

                    if (verdict.IsAllowed)
                    {
                        accepted++;
                    }
                    else
                    {
                        vetoed++;
                        logger.LogWarning("Command vetoed: {Domain}/{CommandType} — {Reasons}",
                            domain, commandType, string.Join("; ", verdict.Reasons));
                    }
                }
                else
                {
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
                logger.LogError(ex, "Error processing event of type {Type}", e.Type);
                errors.Add(new IngestErrorDetail(e.Type, ex.Message));
            }
        }

        await db.SaveChangesAsync();
        logger.LogInformation("Batch ingested: {Accepted} accepted, {Vetoed} vetoed, {Errors} errors",
            accepted, vetoed, errors.Count);
        return new IngestResultWithVerdicts(accepted, vetoed, errors);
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
                ValidationHelpers.AddRequired(errors, "Payload.domain", TryGetString(e.Payload, "domain"));
                ValidationHelpers.AddRequired(errors, "Payload.command_type", TryGetString(e.Payload, "command_type"));
            }
        }

        return errors;
    }

    private static string? TryGetString(JsonElement elem, string propertyName) =>
        elem.TryGetProperty(propertyName, out var prop) ? prop.GetString() : null;

    /// <summary>Copy the payload and append the Guardian's "_verdict".</summary>
    private static string AddVerdictToPayload(JsonElement originalPayload, SafetyVerdict verdict)
    {
        using var ms = new MemoryStream();
        using var writer = new Utf8JsonWriter(ms);

        writer.WriteStartObject();
        foreach (var prop in originalPayload.EnumerateObject())
            prop.WriteTo(writer);

        writer.WritePropertyName("_verdict");
        writer.WriteStartObject();
        writer.WriteBoolean("allowed", verdict.IsAllowed);
        writer.WriteStartArray("reasons");
        foreach (var reason in verdict.Reasons)
            writer.WriteStringValue(reason);
        writer.WriteEndArray();
        writer.WriteEndObject();

        writer.WriteEndObject();
        writer.Flush();
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }
}

/// <summary>Ingest result: how many events were stored as-is vs vetoed/rejected.</summary>
public record IngestResultWithVerdicts(int Accepted, int Vetoed, List<IngestErrorDetail> Errors);

public record IngestErrorDetail(string EventType, string Error);
