using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;
using SSGreenhouse.Server.Domain;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// Manages Crop Profile lifecycle: CRUD with versioning, immutable snapshots per cultivation.
/// Every profile update creates a new version; old versions are never deleted.
/// This is the "recipe repository" for the platform.
/// </summary>
public class CropProfileService
{
    private readonly TwinDbContext _db;
    private readonly ILogger<CropProfileService> _logger;

    public CropProfileService(TwinDbContext db, ILogger<CropProfileService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Create a new crop profile (version 1).
    /// </summary>
    public async Task<CropProfile> CreateProfileAsync(
        string id,
        string name,
        string crop,
        string optimizationGoal,
        string createdBy,
        CreateProfileStrategyPayload payload)
    {
        var profile = new CropProfile
        {
            Id = id,
            Name = name,
            Crop = crop,
            OptimizationGoal = optimizationGoal,
            Version = 1,
            CreatedBy = createdBy,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            EnvironmentalTargetsJson = JsonSerializer.Serialize(payload.EnvironmentalTargets ?? new { }),
            IrrigationStrategyJson = JsonSerializer.Serialize(payload.IrrigationStrategy ?? new { }),
            NutritionStrategyJson = JsonSerializer.Serialize(payload.NutritionStrategy ?? new { }),
            LightingStrategyJson = JsonSerializer.Serialize(payload.LightingStrategy ?? new { }),
            GrowthStagesJson = JsonSerializer.Serialize(payload.GrowthStages ?? new object[] { }),
            Notes = payload.Notes,
            IsActive = true
        };

        _db.CropProfiles.Add(profile);
        await _db.SaveChangesAsync();

        _logger.LogInformation("Created crop profile {ProfileId} v{Version} for crop {Crop} by {CreatedBy}",
            id, profile.Version, crop, createdBy);

        return profile;
    }

    /// <summary>
    /// Update an existing profile, creating a new version.
    /// Old version remains in database (immutable); new one is marked active.
    /// Returns the new version.
    /// </summary>
    public async Task<CropProfile> UpdateProfileAsync(
        string id,
        string updatedBy,
        CreateProfileStrategyPayload payload)
    {
        var latest = await _db.CropProfiles
            .Where(p => p.Id == id)
            .OrderByDescending(p => p.Version)
            .FirstOrDefaultAsync();

        if (latest is null)
            throw new InvalidOperationException($"Profile {id} not found");

        // Mark old version as replaced
        latest.IsActive = false;
        latest.ReplacedByProfileId = id; // Link to its successor

        // Create new version
        var newVersion = new CropProfile
        {
            Id = id,
            Name = payload.Name ?? latest.Name,
            Crop = latest.Crop, // Crop is immutable
            OptimizationGoal = payload.OptimizationGoal ?? latest.OptimizationGoal,
            Version = latest.Version + 1,
            CreatedBy = latest.CreatedBy, // Track original creator
            CreatedAtUtc = latest.CreatedAtUtc,
            UpdatedBy = updatedBy,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            EnvironmentalTargetsJson = JsonSerializer.Serialize(payload.EnvironmentalTargets ?? JsonSerializer.Deserialize<object>(latest.EnvironmentalTargetsJson)),
            IrrigationStrategyJson = JsonSerializer.Serialize(payload.IrrigationStrategy ?? JsonSerializer.Deserialize<object>(latest.IrrigationStrategyJson)),
            NutritionStrategyJson = JsonSerializer.Serialize(payload.NutritionStrategy ?? JsonSerializer.Deserialize<object>(latest.NutritionStrategyJson)),
            LightingStrategyJson = JsonSerializer.Serialize(payload.LightingStrategy ?? JsonSerializer.Deserialize<object>(latest.LightingStrategyJson)),
            GrowthStagesJson = JsonSerializer.Serialize(payload.GrowthStages ?? JsonSerializer.Deserialize<object>(latest.GrowthStagesJson)),
            Notes = payload.Notes ?? latest.Notes,
            IsActive = true
        };

        _db.CropProfiles.Update(latest);
        _db.CropProfiles.Add(newVersion);
        await _db.SaveChangesAsync();

        _logger.LogInformation("Updated crop profile {ProfileId} from v{OldVersion} to v{NewVersion} by {UpdatedBy}",
            id, latest.Version, newVersion.Version, updatedBy);

        return newVersion;
    }

    /// <summary>
    /// Get the active (latest) version of a profile.
    /// </summary>
    public async Task<CropProfile?> GetActiveProfileAsync(string profileId)
    {
        return await _db.CropProfiles
            .Where(p => p.Id == profileId && p.IsActive)
            .OrderByDescending(p => p.Version)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Get a specific version of a profile.
    /// </summary>
    public async Task<CropProfile?> GetProfileByVersionAsync(string profileId, int version)
    {
        return await _db.CropProfiles
            .FirstOrDefaultAsync(p => p.Id == profileId && p.Version == version);
    }

    /// <summary>
    /// Get all versions of a profile (history).
    /// </summary>
    public async Task<List<CropProfile>> GetProfileHistoryAsync(string profileId)
    {
        return await _db.CropProfiles
            .Where(p => p.Id == profileId)
            .OrderByDescending(p => p.Version)
            .ToListAsync();
    }

    /// <summary>
    /// List all profiles for a given crop and optimization goal.
    /// Useful for UI: "show me all tomato profiles optimized for yield".
    /// </summary>
    public async Task<List<CropProfile>> ListProfilesByCropAsync(string crop, string? optimizationGoal = null)
    {
        var query = _db.CropProfiles
            .Where(p => p.Crop == crop && p.IsActive);

        if (!string.IsNullOrWhiteSpace(optimizationGoal))
            query = query.Where(p => p.OptimizationGoal == optimizationGoal);

        // SQLite can't ORDER BY a DateTimeOffset column — sort client-side after materializing.
        var profiles = await query.ToListAsync();
        return profiles
            .OrderByDescending(p => p.UpdatedAtUtc ?? p.CreatedAtUtc)
            .ToList();
    }

    /// <summary>
    /// Validate a profile: check that all JSON fields are valid.
    /// </summary>
    public bool ValidateProfile(CropProfile profile)
    {
        try
        {
            _ = JsonSerializer.Deserialize<object>(profile.EnvironmentalTargetsJson);
            _ = JsonSerializer.Deserialize<object>(profile.IrrigationStrategyJson);
            _ = JsonSerializer.Deserialize<object>(profile.NutritionStrategyJson);
            _ = JsonSerializer.Deserialize<object>(profile.LightingStrategyJson);
            _ = JsonSerializer.Deserialize<object[]>(profile.GrowthStagesJson);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Deactivate a profile (without deleting). Useful for archiving.
    /// </summary>
    public async Task DeactivateProfileAsync(string profileId)
    {
        var profiles = await _db.CropProfiles
            .Where(p => p.Id == profileId)
            .ToListAsync();

        if (profiles.Count == 0)
            throw new InvalidOperationException($"Profile {profileId} not found");

        foreach (var p in profiles)
            p.IsActive = false;

        await _db.SaveChangesAsync();
        _logger.LogInformation("Deactivated profile {ProfileId}", profileId);
    }
}

/// <summary>
/// DTO for profile creation/update payload.
/// </summary>
public record CreateProfileStrategyPayload(
    string? Name = null,
    string? OptimizationGoal = null,
    object? EnvironmentalTargets = null,
    object? IrrigationStrategy = null,
    object? NutritionStrategy = null,
    object? LightingStrategy = null,
    object[]? GrowthStages = null,
    string? Notes = null);
