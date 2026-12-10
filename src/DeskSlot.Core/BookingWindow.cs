using System.Globalization;

namespace DeskSlot.Core;

/// <summary>
/// The booking window: from today + MinDaysAhead to today + MaxWeeksAhead × 7, both days included, in calendar days.
/// The one place of this calculation; BookingService.Window and SlotGenerator.IsBookableDay use it.
/// </summary>
public static class BookingWindow
{
    /// <summary>A window shorter than this many calendar days asks for confirmation before it is saved.</summary>
    public const int ShortWarningDays = 7;

    public static (DateOnly From, DateOnly To) For(DateOnly today, SchedulingOptions o) =>
        (today.AddDays(o.MinDaysAhead), today.AddDays(o.MaxWeeksAhead * 7));

    /// <summary>The number of calendar days in the window; 0 or less means nothing can be booked.</summary>
    public static int Days(SchedulingOptions o) => o.MaxWeeksAhead * 7 - o.MinDaysAhead + 1;

    public static bool IsEmpty(SchedulingOptions o) => Days(o) <= 0;

    /// <summary>1 to 6 calendar days: allowed, but only after the admin confirms it.</summary>
    public static bool IsShort(SchedulingOptions o) => Days(o) is >= 1 and < ShortWarningDays;
}

/// <summary>Texts about the booking window, in one place.</summary>
public static class BookingWindowTexts
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");
    public const string DateFormat = "dddd d MMMM yyyy";

    /// <summary>The error code of the 409 answer when a short window needs confirmation.</summary>
    public const string ConfirmCode = "ConfirmShortWindow";

    // {0} = weeks, {1} = weeks × 7, {2} = MinDaysAhead.
    public const string EmptyOneWeek = "Maximaal weken vooruit (1 week, dus {1} dagen) is korter dan Minimaal dagen vooruit ({2}). Er zou dan niets te boeken zijn.";
    public const string EmptyWeeks = "Maximaal weken vooruit ({0} weken, dus {1} dagen) is korter dan Minimaal dagen vooruit ({2}). Er zou dan niets te boeken zijn.";
    // {0} = number of days, {1} = first day, {2} = last day.
    public const string ShortOneDay = "Met deze waarden kunnen gebruikers maar 1 dag vooruit kiezen ({1}). Is dat de bedoeling?";
    public const string ShortDays = "Met deze waarden kunnen gebruikers maar {0} dagen vooruit kiezen (van {1} tot en met {2}). Is dat de bedoeling?";
    // On the tab when the saved values already give an empty window. {0} = the reason (Empty...).
    public const string SavedEmpty = "Het boekingsvenster is nu leeg: geen enkele dienst is te boeken. {0} Pas de waarden aan en sla op.";

    public static string Empty(SchedulingOptions o) =>
        string.Format(Culture, Plural.Pick(o.MaxWeeksAhead, EmptyOneWeek, EmptyWeeks), o.MaxWeeksAhead, o.MaxWeeksAhead * 7, o.MinDaysAhead);

    public static string Short(SchedulingOptions o, DateOnly today)
    {
        var (from, to) = BookingWindow.For(today, o);
        var days = BookingWindow.Days(o);
        return string.Format(Culture, Plural.Pick(days, ShortOneDay, ShortDays), days, from.ToString(DateFormat, Culture), to.ToString(DateFormat, Culture));
    }
}
