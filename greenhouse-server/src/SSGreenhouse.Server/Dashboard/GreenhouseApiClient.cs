using System.Net.Http.Headers;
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

    /// <summary>Outdoor weather (Open-Meteo); Available=false when disabled or offline.</summary>
    public Task<ApiResponse<WeatherSnapshot>> GetWeatherAsync(CancellationToken ct = default) =>
        GetAsync<WeatherSnapshot>("/api/weather", ct);

    /// <summary>All greenhouses — the landing screen (DEC-006).</summary>
    public Task<ApiResponse<List<GreenhouseSummary>>> ListGreenhousesAsync(CancellationToken ct = default) =>
        GetAsync<List<GreenhouseSummary>>("/api/greenhouses", ct);

    /// <summary>One greenhouse with its rows, ordered by row position (DEC-006).</summary>
    public Task<ApiResponse<GreenhouseDetail>> GetGreenhouseAsync(string id, CancellationToken ct = default) =>
        GetAsync<GreenhouseDetail>($"/api/greenhouses/{Uri.EscapeDataString(id)}", ct);

    /// <summary>Register a new, user-named greenhouse.</summary>
    public Task<ApiResponse<GreenhouseSummary>> CreateGreenhouseAsync(CreateGreenhouseRequest request, CancellationToken ct = default) =>
        PostAsync<CreateGreenhouseRequest, GreenhouseSummary>("/api/greenhouses", request, ct);

    /// <summary>Delete a greenhouse (its rows/climate are unassigned server-side, not deleted).</summary>
    public Task<ApiResponse<bool>> DeleteGreenhouseAsync(string id, CancellationToken ct = default) =>
        DeleteAsync($"/api/greenhouses/{Uri.EscapeDataString(id)}", ct);

    /// <summary>All cultivations (declared + event-derived) — used to find ones not yet placed in a greenhouse.</summary>
    public Task<ApiResponse<List<CultivationListItem>>> ListCultivationsAsync(CancellationToken ct = default) =>
        GetAsync<List<CultivationListItem>>("/api/cultivations", ct);

    /// <summary>Register/attach cultivation metadata — places a row (or climate) in a greenhouse with a crop.</summary>
    public Task<ApiResponse<CultivationListItem>> CreateCultivationAsync(CreateCultivationRequest request, CancellationToken ct = default) =>
        PostAsync<CreateCultivationRequest, CultivationListItem>("/api/cultivations", request, ct);

    /// <summary>Edit a cultivation's placement (name/crop/greenhouse/row). GreenhouseId null unassigns it.</summary>
    public Task<ApiResponse<CultivationListItem>> UpdateCultivationAsync(string id, UpdateCultivationRequest request, CancellationToken ct = default) =>
        PutAsync<UpdateCultivationRequest, CultivationListItem>($"/api/cultivations/{Uri.EscapeDataString(id)}", request, ct);

    /// <summary>The crop catalog — the source for the crop picker.</summary>
    public Task<ApiResponse<List<CropSummary>>> ListCropsAsync(CancellationToken ct = default) =>
        GetAsync<List<CropSummary>>("/api/crops", ct);

    /// <summary>Yield analysis for a crop: conditions→yield across its harvested cultivations (Phase-4).</summary>
    public Task<ApiResponse<YieldInsight>> GetYieldInsightAsync(string crop, CancellationToken ct = default) =>
        GetAsync<YieldInsight>($"/api/insights/yield/{Uri.EscapeDataString(crop)}", ct);

    /// <summary>A cultivation's logged harvests, newest first.</summary>
    public Task<ApiResponse<List<HarvestSummary>>> ListHarvestsAsync(string cultivationId, CancellationToken ct = default) =>
        GetAsync<List<HarvestSummary>>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/harvests", ct);

    /// <summary>Log a harvest for a cultivation.</summary>
    public Task<ApiResponse<HarvestSummary>> CreateHarvestAsync(string cultivationId, CreateHarvestRequest request, CancellationToken ct = default) =>
        PostAsync<CreateHarvestRequest, HarvestSummary>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/harvests", request, ct);

    /// <summary>Delete a logged harvest.</summary>
    public Task<ApiResponse<bool>> DeleteHarvestAsync(int harvestId, CancellationToken ct = default) =>
        DeleteAsync($"/api/harvests/{harvestId}", ct);

    /// <summary>A cultivation's observations/interventions (grow diary), newest first.</summary>
    public Task<ApiResponse<List<ObservationSummary>>> ListObservationsAsync(string cultivationId, CancellationToken ct = default) =>
        GetAsync<List<ObservationSummary>>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/observations", ct);

    /// <summary>Record an observation/intervention for a cultivation.</summary>
    public Task<ApiResponse<ObservationSummary>> CreateObservationAsync(string cultivationId, CreateObservationRequest request, CancellationToken ct = default) =>
        PostAsync<CreateObservationRequest, ObservationSummary>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/observations", request, ct);

    /// <summary>Delete a logged observation.</summary>
    public Task<ApiResponse<bool>> DeleteObservationAsync(int observationId, CancellationToken ct = default) =>
        DeleteAsync($"/api/observations/{observationId}", ct);

    /// <summary>A cultivation's photos (newest first).</summary>
    public Task<ApiResponse<List<ImageSummary>>> ListImagesAsync(string cultivationId, CancellationToken ct = default) =>
        GetAsync<List<ImageSummary>>($"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/images", ct);

    /// <summary>Upload one photo (multipart). The bytes must be a buffered, readable stream.</summary>
    public async Task<ApiResponse<ImageSummary>> UploadImageAsync(
        string cultivationId, Stream content, string fileName, string contentType, CancellationToken ct = default)
    {
        var path = $"/api/cultivations/{Uri.EscapeDataString(cultivationId)}/images";
        try
        {
            using var form = new MultipartFormDataContent();
            using var fileContent = new StreamContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(fileContent, "file", fileName);

            using var response = await http.PostAsync(path, form, ct);
            if (response.IsSuccessStatusCode)
            {
                var data = await response.Content.ReadFromJsonAsync<ImageSummary>(cancellationToken: ct);
                return data is null
                    ? ApiResponse<ImageSummary>.Fail(localizer["Api.EmptyResponse"], (int)response.StatusCode)
                    : ApiResponse<ImageSummary>.Ok(data);
            }

            var message = await TryReadErrorMessageAsync(response, ct);
            return ApiResponse<ImageSummary>.Fail(message, (int)response.StatusCode);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Dashboard API unreachable for image upload {Path}", path);
            return ApiResponse<ImageSummary>.NoConnection(localizer["Conn.NoServerConnection"]);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Dashboard API timed out for image upload {Path}", path);
            return ApiResponse<ImageSummary>.NoConnection(localizer["Conn.Timeout"]);
        }
    }

    /// <summary>Delete a photo (its file is removed server-side too).</summary>
    public Task<ApiResponse<bool>> DeleteImageAsync(int imageId, CancellationToken ct = default) =>
        DeleteAsync($"/api/images/{imageId}", ct);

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

    /// <summary>The active profile with its parsed target bands (pH, EC, moisture, temp, NPK).</summary>
    public Task<ApiResponse<ProfileDetail>> GetProfileDetailAsync(string id, CancellationToken ct = default) =>
        GetAsync<ProfileDetail>($"/api/profiles/{Uri.EscapeDataString(id)}/detail", ct);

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

    private async Task<ApiResponse<TResp>> PostAsync<TReq, TResp>(string path, TReq body, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, body, ct);

            if (response.IsSuccessStatusCode)
            {
                var data = await response.Content.ReadFromJsonAsync<TResp>(cancellationToken: ct);
                return data is null
                    ? ApiResponse<TResp>.Fail(localizer["Api.EmptyResponse"], (int)response.StatusCode)
                    : ApiResponse<TResp>.Ok(data);
            }

            var message = await TryReadErrorMessageAsync(response, ct);
            return ApiResponse<TResp>.Fail(message, (int)response.StatusCode);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Dashboard API unreachable for POST {Path}", path);
            return ApiResponse<TResp>.NoConnection(localizer["Conn.NoServerConnection"]);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Dashboard API timed out for POST {Path}", path);
            return ApiResponse<TResp>.NoConnection(localizer["Conn.Timeout"]);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            logger.LogError(ex, "Dashboard API returned an unreadable body for POST {Path}", path);
            return ApiResponse<TResp>.Fail(localizer["Api.UnreadableResponse"]);
        }
    }

    private async Task<ApiResponse<TResp>> PutAsync<TReq, TResp>(string path, TReq body, CancellationToken ct)
    {
        try
        {
            using var response = await http.PutAsJsonAsync(path, body, ct);

            if (response.IsSuccessStatusCode)
            {
                var data = await response.Content.ReadFromJsonAsync<TResp>(cancellationToken: ct);
                return data is null
                    ? ApiResponse<TResp>.Fail(localizer["Api.EmptyResponse"], (int)response.StatusCode)
                    : ApiResponse<TResp>.Ok(data);
            }

            var message = await TryReadErrorMessageAsync(response, ct);
            return ApiResponse<TResp>.Fail(message, (int)response.StatusCode);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Dashboard API unreachable for PUT {Path}", path);
            return ApiResponse<TResp>.NoConnection(localizer["Conn.NoServerConnection"]);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Dashboard API timed out for PUT {Path}", path);
            return ApiResponse<TResp>.NoConnection(localizer["Conn.Timeout"]);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            logger.LogError(ex, "Dashboard API returned an unreadable body for PUT {Path}", path);
            return ApiResponse<TResp>.Fail(localizer["Api.UnreadableResponse"]);
        }
    }

    private async Task<ApiResponse<bool>> DeleteAsync(string path, CancellationToken ct)
    {
        try
        {
            using var response = await http.DeleteAsync(path, ct);
            if (response.IsSuccessStatusCode)
                return ApiResponse<bool>.Ok(true);

            var message = await TryReadErrorMessageAsync(response, ct);
            return ApiResponse<bool>.Fail(message, (int)response.StatusCode);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Dashboard API unreachable for DELETE {Path}", path);
            return ApiResponse<bool>.NoConnection(localizer["Conn.NoServerConnection"]);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Dashboard API timed out for DELETE {Path}", path);
            return ApiResponse<bool>.NoConnection(localizer["Conn.Timeout"]);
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
