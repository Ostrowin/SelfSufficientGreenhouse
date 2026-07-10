using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// Read side of the Safety Guardian's rule set — lets the dashboard show which hard
/// constraints are currently enforced (plan §W5). The rules themselves live in the
/// edge/Guardian; this is metadata for explanation, not an enforcement path.
/// </summary>
public static class SafetyEndpoints
{
    // Display order: most dangerous first.
    private static readonly Dictionary<string, int> SeverityRank = new()
    {
        ["critical"] = 0, ["high"] = 1, ["medium"] = 2, ["low"] = 3
    };

    public static void MapSafetyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/safety").WithTags("Safety");

        // GET /api/safety/rules — list active safety rules (optionally all)
        group.MapGet("/rules", ListRulesAsync)
            .WithName("ListSafetyRules")
            .WithDescription("List safety rules enforced by the Guardian (active by default; ?includeInactive=true for all)")
            .WithSummary("List safety rules")
            .Produces(200, typeof(IEnumerable<SafetyRuleSummary>), "application/json")
            .WithOpenApi();
    }

    private static async Task<IResult> ListRulesAsync(bool? includeInactive, TwinDbContext db)
    {
        var query = db.SafetyRules.AsQueryable();
        if (includeInactive != true)
            query = query.Where(r => r.IsActive);

        // Order client-side: by severity then name (avoids SQLite DateTimeOffset ORDER BY).
        var rules = await query.ToListAsync();
        var summaries = rules
            .OrderBy(r => SeverityRank.GetValueOrDefault(r.Severity, 99))
            .ThenBy(r => r.Name)
            .Select(SafetyRuleSummary.FromDomain)
            .ToList();

        return Results.Ok(summaries);
    }
}

/// <summary>Response DTO summarizing a safety rule (single constructor — dashboard-deserializable).</summary>
public record SafetyRuleSummary(
    string RuleId,
    string Name,
    string RuleType,
    string Domain,
    string Description,
    string ViolationAction,
    string Severity,
    bool IsActive)
{
    public static SafetyRuleSummary FromDomain(SSGreenhouse.Server.Domain.SafetyRule r) => new(
        r.RuleId, r.Name, r.RuleType, r.Domain, r.Description,
        r.ViolationAction, r.Severity, r.IsActive);
}
