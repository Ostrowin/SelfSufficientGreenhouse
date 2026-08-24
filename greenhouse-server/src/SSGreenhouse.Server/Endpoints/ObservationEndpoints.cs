using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Observations — the grower's diary for a cultivation: waterings, feedings, pest
/// sightings, prunings, notes. Closes the "what did I do → what happened" loop that
/// Phase-4 learning correlates against harvests. Mirrors <see cref="HarvestEndpoints"/>.
/// </summary>
public static class ObservationEndpoints
{
    public static void MapObservationEndpoints(this IEndpointRouteBuilder app)
    {
        // A cultivation's observations, newest first.
        app.MapGet("/api/cultivations/{id}/observations", async (string id, TwinDbContext db) =>
        {
            // SQLite can't ORDER BY a DateTimeOffset column — filter in the DB, sort in memory.
            var observations = (await db.Observations
                    .Where(o => o.CultivationId == id)
                    .ToListAsync())
                .OrderByDescending(o => o.AtUtc)
                .Select(ToSummary)
                .ToList();
            return Results.Ok(observations);
        })
        .WithName("ListObservations").WithTags("Observations");

        // Record an observation/intervention.
        app.MapPost("/api/cultivations/{id}/observations", async (
            string id, CreateObservationRequest request, TwinDbContext db) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, nameof(request.Type), request.Type);
            if (!string.IsNullOrWhiteSpace(request.Type) && !ObservationTypes.IsValid(request.Type))
                errors[nameof(request.Type)] =
                    [$"Type must be one of: {string.Join(", ", ObservationTypes.All)}"];
            ValidationHelpers.AddLength(errors, nameof(request.Note), request.Note, minLength: 0, maxLength: 1000);
            if (request.HealthRating is < 1 or > 5)
                errors[nameof(request.HealthRating)] = ["HealthRating must be between 1 and 5"];
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            var observation = new Observation
            {
                CultivationId = id,
                AtUtc = request.AtUtc ?? DateTimeOffset.UtcNow,
                Type = request.Type,
                DetailsJson = BuildDetails(request.Note),
                HealthRating = request.HealthRating,
            };
            db.Observations.Add(observation);
            await db.SaveChangesAsync();

            return Results.Created(
                $"/api/cultivations/{id}/observations", ToSummary(observation));
        })
        .WithName("LogObservation").WithTags("Observations");

        // Delete an observation (fix a mistaken entry).
        app.MapDelete("/api/observations/{observationId:int}", async (int observationId, TwinDbContext db) =>
        {
            var observation = await db.Observations.FindAsync(observationId);
            if (observation is null)
                return ApiResults.NotFound("OBSERVATION_NOT_FOUND", $"No observation {observationId}");
            db.Observations.Remove(observation);
            await db.SaveChangesAsync();
            return Results.NoContent();
        })
        .WithName("DeleteObservation").WithTags("Observations");
    }

    private static ObservationSummary ToSummary(Observation o) => new(
        o.Id, o.CultivationId, o.AtUtc, o.Type, ParseDetails(o.DetailsJson), o.HealthRating);

    /// <summary>The free-form note is the only detail the UI collects today; the JSON
    /// column keeps the door open for type-specific fields (amount, product, pest) later.</summary>
    private static string BuildDetails(string? note) =>
        string.IsNullOrWhiteSpace(note) ? "{}" : JsonSerializer.Serialize(new { note = note.Trim() });

    private static JsonElement ParseDetails(string json)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(json); }
        catch (JsonException) { return JsonSerializer.Deserialize<JsonElement>("{}"); }
    }
}

/// <summary>One observation as the API reports it (single constructor — dashboard-deserializable).
/// <c>Details</c> carries type-specific fields as raw JSON, like <c>EventView.Payload</c>.</summary>
public record ObservationSummary(
    int Id, string CultivationId, DateTimeOffset AtUtc, string Type,
    JsonElement Details, int? HealthRating);

public record CreateObservationRequest(
    string Type, DateTimeOffset? AtUtc = null, string? Note = null, int? HealthRating = null);
