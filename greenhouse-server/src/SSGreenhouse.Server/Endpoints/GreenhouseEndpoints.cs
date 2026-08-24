using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Greenhouses (DEC-006, step 1: model + API before any visual editor).
/// A greenhouse holds rows; a row IS a cultivation — cultivation metadata
/// itself lives under /api/cultivations.
/// </summary>
public static class GreenhouseEndpoints
{
    public static void MapGreenhouseEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/greenhouses").WithTags("Greenhouses");

        group.MapPost("/", async (CreateGreenhouseRequest request, TwinDbContext db) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, nameof(request.Id), request.Id);
            ValidationHelpers.AddLength(errors, nameof(request.Id), request.Id, maxLength: 128);
            ValidationHelpers.AddRequired(errors, nameof(request.Name), request.Name);
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            if (await db.Greenhouses.FindAsync(request.Id) is not null)
                return ApiResults.Conflict("GREENHOUSE_EXISTS", $"Greenhouse '{request.Id}' already exists");

            var greenhouse = new Greenhouse
            {
                Id = request.Id,
                Name = request.Name,
                WidthM = request.WidthM,
                LengthM = request.LengthM,
                Notes = request.Notes,
            };
            db.Greenhouses.Add(greenhouse);
            await db.SaveChangesAsync();

            return Results.Created($"/api/greenhouses/{greenhouse.Id}",
                GreenhouseSummary.FromDomain(greenhouse, cultivations: 0));
        })
        .WithName("CreateGreenhouse");

        group.MapGet("/", async (TwinDbContext db) =>
        {
            var greenhouses = await db.Greenhouses.ToListAsync();
            var counts = await db.Cultivations
                .Where(c => c.GreenhouseId != null)
                .GroupBy(c => c.GreenhouseId!)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count);

            var list = greenhouses
                .OrderBy(g => g.Id)
                .Select(g => GreenhouseSummary.FromDomain(g, counts.GetValueOrDefault(g.Id, 0)))
                .ToList();
            return Results.Ok(list);
        })
        .WithName("ListGreenhouses");

        group.MapGet("/{id}", async (string id, TwinDbContext db) =>
        {
            var greenhouse = await db.Greenhouses.FindAsync(id);
            if (greenhouse is null)
                return ApiResults.NotFound("GREENHOUSE_NOT_FOUND", $"No greenhouse '{id}'");

            var rows = await db.Cultivations
                .Where(c => c.GreenhouseId == id)
                .OrderBy(c => c.RowIndex)
                .ToListAsync();

            var detail = new GreenhouseDetail(
                GreenhouseSummary.FromDomain(greenhouse, rows.Count),
                rows.Select(c => CultivationListItem.From(c.Id, c, totalEvents: 0)).ToList());
            return Results.Ok(detail);
        })
        .WithName("GetGreenhouse");

        // Delete a greenhouse; detach its rows/climate first so no cultivation
        // points at a gone greenhouse (the cultivations + their history stay).
        group.MapDelete("/{id}", async (string id, TwinDbContext db) =>
        {
            var greenhouse = await db.Greenhouses.FindAsync(id);
            if (greenhouse is null)
                return ApiResults.NotFound("GREENHOUSE_NOT_FOUND", $"No greenhouse '{id}'");

            var rows = await db.Cultivations.Where(c => c.GreenhouseId == id).ToListAsync();
            foreach (var c in rows) { c.GreenhouseId = null; c.RowIndex = null; }
            db.Greenhouses.Remove(greenhouse);
            await db.SaveChangesAsync();
            return Results.NoContent();
        })
        .WithName("DeleteGreenhouse");
    }
}

public record CreateGreenhouseRequest(
    string Id, string Name, double? WidthM = null, double? LengthM = null, string? Notes = null);

/// <summary>One greenhouse (single constructor — dashboard-deserializable).</summary>
public record GreenhouseSummary(
    string Id, string Name, double? WidthM, double? LengthM, string? Notes, int Cultivations)
{
    public static GreenhouseSummary FromDomain(Greenhouse g, int cultivations) => new(
        g.Id, g.Name, g.WidthM, g.LengthM, g.Notes, cultivations);
}

/// <summary>A greenhouse with its rows. Row event counts are not loaded here —
/// use GET /api/cultivations for the merged event view.</summary>
public record GreenhouseDetail(GreenhouseSummary Greenhouse, List<CultivationListItem> Rows);
