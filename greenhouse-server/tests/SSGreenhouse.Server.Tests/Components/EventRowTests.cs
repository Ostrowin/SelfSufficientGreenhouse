using System.Text.Json;
using Bunit;
using SSGreenhouse.Server.Components.Shared;
using SSGreenhouse.Server.Contracts;

using SSGreenhouse.Server.Tests.Fakes;

namespace SSGreenhouse.Server.Tests.Components;

/// <summary>
/// EventRow turns a Twin event's opaque JSON payload into a human-readable line.
/// Each event type has its own payload shape (docs/twin-schema.md), so each gets a test.
/// </summary>
public class EventRowTests : LocalizedBunitContext
{
    private static EventView Event(string type, string payloadJson) =>
        new(1, "2026-07-09T14:59:09Z", "test-greenhouse-01", type,
            JsonSerializer.Deserialize<JsonElement>(payloadJson));

    private string Render(string type, string payloadJson) =>
        Render<EventRow>(p => p.Add(x => x.Event, Event(type, payloadJson))).Markup;

    [Fact]
    public void Sensor_reading_shows_sensor_value_and_pretty_unit()
    {
        var markup = Render("sensor_reading", """{"sensorId":"temp-01","value":21,"unit":"celsius"}""");

        Assert.Contains("Odczyt", markup);
        Assert.Contains("temp-01: 21 °C", markup);
    }

    [Theory]
    [InlineData("celsius", "°C")]
    [InlineData("percent", "%")]
    [InlineData("ppm", "ppm")]
    [InlineData("µS/cm", "µS/cm")]   // unknown units pass through verbatim
    public void Sensor_reading_maps_units(string wireUnit, string displayed)
    {
        var markup = Render("sensor_reading", $$"""{"sensorId":"s","value":1,"unit":"{{wireUnit}}"}""");

        Assert.Contains(displayed, markup);
    }

    [Fact]
    public void Command_shows_domain_type_and_parameter()
    {
        var markup = Render("command", """{"domain":"climate","command_type":"start-irrigation","parameter":"auto"}""");

        Assert.Contains("Komenda", markup);
        Assert.Contains("climate · start-irrigation (auto)", markup);
    }

    [Fact]
    public void Safety_event_joins_the_reasons_array()
    {
        // Regression: the Guardian writes "reasons" (array), not "reason" (string).
        var markup = Render("safety_event",
            """{"type":"veto","reasons":["dry-run risk","daily limit reached"],"timestamp":"2026-07-09T14:59:09Z"}""");

        Assert.Contains("Bezpieczeństwo", markup);
        Assert.Contains("dry-run risk; daily limit reached", markup);
    }

    [Fact]
    public void Safety_event_falls_back_to_singular_reason()
    {
        var markup = Render("safety_event", """{"reason":"pump interlock"}""");

        Assert.Contains("pump interlock", markup);
    }

    [Fact]
    public void Known_event_type_gets_a_translated_label()
    {
        var markup = Render("cultivation_started", """{"crop":"tomato"}""");

        Assert.Contains("Start uprawy", markup);
        Assert.Contains("tomato", markup);   // payload falls back to raw JSON
    }

    [Fact]
    public void Untranslated_event_type_falls_back_to_the_raw_wire_type()
    {
        // A type the edge invents tomorrow must still render, not blow up or show a key.
        var markup = Render("some_future_type", """{"crop":"tomato"}""");

        Assert.Contains("some_future_type", markup);
        Assert.DoesNotContain("EventType.", markup);
    }

    [Fact]
    public void Missing_payload_fields_do_not_throw()
    {
        var markup = Render("sensor_reading", """{}""");

        Assert.Contains("?", markup);   // unknown sensor id
        Assert.Contains("—", markup);   // unknown value
    }
}
