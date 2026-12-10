using System.Globalization;

namespace DeskSlot.Core;

/// <summary>
/// A moment stored in UTC, shown in the time zone of the organisation (the tab Instellingen), without the word UTC.
/// The one place for the admin screens, so summer and winter time are always right.
/// </summary>
public static class LocalTime
{
    public const string Minutes = "yyyy-MM-dd HH:mm";
    public const string Seconds = "yyyy-MM-dd HH:mm:ss";

    public static string Format(DateTime utc, TimeZoneInfo zone, string format = Minutes) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString(format, CultureInfo.InvariantCulture);

    /// <summary>The time zone of the organisation from the scheduling settings.</summary>
    public static TimeZoneInfo Zone(ISchedulingOptionsProvider options) => TimeZoneHelper.Find(options.Current.TimeZoneId);
}
