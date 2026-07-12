using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// Time-bucketed series for one metric of one cultivation — the data source
/// for dashboard charts (GET /api/cultivations/{id}/series).
///
/// Readings are loaded and filtered in memory on purpose: `Ts` is a TEXT column
/// with (today) mixed timestamp formats, and the payload JSON is not queryable
/// by EF+SQLite. That is fine at dev volume; real projections/rollups are the
/// Phase-4 answer (roadmap).
/// </summary>
public class TimeSeriesQueryService(TwinDbContext db)
{
    /// <summary>Newest readings considered per query — a dev-volume guard, not a feature.</summary>
    private const int MaxReadingsScanned = 50_000;

    public async Task<List<SeriesBucket>> GetSeriesAsync(
        string cultivationId,
        string metric,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        TimeSpan bucket)
    {
        var rows = await db.Events
            .Where(e => e.CultivationId == cultivationId && e.Type == "reading")
            .OrderByDescending(e => e.Id)
            .Take(MaxReadingsScanned)
            .Select(e => new { e.Ts, e.Payload })
            .ToListAsync();

        // Integer division floors a timestamp to its bucket: two readings share
        // a bucket exactly when UtcTicks / bucketTicks matches.
        var bucketTicks = bucket.Ticks;
        var values = new Dictionary<long, List<double>>();

        foreach (var row in rows)
        {
            if (!DateTimeOffset.TryParse(row.Ts, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var ts))
                continue;
            if (ts < fromUtc || ts > toUtc)
                continue;

            double? value = null;
            try
            {
                var payload = JsonSerializer.Deserialize<JsonElement>(row.Payload);
                if (payload.TryGetProperty("sensor", out var s) && s.GetString() == metric
                    && payload.TryGetProperty("value", out var v) && v.TryGetDouble(out var d))
                {
                    value = d;
                }
            }
            catch (JsonException)
            {
                continue; // one malformed payload skips one point, never the query
            }
            if (value is null)
                continue;

            var key = ts.UtcTicks / bucketTicks;
            if (!values.TryGetValue(key, out var list))
                values[key] = list = new List<double>();
            list.Add(value.Value);
        }

        return values
            .OrderBy(kv => kv.Key)
            .Select(kv => new SeriesBucket(
                new DateTimeOffset(kv.Key * bucketTicks, TimeSpan.Zero),
                kv.Value.Average(), kv.Value.Min(), kv.Value.Max(), kv.Value.Count))
            .ToList();
    }
}

/// <summary>One aggregated bucket (single constructor — dashboard-deserializable).</summary>
public record SeriesBucket(DateTimeOffset BucketStartUtc, double Avg, double Min, double Max, int Count);
