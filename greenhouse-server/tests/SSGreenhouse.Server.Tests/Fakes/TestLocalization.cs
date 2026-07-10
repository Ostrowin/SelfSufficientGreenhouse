using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using SSGreenhouse.Server;

namespace SSGreenhouse.Server.Tests.Fakes;

/// <summary>
/// Real (not stubbed) resource lookup against the server assembly's .resx files, plus
/// explicit culture pinning. Without pinning, tests would silently follow the developer's
/// Windows language and assert against whichever translation happened to load.
/// </summary>
public static class TestLocalization
{
    private static readonly IServiceProvider Provider = BuildProvider();

    public static IStringLocalizer<SharedResource> Localizer { get; } =
        Provider.GetRequiredService<IStringLocalizer<SharedResource>>();

    /// <summary>Register localization into a bUnit / DI service collection.</summary>
    public static IServiceCollection AddLocalizationServices(this IServiceCollection services) =>
        services.AddLocalization(options => options.ResourcesPath = "Resources");

    /// <summary>Pin the ambient culture for the current test.</summary>
    public static void UseCulture(string culture)
    {
        var info = new CultureInfo(culture);
        CultureInfo.CurrentCulture = info;
        CultureInfo.CurrentUICulture = info;
        CultureInfo.DefaultThreadCurrentCulture = info;
        CultureInfo.DefaultThreadCurrentUICulture = info;
    }

    private static IServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();   // ResourceManagerStringLocalizerFactory needs ILoggerFactory
        services.AddLocalizationServices();
        return services.BuildServiceProvider();
    }
}
