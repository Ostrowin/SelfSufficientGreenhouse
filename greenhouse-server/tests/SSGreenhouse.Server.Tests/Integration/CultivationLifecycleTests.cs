using System.Net;
using System.Net.Http.Json;
using SSGreenhouse.Server.Endpoints;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// The row-lifecycle fields (variety, planting date, plant count, stage) must travel
/// the whole way — POST/PUT body → cultivations table → GET response — or the form
/// silently drops them. These run against the real endpoints (same host as
/// <see cref="SchemaContractTests"/>), so a broken DTO or handler fails here.
/// </summary>
public class CultivationLifecycleTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public CultivationLifecycleTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Create_round_trips_every_lifecycle_field()
    {
        var client = _factory.CreateClient();
        var planted = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

        var post = await client.PostAsJsonAsync("/api/cultivations", new
        {
            id = "life-create",
            name = "Tomato row",
            crop = "tomato",
            variety = "Cherry 'Sungold'",
            plantedAtUtc = planted,
            plantCount = 12,
            stage = "vegetative",
        });
        post.EnsureSuccessStatusCode();

        var item = await client.GetFromJsonAsync<CultivationListItem>("/api/cultivations/life-create");
        Assert.NotNull(item);
        Assert.Equal("Cherry 'Sungold'", item!.Variety);
        Assert.Equal(planted, item.PlantedAtUtc);
        Assert.Equal(12, item.PlantCount);
        Assert.Equal("vegetative", item.Stage);
    }

    [Fact]
    public async Task Update_persists_lifecycle_changes()
    {
        var client = _factory.CreateClient();
        (await client.PostAsJsonAsync("/api/cultivations", new
        {
            id = "life-update", name = "Row", crop = "tomato",
        })).EnsureSuccessStatusCode();

        var planted = new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);
        var put = await client.PutAsJsonAsync("/api/cultivations/life-update", new
        {
            name = "Row", crop = "tomato",
            variety = "Beefsteak", plantedAtUtc = planted, plantCount = 6, stage = "flowering",
        });
        put.EnsureSuccessStatusCode();

        var item = await client.GetFromJsonAsync<CultivationListItem>("/api/cultivations/life-update");
        Assert.Equal("Beefsteak", item!.Variety);
        Assert.Equal(planted, item.PlantedAtUtc);
        Assert.Equal(6, item.PlantCount);
        Assert.Equal("flowering", item.Stage);
    }

    [Fact]
    public async Task Unassigning_a_greenhouse_keeps_the_lifecycle_intact()
    {
        // The dashboard's "Remove" path PUTs GreenhouseId=null while carrying the
        // lifecycle through; the server must not wipe it just because placement changed.
        var client = _factory.CreateClient();
        (await client.PostAsJsonAsync("/api/cultivations", new
        {
            id = "life-unassign", name = "Row", crop = "tomato",
            variety = "Marmande", plantCount = 4, stage = "fruiting",
        })).EnsureSuccessStatusCode();

        var put = await client.PutAsJsonAsync("/api/cultivations/life-unassign", new
        {
            name = "Row", crop = "tomato", greenhouseId = (string?)null, rowIndex = (int?)null,
            variety = "Marmande", plantCount = 4, stage = "fruiting",
        });
        put.EnsureSuccessStatusCode();

        var item = await client.GetFromJsonAsync<CultivationListItem>("/api/cultivations/life-unassign");
        Assert.Equal("Marmande", item!.Variety);
        Assert.Equal(4, item.PlantCount);
        Assert.Equal("fruiting", item.Stage);
    }

    [Fact]
    public async Task An_unknown_stage_is_rejected()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/cultivations", new
        {
            id = "life-badstage", name = "Row", crop = "tomato", stage = "banana",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_negative_plant_count_is_rejected()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/cultivations", new
        {
            id = "life-badcount", name = "Row", crop = "tomato", plantCount = -3,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
