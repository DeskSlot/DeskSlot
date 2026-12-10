using System.Globalization;

namespace DeskSlot.Core;

/// <summary>A closed day in new rules with this many appointments (Booked, not yet over) on it.</summary>
public record ClosedDayBookings(DateOnly Date, int Count);

/// <summary>
/// The warning before saving rules that close a day with appointments on it. Only days that are
/// new in the closed days count: a day that was already closed and stays closed gives no warning again. Saving never
/// cancels or moves an appointment; the admin does that himself.
/// </summary>
public static class ClosedDays
{
    /// <summary>The closed days of <paramref name="next"/> that are not closed in <paramref name="current"/>.</summary>
    public static IReadOnlyList<DateOnly> NewlyClosed(SchedulingOptions current, SchedulingOptions next)
    {
        var before = current.GetClosedDates();
        return next.GetClosedDates().Where(d => !before.Contains(d)).Order().ToList();
    }
}

/// <summary>Texts of the warning about closed days with appointments, in one place.</summary>
public static class ClosedDayTexts
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");
    public const string DateFormat = "dddd d MMMM yyyy";

    public const string IntroOne = "Let op: je sluit 1 dag waarop nog afspraken staan.";
    public const string IntroMany = "Let op: je sluit {0} dagen waarop nog afspraken staan.";
    // {0} = the day, written out; {1} = the number of appointments.
    public const string LineOne = "{0}: 1 afspraak";
    public const string LineMany = "{0}: {1} afspraken";
    public const string Footer = "De afspraken blijven staan: er wordt niets geannuleerd of verzet, en de gebruikers krijgen geen bericht. Annuleer ze daarna op de pagina Afspraken met Alle afspraken van deze dag annuleren; de gebruikers krijgen dan een afzegging en kunnen zelf een nieuwe afspraak maken. Toch opslaan?";

    public static string Intro(int days) => string.Format(Culture, Plural.Pick(days, IntroOne, IntroMany), days);

    public static string Line(ClosedDayBookings d) =>
        string.Format(Culture, Plural.Pick(d.Count, LineOne, LineMany), d.Date.ToString(DateFormat, Culture), d.Count);
}
