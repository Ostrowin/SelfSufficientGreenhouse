using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>The crop catalog — read-only reference data behind the crop picker.</summary>
public static class CropEndpoints
{
    public static void MapCropEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/crops", async (TwinDbContext db) =>
        {
            var crops = await db.Crops
                .OrderBy(c => c.Category).ThenBy(c => c.Name)
                .Select(c => new CropSummary(c.Id, c.Name, c.Category, c.DaysToMaturity))
                .ToListAsync();
            return Results.Ok(crops);
        })
        .WithName("ListCrops")
        .WithTags("Crops");
    }
}

/// <summary>One catalog crop (single constructor — dashboard-deserializable).</summary>
public record CropSummary(string Id, string Name, string Category, int? DaysToMaturity);
