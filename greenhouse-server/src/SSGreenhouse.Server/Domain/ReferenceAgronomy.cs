namespace SSGreenhouse.Server.Domain;

/// <summary>An inclusive [Min, Max] target band for one metric.</summary>
public readonly record struct Band(double Min, double Max);

/// <summary>Relative N-P-K emphasis (weights, not absolute mg/kg) for one growth stage.</summary>
public readonly record struct StageNpk(string Stage, double N, double P, double K);

/// <summary>
/// The reference agronomic setpoints for one crop: the target bands the control loop
/// aims for and the yield analysis compares against. These map 1:1 onto the soil probe's
/// metrics (moisture, temperature, EC, pH, N/P/K) plus the climate probe (air temp,
/// humidity).
/// </summary>
public sealed record AgronomyReference(
    Band Ph,
    Band Ec,
    Band SoilMoisture,
    Band SoilTemp,
    Band AirTempDay,
    Band AirTempNight,
    Band Humidity,
    IReadOnlyList<StageNpk> Stages);

/// <summary>
/// General horticultural reference ranges (soil-grown, greenhouse), keyed by crop
/// category with a few crop-specific overrides. This is the Tier-1 "expert prior": it
/// drives control from day one and is the baseline the Tier-2 yield analysis refines.
/// The numbers are widely-published starting ranges, NOT lab-exact — a grower tunes them
/// (that's what profile versioning is for). EC is in mS/cm; N-P-K are relative weights.
/// </summary>
public static class ReferenceAgronomy
{
    // ----- nutrition archetypes: N-P-K emphasis by growth stage -----

    // Fruit-bearing crops: nitrogen to build the plant, then swing to potassium for fruit.
    private static readonly StageNpk[] Fruiting =
    [
        new(CultivationStages.Seedling, 1, 1, 1),
        new(CultivationStages.Vegetative, 3, 1, 2),
        new(CultivationStages.Flowering, 1, 2, 2),
        new(CultivationStages.Fruiting, 1, 1, 3),
        new(CultivationStages.Harvest, 1, 1, 2),
    ];

    // Leaf/stem crops harvested before fruiting: nitrogen-led throughout.
    private static readonly StageNpk[] Leafy =
    [
        new(CultivationStages.Seedling, 1, 1, 1),
        new(CultivationStages.Vegetative, 3, 1, 2),
        new(CultivationStages.Harvest, 2, 1, 2),
    ];

    // Roots/bulbs: moderate nitrogen early, phosphorus/potassium for bulking.
    private static readonly StageNpk[] Root =
    [
        new(CultivationStages.Seedling, 1, 1, 1),
        new(CultivationStages.Vegetative, 2, 2, 2),
        new(CultivationStages.Fruiting, 1, 2, 3),
    ];

    // Legumes fix their own nitrogen: keep N low, favour P/K.
    private static readonly StageNpk[] Legume =
    [
        new(CultivationStages.Seedling, 1, 1, 1),
        new(CultivationStages.Vegetative, 1, 2, 2),
        new(CultivationStages.Flowering, 1, 2, 3),
    ];

    // ----- category base bands -----

    private static readonly Dictionary<string, AgronomyReference> ByCategory = new()
    {
        ["fruiting-vegetable"] = new(
            Ph: new(5.8, 6.8), Ec: new(2.0, 3.5), SoilMoisture: new(60, 80), SoilTemp: new(18, 24),
            AirTempDay: new(21, 27), AirTempNight: new(16, 18), Humidity: new(60, 80), Stages: Fruiting),
        ["leafy-green"] = new(
            Ph: new(6.0, 7.0), Ec: new(1.2, 1.8), SoilMoisture: new(65, 85), SoilTemp: new(15, 20),
            AirTempDay: new(16, 22), AirTempNight: new(10, 15), Humidity: new(50, 70), Stages: Leafy),
        ["brassica"] = new(
            Ph: new(6.0, 7.5), Ec: new(1.8, 2.4), SoilMoisture: new(65, 85), SoilTemp: new(13, 20),
            AirTempDay: new(15, 20), AirTempNight: new(10, 15), Humidity: new(60, 80), Stages: Leafy),
        ["herb"] = new(
            Ph: new(6.0, 7.0), Ec: new(1.0, 1.6), SoilMoisture: new(55, 75), SoilTemp: new(16, 22),
            AirTempDay: new(18, 24), AirTempNight: new(14, 18), Humidity: new(40, 60), Stages: Leafy),
        ["root-vegetable"] = new(
            Ph: new(6.0, 6.8), Ec: new(1.4, 2.0), SoilMoisture: new(60, 75), SoilTemp: new(12, 20),
            AirTempDay: new(15, 20), AirTempNight: new(10, 15), Humidity: new(50, 70), Stages: Root),
        ["legume"] = new(
            Ph: new(6.0, 7.0), Ec: new(1.6, 2.2), SoilMoisture: new(60, 75), SoilTemp: new(16, 22),
            AirTempDay: new(18, 24), AirTempNight: new(12, 16), Humidity: new(55, 70), Stages: Legume),
        ["fruit"] = new(
            Ph: new(5.5, 6.5), Ec: new(1.4, 2.2), SoilMoisture: new(60, 75), SoilTemp: new(16, 22),
            AirTempDay: new(18, 24), AirTempNight: new(12, 16), Humidity: new(55, 70), Stages: Fruiting),
        ["edible-flower"] = new(
            Ph: new(6.0, 7.0), Ec: new(1.0, 1.6), SoilMoisture: new(55, 75), SoilTemp: new(15, 22),
            AirTempDay: new(16, 22), AirTempNight: new(12, 16), Humidity: new(45, 65), Stages: Leafy),
        ["microgreen"] = new(
            Ph: new(5.8, 6.5), Ec: new(0.8, 1.2), SoilMoisture: new(70, 90), SoilTemp: new(18, 22),
            AirTempDay: new(18, 22), AirTempNight: new(15, 18), Humidity: new(50, 70), Stages: Leafy),
    };

    // ----- crop-specific overrides where the category base is notably off -----

    private static readonly Dictionary<string, AgronomyReference> ByCrop = new()
    {
        ["tomato"] = ByCategory["fruiting-vegetable"] with { Ec = new(2.5, 4.0) },
        ["cucumber"] = ByCategory["fruiting-vegetable"] with { SoilTemp = new(20, 25), Humidity = new(70, 85) },
        ["strawberry"] = ByCategory["fruit"] with { Ph = new(5.5, 6.2) },
        ["wild-strawberry"] = ByCategory["fruit"] with { Ph = new(5.5, 6.2) },
        ["spinach"] = ByCategory["leafy-green"] with { Ph = new(6.5, 7.5), AirTempDay = new(15, 20) },
        ["dwarf-lemon"] = ByCategory["fruit"] with { Ph = new(6.0, 7.0), AirTempNight = new(14, 18) },
    };

    /// <summary>Reference bands for a crop: its own override, else its category, else a safe default.</summary>
    public static AgronomyReference For(string cropId, string category) =>
        ByCrop.GetValueOrDefault(cropId)
        ?? ByCategory.GetValueOrDefault(category)
        ?? ByCategory["fruiting-vegetable"];
}
