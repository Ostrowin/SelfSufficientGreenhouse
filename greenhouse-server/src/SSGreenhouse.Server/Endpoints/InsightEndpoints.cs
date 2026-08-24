using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>Read-only yield analytics (Phase-4 Tier-2): conditions → yield per crop.</summary>
public static class InsightEndpoints
{
    public static void MapInsightEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/insights/yield/{crop}", async (string crop, YieldInsightService insights) =>
        {
            var errors = new Dictionary<string, string[]>();
            ValidationHelpers.AddRequired(errors, "crop", crop);
            ValidationHelpers.AddLength(errors, "crop", crop, maxLength: 100);
            if (errors.Count > 0)
                return ApiResults.Validation(errors);

            return Results.Ok(await insights.AnalyzeAsync(crop));
        })
        .WithName("GetYieldInsight").WithTags("Insights");
    }
}
