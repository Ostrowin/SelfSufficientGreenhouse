namespace SSGreenhouse.Server.Domain;

/// <summary>
/// A physical greenhouse (DEC-006). Dimensions are optional metadata for now —
/// nothing automates on them yet; the model and API come before the visual editor.
/// </summary>
public class Greenhouse
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double? WidthM { get; set; }
    public double? LengthM { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// DEC-006: a row IS a cultivation — one crop, one pinned profile, one Twin.
/// This is declared metadata; the append-only event stream in `events` is keyed
/// by the same Id, and its history exists whether or not this row does.
/// </summary>
public class Cultivation
{
    public string Id { get; set; } = "";

    /// <summary>Which greenhouse this row lives in; null until assigned.</summary>
    public string? GreenhouseId { get; set; }

    public string Name { get; set; } = "";

    public string Crop { get; set; } = "";

    /// <summary>Position within the greenhouse (row number); optional for now.</summary>
    public int? RowIndex { get; set; }

    /// <summary>The Crop Profile this cultivation follows (plan gap §7: profile↔cultivation).</summary>
    public string? PinnedProfileId { get; set; }
    public int? PinnedProfileVersion { get; set; }

    // ----- lifecycle (added with the crop-catalog migration) -----

    /// <summary>Catalog crop id (crops.Id). Soft reference — `Crop` (the string) stays for
    /// legacy/free-text; the picker will set both.</summary>
    public string? CropId { get; set; }

    /// <summary>Cultivar/variety, e.g. "Cherry 'Sungold'".</summary>
    public string? Variety { get; set; }

    /// <summary>When this was sown/planted (distinct from CreatedAtUtc = registration time).</summary>
    public DateTimeOffset? PlantedAtUtc { get; set; }

    /// <summary>Number of plants in this row — enables yield-per-plant.</summary>
    public int? PlantCount { get; set; }

    /// <summary>Growth stage — one of <see cref="CultivationStages"/>, or null when not yet set.</summary>
    public string? Stage { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Canonical growth stages for a cultivation, ordered by lifecycle progression.
/// The server validates <see cref="Cultivation.Stage"/> against this set; the UI
/// renders it as a picker. Stored as the raw slug — labels are localized in the resx
/// under "Stage.&lt;slug&gt;".
/// </summary>
public static class CultivationStages
{
    public const string Seedling = "seedling";
    public const string Vegetative = "vegetative";
    public const string Flowering = "flowering";
    public const string Fruiting = "fruiting";
    public const string Harvest = "harvest";

    public static readonly string[] All = [Seedling, Vegetative, Flowering, Fruiting, Harvest];

    public static bool IsValid(string? stage) => stage is not null && Array.IndexOf(All, stage) >= 0;
}
