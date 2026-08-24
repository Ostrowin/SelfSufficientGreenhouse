using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SSGreenhouse.Server.Endpoints;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// The grow-diary endpoints: an observation must travel POST body → observations table →
/// GET response, with the free-form note tucked inside the Details JSON. Runs against the
/// real host (same as <see cref="SchemaContractTests"/>).
/// </summary>
public class ObservationEndpointTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public ObservationEndpointTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Logging_an_observation_round_trips_type_note_and_health()
    {
        var client = _factory.CreateClient();
        var at = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        var post = await client.PostAsJsonAsync("/api/cultivations/obs-1/observations", new
        {
            type = "watering", atUtc = at, note = "watered 2 L", healthRating = 4,
        });
        post.EnsureSuccessStatusCode();

        var list = await client.GetFromJsonAsync<List<ObservationSummary>>("/api/cultivations/obs-1/observations");
        var item = Assert.Single(list!);
        Assert.Equal("watering", item.Type);
        Assert.Equal(at, item.AtUtc);
        Assert.Equal(4, item.HealthRating);
        Assert.Equal("watered 2 L", item.Details.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Observations_come_back_newest_first()
    {
        var client = _factory.CreateClient();
        await client.PostAsJsonAsync("/api/cultivations/obs-order/observations", new
        {
            type = "note", atUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), note = "older",
        });
        await client.PostAsJsonAsync("/api/cultivations/obs-order/observations", new
        {
            type = "note", atUtc = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), note = "newer",
        });

        var list = await client.GetFromJsonAsync<List<ObservationSummary>>("/api/cultivations/obs-order/observations");
        Assert.Equal(2, list!.Count);
        Assert.Equal("newer", list[0].Details.GetProperty("note").GetString());
        Assert.Equal("older", list[1].Details.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Deleting_an_observation_removes_it()
    {
        var client = _factory.CreateClient();
        var post = await client.PostAsJsonAsync("/api/cultivations/obs-del/observations", new { type = "pruning" });
        var created = await post.Content.ReadFromJsonAsync<ObservationSummary>();

        var delete = await client.DeleteAsync($"/api/observations/{created!.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var list = await client.GetFromJsonAsync<List<ObservationSummary>>("/api/cultivations/obs-del/observations");
        Assert.Empty(list!);
    }

    [Fact]
    public async Task An_empty_note_stores_an_empty_details_object()
    {
        var client = _factory.CreateClient();
        (await client.PostAsJsonAsync("/api/cultivations/obs-nonote/observations", new { type = "pest" }))
            .EnsureSuccessStatusCode();

        var list = await client.GetFromJsonAsync<List<ObservationSummary>>("/api/cultivations/obs-nonote/observations");
        var item = Assert.Single(list!);
        Assert.Equal(JsonValueKind.Object, item.Details.ValueKind);
        Assert.False(item.Details.TryGetProperty("note", out _));
    }

    [Fact]
    public async Task An_unknown_type_is_rejected()
    {
        var response = await _factory.CreateClient()
            .PostAsJsonAsync("/api/cultivations/obs-bad/observations", new { type = "dancing" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_health_rating_out_of_range_is_rejected()
    {
        var response = await _factory.CreateClient()
            .PostAsJsonAsync("/api/cultivations/obs-badhealth/observations", new { type = "note", healthRating = 9 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
