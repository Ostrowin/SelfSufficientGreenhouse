using System.Globalization;

namespace SSGreenhouse.Server.Localization;

/// <summary>Single source of truth for which languages the dashboard offers.</summary>
public static class SupportedCultures
{
    public const string Default = "pl";

    /// <summary>Culture codes, in the order the language switcher shows them.</summary>
    public static readonly string[] Codes = ["pl", "en"];

    public static readonly CultureInfo[] All = [.. Codes.Select(c => new CultureInfo(c))];

    public static bool IsSupported(string? culture) =>
        culture is not null && Codes.Contains(culture, StringComparer.OrdinalIgnoreCase);
}
