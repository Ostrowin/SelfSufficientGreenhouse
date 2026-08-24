using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Data;

/// <summary>
/// Seeds one reference Crop Profile per catalog crop — the Tier-1 "expert prior" that
/// drives control from day one and anchors the yield analysis. Idempotent and safe in
/// production: it only inserts profiles that don't exist yet, so it never clobbers a
/// grower's edits (those live as higher versions the seeder leaves alone).
/// </summary>
public static class ReferenceProfileSeeder
{
    /// <summary>Suffix that marks a system-seeded reference profile: "{crop}-reference-v1".</summary>
    public const string IdSuffix = "-reference-v1";

    public static async Task SeedAsync(TwinDbContext db)
    {
        var existingIds = (await db.CropProfiles.Select(p => p.Id).ToListAsync()).ToHashSet();

        var toAdd = CropCatalog.All
            .Select(BuildProfile)
            .Where(p => !existingIds.Contains(p.Id))
            .ToList();

        if (toAdd.Count == 0)
            return;

        db.CropProfiles.AddRange(toAdd);
        await db.SaveChangesAsync();
    }

    private static CropProfile BuildProfile(Crop crop)
    {
        var a = ReferenceAgronomy.For(crop.Id, crop.Category);
        return new CropProfile
        {
            Id = crop.Id + IdSuffix,
            Name = $"{crop.Name} — Reference",
            Crop = crop.Id,
            OptimizationGoal = "yield",
            Version = 1,
            CreatedBy = "system",
            IsActive = true,
            Notes = "Reference agronomic ranges (general horticultural norms). Tune to your setup — "
                  + "edits create a new version and never overwrite this baseline.",
            EnvironmentalTargetsJson = Json(new
            {
                airTempMin = a.AirTempDay.Min,
                airTempMax = a.AirTempDay.Max,
                airTempNightMin = a.AirTempNight.Min,
                airTempNightMax = a.AirTempNight.Max,
                humidityMin = a.Humidity.Min,
                humidityMax = a.Humidity.Max,
            }),
            IrrigationStrategyJson = Json(new
            {
                soilMoistureMin = a.SoilMoisture.Min,
                soilMoistureMax = a.SoilMoisture.Max,
                soilTempMin = a.SoilTemp.Min,
                soilTempMax = a.SoilTemp.Max,
            }),
            NutritionStrategyJson = Json(new
            {
                phMin = a.Ph.Min,
                phMax = a.Ph.Max,
                ecMin = a.Ec.Min,
                ecMax = a.Ec.Max,
                ecUnit = "mS/cm",
            }),
            GrowthStagesJson = Json(a.Stages
                .Select(s => new { stage = s.Stage, n = s.N, p = s.P, k = s.K })
                .ToArray()),
        };
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
