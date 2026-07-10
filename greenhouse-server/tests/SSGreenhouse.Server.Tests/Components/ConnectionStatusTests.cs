using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SSGreenhouse.Server.Components.Layout;
using SSGreenhouse.Server.Dashboard;
using SSGreenhouse.Server.Tests.Fakes;

namespace SSGreenhouse.Server.Tests.Components;

/// <summary>
/// The topbar indicator answers two different questions with one dot:
/// "can I reach the server?" and "is the edge still talking to it?".
/// </summary>
public class ConnectionStatusTests : LocalizedBunitContext
{
    /// <summary>Health payload whose last edge contact is <paramref name="edgeSilentFor"/> old.</summary>
    private static string HealthWithEdgeContact(TimeSpan edgeSilentFor)
    {
        var last = DateTimeOffset.UtcNow - edgeSilentFor;
        return $$$"""
        {"status":"ok","timestamp":"{{{DateTimeOffset.UtcNow:O}}}",
         "database":{"connected":true,"totalEvents":13,"lastEventTimestamp":"{{{last:O}}}","lastEventReceivedUtc":"{{{last:O}}}"},
         "sensors":{"registered":3,"healthy":3,"unhealthy":0,"stale":0},
         "profiles":{"active":1},"safety":{"activeRules":1}}
        """;
    }

    private void UseApi(StubHttpMessageHandler handler)
    {
        var client = new GreenhouseApiClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://stub.local") },
            NullLogger<GreenhouseApiClient>.Instance, TestLocalization.Localizer);
        Services.AddSingleton(client);
    }

    [Fact]
    public void Shows_Online_when_server_answers_and_edge_is_fresh()
    {
        UseApi(StubHttpMessageHandler.Returning(HealthWithEdgeContact(TimeSpan.FromSeconds(30))));

        var cut = Render<ConnectionStatus>();

        Assert.Contains("conn--online", cut.Markup);
        Assert.Contains("Online", cut.Markup);
    }

    [Fact]
    public void Warns_when_the_server_is_fine_but_the_edge_went_quiet()
    {
        // Server reachable, but no event received for longer than the 5-minute window.
        UseApi(StubHttpMessageHandler.Returning(HealthWithEdgeContact(TimeSpan.FromMinutes(12))));

        var cut = Render<ConnectionStatus>();

        Assert.Contains("conn--warn", cut.Markup);
        Assert.Contains("Edge cichy", cut.Markup);
    }

    [Fact]
    public void Shows_Offline_when_the_server_cannot_be_reached()
    {
        UseApi(StubHttpMessageHandler.Unreachable());

        var cut = Render<ConnectionStatus>();

        Assert.Contains("conn--offline", cut.Markup);
        Assert.Contains("Offline", cut.Markup);
    }

    [Fact]
    public void Edge_silence_just_under_the_threshold_still_counts_as_online()
    {
        UseApi(StubHttpMessageHandler.Returning(HealthWithEdgeContact(TimeSpan.FromMinutes(4.5))));

        var cut = Render<ConnectionStatus>();

        Assert.Contains("conn--online", cut.Markup);
    }
}
