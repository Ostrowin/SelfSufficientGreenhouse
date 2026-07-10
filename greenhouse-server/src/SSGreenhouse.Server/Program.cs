using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Serilog;
using SSGreenhouse.Server.Components;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Endpoints;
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

// Skeleton: create the schema on first run. Swap for EF Core migrations before
// this ever runs against a database you care about keeping.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TwinDbContext>();
    db.Database.EnsureCreated();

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
                <link href="https://cdn.jsdelivr.net/npm/swagger-ui-dist@4/swagger-ui.css" rel="stylesheet">
            </head>
            <body>
                <div id="swagger-ui"></div>
                <script src="https://cdn.jsdelivr.net/npm/swagger-ui-dist@4/swagger-ui-bundle.js"></script>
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
