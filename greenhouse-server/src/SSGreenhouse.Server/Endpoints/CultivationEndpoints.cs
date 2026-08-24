using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Read side of the Digital Twin plus cultivation metadata (DEC-006: a row IS a
/// cultivation). History and summary come from the event stream; name/crop/
/// greenhouse/pinned-profile come from the declared `cultivations` table —
/// a cultivation can exist in either or both.
/// </summary>
public static class CultivationEndpoints
{
    public static void MapCultivationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/cultivations").WithTags("Cultivations");

        // All known cultivations: declared metadata merged with event counts.
        // The dashboard no longer needs a hardcoded DefaultCultivationId to
        // discover what exists (plan gap §7).
        group.MapGet("/", async (TwinDbContext db) =>
        {
            var eventCounts = await db.Events
                .GroupBy(e => e.CultivationId)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count);
            var metas = await db.Cultivations.ToListAsync();

            var ids = metas.Select(m => m.Id).Union(eventCounts.Keys).OrderBy(id => id);
            var items = ids.Select(id => CultivationListItem.From(
                id, metas.FirstOrDefault(m => m.Id == id), eventCounts.GetValueOrDefault(id, 0)));
            return Results.Ok(items.ToList());
        })
        .WithName("ListCultivations");

        // Register cultivation metadata (name, crop, greenhouse, row position).
        group.MapPost("/", async (CreateCultivationRequest request, TwinDbContext db) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, nameof(request.Id), request.Id);
            ValidationHelpers.AddLength(errors, nameof(request.Id), request.Id, maxLength: 128);
            ValidationHelpers.AddRequired(errors, nameof(request.Name), request.Name);
            ValidationHelpers.AddRequired(errors, nameof(request.Crop), request.Crop);
            ValidateLifecycle(errors, request.Variety, request.PlantCount, request.Stage);
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            if (await db.Cultivations.FindAsync(request.Id) is not null)
                return ApiResults.Conflict("CULTIVATION_EXISTS", $"Cultivation '{request.Id}' already registered");
            if (request.GreenhouseId is not null && await db.Greenhouses.FindAsync(request.GreenhouseId) is null)
                return ApiResults.NotFound("GREENHOUSE_NOT_FOUND", $"Greenhouse '{request.GreenhouseId}' does not exist");

            var cultivation = new Cultivation
            {
                Id = request.Id,
                Name = request.Name,
                Crop = request.Crop,
                CropId = request.CropId,
                GreenhouseId = request.GreenhouseId,
                RowIndex = request.RowIndex,
                Variety = NullIfBlank(request.Variety),
                PlantedAtUtc = request.PlantedAtUtc,
                PlantCount = request.PlantCount,
                Stage = NullIfBlank(request.Stage),
            };
            db.Cultivations.Add(cultivation);
            await db.SaveChangesAsync();

            var count = await db.Events.CountAsync(e => e.CultivationId == request.Id);
            return Results.Created($"/api/cultivations/{cultivation.Id}",
                CultivationListItem.From(cultivation.Id, cultivation, count));
        })
        .WithName("RegisterCultivation");

        // One cultivation: metadata + event count. 404 only when it exists nowhere.
        group.MapGet("/{id}", async (string id, TwinDbContext db) =>
        {
            var meta = await db.Cultivations.FindAsync(id);
            var count = await db.Events.CountAsync(e => e.CultivationId == id);
            if (meta is null && count == 0)
                return ApiResults.NotFound("CULTIVATION_NOT_FOUND", $"No cultivation '{id}'");
            return Results.Ok(CultivationListItem.From(id, meta, count));
        })
        .WithName("GetCultivation");

        // Pin a Crop Profile to a cultivation (plan gap §7: "active profile for
        // a cultivation"). Version omitted = the profile's active version.
        group.MapPut("/{id}/profile", async (
            string id, PinProfileRequest request, TwinDbContext db, CropProfileService profiles) =>
        {
            var cultivation = await db.Cultivations.FindAsync(id);
            if (cultivation is null)
                return ApiResults.NotFound("CULTIVATION_NOT_FOUND",
                    $"Cultivation '{id}' is not registered — POST /api/cultivations first");

            var profile = request.Version is int version
                ? await profiles.GetProfileByVersionAsync(request.ProfileId, version)
                : await profiles.GetActiveProfileAsync(request.ProfileId);
            if (profile is null)
                return ApiResults.NotFound("PROFILE_NOT_FOUND",
                    $"No profile '{request.ProfileId}'" + (request.Version is int v ? $" v{v}" : " (active)"));

            cultivation.PinnedProfileId = profile.Id;
            cultivation.PinnedProfileVersion = profile.Version;
            await db.SaveChangesAsync();

            var count = await db.Events.CountAsync(e => e.CultivationId == id);
            return Results.Ok(CultivationListItem.From(id, cultivation, count));
        })
        .WithName("PinCultivationProfile");

        // Edit a row/climate's placement: name, crop, greenhouse, row position.
        // GreenhouseId = null unassigns it (drops it from a greenhouse's rows).
        group.MapPut("/{id}", async (string id, UpdateCultivationRequest request, TwinDbContext db) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, nameof(request.Name), request.Name);
            ValidationHelpers.AddRequired(errors, nameof(request.Crop), request.Crop);
            ValidateLifecycle(errors, request.Variety, request.PlantCount, request.Stage);
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            var cultivation = await db.Cultivations.FindAsync(id);
            if (cultivation is null)
                return ApiResults.NotFound("CULTIVATION_NOT_FOUND",
                    $"Cultivation '{id}' is not registered — POST /api/cultivations first");
            if (request.GreenhouseId is not null && await db.Greenhouses.FindAsync(request.GreenhouseId) is null)
                return ApiResults.NotFound("GREENHOUSE_NOT_FOUND", $"Greenhouse '{request.GreenhouseId}' does not exist");

            cultivation.Name = request.Name;
            cultivation.Crop = request.Crop;
            cultivation.CropId = request.CropId;
            cultivation.GreenhouseId = request.GreenhouseId;
            cultivation.RowIndex = request.RowIndex;
            cultivation.Variety = NullIfBlank(request.Variety);
            cultivation.PlantedAtUtc = request.PlantedAtUtc;
            cultivation.PlantCount = request.PlantCount;
            cultivation.Stage = NullIfBlank(request.Stage);
            await db.SaveChangesAsync();

            var count = await db.Events.CountAsync(e => e.CultivationId == id);
            return Results.Ok(CultivationListItem.From(id, cultivation, count));
        })
        .WithName("UpdateCultivation");

        // Aggregated time series for one metric — the chart source (plan §7.2).
        group.MapGet("/{id}/series", async (
            string id, string? metric, string? from, string? to, int? bucketMinutes,
            TimeSeriesQueryService series) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, "metric", metric);
            var fromUtc = ParseTimestamp(from, errors, "from");
            var toUtc = ParseTimestamp(to, errors, "to");
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            var end = toUtc ?? DateTimeOffset.UtcNow;
            var start = fromUtc ?? end.AddHours(-24);
            if (start >= end)
                return ApiResults.BadRequest("INVALID_RANGE", "'from' must be earlier than 'to'");

            var bucket = TimeSpan.FromMinutes(Math.Clamp(bucketMinutes ?? 30, 1, 1440));
            var data = await series.GetSeriesAsync(id, metric!, start, end, bucket);
            return Results.Ok(data);
        })
        .WithName("GetCultivationSeries");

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

            // LatestMoisture must actually be MOISTURE: with a multi-metric
            // probe the newest reading is usually pH or EC. Payload JSON is not
            // queryable by EF+SQLite, so scan the newest readings in memory
            // (same approach as the Safety Guardian).
            var recentReadings = await events
                .Where(e => e.Type == "reading")
                .OrderByDescending(e => e.Id)
                .Take(200)
                .Select(e => new { e.Ts, e.Payload })
                .ToListAsync();

            double? latestMoisture = null;
            string? latestMoistureAt = null;
            foreach (var r in recentReadings)
            {
                try
                {
                    var p = JsonSerializer.Deserialize<JsonElement>(r.Payload);
                    if (p.TryGetProperty("sensor", out var s) && s.GetString() == "soil_moisture"
                        && p.TryGetProperty("value", out var v) && v.TryGetDouble(out var d))
                    {
                        latestMoisture = d;
                        latestMoistureAt = r.Ts;
                        break;
                    }
                }
                catch (JsonException) { /* one malformed payload — keep scanning */ }
            }

            var lastSafety = await events
                .Where(e => e.Type == "safety_event")
                .OrderByDescending(e => e.Id)
                .FirstOrDefaultAsync();

            // Edge events carry "reason"; the server's own Guardian writes
            // "reasons" (an array) — accept both shapes.
            string? lastSafetyReason = null;
            if (lastSafety is not null)
            {
                var p = JsonSerializer.Deserialize<JsonElement>(lastSafety.Payload);
                if (p.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String)
                    lastSafetyReason = r.GetString();
                else if (p.TryGetProperty("reasons", out var rs) && rs.ValueKind == JsonValueKind.Array)
                    lastSafetyReason = string.Join("; ", rs.EnumerateArray()
                        .Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString()));
            }

            var summary = new CultivationSummary(
                id, total, counts, latestMoisture, latestMoistureAt,
                counts.GetValueOrDefault("safety_event", 0), lastSafetyReason);

            return Results.Ok(summary);
        })
        .WithName("GetCultivationSummary");
    }

    /// <summary>Lifecycle-field rules shared by create and update: variety length,
    /// non-negative plant count, and a stage drawn from the canonical set.</summary>
    private static void ValidateLifecycle(
        Dictionary<string, string[]> errors, string? variety, int? plantCount, string? stage)
    {
        ValidationHelpers.AddLength(errors, nameof(Cultivation.Variety), variety, minLength: 0, maxLength: 128);
        if (plantCount is < 0)
            errors[nameof(Cultivation.PlantCount)] = ["PlantCount must be zero or greater"];
        if (!string.IsNullOrWhiteSpace(stage) && !CultivationStages.IsValid(stage))
            errors[nameof(Cultivation.Stage)] =
                [$"Stage must be one of: {string.Join(", ", CultivationStages.All)}"];
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTimeOffset? ParseTimestamp(string? value, Dictionary<string, string[]> errors, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            return parsed;
        errors[field] = [$"{field} must be a valid ISO-8601 datetime"];
        return null;
    }
}

/// <summary>One cultivation as the API reports it (single constructor — dashboard-deserializable).</summary>
public record CultivationListItem(
    string CultivationId,
    string? Name,
    string? Crop,
    string? CropId,
    string? Variety,
    DateTimeOffset? PlantedAtUtc,
    int? PlantCount,
    string? Stage,
    string? GreenhouseId,
    int? RowIndex,
    string? PinnedProfileId,
    int? PinnedProfileVersion,
    int TotalEvents)
{
    public static CultivationListItem From(string id, Cultivation? meta, int totalEvents) => new(
        id, meta?.Name, meta?.Crop, meta?.CropId,
        meta?.Variety, meta?.PlantedAtUtc, meta?.PlantCount, meta?.Stage,
        meta?.GreenhouseId, meta?.RowIndex,
        meta?.PinnedProfileId, meta?.PinnedProfileVersion, totalEvents);
}

public record CreateCultivationRequest(
    string Id, string Name, string Crop, string? GreenhouseId = null, int? RowIndex = null, string? CropId = null,
    string? Variety = null, DateTimeOffset? PlantedAtUtc = null, int? PlantCount = null, string? Stage = null);

public record UpdateCultivationRequest(
    string Name, string Crop, string? GreenhouseId = null, int? RowIndex = null, string? CropId = null,
    string? Variety = null, DateTimeOffset? PlantedAtUtc = null, int? PlantCount = null, string? Stage = null);

public record PinProfileRequest(string ProfileId, int? Version = null);
