using Bunit;
using SSGreenhouse.Server.Components.Shared;

using SSGreenhouse.Server.Tests.Fakes;

namespace SSGreenhouse.Server.Tests.Components;

public class StatCardTests : LocalizedBunitContext
{
    [Fact]
    public void Renders_value_label_and_hint()
    {
        var cut = Render<StatCard>(p => p
            .Add(x => x.Label, "Czujniki zdrowe")
            .Add(x => x.Value, "3 / 3")
            .Add(x => x.Hint, "wszystkie OK"));

        Assert.Contains("3 / 3", cut.Markup);
        Assert.Contains("Czujniki zdrowe", cut.Markup);
        Assert.Contains("wszystkie OK", cut.Markup);
    }

    [Fact]
    public void Hint_is_omitted_when_not_supplied()
    {
        var cut = Render<StatCard>(p => p.Add(x => x.Label, "L").Add(x => x.Value, "1"));

        Assert.DoesNotContain("stat-hint", cut.Markup);
    }

    [Theory]
    [InlineData(StatCard.StatTone.Neutral, "stat--neutral")]
    [InlineData(StatCard.StatTone.Good, "stat--good")]
    [InlineData(StatCard.StatTone.Warn, "stat--warn")]
    [InlineData(StatCard.StatTone.Bad, "stat--bad")]
    public void Tone_drives_the_css_modifier(StatCard.StatTone tone, string expectedClass)
    {
        var cut = Render<StatCard>(p => p
            .Add(x => x.Label, "L").Add(x => x.Value, "1").Add(x => x.Tone, tone));

        Assert.Contains(expectedClass, cut.Markup);
    }
}

public class SparklineTests : LocalizedBunitContext
{
    [Fact]
    public void Needs_at_least_two_points_to_draw()
    {
        var cut = Render<Sparkline>(p => p.Add(x => x.Values, new List<double> { 42 }));

        Assert.Contains("Za mało danych", cut.Markup);
        Assert.DoesNotContain("<polyline", cut.Markup);
    }

    [Fact]
    public void Draws_a_polyline_with_one_point_per_value()
    {
        var cut = Render<Sparkline>(p => p
            .Add(x => x.Values, new List<double> { 1, 2, 3, 4 })
            .Add(x => x.Unit, " °C"));

        Assert.Contains("<polyline", cut.Markup);

        var points = cut.Find("polyline").GetAttribute("points")!;
        Assert.Equal(4, points.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Legend_reports_min_current_and_max_with_unit()
    {
        var cut = Render<Sparkline>(p => p
            .Add(x => x.Values, new List<double> { 5, 20, 12 })
            .Add(x => x.Unit, " °C"));

        Assert.Contains("min 5 °C", cut.Markup);
        Assert.Contains("max 20 °C", cut.Markup);
        Assert.Contains("teraz 12 °C", cut.Markup);   // "current" is the last sample, not the max
    }

    [Fact]
    public void A_flat_series_does_not_divide_by_zero()
    {
        var cut = Render<Sparkline>(p => p.Add(x => x.Values, new List<double> { 7, 7, 7 }));

        Assert.Contains("<polyline", cut.Markup);
        Assert.DoesNotContain("NaN", cut.Markup);
    }

    [Fact]
    public void Points_use_invariant_decimal_separator()
    {
        // Rendering under a comma-decimal culture must still emit "12.5,30.1" style SVG points.
        var cut = Render<Sparkline>(p => p.Add(x => x.Values, new List<double> { 0, 1, 0.5 }));

        var points = cut.Find("polyline").GetAttribute("points")!;
        Assert.DoesNotContain(";", points);
        foreach (var pair in points.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            Assert.Equal(2, pair.Split(',').Length);   // exactly one comma per "x,y" pair
    }
}
