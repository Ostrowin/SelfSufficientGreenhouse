using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Bunit;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;
using SSGreenhouse.Server.Components.Layout;
using SSGreenhouse.Server.Components.Shared;
using SSGreenhouse.Server.Contracts;
using SSGreenhouse.Server.Tests.Fakes;
using SSGreenhouse.Server.Tests.Integration;

namespace SSGreenhouse.Server.Tests;

/// <summary>
/// Guards the two .resx files against drifting apart. A missing key does not throw —
/// IStringLocalizer quietly returns the key name — so only a test catches it.
/// </summary>
public class ResourceFileTests
{
    private static readonly string ResourcesDir = FindResourcesDirectory();

    private static Dictionary<string, string> Load(string fileName)
    {
        var doc = XDocument.Load(Path.Combine(ResourcesDir, fileName));
        return doc.Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);
    }

    [Fact]
    public void Neutral_and_english_resources_define_exactly_the_same_keys()
    {
        var polish = Load("SharedResource.resx");
        var english = Load("SharedResource.en.resx");

        var missingInEnglish = polish.Keys.Except(english.Keys).OrderBy(k => k).ToList();
        var missingInPolish = english.Keys.Except(polish.Keys).OrderBy(k => k).ToList();

        Assert.Empty(missingInEnglish);
        Assert.Empty(missingInPolish);
    }

    [Fact]
    public void No_resource_value_is_blank()
    {
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.en.resx" })
            foreach (var (key, value) in Load(file))
                Assert.False(string.IsNullOrWhiteSpace(value), $"{file}: '{key}' is blank");
    }

    [Fact]
    public void Placeholders_match_between_the_two_languages()
    {
        // "{0} czujników" translated as "sensors" (no {0}) would silently drop the count.
        var polish = Load("SharedResource.resx");
        var english = Load("SharedResource.en.resx");

        foreach (var (key, plValue) in polish)
        {
            var expected = Placeholders(plValue);
            var actual = Placeholders(english[key]);
            Assert.True(expected.SetEquals(actual),
                $"'{key}': PL uses {{{string.Join(",", expected.Order())}}}, EN uses {{{string.Join(",", actual.Order())}}}");
        }
    }

    private static HashSet<string> Placeholders(string value) =>
        [.. Regex.Matches(value, @"\{(\d+)\}").Select(m => m.Groups[1].Value)];

    /// <summary>Walk up from the test output folder to the server project's Resources.</summary>
    private static string FindResourcesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "SSGreenhouse.Server", "Resources");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate the server's Resources directory.");
    }
}

/// <summary>Components must actually render the selected language, not just the neutral one.</summary>
public class ComponentLocalizationTests : LocalizedBunitContext
{
    private static EventView Reading() =>
        new(1, "2026-07-09T14:59:09Z", "c1", "reading",
            System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(
                """{"sensor":"air_temperature","value":21,"unit":"C","quality":"ok"}"""));

    [Fact]
    public void Polish_is_the_default_culture()
    {
        var cut = Render<EventRow>(p => p.Add(x => x.Event, Reading()));

        Assert.Contains("Odczyt", cut.Markup);
    }

    [Fact]
    public void English_culture_renders_the_english_satellite_resources()
    {
        // Proves SharedResource.en.resx is compiled into a satellite assembly and found.
        SwitchCulture("en");

        var cut = Render<EventRow>(p => p.Add(x => x.Event, Reading()));

        Assert.Contains("Reading", cut.Markup);
        Assert.DoesNotContain("Odczyt", cut.Markup);
    }

    [Fact]
    public void Sparkline_legend_translates()
    {
        SwitchCulture("en");

        var cut = Render<Sparkline>(p => p.Add(x => x.Values, new List<double> { 1, 2, 3 }));

        Assert.Contains("now", cut.Markup);
        Assert.DoesNotContain("teraz", cut.Markup);
    }

    [Fact]
    public void A_missing_translation_never_leaks_the_resource_key()
    {
        SwitchCulture("en");
        var localizer = TestLocalization.Localizer;

        var value = localizer["Nav.Dashboard"];

        Assert.False(value.ResourceNotFound);
        Assert.Equal("Dashboard", value.Value);
    }
}

/// <summary>The culture cookie endpoint: it is the only way to change language.</summary>
public class CultureEndpointTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public CultureEndpointTests(DashboardFactory factory) => _factory = factory;

    private HttpClient NoRedirectClient() =>
        _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

    [Fact]
    public async Task Setting_a_supported_culture_writes_the_cookie_and_redirects_back()
    {
        var response = await NoRedirectClient().GetAsync("/culture/set?culture=en&redirectUri=%2Fuprawa");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/uprawa", response.Headers.Location!.ToString());

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains(CookieRequestCultureProvider.DefaultCookieName, cookie);
        Assert.Contains("uic=en", Uri.UnescapeDataString(cookie));
    }

    [Fact]
    public async Task An_unsupported_culture_is_rejected()
    {
        var response = await NoRedirectClient().GetAsync("/culture/set?culture=de&redirectUri=%2F");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task An_absolute_redirectUri_cannot_be_used_to_bounce_users_off_site()
    {
        var response = await NoRedirectClient()
            .GetAsync("/culture/set?culture=en&redirectUri=https%3A%2F%2Fevil.example%2Fx");

        Assert.NotEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain("evil.example", response.Headers.Location?.ToString() ?? "");
    }

    [Fact]
    public async Task The_html_lang_attribute_follows_the_culture_cookie()
    {
        // Fixes the accessibility bug where Polish text was served as lang="en".
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{CookieRequestCultureProvider.DefaultCookieName}={CookieRequestCultureProvider.MakeCookieValue(new RequestCulture("en"))}");

        var html = await client.GetStringAsync("/");

        Assert.Contains("<html lang=\"en\"", html);
    }

    [Fact]
    public async Task Without_a_cookie_the_dashboard_is_served_in_polish()
    {
        var html = await _factory.CreateClient().GetStringAsync("/");

        Assert.Contains("<html lang=\"pl\"", html);
    }
}
