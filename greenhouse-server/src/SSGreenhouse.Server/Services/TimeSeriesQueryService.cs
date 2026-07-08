using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SSGreenhouse.Server.Data;

namespace SSGreenhouse.Server.Services;

/// <summary>
/// Time-series query service: retrieve normalized sensor history for analysis, reporting, and dashboards.
/// Supports rollups (aggregation) to reduce data volume for long-term queries.
/// Foundation for anomaly detection and learning pipelines.
/// </summary>
public class TimeSeriesQueryService
{
    private readonly TwinDbContext _db;
    private readonly ILogger<TimeSeriesQueryService> _logger;

    public TimeSeriesQueryService(TwinDbContext db, ILogger<TimeSeriesQueryService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Get raw sensor history for a sensor over a time range.
    /// Returns tuples of (timestamp, value).
    /// </summary>
    public async Task<List<(DateTimeOffset Timestamp, double Value)>> GetSensorHistoryAsync(
        string cultivationId,
        string sensorId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        var results = new List<(DateTimeOffset, double)>();

        try
        {
            var startStr = startUtc.ToString("O");
            var endStr = endUtc.ToString("O");

            var events = await _db.Events
                .Where(e => e.CultivationId == cultivationId &&
                           e.Type == "reading" &&
                           string.Compare(e.Ts, startStr) >= 0 &&
                           string.Compare(e.Ts, endStr) <= 0)
                .OrderBy(e => e.Ts)
                .ToListAsync();

            foreach (var e in events)
            {
                // Parse ISO-8601 timestamp
                if (!DateTimeOffset.TryParse(e.Ts, out var ts))
                    continue;

                // Extract sensor ID and value from payload
                try
                {
                    var payload = JsonSerializer.Deserialize<JsonElement>(e.Payload);
                    if (!payload.TryGetProperty("sensor_id", out var sId) ||
                        sId.GetString() != sensorId)
                        continue;

                    if (payload.TryGetProperty("value", out var v) && v.TryGetDouble(out var d))
                    {
                        results.Add((Timestamp: ts, Value: d));
                    }
                }
                catch { }
            }

            _logger.LogInformation("Retrieved {Count} readings for sensor {SensorId} from {Start} to {End}",
                results.Count, sensorId, startUtc, endUtc);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving sensor history for {SensorId}", sensorId);
        }

        return results;
    }

    /// <summary>
    /// Get all sensors' latest readings for a cultivation.
    /// Useful for current state dashboard.
    /// </summary>
    public async Task<Dictionary<string, LatestSensorReading>> GetLatestReadingsAsync(string cultivationId)
    {
        var results = new Dictionary<string, LatestSensorReading>();

        try
        {
            // Find latest reading event for each sensor in this cultivation
            var latestReadings = await _db.Events
                .Where(e => e.CultivationId == cultivationId && e.Type == "reading")
                .OrderByDescending(e => e.Id)
                .GroupBy(e => ExtractSensorId(e.Payload))
                .Select(g => g.FirstOrDefault())
                .ToListAsync();

            foreach (var evt in latestReadings)
            {
                if (evt is null) continue;

                try
                {
                    var payload = JsonSerializer.Deserialize<JsonElement>(evt.Payload);
                    var sensorId = payload.TryGetProperty("sensor_id", out var sId) ? sId.GetString() : null;
                    var value = (payload.TryGetProperty("value", out var v) && v.TryGetDouble(out var d)) ? (double?)d : null;

                    if (sensorId is not null && value.HasValue)
                    {
                        if (DateTimeOffset.TryParse(evt.Ts, out var ts))
                        {
                            results[sensorId] = new LatestSensorReading(sensorId, value.Value, ts);
                        }
                    }
                }
                catch { }
            }

            _logger.LogInformation("Retrieved latest readings for {Count} sensors in cultivation {Id}",
                results.Count, cultivationId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving latest readings for cultivation {Id}", cultivationId);
        }

        return results;
    }

    /// <summary>
    /// Roll up (aggregate) time-series data into buckets.
    /// Computes avg, min, max, count per bucket.
    /// Useful for frontend charts over long time ranges.
    /// </summary>
    public List<TimeSeriesBucket> RollupTimeSeries(
        List<(DateTimeOffset Timestamp, double Value)> rawData,
        TimeSpan bucketSize)
    {
        if (!rawData.Any())
            return new();

        var buckets = new Dictionary<long, TimeSeriesBucket>();
        var bucketMs = (long)bucketSize.TotalMilliseconds;

        foreach (var (ts, value) in rawData)
        {
            var bucketKey = ts.UtcTicks / bucketMs;
            var bucketStart = new DateTimeOffset(new DateTime(bucketKey * bucketMs * 10000L, DateTimeKind.Utc));

            if (!buckets.ContainsKey(bucketKey))
            {
                buckets[bucketKey] = new TimeSeriesBucket
                {
                    BucketStartUtc = bucketStart,
                    Values = new(),
                };
            }

            buckets[bucketKey].Values.Add(value);
        }

        // Compute aggregates
        var result = buckets.Values
            .OrderBy(b => b.BucketStartUtc)
            .Select(b => new TimeSeriesBucket
            {
                BucketStartUtc = b.BucketStartUtc,
                Average = b.Values.Average(),
                Min = b.Values.Min(),
                Max = b.Values.Max(),
                Count = b.Values.Count,
                Values = b.Values
            })
            .ToList();

        _logger.LogInformation("Rolled up {InputCount} raw readings into {BucketCount} buckets of {BucketSize}ms",
            rawData.Count, result.Count, bucketMs);

        return result;
    }

    /// <summary>
    /// Detect anomalies in a sensor time-series using simple statistical bounds.
    /// Returns readings that fall outside (mean ± 2*stddev).
    /// </summary>
    public List<AnomalyEvent> DetectAnomalies(List<(DateTimeOffset Timestamp, double Value)> readings)
    {
        if (readings.Count < 3)
            return new(); // Need at least 3 points for meaningful stats

        var values = readings.Select(r => r.Value).ToList();
        var mean = values.Average();
        var stdDev = Math.Sqrt(values.Average(v => Math.Pow(v - mean, 2)));
        var lowerBound = mean - 2 * stdDev;
        var upperBound = mean + 2 * stdDev;

        var anomalies = readings
            .Where(r => r.Value < lowerBound || r.Value > upperBound)
            .Select(r => new AnomalyEvent(r.Timestamp, r.Value, lowerBound, upperBound))
            .ToList();

        _logger.LogInformation("Detected {Count} anomalies in time-series (mean={Mean:F2}, stdDev={StdDev:F2})",
            anomalies.Count, mean, stdDev);

        return anomalies;
    }

    /// <summary>
    /// Get events of a specific type within a time range.
    /// Useful for correlating events with sensor readings.
    /// </summary>
    public async Task<List<EventSummary>> GetEventsByTypeAsync(
        string cultivationId,
        string eventType,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        var startStr = startUtc.ToString("O");
        var endStr = endUtc.ToString("O");

        var events = await _db.Events
            .Where(e => e.CultivationId == cultivationId &&
                       e.Type == eventType &&
                       string.Compare(e.Ts, startStr) >= 0 &&
                       string.Compare(e.Ts, endStr) <= 0)
            .OrderBy(e => e.Ts)
            .Select(e => new EventSummary(e.Id, e.Type, e.Ts, e.Payload))
            .ToListAsync();

        return events;
    }

    /// <summary>
    /// Helper: extract sensor_id from event payload.
    /// </summary>
    private static string? ExtractSensorId(string payloadJson)
    {
        try
        {
            var elem = JsonSerializer.Deserialize<JsonElement>(payloadJson);
            if (elem.TryGetProperty("sensor_id", out var sId))
                return sId.GetString();
        }
        catch { }

        return null;
    }
}

/// <summary>
/// DTO: Latest sensor reading.
/// </summary>
public record LatestSensorReading(
    string SensorId,
    double Value,
    DateTimeOffset Timestamp);

/// <summary>
/// DTO: Aggregated time-series bucket.
/// </summary>
public class TimeSeriesBucket
{
    public DateTimeOffset BucketStartUtc { get; set; }
    public double Average { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    public int Count { get; set; }
    public List<double> Values { get; set; } = new();
}

/// <summary>
/// DTO: Anomaly detected in a time-series.
/// </summary>
public record AnomalyEvent(
    DateTimeOffset Timestamp,
    double Value,
    double LowerBound,
    double UpperBound);

/// <summary>
/// DTO: Event summary for correlation analysis.
/// </summary>
public record EventSummary(
    long Id,
    string Type,
    string Ts,
    string Payload);