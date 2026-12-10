using System.Globalization;

namespace DeskSlot.Core;

/// <summary>Is the appointment already in the desk calendar? From the calendar outbox (CalendarSync), not from the reservation.</summary>
public enum CalendarMark { None, Waiting, Failed }

/// <summary>A service as a column or block of the day overview.</summary>
public sealed record DayService(int Id, string Label, int SlotMinutes);

/// <summary>
/// One appointment of the day (never cancelled), as read from the database; only name and organisation of the person
/// (FO 8.2). Anonymous: made anonymous by the clean-up task; its status does not change any more.
/// Assets: the assets stored with the appointment as one text ("Laptop W22007, Smartphone G20005"), or empty.
/// </summary>
public sealed record DayEntry(Guid Id, DateTime StartUtc, DateTime EndUtc, string Name, string Organization, int ServiceId, ReservationStatus Status, CalendarMark Mark,
    bool Anonymous = false, string Assets = "");

/// <summary>An appointment ready to show: the time as text in the time zone of the settings, and the service.</summary>
public sealed record DayLine(DayEntry Entry, string Time, string ServiceLabel);

/// <summary>Part 1 of the report: one service with its appointments, early to late (empty: "Geen afspraken").</summary>
public sealed record DayServiceBlock(DayService Service, IReadOnlyList<DayLine> Lines);

public enum GridRowKind { Slot, Pause, Closed }

/// <summary>
/// A row of the day grid (part 2): the time, per column the names of the appointments that start then, and how many
/// places are taken at that moment (all services together, as they share the places) out of how many; and per column
/// the names of the appointments that started earlier and still run then (Continued; empty in a pause or
/// closed row).
/// </summary>
public sealed record GridRow(string Time, GridRowKind Kind, IReadOnlyList<IReadOnlyList<string>> Cells, int Occupied, int Places,
    IReadOnlyList<IReadOnlyList<string>> Continued);

/// <summary>Part 2: times as rows, services as columns, and the number of appointments per service.</summary>
public sealed record DayGrid(IReadOnlyList<DayService> Columns, IReadOnlyList<GridRow> Rows, IReadOnlyList<int> Totals);

/// <summary>
/// The day overview of the desk (part; FO 8.1): the same content for the screen and the PDF.
/// OutsideRetention: the day lies more than the retention period back, so nothing is shown (FO 12.3).
/// </summary>
public sealed record DayOverview(DateOnly Date, bool OutsideRetention, bool Closed, string ClosedReason, bool Filtered,
    IReadOnlyList<DayService> Shown, IReadOnlyList<DayLine> Lines, IReadOnlyList<DayServiceBlock> Blocks, DayGrid Grid)
{
    public bool Empty => Lines.Count == 0;
}

/// <summary>Limits and rules of the day overview and its PDF.</summary>
public static class DayReportRules
{
    /// <summary>Appointments are kept one year after their date (FO 8.1); older days show nothing, also before the clean-up task exists.</summary>
    public static bool WithinRetention(DateOnly date, DateOnly today) => date >= today.AddYears(-1);

    /// <summary>
    /// The fixed note about the limit of one year shows from this many days before that limit
    /// ("vlakbij": about a month).
    /// </summary>
    public const int RetentionNoteDays = 31;

    /// <summary>Older than a year, or within RetentionNoteDays of that limit: the screen and the PDF show ReportTexts.RetentionNote.</summary>
    public static bool ShowRetentionNote(DateOnly date, DateOnly today) => date < today.AddYears(-1).AddDays(RetentionNoteDays);

    /// <summary>At most this many appointments in one PDF (computing work); more: a message to choose fewer services.</summary>
    public const int MaxAppointments = 1000;

    /// <summary>The next weekday after today that is not a closed day of the settings.</summary>
    public static DateOnly NextWorkday(DateOnly today, SchedulingOptions opt)
    {
        var closed = opt.GetClosedDates();
        var d = today.AddDays(1);
        while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || closed.Contains(d)) d = d.AddDays(1);
        return d;
    }

    /// <summary>File name without personal data, for example afspraken-2026-10-22.pdf.</summary>
    public static string FileName(DateOnly date) => string.Format(CultureInfo.InvariantCulture, ReportTexts.FileName, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}

/// <summary>Builds the day overview from what the database gave; no database here, so it is tested on its own.</summary>
public static class DayOverviewBuilder
{
    /// <param name="services">The services that can be shown: the active ones and those with an appointment on this day, in their order.</param>
    /// <param name="entries">All appointments of the day that are not cancelled, of all services (the grid counts the taken places over all of them).</param>
    /// <param name="filter">The chosen services, or null: all.</param>
    public static DayOverview Build(DateOnly date, DateOnly today, IReadOnlyList<DayService> services, IReadOnlyList<DayEntry> entries,
        IReadOnlySet<int>? filter, SchedulingOptions opt, TimeZoneInfo tz, IReadOnlyList<CapacityOverride> overrides)
    {
        var filtered = filter is { Count: > 0 };
        var shown = services.Where(s => !filtered || filter!.Contains(s.Id)).ToList();
        if (!DayReportRules.WithinRetention(date, today))
            return new DayOverview(date, true, false, "", filtered, shown, new List<DayLine>(), shown.Select(s => new DayServiceBlock(s, new List<DayLine>())).ToList(),
                new DayGrid(shown, new List<GridRow>(), shown.Select(_ => 0).ToList()));

        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        var labels = shown.ToDictionary(s => s.Id, s => s.Label);
        var lines = entries.Where(e => labels.ContainsKey(e.ServiceId))
            .OrderBy(e => e.StartUtc).ThenBy(e => labels[e.ServiceId], StringComparer.CurrentCulture).ThenBy(e => e.Name, StringComparer.CurrentCulture)
            .Select(e => new DayLine(e, ReportTexts.TimeRange(Local(e.StartUtc), Local(e.EndUtc)), labels[e.ServiceId]))
            .ToList();
        var blocks = shown.Select(s => new DayServiceBlock(s, lines.Where(l => l.Entry.ServiceId == s.Id).ToList())).ToList();
        var (closed, reason) = ClosedDay(date, opt, overrides);
        return new DayOverview(date, false, closed, reason, filtered, shown, lines, blocks, Grid(date, shown, lines, entries, closed, opt, tz, overrides));
    }

    /// <summary>Closed all day: a weekend, a closed day of the settings, or 0 places during all opening hours (with its reason).</summary>
    public static (bool Closed, string Reason) ClosedDay(DateOnly date, SchedulingOptions opt, IReadOnlyList<CapacityOverride> overrides)
    {
        if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || opt.GetClosedDates().Contains(date)) return (true, "");
        var start = opt.GetOpeningStart();
        var end = opt.GetOpeningEnd();
        if (start >= end) return (true, "");
        for (var t = start; t < end; t = t.AddMinutes(5))
        {
            if (CapacityRules.PlacesFor(date, t, opt.Capacity, overrides) > 0) return (false, "");
            if (t.AddMinutes(5) <= t) break;   // past midnight
        }
        return (true, CapacityRules.Winner(date, start, overrides)?.Reason.Trim() ?? "");
    }

    private static DayGrid Grid(DateOnly date, List<DayService> shown, List<DayLine> lines, IReadOnlyList<DayEntry> all, bool closedDay,
        SchedulingOptions opt, TimeZoneInfo tz, IReadOnlyList<CapacityOverride> overrides)
    {
        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        // The times: every slot of a shown service (with the current rules), every start of an appointment (also one made
        // under other rules) and the breaks. On a day that is closed all day only the appointments.
        var times = new SortedDictionary<TimeOnly, GridRowKind>();
        if (!closedDay)
        {
            foreach (var svc in shown)
                foreach (var slot in SlotGenerator.Generate(date, new Service { SlotMinutes = svc.SlotMinutes }, opt, tz))
                    times[TimeOnly.FromDateTime(Local(slot.StartUtc))] = GridRowKind.Slot;
            foreach (var b in opt.GetBreaks()) times.TryAdd(b.From, GridRowKind.Pause);
        }
        foreach (var l in lines) times[TimeOnly.FromDateTime(Local(l.Entry.StartUtc))] = GridRowKind.Slot;

        var breaks = opt.GetBreaks();
        var allLocal = all.Select(e => (Start: Local(e.StartUtc), End: Local(e.EndUtc))).ToList();
        var rows = new List<GridRow>();
        foreach (var (t, kind) in times)
        {
            var at = date.ToDateTime(t);
            var cells = shown.Select(s => (IReadOnlyList<string>)lines
                .Where(l => l.Entry.ServiceId == s.Id && TimeOnly.FromDateTime(Local(l.Entry.StartUtc)) == t)
                .Select(l => l.Entry.Name).ToList()).ToList();
            // An appointment that started in an earlier row and still runs at this time, [start, end)
            // without the margin (the same rule as the column Bezet), per service in the order of their start.
            var continued = shown.Select(s => (IReadOnlyList<string>)lines
                .Where(l => l.Entry.ServiceId == s.Id && Local(l.Entry.StartUtc) < at && at < Local(l.Entry.EndUtc))
                .OrderBy(l => l.Entry.StartUtc).Select(l => l.Entry.Name).ToList()).ToList();
            var places = CapacityRules.PlacesFor(date, t, opt.Capacity, overrides);
            var occupied = allLocal.Count(e => e.Start <= at && at < e.End);
            var rowKind = kind == GridRowKind.Pause && cells.All(c => c.Count == 0) ? GridRowKind.Pause
                : places == 0 && cells.All(c => c.Count == 0) ? GridRowKind.Closed : GridRowKind.Slot;
            var label = rowKind == GridRowKind.Pause
                ? ReportTexts.TimeRange(at, date.ToDateTime(breaks.First(b => b.From == t).To))
                : ReportTexts.Time(at);
            // A pause or closed row stays as it is (only a start there makes it a slot row); a continuing appointment is not
            // shown in it and continues in the next slot row.
            rows.Add(new GridRow(label, rowKind, cells, occupied, places, rowKind == GridRowKind.Slot ? continued : shown.Select(_ => (IReadOnlyList<string>)Array.Empty<string>()).ToList()));
        }
        return new DayGrid(shown, rows, shown.Select(s => lines.Count(l => l.Entry.ServiceId == s.Id)).ToList());
    }
}

/// <summary>
/// Texts of the day overview and its PDF (one place, whole sentences with placeholders, notations through
/// the culture). The screen has its own list (DAY_TXT in admin.js). Both move to the language file.
/// </summary>
public static class ReportTexts
{
    /// <summary>The culture of the dates and times in the report; fixed Dutch until the language file.</summary>
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");

    public static string Time(DateTime local) => local.ToString("t", Culture);
    /// <summary>{0} = start, {1} = end.</summary>
    public const string TimeRangeText = "{0} – {1}";
    public static string TimeRange(DateTime start, DateTime end) => string.Format(Culture, TimeRangeText, Time(start), Time(end));
    /// <summary>The date written out, for example "donderdag 15 oktober 2026".</summary>
    public static string LongDate(DateOnly date) => date.ToString("dddd d MMMM yyyy", Culture);
    /// <summary>{0} = the date written out, {1} = the time.</summary>
    public const string DateAndTimeText = "{0} om {1}";
    /// <summary>A moment in the notation of the tab Afspraken, for example "donderdag 5 november 2026 om 20:39".</summary>
    public static string DateAndTime(DateTime utc, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        return string.Format(Culture, DateAndTimeText, LongDate(DateOnly.FromDateTime(local)), Time(local));
    }

    public const string ReportName = "Afspraken per dag";
    /// <summary>{0} = the date written out.</summary>
    public const string Title = "Afspraken {0}";
    /// <summary>{0} = date, {1} = time of printing.</summary>
    public const string Printed = "Afgedrukt op {0} om {1}";
    /// <summary>{0} = page number, {1} = number of pages.</summary>
    public const string Page = "Pagina {0} van {1}";
    /// <summary>{0} = the chosen services.</summary>
    public const string Filter = "Diensten: {0}";
    public const string AllServices = "Alle diensten";
    public const string PartServices = "Deel 1: per dienst";
    public const string PartGrid = "Deel 2: dagoverzicht";
    /// <summary>{0} = page part of the grid, {1} = number of parts (many services: the columns over more pages).</summary>
    public const string PartGridMore = "Deel 2: dagoverzicht ({0} van {1})";
    /// <summary>{0} = service, {1} = number of appointments.</summary>
    public const string ServiceHeading = "{0}: {1} afspraken";
    public const string ServiceHeadingOne = "{0}: 1 afspraak";
    public const string NoAppointmentsService = "Geen afspraken";
    public const string Empty = "Er zijn geen afspraken op deze dag.";
    /// <summary>
    /// The day overview and the PDF stay limited to one year back, whatever the retention period;
    /// the tab Overzicht en export follows the retention period.
    /// </summary>
    public const string RetentionNote = "Het dagoverzicht en de PDF tonen hooguit een jaar terug; oudere afspraken staan op de pagina Overzicht en export.";
    /// <summary>{0} = reason of the closing.</summary>
    public const string ClosedReason = "De balie is gesloten: {0}.";
    public const string ClosedNoReason = "De balie is gesloten.";
    public static string ClosedText(string reason) => reason.Length == 0 ? ClosedNoReason : string.Format(Culture, ClosedReason, reason.TrimEnd('.'));

    public const string ColTime = "Tijd";
    public const string ColName = "Naam";
    /// <summary>The name of an appointment made anonymous by the clean-up task: it still counts.</summary>
    public const string Anonymous = "(geanonimiseerd)";
    public const string ColOrganization = "Organisatie";
    /// <summary>The assets stored with the appointment; the column is only there when the day has any.</summary>
    public const string ColAssets = "Middelen";
    public const string ColStatus = "Status";
    public const string ColPresent = "Aanwezig";
    public const string ColOccupied = "Bezet";
    public const string Total = "Totaal";
    public const string Pause = "Pauze";
    public const string Closed = "Gesloten";
    /// <summary>{0} = taken places, {1} = places.</summary>
    public const string Occupied = "{0} van {1}";
    /// <summary>
    /// An appointment that started in an earlier row and still runs, in each next row of the day grid;
    /// {0} = the name. The arrow is in Liberation Sans, so it reads without colour too.
    /// </summary>
    public const string Continued = "↓ {0}";

    public static string Status(ReservationStatus s) => s switch
    {
        ReservationStatus.Booked => "Geboekt",
        ReservationStatus.Attended => "Verschenen",
        ReservationStatus.NoShow => "Niet verschenen",
        ReservationStatus.Unregistered => "Niet geregistreerd",
        ReservationStatus.Cancelled => "Geannuleerd",
        _ => s.ToString()
    };

    /// <summary>The marking of an appointment that is not (yet) in the desk calendar (FO 8.1).</summary>
    public static string Mark(CalendarMark m) => m switch
    {
        CalendarMark.Waiting => "nog niet in de agenda",
        CalendarMark.Failed => "niet in de agenda: versturen mislukt",
        _ => ""
    };
    /// <summary>{0} = status, {1} = marking.</summary>
    public const string StatusWithMark = "{0} ({1})";
    public static string StatusText(ReservationStatus s, CalendarMark m) => m == CalendarMark.None ? Status(s) : string.Format(Culture, StatusWithMark, Status(s), Mark(m));

    /// <summary>{0} = yyyy-MM-dd.</summary>
    public const string FileName = "afspraken-{0}.pdf";

    // ---- server messages ----
    /// <summary>{0} = the maximum.</summary>
    public const string TooManyAppointments = "Dit rapport zou meer dan {0} afspraken bevatten. Kies een of meer diensten om het kleiner te maken.";
    public const string BadDate = "Kies een geldige datum.";
    public const string BadServices = "De keuze van diensten is ongeldig.";

    // ---- audit (FO 8.2: who, which report, which day; never names of clients) ----
}
