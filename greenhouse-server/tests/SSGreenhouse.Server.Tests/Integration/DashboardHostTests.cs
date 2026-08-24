using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SSGreenhouse.Server.Dashboard;
using SSGreenhouse.Server.Tests.Fakes;

namespace SSGreenhouse.Server.Tests.Integration;

/// <summary>
/// Boots the real app in-memory. These assertions cover things that only exist once
/// the whole host is wired up — routing precedence and render modes — which unit tests
/// and `curl`-style HTML checks both miss.
/// </summary>
public class DashboardHostTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public DashboardHostTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Root_serves_the_dashboard()
    {
        var response = await _factory.CreateClient().GetAsync("/");

        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        // A page-agnostic marker: the app shell/brand, so this survives changing
        // which page owns "/" (the landing is the greenhouses list now).
        Assert.Contains("SSGreenhouse", html);
        Assert.Contains("blazor.web", html);
    }

    [Fact]
    public async Task Dashboard_components_are_rendered_interactively()
    {
        // The regression this guards: without @rendermode on <Routes>/<HeadOutlet> the app
        // silently degrades to static SSR — the HTML still looks perfect, but no SignalR
        // circuit starts, so every button, select and auto-refresh is dead.
        var html = await _factory.CreateClient().GetStringAsync("/");

        Assert.Contains("<!--Blazor:", html);
        Assert.Contains("\"type\":\"server\"", html);
    }

    [Fact]
    public async Task Unknown_api_routes_still_answer_as_api_not_as_the_blazor_page()
    {
        // The dashboard owns "/", so its catch-all must not swallow /api/*.
        var response = await _factory.CreateClient().GetAsync("/api/definitely-not-a-route");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Health_endpoint_is_reachable_through_the_real_pipeline()
    {
        var response = await _factory.CreateClient().GetAsync("/health");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal("ok", body!["status"]);
    }

    [Fact]
    public async Task Safety_rules_endpoint_is_mounted()
    {
        var response = await _factory.CreateClient().GetAsync("/api/safety/rules");

        response.EnsureSuccessStatusCode();
        Assert.Contains("application/json", response.Content.Headers.ContentType!.ToString());
    }
}

/// <summary>
/// Hosts the real Program with two things swapped out: a throwaway SQLite file, and a
/// stubbed HttpClient so the co-hosted dashboard's self-calls never touch the network.
/// </summary>
public class DashboardFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ssgh-test-{Guid.NewGuid():N}.db");
    private readonly string _mediaRoot = Path.Combine(Path.GetTempPath(), $"ssgh-media-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Production keeps the Development-only seeder and sensor simulator out of the test.
        builder.UseEnvironment(Environments.Production);
        builder.UseSetting("ConnectionStrings:Twin", $"Data Source={_dbPath}");
        builder.UseSetting("Dashboard:ApiBaseUrl", "http://stub.local");
        builder.UseSetting("Media:Root", _mediaRoot); // throwaway photo store per test run
        builder.UseSetting("Weather:Enabled", "false"); // never touch the network in tests

        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient<GreenhouseApiClient>(c => c.BaseAddress = new Uri("http://stub.local"))
                .ConfigurePrimaryHttpMessageHandler(() => new StubHttpMessageHandler(RouteToCannedJson));
        });
    }

    private static HttpResponseMessage RouteToCannedJson(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        var json = path switch
        {
            "/api/health/status" => ApiJson.SystemHealth,
            var p when p.EndsWith("/summary") => ApiJson.CultivationSummary,
            _ => "[]"
        };

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try { File.Delete(_dbPath); } catch (IOException) { /* best effort */ }
            try { if (Directory.Exists(_mediaRoot)) Directory.Delete(_mediaRoot, recursive: true); }
            catch (IOException) { /* best effort */ }
        }
    }
}
