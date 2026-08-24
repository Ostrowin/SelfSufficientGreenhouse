using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// Every catalog crop ships a Tier-1 reference profile (seeded at startup in all
/// environments). These prove the seed is present, exposes its target bands, applies
/// crop overrides, and is idempotent (safe to run on every boot).
/// </summary>
public class ReferenceProfileTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public ReferenceProfileTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Every_catalog_crop_is_seeded_once_and_seeding_is_idempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TwinDbContext>();

        var before = await db.CropProfiles.CountAsync(p => p.Id.EndsWith(ReferenceProfileSeeder.IdSuffix));
        await ReferenceProfileSeeder.SeedAsync(db); // run again — must add nothing
        var after = await db.CropProfiles.CountAsync(p => p.Id.EndsWith(ReferenceProfileSeeder.IdSuffix));

        Assert.Equal(before, after);
        Assert.Equal(CropCatalog.All.Length, after);
    }

    [Fact]
    public async Task A_reference_profile_appears_in_its_crops_active_list()
    {
        var list = await _factory.CreateClient().GetFromJsonAsync<JsonElement>("/api/profiles/crop/tomato");

        var ids = list.EnumerateArray().Select(p => p.GetProperty("id").GetString()).ToList();
        Assert.Contains("tomato" + ReferenceProfileSeeder.IdSuffix, ids);
    }

    [Fact]
    public async Task The_detail_endpoint_exposes_every_target_band()
    {
        var detail = await _factory.CreateClient()
            .GetFromJsonAsync<JsonElement>("/api/profiles/tomato-reference-v1/detail");

        var nutrition = detail.GetProperty("nutritionStrategy");
        Assert.True(nutrition.TryGetProperty("phMin", out _));
        Assert.True(nutrition.TryGetProperty("ecMin", out _));

        var irrigation = detail.GetProperty("irrigationStrategy");
        Assert.True(irrigation.TryGetProperty("soilMoistureMin", out _));
        Assert.True(irrigation.TryGetProperty("soilTempMin", out _));

        var env = detail.GetProperty("environmentalTargets");
        Assert.True(env.TryGetProperty("airTempMin", out _));
        Assert.True(env.TryGetProperty("humidityMin", out _));

        Assert.True(detail.GetProperty("growthStages").GetArrayLength() > 0);
    }

    [Fact]
    public async Task A_crop_override_diverges_from_its_category_base()
    {
        var client = _factory.CreateClient();

        // Tomato override raises EC well above the fruiting-vegetable base (2.0).
        var tomato = await client.GetFromJsonAsync<JsonElement>("/api/profiles/tomato-reference-v1/detail");
        Assert.Equal(2.5, tomato.GetProperty("nutritionStrategy").GetProperty("ecMin").GetDouble());

        // Lettuce keeps the leafy-green base (much lower EC).
        var lettuce = await client.GetFromJsonAsync<JsonElement>("/api/profiles/lettuce-reference-v1/detail");
        Assert.Equal(1.8, lettuce.GetProperty("nutritionStrategy").GetProperty("ecMax").GetDouble());
    }
}
