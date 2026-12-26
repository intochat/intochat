using IntoChat.Sdk.Settings;
using System.Globalization;

namespace IntoChat.Software.Settings.Internal.Settings.Rendering;

internal sealed class UiFormat(AppearanceSettings appearance, TimeProvider? clock = null) : IUiFormat
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    public const string LanguageNote = "Language is saved for Ino and future translations, but interface text is still English.";

    public string Date(DateTimeOffset value)
    {
        var local = InZone(value);
        return appearance.DateFormat.Trim() switch
        {
            "2026-10-17" => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "10/17/2026" => local.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture),
            _ => local.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
        };
    }

    public string Time(DateTimeOffset value) => InZone(value).ToString("HH:mm", CultureInfo.InvariantCulture);

    public string TimeZoneLabel
    {
        get
        {
            var zone = Zone(appearance.TimeZone);
            var offset = zone.GetUtcOffset(_clock.GetUtcNow());
            if (offset == TimeSpan.Zero)
            {
                return string.Equals(zone.Id, "UTC", StringComparison.OrdinalIgnoreCase) ? "UTC" : $"{zone.Id} (UTC)";
            }

            var sign = offset < TimeSpan.Zero ? "-" : "+";
            var absolute = offset.Duration();
            var hours = absolute.Hours + (absolute.Days * 24);
            return $"{zone.Id} (UTC{sign}{hours:00}:{absolute.Minutes:00})";
        }
    }

    public static string Preview(IUiFormat format, DateTimeOffset now) => $"{format.Date(now)}  {format.Time(now)}  {format.TimeZoneLabel}";
    private DateTimeOffset InZone(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Zone(appearance.TimeZone));
    private static TimeZoneInfo Zone(string? id)
        => string.IsNullOrWhiteSpace(id) ? TimeZoneInfo.Utc : TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out var zone) ? zone! : TimeZoneInfo.Utc;
}