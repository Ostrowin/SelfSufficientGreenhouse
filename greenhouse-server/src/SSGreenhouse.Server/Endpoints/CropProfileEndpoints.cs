using System.Text.Json;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Endpoints;

/// <summary>
/// HTTP API for Crop Profile management.
/// Supports creating, versioning, and querying cultivation recipes.
/// </summary>
public static class CropProfileEndpoints
{
    public static void MapCropProfileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/profiles").WithTags("Crop Profiles");

        // POST /api/profiles — create new profile
        group.MapPost("/", CreateProfileAsync)
            .WithName("CreateProfile")
            .WithDescription("Create a new crop profile with environmental targets and strategies")
            .WithSummary("Create crop profile")
            .Produces(201, typeof(ProfileSummary), "application/json")
            .Produces(400, typeof(ValidationErrorResponse), "application/json")
            .WithOpenApi();

        // GET /api/profiles/{id} — fetch active profile by ID
        group.MapGet("/{id}", GetActiveProfileAsync)
            .WithName("GetActiveProfile")
            .WithDescription("Fetch the currently active version of a crop profile")
            .WithSummary("Get active profile")
            .Produces(200, typeof(ProfileSummary), "application/json")
            .Produces(404, typeof(ApiError), "application/json")
            .WithOpenApi();

        // GET /api/profiles/{id}/detail — active profile WITH its parsed strategy bands
        group.MapGet("/{id}/detail", GetActiveProfileDetailAsync)
            .WithName("GetActiveProfileDetail")
            .WithDescription("Fetch the active profile with its environmental/irrigation/nutrition/stage targets")
            .WithSummary("Get active profile detail")
            .Produces(200, typeof(ProfileDetail), "application/json")
            .Produces(404, typeof(ApiError), "application/json")
            .WithOpenApi();

        // GET /api/profiles/{id}/versions — fetch all versions (history)
        group.MapGet("/{id}/versions", GetProfileHistoryAsync)
            .WithName("GetProfileHistory")
            .WithDescription("List all historical versions of a crop profile")
            .WithSummary("Get profile version history")
            .Produces(200, typeof(IEnumerable<ProfileSummary>), "application/json")
            .WithOpenApi();

        // GET /api/profiles/{id}/v/{version} — fetch specific version
        group.MapGet("/{id}/v/{version}", GetProfileByVersionAsync)
            .WithName("GetProfileByVersion")
            .WithDescription("Fetch a specific version of a crop profile")
            .WithSummary("Get profile by version")
            .Produces(200, typeof(ProfileSummary), "application/json")
            .Produces(404, typeof(ApiError), "application/json")
            .WithOpenApi();

        // PUT /api/profiles/{id} — update profile (creates new version)
        group.MapPut("/{id}", UpdateProfileAsync)
            .WithName("UpdateProfile")
            .WithDescription("Update a crop profile (creates a new version, keeps history)")
            .WithSummary("Update profile")
            .Produces(200, typeof(ProfileSummary), "application/json")
            .Produces(404, typeof(ApiError), "application/json")
            .Produces(400, typeof(ValidationErrorResponse), "application/json")
            .WithOpenApi();

        // GET /api/profiles/crop/{crop} — list all profiles for a crop
        group.MapGet("/crop/{crop}", ListProfilesByCropAsync)
            .WithName("ListProfilesByCrop")
            .WithDescription("List all active profiles for a specific crop type (e.g., 'tomato', 'lettuce')")
            .WithSummary("List profiles by crop")
            .Produces(200, typeof(IEnumerable<ProfileSummary>), "application/json")
            .WithOpenApi();

        // DELETE /api/profiles/{id} — deactivate profile
        group.MapDelete("/{id}", DeactivateProfileAsync)
            .WithName("DeactivateProfile")
            .WithDescription("Deactivate a crop profile (soft delete; can be reactivated)")
            .WithSummary("Deactivate profile")
            .Produces(200, typeof(ProfileSummary), "application/json")
            .Produces(404, typeof(string), "application/json")
            .WithOpenApi();
    }

    private static async Task<IResult> CreateProfileAsync(
        CreateProfileRequest request,
        CropProfileService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("CropProfileEndpoints");
        try
        {
            var errors = ValidateCreateProfile(request);
            if (errors.Count > 0)
            {
                logger.LogWarning("CreateProfile rejected with validation errors: {@Errors}", errors);
                return ApiResults.Validation(errors);
            }

            var profile = await service.CreateProfileAsync(
                request.Id,
                request.Name,
                request.Crop,
                request.OptimizationGoal,
                request.CreatedBy,
                new CreateProfileStrategyPayload(
                    request.Name,
                    request.OptimizationGoal,
                    request.EnvironmentalTargets,
                    request.IrrigationStrategy,
                    request.NutritionStrategy,
                    request.LightingStrategy,
                    request.GrowthStages,
                    request.Notes));

            logger.LogInformation("Crop profile created: {id} ({name})", request.Id, request.Name);

            return Results.Created($"/api/profiles/{profile.Id}", ProfileSummary.FromDomain(profile));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "CreateProfile failed for {ProfileId}", request.Id);
            return ApiResults.Conflict("PROFILE_CREATE_FAILED", ex.Message);
        }
    }

    private static async Task<IResult> GetActiveProfileAsync(
        string id,
        CropProfileService service)
    {
        var profile = await service.GetActiveProfileAsync(id);
        if (profile is null)
            return ApiResults.NotFound("PROFILE_NOT_FOUND", $"No active profile found for {id}");

        return Results.Ok(ProfileSummary.FromDomain(profile));
    }

    private static async Task<IResult> GetActiveProfileDetailAsync(
        string id,
        CropProfileService service)
    {
        var profile = await service.GetActiveProfileAsync(id);
        if (profile is null)
            return ApiResults.NotFound("PROFILE_NOT_FOUND", $"No active profile found for {id}");

        return Results.Ok(ProfileDetail.FromDomain(profile));
    }

    private static async Task<IResult> GetProfileHistoryAsync(
        string id,
        CropProfileService service)
    {
        var profiles = await service.GetProfileHistoryAsync(id);
        if (!profiles.Any())
            return ApiResults.NotFound("PROFILE_NOT_FOUND", $"No profiles found for {id}");

        var summaries = profiles.Select(p => ProfileSummary.FromDomain(p)).ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> GetProfileByVersionAsync(
        string id,
        int version,
        CropProfileService service)
    {
        var profile = await service.GetProfileByVersionAsync(id, version);
        if (profile is null)
            return ApiResults.NotFound("PROFILE_NOT_FOUND", $"Profile {id} v{version} not found");

        return Results.Ok(ProfileSummary.FromDomain(profile));
    }

    private static async Task<IResult> UpdateProfileAsync(
        string id,
        UpdateProfileRequest request,
        CropProfileService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("CropProfileEndpoints");
        try
        {
            var errors = ValidateUpdateProfile(id, request);
            if (errors.Count > 0)
            {
                logger.LogWarning("UpdateProfile rejected with validation errors for {ProfileId}: {@Errors}", id, errors);
                return ApiResults.Validation(errors);
            }

            var updated = await service.UpdateProfileAsync(
                id,
                request.UpdatedBy,
                new CreateProfileStrategyPayload(
                    request.Name,
                    request.OptimizationGoal,
                    request.EnvironmentalTargets,
                    request.IrrigationStrategy,
                    request.NutritionStrategy,
                    request.LightingStrategy,
                    request.GrowthStages,
                    request.Notes));

            return Results.Ok(ProfileSummary.FromDomain(updated));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "UpdateProfile failed for {ProfileId}", id);
            return ApiResults.NotFound("PROFILE_NOT_FOUND", ex.Message);
        }
    }

    private static async Task<IResult> ListProfilesByCropAsync(
        string crop,
        string? goal,
        CropProfileService service)
    {
        var profiles = await service.ListProfilesByCropAsync(crop, goal);
        var summaries = profiles.Select(p => ProfileSummary.FromDomain(p)).ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> DeactivateProfileAsync(
        string id,
        CropProfileService service,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("CropProfileEndpoints");
        try
        {
            await service.DeactivateProfileAsync(id);
            return Results.Ok(new { message = $"Profile {id} deactivated" });
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "DeactivateProfile failed for {ProfileId}", id);
            return ApiResults.NotFound("PROFILE_NOT_FOUND", ex.Message);
        }
    }

    private static Dictionary<string, string[]> ValidateCreateProfile(CreateProfileRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        ValidationHelpers.AddRequired(errors, nameof(request.Id), request.Id);
        ValidationHelpers.AddLength(errors, nameof(request.Id), request.Id, maxLength: 128);
        ValidationHelpers.AddRequired(errors, nameof(request.Name), request.Name);
        ValidationHelpers.AddLength(errors, nameof(request.Name), request.Name, maxLength: 200);
        ValidationHelpers.AddRequired(errors, nameof(request.Crop), request.Crop);
        ValidationHelpers.AddLength(errors, nameof(request.Crop), request.Crop, maxLength: 100);
        ValidationHelpers.AddRequired(errors, nameof(request.OptimizationGoal), request.OptimizationGoal);
        ValidationHelpers.AddLength(errors, nameof(request.OptimizationGoal), request.OptimizationGoal, maxLength: 100);
        ValidationHelpers.AddRequired(errors, nameof(request.CreatedBy), request.CreatedBy);
        ValidationHelpers.AddLength(errors, nameof(request.CreatedBy), request.CreatedBy, maxLength: 100);
        ValidationHelpers.AddLength(errors, nameof(request.Notes), request.Notes, maxLength: 2000);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateUpdateProfile(string id, UpdateProfileRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        ValidationHelpers.AddRequired(errors, "id", id);
        ValidationHelpers.AddLength(errors, "id", id, maxLength: 128);
        ValidationHelpers.AddRequired(errors, nameof(request.UpdatedBy), request.UpdatedBy);
        ValidationHelpers.AddLength(errors, nameof(request.UpdatedBy), request.UpdatedBy, maxLength: 100);
        ValidationHelpers.AddLength(errors, nameof(request.Name), request.Name, maxLength: 200);
        ValidationHelpers.AddLength(errors, nameof(request.OptimizationGoal), request.OptimizationGoal, maxLength: 100);
        ValidationHelpers.AddLength(errors, nameof(request.Notes), request.Notes, maxLength: 2000);
        return errors;
    }
}

/// <summary>
/// Request DTO for creating a new profile.
/// </summary>
public record CreateProfileRequest(
    string Id,
    string Name,
    string Crop,
    string OptimizationGoal,
    string CreatedBy,
    object? EnvironmentalTargets = null,
    object? IrrigationStrategy = null,
    object? NutritionStrategy = null,
    object? LightingStrategy = null,
    object[]? GrowthStages = null,
    string? Notes = null);

/// <summary>
/// Request DTO for updating an existing profile.
/// </summary>
public record UpdateProfileRequest(
    string UpdatedBy,
    string? Name = null,
    string? OptimizationGoal = null,
    object? EnvironmentalTargets = null,
    object? IrrigationStrategy = null,
    object? NutritionStrategy = null,
    object? LightingStrategy = null,
    object[]? GrowthStages = null,
    string? Notes = null);

/// <summary>
/// Response DTO summarizing a profile.
/// </summary>
public record ProfileSummary(
    string Id,
    string Name,
    string Crop,
    string OptimizationGoal,
    int Version,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    string? UpdatedBy,
    DateTimeOffset? UpdatedAtUtc)
{
    // Factory (not a second constructor) so the record keeps a single constructor
    // and stays unambiguously deserializable by System.Text.Json on the dashboard side.
    public static ProfileSummary FromDomain(SSGreenhouse.Server.Domain.CropProfile p) => new(
        p.Id, p.Name, p.Crop, p.OptimizationGoal, p.Version, p.IsActive,
        p.CreatedAtUtc, p.UpdatedBy, p.UpdatedAtUtc);
}

/// <summary>A profile with its strategy targets parsed for display (single constructor —
/// dashboard-deserializable). The strategy fields are raw JSON, like <c>EventView.Payload</c>.</summary>
public record ProfileDetail(
    string Id,
    string Name,
    string Crop,
    string OptimizationGoal,
    int Version,
    bool IsActive,
    JsonElement EnvironmentalTargets,
    JsonElement IrrigationStrategy,
    JsonElement NutritionStrategy,
    JsonElement GrowthStages,
    string? Notes)
{
    public static ProfileDetail FromDomain(SSGreenhouse.Server.Domain.CropProfile p) => new(
        p.Id, p.Name, p.Crop, p.OptimizationGoal, p.Version, p.IsActive,
        Parse(p.EnvironmentalTargetsJson), Parse(p.IrrigationStrategyJson),
        Parse(p.NutritionStrategyJson), Parse(p.GrowthStagesJson), p.Notes);

    private static JsonElement Parse(string json)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(json); }
        catch (JsonException) { return JsonSerializer.Deserialize<JsonElement>("{}"); }
    }
}
