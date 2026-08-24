using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>Harvests — the recorded yield of a cultivation (the Phase-4 ground truth).</summary>
public static class HarvestEndpoints
{
    public static void MapHarvestEndpoints(this IEndpointRouteBuilder app)
    {
        // A cultivation's harvests, newest first.
        app.MapGet("/api/cultivations/{id}/harvests", async (string id, TwinDbContext db) =>
        {
            // SQLite can't ORDER BY a DateTimeOffset column — filter in the DB, sort in memory.
            var harvests = (await db.Harvests
                    .Where(h => h.CultivationId == id)
                    .ToListAsync())
                .OrderByDescending(h => h.HarvestedAtUtc)
                .Select(h => new HarvestSummary(
                    h.Id, h.CultivationId, h.HarvestedAtUtc, h.QuantityKg, h.QuantityCount, h.Quality, h.Notes))
                .ToList();
            return Results.Ok(harvests);
        })
        .WithName("ListHarvests").WithTags("Harvests");

        // Log a harvest.
        app.MapPost("/api/cultivations/{id}/harvests", async (string id, CreateHarvestRequest request, TwinDbContext db) =>
        {
            if (request.QuantityKg is null && request.QuantityCount is null)
                return ApiResults.BadRequest("HARVEST_EMPTY", "Provide at least a weight (kg) or a count.");
            if (request.QuantityKg is < 0 || request.QuantityCount is < 0)
                return ApiResults.BadRequest("HARVEST_NEGATIVE", "Quantities cannot be negative.");

            var harvest = new Harvest
            {
                CultivationId = id,
                HarvestedAtUtc = request.HarvestedAtUtc ?? DateTimeOffset.UtcNow,
                QuantityKg = request.QuantityKg,
                QuantityCount = request.QuantityCount,
                Quality = request.Quality,
                Notes = request.Notes,
            };
            db.Harvests.Add(harvest);
            await db.SaveChangesAsync();

            return Results.Created($"/api/cultivations/{id}/harvests", new HarvestSummary(
                harvest.Id, harvest.CultivationId, harvest.HarvestedAtUtc,
                harvest.QuantityKg, harvest.QuantityCount, harvest.Quality, harvest.Notes));
        })
        .WithName("LogHarvest").WithTags("Harvests");

        // Delete a harvest (fix a mistaken entry).
        app.MapDelete("/api/harvests/{harvestId:int}", async (int harvestId, TwinDbContext db) =>
        {
            var harvest = await db.Harvests.FindAsync(harvestId);
            if (harvest is null)
                return ApiResults.NotFound("HARVEST_NOT_FOUND", $"No harvest {harvestId}");
            db.Harvests.Remove(harvest);
            await db.SaveChangesAsync();
            return Results.NoContent();
        })
        .WithName("DeleteHarvest").WithTags("Harvests");
    }
}

/// <summary>One harvest as the API reports it (single constructor — dashboard-deserializable).</summary>
public record HarvestSummary(
    int Id, string CultivationId, DateTimeOffset HarvestedAtUtc,
    double? QuantityKg, int? QuantityCount, string? Quality, string? Notes);

public record CreateHarvestRequest(
    DateTimeOffset? HarvestedAtUtc = null, double? QuantityKg = null,
    int? QuantityCount = null, string? Quality = null, string? Notes = null);
