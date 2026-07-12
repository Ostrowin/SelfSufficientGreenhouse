using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Localization;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Endpoints;
using SSGreenhouse.Server.Services;

namespace SSGreenhouse.Server.Dashboard;

/// <summary>
/// Typed, read-only client for the greenhouse REST API. Co-hosted with the server
/// so it reuses the server DTOs directly (no duplication) and stays same-origin.
///
/// Deliberately goes through HTTP rather than calling services in-process: this is
/// the seam that survives the WASM/PWA migration (plan §W6) unchanged — only the
/// registered <see cref="HttpClient"/> base address changes.
/// </summary>
public sealed class GreenhouseApiClient(
    HttpClient http,
    ILogger<GreenhouseApiClient> logger,
    IStringLocalizer<SharedResource> localizer)
{
    /// <summary>System-wide health/status card source (plan §W0–W1).</summary>
    public Task<ApiResponse<SystemHealth>> GetSystemHealthAsync(CancellationToken ct = default) =>
        GetAsync<SystemHealth>("/api/health/status", ct);

    /// <summary>At-a-glance state of a single cultivation (plan §W1).</summary>
    public Task<ApiResponse<CultivationSummary>> GetCultivationSummaryAsync(string cultivationId, CancellationToken ct = default) =>
        GetAsync<CultivationSummary>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/summary", ct);

    /// <summary>Cultivation metadata: name, crop, greenhouse, pinned profile (DEC-006).</summary>
    public Task<ApiResponse<CultivationListItem>> GetCultivationInfoAsync(string cultivationId, CancellationToken ct = default) =>
        GetAsync<CultivationListItem>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}", ct);

    /// <summary>Aggregated series for one metric — the chart source (plan §7.2, now real).</summary>
    public Task<ApiResponse<List<SeriesBucket>>> GetSeriesAsync(
        string cultivationId, string metric,
        DateTimeOffset? from = null, DateTimeOffset? to = null, int bucketMinutes = 30,
        CancellationToken ct = default)
    {
        var query = $"?metric={Uri.EscapeDataString(metric)}&bucketMinutes={bucketMinutes}";
        if (from is { } f)
            query += $"&from={Uri.EscapeDataString(f.UtcDateTime.ToString("O"))}";
        if (to is { } t)
            query += $"&to={Uri.EscapeDataString(t.UtcDateTime.ToString("O"))}";
        return GetAsync<List<SeriesBucket>>(
            $"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/series{query}", ct);
    }

    /// <summary>Active profiles for a crop, optional optimization-goal filter (plan §W3).</summary>
    public Task<ApiResponse<List<ProfileSummary>>> ListProfilesByCropAsync(
        string crop, string? goal = null, CancellationToken ct = default)
    {
        var query = string.IsNullOrWhiteSpace(goal) ? "" : $"?goal={Uri.EscapeDataString(goal)}";
        return GetAsync<List<ProfileSummary>>($"/api/profiles/crop/{Uri.EscapeDataString(crop)}{query}", ct);
    }

    /// <summary>All historical versions of a profile, for the version history view (plan §W3).</summary>
    public Task<ApiResponse<List<ProfileSummary>>> GetProfileHistoryAsync(string id, CancellationToken ct = default) =>
        GetAsync<List<ProfileSummary>>($"/api/profiles/{Uri.EscapeDataString(id)}/versions", ct);

    /// <summary>All sensors deployed in a cultivation (plan §W4).</summary>
    public Task<ApiResponse<List<SensorSummary>>> ListSensorsByCultivationAsync(string cultivationId, CancellationToken ct = default) =>
        GetAsync<List<SensorSummary>>($"/api/sensors/cultivation/{Uri.EscapeDataString(cultivationId)}", ct);

    /// <summary>Sensors not reporting within the stale window (default 300 s) — likely offline (plan §W4).</summary>
    public Task<ApiResponse<List<SensorSummary>>> GetStaleSensorsAsync(int staleAfterSeconds = 300, CancellationToken ct = default) =>
        GetAsync<List<SensorSummary>>($"/api/sensors/stale?staleAfterSeconds={staleAfterSeconds}", ct);

    /// <summary>Unhealthy sensors within a cultivation (plan §W4).</summary>
    public Task<ApiResponse<List<SensorSummary>>> GetUnhealthySensorsAsync(string cultivationId, CancellationToken ct = default) =>
        GetAsync<List<SensorSummary>>($"/api/sensors/cultivation/{Uri.EscapeDataString(cultivationId)}/unhealthy", ct);

    /// <summary>Active safety rules enforced by the Guardian, severity-ordered (plan §W5).</summary>
    public Task<ApiResponse<List<SafetyRuleSummary>>> GetSafetyRulesAsync(CancellationToken ct = default) =>
        GetAsync<List<SafetyRuleSummary>>("/api/safety/rules", ct);

    /// <summary>Recent Twin events, newest-first. Optional type filter, limit 1–1000 (plan §W2).</summary>
    public Task<ApiResponse<List<EventView>>> GetEventsAsync(
        string cultivationId, string? type = null, int limit = 100, CancellationToken ct = default)
    {
        var query = $"?limit={Math.Clamp(limit, 1, 1000)}";
        if (!string.IsNullOrWhiteSpace(type))
            query += $"&type={Uri.EscapeDataString(type)}";
        return GetAsync<List<EventView>>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/events{query}", ct);
    }

    private async Task<ApiResponse<T>> GetAsync<T>(string path, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(path, ct);

            if (response.IsSuccessStatusCode)
            {
                var data = await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
                return data is null
                    ? ApiResponse<T>.Fail(localizer["Api.EmptyResponse"], (int)response.StatusCode)
                    : ApiResponse<T>.Ok(data);
            }

            var message = await TryReadErrorMessageAsync(response, ct);
            return ApiResponse<T>.Fail(message, (int)response.StatusCode);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Dashboard API unreachable for {Path}", path);
            return ApiResponse<T>.NoConnection(localizer["Conn.NoServerConnection"]);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Dashboard API timed out for {Path}", path);
            return ApiResponse<T>.NoConnection(localizer["Conn.Timeout"]);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // A 200 whose body we cannot map: malformed JSON, a changed DTO shape, or a
            // response record that stopped being deserializable. Must not escape as an
            // unhandled exception — that 500s the co-hosted dashboard during prerender.
            logger.LogError(ex, "Dashboard API returned an unreadable body for {Path}", path);
            return ApiResponse<T>.Fail(localizer["Api.UnreadableResponse"]);
        }
    }

    /// <summary>Parse the server's standard <see cref="ApiError"/> body; fall back to the status text.</summary>
    private async Task<string> TryReadErrorMessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken: ct);
            if (!string.IsNullOrWhiteSpace(error?.Message))
                return error!.Message;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Non-JSON body (e.g. proxy error page) — fall through to status text.
        }

        return localizer["Api.ServerError", (int)response.StatusCode, response.ReasonPhrase ?? ""];
    }
}
