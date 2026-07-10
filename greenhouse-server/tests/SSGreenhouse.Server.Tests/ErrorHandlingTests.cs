using System.Net;
using System.Text;
using Bunit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SSGreenhouse.Server.Components.Layout;
using SSGreenhouse.Server.Components.Pages;
using SSGreenhouse.Server.Dashboard;
using SSGreenhouse.Server.Tests.Fakes;

namespace SSGreenhouse.Server.Tests;

/// <summary>
/// Failures must degrade into visible, honest UI states — never into an unhandled
/// exception, and never into a reassuring "all clear" that we did not actually verify.
/// </summary>
public class ApiClientErrorHandlingTests
{
    public ApiClientErrorHandlingTests() => TestLocalization.UseCulture("pl");

    private static GreenhouseApiClient Client(StubHttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://stub.local") },
            NullLogger<GreenhouseApiClient>.Instance, TestLocalization.Localizer);

    [Fact]
    public async Task Malformed_json_on_a_200_is_an_error_not_an_exception()
    {
        // Regression: an unreadable 200 body used to escape as JsonException and 500 the
        // co-hosted dashboard during prerender.
        var client = Client(StubHttpMessageHandler.Returning("{ this is not json", HttpStatusCode.OK));

        var result = await client.GetSystemHealthAsync();

        Assert.False(result.IsSuccess);
        Assert.False(result.IsConnectionError);
        Assert.Contains("Nieprawidłowa odpowiedź serwera", result.ErrorMessage);
    }

    [Fact]
    public async Task Wrong_json_shape_on_a_200_is_an_error_not_an_exception()
    {
        // Server returns an object where the client expects an array.
        var client = Client(StubHttpMessageHandler.Returning("""{"unexpected":true}""", HttpStatusCode.OK));

        var result = await client.ListProfilesByCropAsync("tomato");

        Assert.False(result.IsSuccess);
        Assert.Contains("Nieprawidłowa odpowiedź serwera", result.ErrorMessage);
    }

    [Fact]
    public async Task Literal_null_body_is_reported_as_an_empty_response()
    {
        var client = Client(StubHttpMessageHandler.Returning("null", HttpStatusCode.OK));

        var result = await client.GetSystemHealthAsync();

        Assert.False(result.IsSuccess);
        Assert.Contains("Pusta odpowiedź", result.ErrorMessage);
    }
}

public class SensorsPageErrorTests : LocalizedBunitContext
{
    private void UseApi(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var client = new GreenhouseApiClient(
            new HttpClient(new StubHttpMessageHandler(responder)) { BaseAddress = new Uri("http://stub.local") },
            NullLogger<GreenhouseApiClient>.Instance, TestLocalization.Localizer);
        Services.AddSingleton(client);
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Dashboard:DefaultCultivationId"] = "c1" })
            .Build());
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public void When_the_stale_lookup_fails_sensors_are_not_declared_healthy()
    {
        // The dangerous default: a failed /stale call once produced an empty stale set,
        // painting every sensor "OK" on the very screen you check for hardware trouble.
        UseApi(req => req.RequestUri!.AbsolutePath.Contains("/stale")
            ? Json("""{"code":"BOOM","message":"stale lookup exploded"}""", HttpStatusCode.InternalServerError)
            : Json(ApiJson.SensorList));

        var cut = Render<Sensors>();

        Assert.DoesNotContain(">OK<", cut.Markup);
        Assert.Contains("brak danych", cut.Markup);
        Assert.Contains("sensor--unknown", cut.Markup);
        Assert.Contains("stale: nieznane", cut.Markup);
        Assert.Contains("nie traktuj tego jako", cut.Markup);
    }

    [Fact]
    public void When_everything_loads_a_fresh_sensor_still_reads_OK()
    {
        UseApi(req => req.RequestUri!.AbsolutePath.Contains("/stale")
            ? Json("[]")
            : Json(ApiJson.SensorList));

        var cut = Render<Sensors>();

        Assert.Contains("sensor--good", cut.Markup);
        Assert.Contains("0 stale", cut.Markup);
        Assert.DoesNotContain("brak danych", cut.Markup);
    }
}

public class AlertsPageErrorTests : LocalizedBunitContext
{
    private void UseApi(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var client = new GreenhouseApiClient(
            new HttpClient(new StubHttpMessageHandler(responder)) { BaseAddress = new Uri("http://stub.local") },
            NullLogger<GreenhouseApiClient>.Instance, TestLocalization.Localizer);
        Services.AddSingleton(client);
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Dashboard:DefaultCultivationId"] = "c1" })
            .Build());
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public void A_failed_event_load_never_shows_the_all_clear_message()
    {
        UseApi(req => req.RequestUri!.AbsolutePath.Contains("/events")
            ? Json("""{"code":"BOOM","message":"events exploded"}""", HttpStatusCode.InternalServerError)
            : Json(ApiJson.SafetyRules));

        var cut = Render<Alerts>();

        Assert.DoesNotContain("Strażnik nic nie zawetował", cut.Markup);
        Assert.Contains("Nie udało się pobrać zdarzeń bezpieczeństwa", cut.Markup);
        // The independent rules call still succeeded and must still render.
        Assert.Contains("Overheat Protection", cut.Markup);
    }

    [Fact]
    public void A_rules_failure_is_not_hidden_behind_a_successful_event_load()
    {
        // Regression: `_error ??=` meant only the first failure was ever shown.
        UseApi(req => req.RequestUri!.AbsolutePath.Contains("/safety/rules")
            ? Json("""{"code":"BOOM","message":"rules exploded"}""", HttpStatusCode.InternalServerError)
            : Json("[]"));

        var cut = Render<Alerts>();

        Assert.Contains("Nie udało się pobrać reguł bezpieczeństwa", cut.Markup);
        Assert.Contains("rules exploded", cut.Markup);
        Assert.Contains("Strażnik nic nie zawetował", cut.Markup);   // events genuinely were empty
    }
}

public class ConnectionStatusErrorTests : LocalizedBunitContext
{
    [Fact]
    public void An_unreadable_health_body_shows_Offline_rather_than_crashing()
    {
        var client = new GreenhouseApiClient(
            new HttpClient(StubHttpMessageHandler.Returning("<<garbage>>")) { BaseAddress = new Uri("http://stub.local") },
            NullLogger<GreenhouseApiClient>.Instance, TestLocalization.Localizer);
        Services.AddSingleton(client);

        var cut = Render<ConnectionStatus>();

        Assert.Contains("conn--offline", cut.Markup);
    }
}
