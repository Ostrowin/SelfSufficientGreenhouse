using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Read side of the Digital Twin — history queries and a lightweight summary.
/// This is what a mobile app or dashboard will consume later.
/// </summary>
public static class CultivationEndpoints
{
    public static void MapCultivationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/cultivations").WithTags("Cultivations");

        // Recent history, newest first. Optional ?type= filter, ?limit= (1..1000).
        group.MapGet("/{id}/events", async (string id, string? type, int? limit, TwinDbContext db) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, "id", id);
            ValidationHelpers.AddLength(errors, "id", id, maxLength: 128);
            ValidationHelpers.AddLength(errors, nameof(type), type, maxLength: 64);
            if (limit is <= 0 or > 1000)
                errors[nameof(limit)] = ["limit must be between 1 and 1000"];
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            var query = db.Events.Where(e => e.CultivationId == id);
            if (!string.IsNullOrWhiteSpace(type))
                query = query.Where(e => e.Type == type);

            var rows = await query
                .OrderByDescending(e => e.Id)
                .Take(Math.Clamp(limit ?? 100, 1, 1000))
                .ToListAsync();

            var view = rows.Select(e => new EventView(
                e.Id, e.Ts, e.CultivationId, e.Type,
                JsonSerializer.Deserialize<JsonElement>(e.Payload)));

            return Results.Ok(view);
        })
        .WithName("GetCultivationEvents");

        // Cheap at-a-glance state for one cultivation.
        group.MapGet("/{id}/summary", async (string id, TwinDbContext db) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, "id", id);
            ValidationHelpers.AddLength(errors, "id", id, maxLength: 128);
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            var events = db.Events.Where(e => e.CultivationId == id);

            var total = await events.CountAsync();
            if (total == 0)
                return ApiResults.NotFound("CULTIVATION_NOT_FOUND", $"No events for cultivation '{id}'");

            var counts = await events
                .GroupBy(e => e.Type)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

            var latestReading = await events
                .Where(e => e.Type == "reading")
                .OrderByDescending(e => e.Id)
                .FirstOrDefaultAsync();

            double? latestMoisture = null;
            string? latestMoistureAt = null;
            if (latestReading is not null)
            {
                var p = JsonSerializer.Deserialize<JsonElement>(latestReading.Payload);
                if (p.TryGetProperty("value", out var v) && v.TryGetDouble(out var d))
                    latestMoisture = d;
                latestMoistureAt = latestReading.Ts;
            }

            var lastSafety = await events
                .Where(e => e.Type == "safety_event")
                .OrderByDescending(e => e.Id)
                .FirstOrDefaultAsync();

            string? lastSafetyReason = null;
            if (lastSafety is not null)
            {
                var p = JsonSerializer.Deserialize<JsonElement>(lastSafety.Payload);
                if (p.TryGetProperty("reason", out var r))
                    lastSafetyReason = r.GetString();
            }

            var summary = new CultivationSummary(
                id, total, counts, latestMoisture, latestMoistureAt,
                counts.GetValueOrDefault("safety_event", 0), lastSafetyReason);

            return Results.Ok(summary);
        })
        .WithName("GetCultivationSummary");
    }
}
