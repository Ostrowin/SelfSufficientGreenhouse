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

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
