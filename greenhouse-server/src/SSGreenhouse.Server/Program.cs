using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using Serilog;
using SSGreenhouse.Server.Components;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Endpoints;
using SSGreenhouse.Server.Localization;
using SSGreenhouse.Server.Services;

var builder = WebApplication.CreateBuilder(args);

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .CreateLogger();

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

builder.Services.AddDbContext<TwinDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("Twin") ?? "Data Source=twin.db"));

// Register services
builder.Services.AddScoped<CropProfileService>();
builder.Services.AddScoped<SensorRegistryService>();
builder.Services.AddScoped<SafetyGuardianService>();
builder.Services.AddScoped<TimeSeriesQueryService>();
builder.Services.AddScoped<TelemetryIngestService>();
builder.Services.AddScoped<YieldInsightService>();

// Photo storage lives on the local filesystem (offline-friendly). Singleton: it holds
// only the resolved media-root path and is stateless per request.
builder.Services.AddSingleton<MediaStorageService>();

// Outdoor weather (Open-Meteo). Singleton so its cache survives across requests; it
// pulls short-lived HttpClients from the factory rather than holding one.
builder.Services.AddHttpClient("open-meteo", c =>
{
    c.BaseAddress = new Uri("https://api.open-meteo.com");
    c.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddSingleton<WeatherService>();

// MQTT ingest: second adapter over the same TelemetryIngestService path.
// No-op unless Mqtt:Enabled=true (needs a broker, e.g. local Mosquitto).
builder.Services.AddHostedService<MqttIngestService>();

// Register background services (Development only)
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<SensorSimulator>();
}

// Remove SwaggerGen, use .NET 10's built-in Scalar
builder.Services.AddOpenApi();

// Blazor dashboard (co-hosted, same-origin) — User Interaction Layer.
// Interactive Server render mode; SignalR gives live UI without extra push infra.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// PL/EN localization. Neutral resources are Polish; English is a satellite (.en.resx).
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");

// Typed read-only API client for the dashboard. When co-hosted (the default) it must
// call the server's OWN address whatever port Kestrel bound — hardcoding a port breaks
// the dashboard under `dotnet run`/VS/prod when the port differs. So: use an explicit
// Dashboard:ApiBaseUrl if configured (separate-host scenario), otherwise resolve the
// live listening address at first use. See web-dashboard-plan.md §W0.
builder.Services.AddHttpClient<SSGreenhouse.Server.Dashboard.GreenhouseApiClient>((sp, client) =>
{
    var configured = builder.Configuration["Dashboard:ApiBaseUrl"];
    client.BaseAddress = !string.IsNullOrWhiteSpace(configured)
        ? new Uri(configured)
        : new Uri(ResolveSelfBaseUrl(sp));
    client.Timeout = TimeSpan.FromSeconds(5);
});

var app = builder.Build();

// Culture must be resolved before anything renders. Cookie first (the switcher writes it),
// then the browser's Accept-Language, then Polish.
var supportedCultures = SupportedCultures.All;
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(SupportedCultures.Default),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures,
});

app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("RemoteIpAddress", httpContext.Connection.RemoteIpAddress?.ToString());
        diagnosticContext.Set("UserAgent", httpContext.Request.Headers.UserAgent.ToString());
        diagnosticContext.Set("TraceId", httpContext.TraceIdentifier);
    };
});

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GlobalExceptionHandler");
        var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        if (exception is not null)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await ApiResults.InternalServerError(context.TraceIdentifier).ExecuteAsync(context);
    });
});

// Apply EF Core migrations on startup — the schema (and the crop-catalog seed) is
// created or upgraded in place. Adding a table/column no longer wipes the database.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TwinDbContext>();
    db.Database.Migrate();

    // Reference crop profiles (Tier-1 prior) ship in every environment — idempotent.
    await ReferenceProfileSeeder.SeedAsync(db);

    // Seed test data in Development
    if (app.Environment.IsDevelopment())
    {
        await SeedData.SeedAsync(db);
    }
}

// OpenAPI document at /openapi/v1.json
app.MapOpenApi();

// Serve Swagger UI HTML at /swagger (root "/" is owned by the Blazor dashboard).
if (app.Environment.IsDevelopment())
{
    app.MapGet("/swagger", () =>
    {
        return Results.Content("""
            <!DOCTYPE html>
            <html>
            <head>
                <title>SSGreenhouse API</title>
                <meta charset="utf-8"/>
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <link href="https://cdn.jsdelivr.net/npm/swagger-ui-dist@5/swagger-ui.css" rel="stylesheet">
            </head>
            <body>
                <div id="swagger-ui"></div>
                <!-- v5+ supports OpenAPI 3.1, which .NET 10's built-in generator emits (3.1.1). -->
                <script src="https://cdn.jsdelivr.net/npm/swagger-ui-dist@5/swagger-ui-bundle.js"></script>
                <script>
                    const ui = SwaggerUIBundle({
                        url: '/openapi/v1.json',
                        dom_id: '#swagger-ui',
                        presets: [SwaggerUIBundle.presets.apis, SwaggerUIBundle.SwaggerUIStandalonePreset],
                        layout: "BaseLayout"
                    });
                </script>
            </body>
            </html>
            """, "text/html");
    });
}

// Language switcher target. Must be a plain endpoint, not an interactive component:
// writing the culture cookie needs an HttpContext, which a SignalR circuit does not have.
app.MapGet("/culture/set", (string culture, string redirectUri, HttpContext http) =>
{
    if (!SupportedCultures.IsSupported(culture))
        return Results.BadRequest();

    http.Response.Cookies.Append(
        CookieRequestCultureProvider.DefaultCookieName,
        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
        new CookieOptions { Path = "/", IsEssential = true, MaxAge = TimeSpan.FromDays(365) });

    // LocalRedirect refuses absolute URLs — no open-redirect via ?redirectUri=.
    return Results.LocalRedirect(string.IsNullOrWhiteSpace(redirectUri) ? "/" : redirectUri);
})
.WithName("SetCulture")
.ExcludeFromDescription();

// Health check endpoint
app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
   .WithName("Health Check")
   .WithDescription("Quick health check endpoint")
   .WithTags("Health")
   .Produces(200);

// Antiforgery is required by Blazor's interactive components.
app.UseAntiforgery();

// Mount all endpoint groups
app.MapTelemetryEndpoints();
app.MapCropProfileEndpoints();
app.MapSensorEndpoints();
app.MapHealthEndpoints();
app.MapCultivationEndpoints();
app.MapGreenhouseEndpoints();
app.MapCropEndpoints();
app.MapHarvestEndpoints();
app.MapObservationEndpoints();
app.MapImageEndpoints();
app.MapWeatherEndpoints();
app.MapInsightEndpoints();
app.MapSafetyEndpoints();

// Blazor dashboard (static assets + interactive Server components). Owns "/".
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

// Resolve the server's own base URL from the live listening addresses, so the co-hosted
// dashboard's HttpClient calls itself on whatever port Kestrel actually bound.
static string ResolveSelfBaseUrl(IServiceProvider sp)
{
    var addresses = sp.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;

    // Prefer an http address (avoids dev-cert hassle on self-calls); else take whatever is bound.
    var address = addresses?.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                  ?? addresses?.FirstOrDefault()
                  ?? "http://localhost:5000";

    // Wildcard binds aren't dialable — point self-calls at loopback.
    return address
        .Replace("://0.0.0.0", "://localhost")
        .Replace("://[::]", "://localhost")
        .Replace("://*", "://localhost");
}

/// <summary>Exposed so integration tests can boot the real app via WebApplicationFactory.</summary>
public partial class Program;
