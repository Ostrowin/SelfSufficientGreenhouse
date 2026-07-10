using Microsoft.Extensions.Localization;

namespace SSGreenhouse.Server.Localization;

/// <summary>
/// Human-readable durations ("12 min", "12 min temu"). Lived in three components as
/// copy-pasted private helpers; localization made a single home worth it.
/// </summary>
public static class TimeFormat
{
    /// <summary>Coarse duration: seconds → minutes → hours → days.</summary>
    public static string Duration(TimeSpan span, IStringLocalizer localizer) =>
        span.TotalSeconds < 60 ? localizer["Time.Seconds", (int)span.TotalSeconds]
        : span.TotalMinutes < 60 ? localizer["Time.Minutes", (int)span.TotalMinutes]
        : span.TotalHours < 24 ? localizer["Time.Hours", (int)span.TotalHours]
        : localizer["Time.Days", (int)span.TotalDays];

    /// <summary>"12 min temu" / "12 min ago".</summary>
    public static string Ago(TimeSpan span, IStringLocalizer localizer) =>
        localizer["Time.Ago", Duration(span, localizer)];

    /// <summary>"12 min temu" for a timestamp; an em dash when there is none.</summary>
    public static string AgoOrDash(DateTimeOffset? timestamp, IStringLocalizer localizer)
    {
        if (timestamp is null) return "—";

        var span = DateTimeOffset.UtcNow - timestamp.Value;
        return span < TimeSpan.Zero ? localizer["Time.JustNow"] : Ago(span, localizer);
    }
}
