namespace SSGreenhouse.Server.Domain;

/// <summary>
/// A plant the user can grow — the catalog behind the crop picker. Static reference
/// data, seeded via migration (HasData). Extend it by adding rows in a new migration,
/// never by wiping the database. English-only for now; a NamePl column is a future
/// migration (exactly the flexibility migrations buy us).
/// </summary>
public class Crop
{
    /// <summary>Slug id, e.g. "tomato".</summary>
    public string Id { get; set; } = "";

    /// <summary>English display name, e.g. "Tomato".</summary>
    public string Name { get; set; } = "";

    /// <summary>fruiting-vegetable | leafy-green | brassica | herb | root-vegetable | legume | fruit | edible-flower | microgreen</summary>
    public string Category { get; set; } = "";

    /// <summary>Typical days from planting to first harvest (rough guide for the UI).</summary>
    public int? DaysToMaturity { get; set; }
}

/// <summary>One recorded harvest from a cultivation — the yield ground truth that
/// makes Phase-4 learning possible (correlate conditions/interventions -> outcome).</summary>
public class Harvest
{
    public int Id { get; set; }
    public string CultivationId { get; set; } = "";
    public DateTimeOffset HarvestedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public double? QuantityKg { get; set; }
    public int? QuantityCount { get; set; }
    /// <summary>Free-form quality grade/rating, e.g. "A", "market", "3/5".</summary>
    public string? Quality { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A timestamped photo of a cultivation, kept for visual/AI analysis later
/// (growth tracking, disease/pest spotting). Stores a path/URL, not the bytes.</summary>
public class CultivationImage
{
    public int Id { get; set; }
    public string CultivationId { get; set; } = "";
    public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>File path or URL to the image.</summary>
    public string Path { get; set; } = "";
    public string? Stage { get; set; }
    public string? Note { get; set; }
}

/// <summary>A grower intervention or observation — closes the "what did I do -> what
/// happened" loop. DetailsJson carries type-specific fields (amount, product, pest, …).</summary>
public class Observation
{
    public int Id { get; set; }
    public string CultivationId { get; set; } = "";
    public DateTimeOffset AtUtc { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>One of <see cref="ObservationTypes"/>.</summary>
    public string Type { get; set; } = ObservationTypes.Note;
    public string DetailsJson { get; set; } = "{}";
    /// <summary>Optional overall plant-health rating, 1 (poor) – 5 (excellent).</summary>
    public int? HealthRating { get; set; }
}

/// <summary>
/// Canonical observation/intervention types. The server validates
/// <see cref="Observation.Type"/> against this set; the UI renders it as a picker.
/// Stored as the raw slug — labels are localized in the resx under "ObsType.&lt;slug&gt;".
/// </summary>
public static class ObservationTypes
{
    public const string Fertilization = "fertilization";
    public const string Watering = "watering";
    public const string Pest = "pest";
    public const string Disease = "disease";
    public const string Pruning = "pruning";
    public const string Transplant = "transplant";
    public const string Loss = "loss";
    public const string Note = "note";

    public static readonly string[] All =
        [Fertilization, Watering, Pest, Disease, Pruning, Transplant, Loss, Note];

    public static bool IsValid(string? type) => type is not null && Array.IndexOf(All, type) >= 0;
}

/// <summary>The seed catalog of greenhouse-growable crops (extend freely — a migration,
/// not a wipe). Kept here so the DbContext's OnModelCreating stays readable.</summary>
public static class CropCatalog
{
    private static Crop C(string id, string name, string category, int? days) =>
        new() { Id = id, Name = name, Category = category, DaysToMaturity = days };

    public static readonly Crop[] All =
    [
        // Fruiting vegetables
        C("tomato", "Tomato", "fruiting-vegetable", 65),
        C("cucumber", "Cucumber", "fruiting-vegetable", 55),
        C("bell-pepper", "Bell pepper", "fruiting-vegetable", 70),
        C("chili-pepper", "Chili pepper", "fruiting-vegetable", 75),
        C("eggplant", "Eggplant", "fruiting-vegetable", 75),
        C("zucchini", "Zucchini", "fruiting-vegetable", 50),
        C("squash", "Squash", "fruiting-vegetable", 90),
        C("melon", "Melon", "fruiting-vegetable", 80),
        C("watermelon", "Watermelon", "fruiting-vegetable", 85),
        C("ground-cherry", "Ground cherry (physalis)", "fruiting-vegetable", 70),
        C("okra", "Okra", "fruiting-vegetable", 60),
        C("tomatillo", "Tomatillo", "fruiting-vegetable", 75),

        // Leafy greens
        C("lettuce", "Lettuce", "leafy-green", 45),
        C("spinach", "Spinach", "leafy-green", 40),
        C("arugula", "Arugula", "leafy-green", 30),
        C("kale", "Kale", "leafy-green", 55),
        C("swiss-chard", "Swiss chard", "leafy-green", 50),
        C("pak-choi", "Pak choi", "leafy-green", 45),
        C("lambs-lettuce", "Lamb's lettuce", "leafy-green", 50),
        C("endive", "Endive", "leafy-green", 60),
        C("watercress", "Watercress", "leafy-green", 40),
        C("mizuna", "Mizuna", "leafy-green", 40),

        // Brassicas
        C("broccoli", "Broccoli", "brassica", 70),
        C("cauliflower", "Cauliflower", "brassica", 75),
        C("cabbage", "Cabbage", "brassica", 80),
        C("kohlrabi", "Kohlrabi", "brassica", 55),

        // Herbs
        C("basil", "Basil", "herb", 30),
        C("parsley", "Parsley", "herb", 70),
        C("cilantro", "Cilantro", "herb", 45),
        C("dill", "Dill", "herb", 45),
        C("mint", "Mint", "herb", 60),
        C("oregano", "Oregano", "herb", 80),
        C("thyme", "Thyme", "herb", 90),
        C("rosemary", "Rosemary", "herb", 120),
        C("chives", "Chives", "herb", 60),
        C("sage", "Sage", "herb", 75),
        C("tarragon", "Tarragon", "herb", 80),
        C("lemon-balm", "Lemon balm", "herb", 70),
        C("marjoram", "Marjoram", "herb", 70),

        // Root vegetables
        C("radish", "Radish", "root-vegetable", 25),
        C("carrot", "Carrot", "root-vegetable", 70),
        C("beetroot", "Beetroot", "root-vegetable", 55),
        C("spring-onion", "Spring onion", "root-vegetable", 60),
        C("fennel", "Fennel", "root-vegetable", 80),
        C("turnip", "Turnip", "root-vegetable", 50),

        // Legumes
        C("bush-bean", "Bush bean", "legume", 55),
        C("pea", "Pea", "legume", 60),
        C("broad-bean", "Broad bean", "legume", 80),

        // Fruit
        C("strawberry", "Strawberry", "fruit", 90),
        C("wild-strawberry", "Wild strawberry", "fruit", 90),
        C("grape", "Grape", "fruit", 150),
        C("fig", "Fig", "fruit", 120),
        C("dwarf-lemon", "Dwarf lemon", "fruit", 200),

        // Other
        C("nasturtium", "Nasturtium", "edible-flower", 50),
        C("microgreens", "Microgreens", "microgreen", 14),
    ];
}
