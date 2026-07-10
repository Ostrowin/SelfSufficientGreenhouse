using Bunit;
using Microsoft.Extensions.DependencyInjection;

namespace SSGreenhouse.Server.Tests.Fakes;

/// <summary>
/// bUnit context with localization wired up and the culture pinned to Polish (the
/// project default), so component markup assertions are deterministic regardless of the
/// developer's machine language.
/// </summary>
public abstract class LocalizedBunitContext : BunitContext
{
    protected LocalizedBunitContext()
    {
        TestLocalization.UseCulture("pl");
        Services.AddLocalizationServices();
    }

    /// <summary>Re-render everything under a different culture (used by the PL/EN tests).</summary>
    protected void SwitchCulture(string culture) => TestLocalization.UseCulture(culture);
}
