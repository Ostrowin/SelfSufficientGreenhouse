using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<TwinDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("Twin") ?? "Data Source=twin.db"));

builder.Services.AddOpenApi();

var app = builder.Build();

// Skeleton: create the schema on first run. Swap for EF Core migrations before
// this ever runs against a database you care about keeping.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TwinDbContext>();
    db.Database.EnsureCreated();
}

// OpenAPI document at /openapi/v1.json (wire up Scalar/Swagger UI later).
app.MapOpenApi();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
   .WithTags("Health");

app.MapTelemetryEndpoints();
app.MapCultivationEndpoints();

app.Run();
