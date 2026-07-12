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
    public void Reading_shows_metric_value_and_pretty_unit()
    {
        // Contract shape (docs/twin-schema.md): payload.sensor = metric name.
        var markup = Render("reading", """{"sensor":"air_temperature","value":21,"unit":"C","quality":"ok"}""");

        Assert.Contains("Odczyt", markup);
        Assert.Contains("air_temperature: 21 °C", markup);
    }

    [Theory]
    [InlineData("C", "°C")]
    [InlineData("%", "%")]
    [InlineData("ppm", "ppm")]
    [InlineData("uS/cm", "uS/cm")]   // registry units pass through verbatim
    public void Reading_maps_units(string wireUnit, string displayed)
    {
        var markup = Render("reading", $$"""{"sensor":"s","value":1,"unit":"{{wireUnit}}","quality":"ok"}""");

        Assert.Contains(displayed, markup);
    }

    [Theory]
    [InlineData("fault")]
    [InlineData("stale")]
    public void Reading_flags_non_ok_quality(string quality)
    {
        // A bad reading must be visible at a glance, never rendered like a healthy one.
        var markup = Render("reading", $$"""{"sensor":"soil_moisture","value":0,"unit":"%","quality":"{{quality}}"}""");

        Assert.Contains($"[{quality}]", markup);
    }

    [Fact]
    public void Ok_quality_is_not_rendered_as_noise()
    {
        var markup = Render("reading", """{"sensor":"soil_moisture","value":41.3,"unit":"%","quality":"ok"}""");

        Assert.DoesNotContain("[ok]", markup);
    }

    [Fact]
    public void Command_shows_domain_and_command_type()
    {
        var markup = Render("command", """{"domain":"irrigation","command_type":"valve.open","actuator":"water_valve","command":"open"}""");

        Assert.Contains("Komenda", markup);
        Assert.Contains("irrigation · valve.open", markup);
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
        var markup = Render("reading", """{}""");

        Assert.Contains("?", markup);   // unknown metric name
        Assert.Contains("—", markup);   // unknown value
    }
}
