using System.Globalization;

namespace DeskSlot.Core;

// The extra PDF reports of the desk (FO 8.3): week overview, occupancy and progress,
// no-shows and conflicts. Like DayOverview: the builders get what the database gave and decide the content, so they
// are tested without a database and without a PDF. Per client only name and organisation (FO 8.2).

/// <summary>An appointment as the reports read it (cancelled ones only for the progress report).</summary>
public sealed record ReportEntry(Guid Id, DateTime StartUtc, DateTime EndUtc, int ServiceId, ReservationStatus Status,
    string Name, string Organization, string Sam, DateTime CreatedUtc, CancelledBy CancelledBy = CancelledBy.None)
{
    /// <summary>Made anonymous by the clean-up task: no name or user key any more.</summary>
    public bool Anonymous => Name.Length == 0 || Sam.Length == 0;
}

// ---------- 1. week overview ----------

/// <summary>
/// One day of the week overview: per service (in the order of Services) the number of appointments, the total, the
/// occupancy in percent (null on a closed day or without places) and the deviating numbers of places of that day.
/// </summary>
public sealed record WeekDay(DateOnly Date, bool Closed, string ClosedReason, IReadOnlyList<int> PerService, int Total, int? Percent,
    IReadOnlyList<string> Deviations);

public sealed record WeekReport(DateOnly Monday, IReadOnlyList<DayService> Services, IReadOnlyList<WeekDay> Days, IReadOnlyList<int> ServiceTotals, int Total)
{
    public DateOnly Friday => Monday.AddDays(4);
    public bool Empty => Total == 0;
    /// <summary>
    /// Something to show in the table of a week without appointments: a closed day or a deviating
    /// number of places. Without it, a week without appointments shows only the sentence, not a table with only zeros.
    /// </summary>
    public bool HasDayNotes => Days.Any(d => d.Closed || d.Deviations.Count > 0);
}

// ---------- 2. occupancy and progress ----------

/// <summary>
/// Counts per service. Booked: still to come (status Booked, not yet over). ToRegister: Booked but over, without a
/// registration yet (it becomes Niet geregistreerd at the next booking of that person). The cancelled
/// appointments per kind: by the user, by the desk, and Moved (the old row of a change: not a
/// cancellation, the appointment goes on at another time). Total counts every row, so the columns add up to it.
/// </summary>
public sealed record ProgressRow(string Label, int Booked, int ToRegister, int Attended, int NoShow, int Unregistered,
    int CancelledByUser, int CancelledByDesk, int Moved)
{
    public int Total => Booked + ToRegister + Attended + NoShow + Unregistered + CancelledByUser + CancelledByDesk + Moved;
}

public sealed record ProgressReport(DateOnly From, DateOnly To, IReadOnlyList<ProgressRow> Rows, ProgressRow Totals)
{
    public bool Empty => Totals.Total == 0;
}

// ---------- 3. no-shows ----------

/// <summary>What happened with "Opnieuw uitnodigen" for one appointment, as the report shows it.</summary>
public sealed record InvitationState(ReminderState State, DateTime? SentUtc);

/// <summary>
/// One appointment with status Niet verschenen. Count: how often this person did not show up in total (what the
/// retention period still keeps; null when anonymous). NewAppointment: the person booked this service again after it.
/// </summary>
public sealed record NoShowLine(DateOnly Date, string Time, string Service, string Name, string Organization, int? Count, string Invitation, bool NewAppointment);

public sealed record NoShowReport(DateOnly From, DateOnly To, IReadOnlyList<NoShowLine> Lines)
{
    public bool Empty => Lines.Count == 0;
}

// ---------- 4. conflicts ----------

/// <summary>Why an appointment no longer fits the rules.</summary>
public enum ConflictKind { ClosedDay, Pause, OutsideHours, Overbooked }

public sealed record ConflictLine(DateOnly Date, string Time, string Service, string Name, string Organization, IReadOnlyList<ConflictKind> Kinds);

public sealed record ConflictReport(DateOnly From, IReadOnlyList<ConflictLine> Lines)
{
    public bool Empty => Lines.Count == 0;
}

/// <summary>Limits and defaults of the extra reports.</summary>
public static class PeriodReportRules
{
    /// <summary>At most this many rows in a list (no-shows, conflicts): more gives a message to choose a shorter period. Like DayReportRules.MaxAppointments.</summary>
    public const int MaxRows = 1000;

    /// <summary>At most this many appointments counted in the week or progress report (the limit of the export).</summary>
    public const int MaxEntries = 50_000;

    /// <summary>The longest period that can be chosen (the longest retention period, 60 months).</summary>
    public const int MaxDays = 366 * 5;

    /// <summary>The default period of the no-show report: the last 30 days up to today.</summary>
    public const int NoShowDefaultDays = 30;

    /// <summary>The occupancy is measured in steps of this many minutes within the opening hours, without the breaks.</summary>
    public const int StepMinutes = 5;

    public static DateOnly MondayOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>The week number by ISO 8601 (the week with the first Thursday of the year is week 1), as on Dutch calendars.</summary>
    public static int WeekNumber(DateOnly date) => ISOWeek.GetWeekOfYear(date.ToDateTime(TimeOnly.MinValue));

    /// <summary>The Monday of the week before or after (the week picker: Vorige week, Volgende week).</summary>
    public static DateOnly ShiftWeek(DateOnly monday, int weeks) => MondayOf(monday).AddDays(7 * weeks);

    /// <summary>A period is valid when From is not after To and it is not longer than MaxDays.</summary>
    public static bool ValidPeriod(DateOnly from, DateOnly to) => from <= to && to.DayNumber - from.DayNumber < MaxDays;

    /// <summary>File names without personal data: only the kind and the period.</summary>
    public static string FileName(string kind, DateOnly from, DateOnly to) =>
        string.Format(CultureInfo.InvariantCulture, PeriodReportTexts.FileName, kind, D(from), D(to));

    public static string FileName(string kind, DateOnly from) =>
        string.Format(CultureInfo.InvariantCulture, PeriodReportTexts.FileNameFrom, kind, D(from));

    public static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public static class PeriodReportBuilder
{
    private static DateTime Local(DateTime utc, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);

    // ---------- 1. week overview ----------

    /// <param name="services">The services to show: the active ones and those with an appointment in the week.</param>
    /// <param name="entries">The appointments of the week that are not cancelled (like the day overview).</param>
    public static WeekReport Week(DateOnly monday, IReadOnlyList<DayService> services, IReadOnlyList<ReportEntry> entries,
        SchedulingOptions opt, TimeZoneInfo tz, IReadOnlyList<CapacityOverride> overrides)
    {
        var days = new List<WeekDay>();
        for (var i = 0; i < 5; i++)
        {
            var date = monday.AddDays(i);
            var ofDay = entries.Where(e => DateOnly.FromDateTime(Local(e.StartUtc, tz)) == date).ToList();
            var per = services.Select(s => ofDay.Count(e => e.ServiceId == s.Id)).ToList();
            var (closed, reason) = DayOverviewBuilder.ClosedDay(date, opt, overrides);
            days.Add(new WeekDay(date, closed, reason, per, per.Sum(), closed ? null : Occupancy(date, ofDay, opt, tz, overrides),
                closed ? new List<string>() : Deviations(date, opt, overrides)));
        }
        var totals = services.Select((_, k) => days.Sum(d => d.PerService[k])).ToList();
        return new WeekReport(monday, services, days, totals, totals.Sum());
    }

    /// <summary>
    /// The occupancy of a day: per step of five minutes within the opening hours (not in a break) the taken places
    /// (appointments that run then, at most the places) against the places of that moment by the rules, with the
    /// deviations of that day (CapacityRules.PlacesFor). Null when the day has no places at all.
    /// </summary>
    public static int? Occupancy(DateOnly date, IReadOnlyList<ReportEntry> ofDay, SchedulingOptions opt, TimeZoneInfo tz, IReadOnlyList<CapacityOverride> overrides)
    {
        var start = opt.GetOpeningStart();
        var end = opt.GetOpeningEnd();
        var breaks = opt.GetBreaks();
        var local = ofDay.Select(e => (Start: Local(e.StartUtc, tz), End: Local(e.EndUtc, tz))).ToList();
        long available = 0, taken = 0;
        for (var t = start; t < end; t = t.AddMinutes(PeriodReportRules.StepMinutes))
        {
            if (breaks.Any(b => t >= b.From && t < b.To)) continue;
            var places = CapacityRules.PlacesFor(date, t, opt.Capacity, overrides);
            var at = date.ToDateTime(t);
            available += places;
            taken += Math.Min(places, local.Count(e => e.Start <= at && at < e.End));
            if (t.AddMinutes(PeriodReportRules.StepMinutes) <= t) break;   // past midnight
        }
        return available == 0 ? null : (int)Math.Round(100.0 * taken / available, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// The deviating numbers of places that apply on this day: an override for this date, or for this
    /// weekday within its period, with its part of the day and its reason. Without them the percentage cannot be read.
    /// </summary>
    public static List<string> Deviations(DateOnly date, SchedulingOptions opt, IReadOnlyList<CapacityOverride> overrides)
    {
        var list = new List<string>();
        foreach (var o in overrides
                     .Where(o => o.Date == date || (o.Date is null && o.Weekday == (int)date.DayOfWeek
                                 && (o.ValidFrom is null || date >= o.ValidFrom) && (o.ValidUntil is null || date <= o.ValidUntil)))
                     .OrderBy(o => o.From ?? TimeOnly.MinValue))
        {
            var places = string.Format(PeriodReportTexts.Culture, Plural.Pick(o.Places, PeriodReportTexts.PlacesOne, PeriodReportTexts.Places), o.Places);
            var text = o.From is null && o.To is null
                ? string.Format(PeriodReportTexts.Culture, PeriodReportTexts.DeviationWholeDay, places)
                : string.Format(PeriodReportTexts.Culture, PeriodReportTexts.DeviationPart,
                    ReportTexts.Time(date.ToDateTime(o.From ?? opt.GetOpeningStart())), ReportTexts.Time(date.ToDateTime(o.To ?? opt.GetOpeningEnd())), places);
            var reason = o.Reason.Trim().TrimEnd('.');
            list.Add(reason.Length == 0 ? text : string.Format(PeriodReportTexts.Culture, PeriodReportTexts.DeviationReason, text, reason));
        }
        return list;
    }

    // ---------- 2. occupancy and progress ----------

    /// <param name="entries">All appointments of the period, also the cancelled ones.</param>
    public static ProgressReport Progress(DateOnly from, DateOnly to, IReadOnlyList<DayService> services, IReadOnlyList<ReportEntry> entries, DateTime nowUtc)
    {
        ProgressRow Count(string label, IEnumerable<ReportEntry> e)
        {
            var l = e.ToList();
            return new ProgressRow(label,
                l.Count(x => x.Status == ReservationStatus.Booked && x.EndUtc > nowUtc),
                l.Count(x => x.Status == ReservationStatus.Booked && x.EndUtc <= nowUtc),
                l.Count(x => x.Status == ReservationStatus.Attended),
                l.Count(x => x.Status == ReservationStatus.NoShow),
                l.Count(x => x.Status == ReservationStatus.Unregistered),
                // A cancelled row from before the column (CancelledBy.None) counts as the user.
                l.Count(x => x.Status == ReservationStatus.Cancelled && x.CancelledBy is CancelledBy.User or CancelledBy.None),
                l.Count(x => x.Status == ReservationStatus.Cancelled && x.CancelledBy == CancelledBy.Desk),
                l.Count(x => x.Status == ReservationStatus.Cancelled && x.CancelledBy == CancelledBy.Moved));
        }
        var rows = services.Select(s => Count(s.Label, entries.Where(e => e.ServiceId == s.Id))).ToList();
        return new ProgressReport(from, to, rows, Count(ReportTexts.Total, entries.Where(e => services.Any(s => s.Id == e.ServiceId))));
    }

    // ---------- 3. no-shows ----------

    /// <param name="noShows">The appointments with status NoShow in the period.</param>
    /// <param name="countPerPerson">Per user key the number of NoShow appointments in the database.</param>
    /// <param name="invitations">Per appointment the invitation, if the desk asked for one.</param>
    /// <param name="laterBookings">Per user key the (service, made at) of their appointments that are not cancelled.</param>
    public static NoShowReport NoShows(DateOnly from, DateOnly to, IReadOnlyList<ReportEntry> noShows, IReadOnlyDictionary<int, string> labels,
        IReadOnlyDictionary<string, int> countPerPerson, IReadOnlyDictionary<Guid, InvitationState> invitations,
        IReadOnlyDictionary<string, List<(int ServiceId, DateTime CreatedUtc)>> laterBookings, TimeZoneInfo tz)
    {
        var lines = noShows.OrderBy(e => e.StartUtc).ThenBy(e => e.Name, StringComparer.CurrentCulture).Select(e =>
        {
            var start = Local(e.StartUtc, tz);
            var anonymous = e.Anonymous;
            var again = !anonymous && laterBookings.TryGetValue(e.Sam, out var later) && later.Any(b => b.ServiceId == e.ServiceId && b.CreatedUtc > e.StartUtc);
            return new NoShowLine(DateOnly.FromDateTime(start), ReportTexts.Time(start), labels.GetValueOrDefault(e.ServiceId, ""),
                anonymous ? ReportTexts.Anonymous : e.Name, anonymous ? "" : e.Organization,
                anonymous ? null : countPerPerson.GetValueOrDefault(e.Sam, 1),
                InvitationText(invitations.TryGetValue(e.Id, out var i) ? i : null, tz), again);
        }).ToList();
        return new NoShowReport(from, to, lines);
    }

    public static string InvitationText(InvitationState? i, TimeZoneInfo tz) => i is null ? PeriodReportTexts.InviteNone : i.State switch
    {
        ReminderState.Sent when i.SentUtc is { } s => string.Format(PeriodReportTexts.Culture, PeriodReportTexts.InviteSent, ReportTexts.DateAndTime(s, tz)),
        ReminderState.Sent => PeriodReportTexts.InviteSentNoDate,
        ReminderState.Pending => PeriodReportTexts.InvitePending,
        ReminderState.Failed => PeriodReportTexts.InviteFailed,
        _ => PeriodReportTexts.InviteSkipped
    };

    // ---------- 4. conflicts ----------

    /// <summary>
    /// Booked appointments that are not over and no longer fit the current rules. The existing checks, not a second
    /// version of the rules: a closed day as the day overview sees it (DayOverviewBuilder.ClosedDay: a weekend, a closed
    /// day, or 0 places all day), the appointment itself, [start, end), in a break or outside the opening hours (the
    /// checks of SlotGenerator), and the overbooked moments of the warning of the tab Regels en capaciteit
    /// (BookingService.GetOverbookedAsync). A start off the current step of start times is no conflict, so
    /// appointments made under an earlier grid stay quiet. Blocks in the desk calendar are not read.
    /// </summary>
    /// <param name="overbooked">The overbooked moments now: (local date, "HH:mm").</param>
    public static ConflictReport Conflicts(DateOnly from, IReadOnlyList<ReportEntry> booked, IReadOnlyDictionary<int, Service> services,
        IReadOnlySet<(DateOnly Date, string Time)> overbooked, SchedulingOptions opt, TimeZoneInfo tz, IReadOnlyList<CapacityOverride> overrides)
    {
        var breaks = opt.GetBreaks();
        var lines = new List<ConflictLine>();
        foreach (var e in booked.OrderBy(e => e.StartUtc).ThenBy(e => e.Name, StringComparer.CurrentCulture))
        {
            if (!services.TryGetValue(e.ServiceId, out var svc)) continue;
            var start = Local(e.StartUtc, tz);
            var end = Local(e.EndUtc, tz);
            var date = DateOnly.FromDateTime(start);
            var kinds = new List<ConflictKind>();
            if (DayOverviewBuilder.ClosedDay(date, opt, overrides).Closed) kinds.Add(ConflictKind.ClosedDay);
            else
            {
                var s = start.TimeOfDay;
                var t = end.Date > start.Date ? TimeSpan.FromDays(1) : end.TimeOfDay;
                if (SlotGenerator.TouchesBreak(s, t, breaks)) kinds.Add(ConflictKind.Pause);
                else if (!SlotGenerator.WithinOpening(s, t, opt)) kinds.Add(ConflictKind.OutsideHours);
            }
            if (overbooked.Contains((date, start.ToString("HH:mm", CultureInfo.InvariantCulture)))) kinds.Add(ConflictKind.Overbooked);
            if (kinds.Count == 0) continue;
            lines.Add(new ConflictLine(date, ReportTexts.TimeRange(start, end), ServiceNaming.Label(svc.Name, svc.Subtitle),
                e.Anonymous ? ReportTexts.Anonymous : e.Name, e.Anonymous ? "" : e.Organization, kinds));
        }
        return new ConflictReport(from, lines);
    }
}

/// <summary>
/// Texts of the extra reports (one place, whole sentences with placeholders, notations through the culture
/// of ReportTexts). The screen has its own list (REP_TXT in admin.js). Both move to the language file.
/// </summary>
public static class PeriodReportTexts
{
    public static CultureInfo Culture => ReportTexts.Culture;

    /// <summary>{0} = the date written out.</summary>
    public static string Long(DateOnly d) => ReportTexts.LongDate(d);
    /// <summary>{0} = from, {1} = to (both written out).</summary>
    public const string PeriodText = "{0} tot en met {1}";
    public static string Period(DateOnly from, DateOnly to) => string.Format(Culture, PeriodText, Long(from), Long(to));

    /// <summary>
    /// Monday to Friday of a week, short where the month or year is the same:
    /// "maandag 9 {sep} vrijdag 13 november 2026", "maandag 30 november {sep} vrijdag 4 december 2026", or both dates in
    /// full over the turn of the year.
    /// The screen (REP_TXT.weekLabel in admin.js) writes it the same way; a screen test compares both.
    /// </summary>
    public static string WeekRange(DateOnly monday, string separator)
    {
        var friday = monday.AddDays(4);
        var first = monday.Year != friday.Year ? monday.ToString("dddd d MMMM yyyy", Culture)
            : monday.Month != friday.Month ? monday.ToString("dddd d MMMM", Culture) : monday.ToString("dddd d", Culture);
        return string.Format(Culture, WeekRangeText, first, separator, friday.ToString("dddd d MMMM yyyy", Culture));
    }
    /// <summary>{0} = Monday, {1} = the separator, {2} = Friday.</summary>
    public const string WeekRangeText = "{0} {1} {2}";
    public const string Through = "tot en met";
    public const string ThroughShort = "t/m";
    /// <summary>{0} = the ISO week number, {1} = the range. The label of the week picker on the screen.</summary>
    public const string WeekLabelText = "Week {0}: {1}";
    public static string WeekLabel(DateOnly monday) =>
        string.Format(Culture, WeekLabelText, PeriodReportRules.WeekNumber(monday), WeekRange(monday, ThroughShort));

    // ---- report names (also in the audit line) ----
    public const string WeekName = "Weekoverzicht";
    public const string ProgressName = "Bezetting en voortgang";
    public const string NoShowName = "Niet verschenen";
    public const string ConflictName = "Conflicten";

    // ---- titles ----
    /// <summary>{0} = the ISO week number, {1} = Monday to Friday (WeekRange with "tot en met").</summary>
    public const string WeekTitle = "Weekoverzicht week {0}: {1}";
    public static string WeekTitleOf(DateOnly monday) =>
        string.Format(Culture, WeekTitle, PeriodReportRules.WeekNumber(monday), WeekRange(monday, Through));
    /// <summary>{0} = the period.</summary>
    public const string ProgressTitle = "Bezetting en voortgang, {0}";
    public const string NoShowTitle = "Niet verschenen, {0}";
    /// <summary>{0} = today written out.</summary>
    public const string ConflictTitle = "Conflicten met de regels, vanaf {0}";

    // ---- leads under the title ----
    public const string WeekLead = "Per dag het aantal afspraken per dienst (zonder geannuleerde) en de bezetting: de bezette plekken tegenover alle plekken van die dag volgens de regels, per vijf minuten binnen de openingstijden, zonder pauzes.";
    public const string ProgressLead = "Per dienst de afspraken in deze periode naar status. Een verzette afspraak (de gebruiker koos een andere tijd) staat bij Verzet en telt niet als annulering. Nog niet ingepland (gebruikers zonder afspraak) staat er niet in: dat kan pas met de koppeling met TOPdesk.";
    public const string NoShowLead = "De afspraken met de status Niet verschenen, om opnieuw uit te nodigen. Alleen ter informatie: niet verschijnen heeft geen gevolgen.";
    public const string ConflictLead = "Geboekte afspraken die nog moeten komen en niet meer passen bij de regels. Blokkades in de agenda van de balie staan hier niet in.";

    // ---- week ----
    public const string ColDay = "Dag";
    public const string ColOccupancy = "Bezetting";
    /// <summary>{0} = a percentage.</summary>
    public const string Percent = "{0}%";
    public const string NoPlaces = "geen plekken";
    public const string ClosedCell = "Gesloten";
    /// <summary>{0} = the deviations of the day, joined with "; ".</summary>
    public const string DeviationsLine = "Afwijkend aantal plekken: {0}";
    /// <summary>{0} = number of places.</summary>
    public const string Places = "{0} plekken";
    public const string PlacesOne = "1 plek";
    /// <summary>{0} = "n plekken".</summary>
    public const string DeviationWholeDay = "hele dag {0}";
    /// <summary>{0} = from, {1} = to, {2} = "n plekken".</summary>
    public const string DeviationPart = "{0} – {1} {2}";
    /// <summary>{0} = the deviation, {1} = its reason.</summary>
    public const string DeviationReason = "{0} ({1})";
    public const string EmptyWeek = "Er zijn geen afspraken in deze week.";

    // ---- progress ----
    public const string ColService = "Dienst";
    public const string ColBooked = "Gereserveerd";
    public const string ColToRegister = "Voorbij, nog niet geregistreerd";
    public const string ColAttended = "Verschenen";
    public const string ColNoShow = "Niet verschenen";
    public const string ColUnregistered = "Niet geregistreerd";
    public const string ColCancelledByUser = "Geannuleerd door de gebruiker";
    public const string ColCancelledByDesk = "Geannuleerd door de balie";
    public const string ColMoved = "Verzet";
    public const string EmptyPeriod = "Er zijn geen afspraken in deze periode.";

    // ---- no-shows ----
    public const string ColDate = "Datum";
    public const string ColCount = "Keer niet verschenen";
    public const string ColInvitation = "Uitnodiging";
    public const string ColNewAppointment = "Sindsdien nieuwe afspraak";
    public const string Yes = "Ja";
    public const string No = "Nee";
    public const string InviteNone = "Nee";
    /// <summary>{0} = the moment written out.</summary>
    public const string InviteSent = "Verstuurd op {0}";
    public const string InviteSentNoDate = "Verstuurd";
    public const string InvitePending = "Wacht op versturen";
    public const string InviteFailed = "Mislukt";
    public const string InviteSkipped = "Niet verstuurd";
    public const string EmptyNoShow = "Er zijn geen afspraken met de status Niet verschenen in deze periode.";

    // ---- conflicts ----
    public const string ColReason = "Past niet meer";
    public static string Kind(ConflictKind k) => k switch
    {
        ConflictKind.ClosedDay => "de dag is gesloten",
        ConflictKind.Pause => "in een pauze",
        ConflictKind.OutsideHours => "buiten de openingstijden",
        ConflictKind.Overbooked => "meer afspraken dan plekken",
        _ => k.ToString()
    };
    public const string EmptyConflicts = "Er zijn geen afspraken die niet meer passen bij de regels.";

    /// <summary>{0} = report kind, {1} = from, {2} = to (yyyy-MM-dd); no personal data.</summary>
    public const string FileName = "{0}-{1}-tot-en-met-{2}.pdf";
    /// <summary>{0} = report kind, {1} = from.</summary>
    public const string FileNameFrom = "{0}-vanaf-{1}.pdf";
    public const string KindWeek = "weekoverzicht";
    public const string KindProgress = "bezetting-en-voortgang";
    public const string KindNoShow = "niet-verschenen";
    public const string KindConflicts = "conflicten";

    // ---- server messages ----
    public const string BadPeriod = "Kies een geldige periode: vul bij Van en bij Tot en met een datum in, hooguit vijf jaar uit elkaar.";
    public const string PeriodReversed = "De datum bij Tot en met ligt vóór de datum bij Van. Kies een einddatum op of na de begindatum.";
    // The real number and the real limit, only when the limit is reached; numbers through the culture.
    /// <summary>{0} = the number of rows it would have, {1} = the maximum.</summary>
    public const string TooManyRows = "Dit rapport zou {0} regels bevatten; een rapport bevat ten hoogste {1} regels. Kies een kortere periode.";
    /// <summary>{0} = the number of appointments, {1} = the maximum.</summary>
    public const string TooManyEntries = "Dit rapport zou {0} afspraken tellen; een rapport telt ten hoogste {1} afspraken. Kies een kortere periode.";
    /// <summary>The conflicts have no period. {0} = the number of rows it would have, {1} = the maximum.</summary>
    public const string TooManyConflicts = "Er zijn {0} afspraken die niet meer passen bij de regels; een rapport bevat ten hoogste {1} regels. Pas eerst de regels of een deel van de afspraken aan.";
    /// <summary>{0} = the number of booked appointments to check, {1} = the maximum.</summary>
    public const string TooManyConflictEntries = "Er zijn {0} geboekte afspraken om te controleren; een rapport telt ten hoogste {1} afspraken.";
    public static string Limit(string text, int actual, int max) => string.Format(Culture, text, actual.ToString("N0", Culture), max.ToString("N0", Culture));

    // ---- audit (FO 8.3): who, which report, which period, number of rows; never names of clients ----
}
