using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// Tier-2 of the target system: correlate the soil conditions a cultivation experienced
/// with the yield it produced, and surface the bands the best performers sat in — next to
/// the Tier-1 reference. This is descriptive analytics, NOT a controller and NOT causal:
/// with a handful of harvests it is an anecdote, so every result carries its sample size
/// and an "enough data?" flag. It gets trustworthy only as seasons of ground truth pile up.
/// </summary>
public sealed class YieldInsightService(TwinDbContext db, CropProfileService profiles)
{
    /// <summary>Below this many harvested cultivations, treat results as anecdotal.</summary>
    private const int MinSamples = 3;

    /// <summary>The soil-probe metrics we fingerprint a cultivation's conditions by.</summary>
    private static readonly string[] SoilMetrics =
        ["soil_moisture", "soil_temperature", "soil_ec", "soil_ph", "soil_n", "soil_p", "soil_k"];

    public async Task<YieldInsight> AnalyzeAsync(string crop, CancellationToken ct = default)
    {
        // A cultivation belongs to this crop by catalog id or by the legacy free-text field.
        var cultivations = await db.Cultivations
            .Where(c => c.CropId == crop || c.Crop == crop)
            .ToListAsync(ct);

        var rows = new List<CultivationYield>();
        foreach (var c in cultivations)
        {
            var harvests = await db.Harvests.Where(h => h.CultivationId == c.Id).ToListAsync(ct);
            if (harvests.Count == 0)
                continue; // no outcome to correlate against

            var totalKg = harvests.Sum(h => h.QuantityKg ?? 0);
            var totalCount = harvests.Sum(h => h.QuantityCount ?? 0);
            double? perPlant = c.PlantCount is > 0 && totalKg > 0 ? totalKg / c.PlantCount.Value : null;
            var conditions = await MedianConditionsAsync(c.Id, ct);

            rows.Add(new CultivationYield(
                c.Id, c.Name, totalKg, totalCount, c.PlantCount, perPlant, harvests.Count, conditions));
        }

        // Best first: yield per plant when we can, else raw weight, else piece count.
        rows = rows
            .OrderByDescending(r => r.YieldPerPlantKg ?? r.TotalKg)
            .ThenByDescending(r => r.TotalCount)
            .ToList();

        var referenceBands = await ReferenceBandsAsync(crop, ct);
        var metrics = BuildMetricInsights(rows, referenceBands);

        return new YieldInsight(
            crop, rows.Count, rows.Count >= MinSamples, rows, metrics, rows.FirstOrDefault()?.CultivationId);
    }

    private async Task<IReadOnlyDictionary<string, double>> MedianConditionsAsync(string cultivationId, CancellationToken ct)
    {
        var payloads = await db.Events
            .Where(e => e.CultivationId == cultivationId && e.Type == "reading")
            .Select(e => e.Payload)
            .ToListAsync(ct);

        var byMetric = new Dictionary<string, List<double>>();
        foreach (var payload in payloads)
        {
            try
            {
                var el = JsonSerializer.Deserialize<JsonElement>(payload);
                if (!el.TryGetProperty("sensor", out var s) || s.ValueKind != JsonValueKind.String)
                    continue;
                var sensor = s.GetString()!;
                if (Array.IndexOf(SoilMetrics, sensor) < 0)
                    continue;
                // A "fault" reading is 0.0 and would drag the median — trust only good data.
                if (el.TryGetProperty("quality", out var q) && q.ValueKind == JsonValueKind.String && q.GetString() != "ok")
                    continue;
                if (!el.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d))
                    continue;

                if (!byMetric.TryGetValue(sensor, out var list))
                    byMetric[sensor] = list = [];
                list.Add(d);
            }
            catch (JsonException) { /* one malformed payload — keep scanning */ }
        }

        return byMetric.ToDictionary(kv => kv.Key, kv => Median(kv.Value));
    }

    private async Task<Dictionary<string, (double Min, double Max)>> ReferenceBandsAsync(string crop, CancellationToken ct)
    {
        var bands = new Dictionary<string, (double, double)>();
        var profile = (await profiles.ListProfilesByCropAsync(crop, "yield")).FirstOrDefault();
        if (profile is null)
            return bands;

        AddBand(bands, "soil_ph", profile.NutritionStrategyJson, "phMin", "phMax");
        AddBand(bands, "soil_ec", profile.NutritionStrategyJson, "ecMin", "ecMax");
        AddBand(bands, "soil_moisture", profile.IrrigationStrategyJson, "soilMoistureMin", "soilMoistureMax");
        AddBand(bands, "soil_temperature", profile.IrrigationStrategyJson, "soilTempMin", "soilTempMax");
        return bands;
    }

    private static List<MetricInsight> BuildMetricInsights(
        List<CultivationYield> ranked, Dictionary<string, (double Min, double Max)> referenceBands)
    {
        // The "winners": top third by yield (at least one), the band we'd nudge toward.
        var topN = Math.Max(1, ranked.Count / 3);
        var top = ranked.Take(topN).ToList();

        var result = new List<MetricInsight>();
        foreach (var metric in SoilMetrics)
        {
            var values = top.Where(r => r.Conditions.ContainsKey(metric))
                .Select(r => r.Conditions[metric]).ToList();
            double? topMin = values.Count > 0 ? values.Min() : null;
            double? topMax = values.Count > 0 ? values.Max() : null;
            var reference = referenceBands.TryGetValue(metric, out var b) ? b : ((double, double)?)null;

            if (topMin is null && reference is null)
                continue; // nothing to say about this metric yet

            result.Add(new MetricInsight(metric, topMin, topMax, reference?.Item1, reference?.Item2));
        }
        return result;
    }

    private static void AddBand(
        Dictionary<string, (double, double)> bands, string metric, string json, string minKey, string maxKey)
    {
        try
        {
            var el = JsonSerializer.Deserialize<JsonElement>(json);
            if (el.TryGetProperty(minKey, out var lo) && lo.TryGetDouble(out var min)
                && el.TryGetProperty(maxKey, out var hi) && hi.TryGetDouble(out var max))
                bands[metric] = (min, max);
        }
        catch (JsonException) { /* malformed strategy JSON — skip this band */ }
    }

    private static double Median(List<double> xs)
    {
        xs.Sort();
        var n = xs.Count;
        return n % 2 == 1 ? xs[n / 2] : (xs[n / 2 - 1] + xs[n / 2]) / 2.0;
    }
}

/// <summary>Yield analysis for one crop (single constructor — dashboard-deserializable).</summary>
public record YieldInsight(
    string Crop,
    int SampleCount,
    bool EnoughData,
    IReadOnlyList<CultivationYield> Cultivations,
    IReadOnlyList<MetricInsight> Metrics,
    string? BestCultivationId);

/// <summary>One harvested cultivation: its yield and the median soil conditions it saw.</summary>
public record CultivationYield(
    string CultivationId,
    string? Name,
    double TotalKg,
    int TotalCount,
    int? PlantCount,
    double? YieldPerPlantKg,
    int Harvests,
    IReadOnlyDictionary<string, double> Conditions);

/// <summary>One soil metric: the band the top performers sat in, vs the reference profile band.</summary>
public record MetricInsight(
    string Metric,
    double? TopMin,
    double? TopMax,
    double? RefMin,
    double? RefMax);
