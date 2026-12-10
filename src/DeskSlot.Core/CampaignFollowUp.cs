using System.Globalization;

namespace DeskSlot.Core;

// The invitation campaign: following the participants (the tab Deelnemers
// with its export), "niet gereageerd", finding new participants while a campaign runs, and the outlook of the free
// places against the invited without an appointment. Neutral: no database, no TOPdesk or EWS types.

/// <summary>The rules of following a campaign, in one place.</summary>
public static class CampaignFollowUp
{
    public const int PageSize = 50;
    public const int MaxExportRows = 50_000;
    public const int MaxSearchLength = 100;
    public static readonly IReadOnlySet<string> Formats = new HashSet<string>(StringComparer.Ordinal) { "csv", "xlsx" };

    /// <summary>The filter "niet gereageerd" (not a state of its own: a view on Invited).</summary>
    public const string NoResponseFilter = "NoResponse";

    /// <summary>The choices of the filter on the tab Deelnemers, in this order; empty is all.</summary>
    public static readonly IReadOnlyList<string> Filters =
    [
        nameof(CampaignPersonState.Waiting), nameof(CampaignPersonState.Invited), NoResponseFilter, nameof(CampaignPersonState.Booked),
        nameof(CampaignPersonState.BookedLate), nameof(CampaignPersonState.Dropped), nameof(CampaignPersonState.Failed)
    ];

    public static bool IsFilter(string? code) => string.IsNullOrEmpty(code) || Filters.Contains(code);

    /// <summary>
    /// "Niet gereageerd": invited and still without an appointment, and either
    /// all reminders went and since the last mail one reminder term has passed (with a maximum of 0: one term after the
    /// invitation), or the deadline has passed. Dropped, failed, waiting and booked (also after the deadline) never count.
    /// </summary>
    public static bool NoResponse(Campaign c, CampaignPerson p, DateOnly today, TimeZoneInfo zone)
    {
        if (p.State != CampaignPersonState.Invited) return false;
        if (today > c.Deadline) return true;
        if (p.LastMailUtc is not { } last || p.RemindersSent < c.MaxReminders) return false;
        return today >= CampaignSendRules.LocalDay(last, zone).AddDays(c.ReminderEveryDays);
    }

    /// <summary>Does the participant pass the filter (a state, "NoResponse", or empty for all).</summary>
    public static bool Matches(string? filter, Campaign c, CampaignPerson p, DateOnly today, TimeZoneInfo zone) =>
        string.IsNullOrEmpty(filter) ? true
        : filter == NoResponseFilter ? NoResponse(c, p, today, zone)
        : Enum.TryParse<CampaignPersonState>(filter, out var s) && p.State == s;

    /// <summary>The search text cleaned: trimmed, without control characters, at most <see cref="MaxSearchLength"/>; null when empty.</summary>
    public static string? CleanSearch(string? text)
    {
        var s = new string((text ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (s.Length > MaxSearchLength) s = s[..MaxSearchLength];
        return s.Length == 0 ? null : s;
    }

    /// <summary>The search in .NET (like the tab Overzicht en export): case does not matter, also with accents; no wildcards.</summary>
    public static bool Found(ParticipantRow r, string? search) =>
        search is null || new[] { r.Name, r.Username, r.Email, r.Service, r.Assets }.Any(v => (v ?? "").Contains(search, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Does this participant still wait for an appointment (waiting or invited): the M of the outlook.</summary>
    public static bool WithoutAppointment(CampaignPerson p) => p.State is CampaignPersonState.Waiting or CampaignPersonState.Invited;

    /// <summary>The file name of the export, without personal data: <c>deskslot-campagne-&lt;id&gt;-deelnemers.csv</c>.</summary>
    public static string FileName(int campaignId, string format) =>
        string.Format(CultureInfo.InvariantCulture, "deskslot-campagne-{0}-deelnemers.{1}", campaignId, format);

    // ---------- Nieuwe deelnemers zoeken ----------

    /// <summary>
    /// Who of the invited of a new selection is new for the campaign: not yet a participant by TOPdesk id or user name.
    /// A participant who dropped out earlier is never added again, but counted apart as "eerder afgevallen, nu weer
    /// passend". A person skipped at Starten was never stored, so he is new.
    /// </summary>
    public static (List<CampaignCandidate> New, int PreviouslyDropped) NewPeople(IEnumerable<CampaignCandidate> candidates, IReadOnlyList<CampaignPerson> existing)
    {
        var byId = existing.GroupBy(p => p.TopdeskId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var byName = existing.Where(p => p.UsernameKey.Length > 0).GroupBy(p => p.UsernameKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var result = new List<CampaignCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dropped = 0;
        foreach (var c in candidates.Where(c => c.Reason == CampaignReason.Invited && c.ServiceId is not null))
        {
            if (!seen.Add(c.PersonId)) continue;
            var key = c.Username.Trim().ToLowerInvariant();
            var matches = (byId.TryGetValue(c.PersonId, out var a) ? a : new()).Concat(key.Length > 0 && byName.TryGetValue(key, out var b) ? b : new()).ToList();
            if (matches.Count == 0) result.Add(c);
            else if (matches.Any(p => p.State == CampaignPersonState.Dropped)) dropped++;
        }
        return (result, dropped);
    }
}

/// <summary>One row of the tab Deelnemers and of its export; the dates as yyyy-MM-dd in the time zone of the app.</summary>
public sealed record ParticipantRow(string Name, string Username, string Email, string Service, string Assets, string State, string Reason,
    string InvitedOn, string LastMail, string Reminders);

/// <summary>The neutral table of the tab Deelnemers and its export (CSV and Excel): the same columns as the screen.</summary>
public static class ParticipantTable
{
    public static readonly IReadOnlyList<string> Columns =
        ["Naam", "Gebruikersnaam", "E-mailadres", "Dienst", "Middelen", "Stand", "Reden", "Uitgenodigd op", "Laatste mail", "Herinneringen"];

    public static readonly IReadOnlyList<CellKind> Kinds =
        [CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Date, CellKind.Date, CellKind.Number];

    public static IReadOnlyList<string> Values(ParticipantRow r) =>
        [r.Name, r.Username, r.Email, r.Service, r.Assets, r.State, r.Reason, r.InvitedOn, r.LastMail, r.Reminders];

    /// <param name="invitedUtc">When the invitation went (from CampaignMails), or null.</param>
    /// <param name="ended">The campaign is Beëindigd: Waiting is shown as never invited, only in the text.</param>
    public static ParticipantRow Row(CampaignPerson p, string service, DateTime? invitedUtc, TimeZoneInfo zone, bool ended = false) => new(
        p.DisplayName, p.Username, p.Email, service, BookedAssets.List(BookedAssets.Parse(p.Assets)), CampaignFollowUpTexts.State(p.State, ended),
        p.State is CampaignPersonState.Dropped or CampaignPersonState.Failed ? CampaignSendTexts.Reason(p.Reason) : "",
        invitedUtc is { } i ? Day(i, zone) : "", p.LastMailUtc is { } l ? Day(l, zone) : "",
        p.RemindersSent.ToString(CultureInfo.InvariantCulture));

    private static string Day(DateTime utc, TimeZoneInfo zone) => CampaignSendRules.LocalDay(utc, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The weight of one service in the outlook: its duration and the number of invited without an appointment.</summary>
public sealed record RoomWeight(int SlotMinutes, int Count);

/// <summary>
/// The outlook of the free places: about how many appointments still fit up to
/// the deadline. The free place-minutes from the first day that can still be booked (today + Minimaal dagen vooruit) to
/// the deadline, never beyond the end of the booking window, on the open days (<see cref="SlotGenerator.IsOpenDay"/>),
/// within the opening hours and outside the breaks, with the places per moment (<see cref="CapacityRules"/>, so with the
/// deviations per date, weekday and part of the day), minus the existing appointments with their margin; divided by the
/// average duration plus margin, weighted by the invited per service, rounded down. "About": other services book the
/// same places. Not the forecast of the sending (<see cref="CampaignTexts.ForecastText"/>), which stays as it is.
/// </summary>
public static class CampaignRoom
{
    /// <summary>The period of the outlook, or null when nothing of it can still be booked.</summary>
    public static (DateOnly From, DateOnly To)? Period(DateOnly today, DateOnly deadline, SchedulingOptions opt)
    {
        var (from, to) = BookingWindow.For(today, opt);
        if (deadline < to) to = deadline;
        return to < from ? null : (from, to);
    }

    /// <summary>
    /// The free place-minutes of the period: per minute of an open day within the opening hours and outside the breaks,
    /// the places at that moment minus the occupied intervals [start, end + margin) that contain it (never below 0).
    /// </summary>
    public static long FreePlaceMinutes(DateOnly from, DateOnly to, SchedulingOptions opt, TimeZoneInfo zone, IReadOnlyList<CapacityOverride> overrides,
        IEnumerable<Interval> occupied)
    {
        var closed = opt.GetClosedDates();
        var margin = TimeSpan.FromMinutes(Math.Max(0, opt.MarginMinutes));
        var byDay = new Dictionary<DateOnly, List<(DateTime Start, DateTime End)>>();
        foreach (var o in occupied)
        {
            var s = Local(o.StartUtc, zone);
            var e = Local(o.EndUtc + margin, zone);
            for (var d = DateOnly.FromDateTime(s); d <= DateOnly.FromDateTime(e); d = d.AddDays(1))
            {
                if (!byDay.TryGetValue(d, out var list)) byDay[d] = list = new();
                list.Add((s, e));
            }
        }
        var start = opt.GetOpeningStart();
        var end = opt.GetOpeningEnd();
        var breaks = opt.GetBreaks();
        long free = 0;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (!SlotGenerator.IsOpenDay(day, closed)) continue;
            var busy = byDay.TryGetValue(day, out var l) ? l : new();
            for (var t = start; t < end; t = t.AddMinutes(1))
            {
                if (breaks.Any(b => t >= b.From && t < b.To)) continue;
                var at = day.ToDateTime(t);
                if (zone.IsInvalidTime(at)) continue;
                var places = CapacityRules.PlacesFor(day, t, opt.Capacity, overrides);
                if (places <= 0) continue;
                var taken = busy.Count(x => x.Start <= at && at < x.End);
                free += Math.Max(0, places - taken);
                if (t.AddMinutes(1) <= t) break;   // past midnight
            }
        }
        return free;
    }

    /// <summary>The average length of one appointment plus the margin, weighted by the counts; without counts each service once.</summary>
    public static double AverageMinutes(IReadOnlyList<RoomWeight> weights, int marginMinutes)
    {
        var useful = weights.Where(w => w.SlotMinutes > 0).ToList();
        if (useful.Count == 0) return 0;
        var total = useful.Sum(w => (long)Math.Max(0, w.Count));
        if (total == 0) return useful.Average(w => w.SlotMinutes + Math.Max(0, marginMinutes));
        return useful.Sum(w => (double)Math.Max(0, w.Count) * (w.SlotMinutes + Math.Max(0, marginMinutes))) / total;
    }

    /// <summary>About how many appointments still fit up to the deadline (rounded down); 0 when nothing fits.</summary>
    public static int Estimate(DateOnly today, DateOnly deadline, SchedulingOptions opt, TimeZoneInfo zone, IReadOnlyList<CapacityOverride> overrides,
        IEnumerable<Interval> occupied, IReadOnlyList<RoomWeight> weights)
    {
        if (Period(today, deadline, opt) is not { } p) return 0;
        var average = AverageMinutes(weights, opt.MarginMinutes);
        if (average <= 0) return 0;
        var free = FreePlaceMinutes(p.From, p.To, opt, zone, overrides, occupied);
        return (int)Math.Min(int.MaxValue, Math.Floor(free / average));
    }

    private static DateTime Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
}

/// <summary>Texts of following a campaign, in one place. The screen texts are in CMP_TXT in admin.js.</summary>
public static class CampaignFollowUpTexts
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");

    /// <summary>The service of a participant of an ended campaign was deleted afterwards.</summary>
    public const string DeletedService = "(verwijderde dienst)";

    // ---- the outlook of the free places (D): whole sentences per singular and plural ----
    public const string Room = "Tot de uiterste datum is er ongeveer plaats voor {0} afspraken; {1} uitgenodigden hebben nog geen afspraak.";
    public const string RoomOneAppointment = "Tot de uiterste datum is er ongeveer plaats voor 1 afspraak; {1} uitgenodigden hebben nog geen afspraak.";
    public const string RoomOneInvited = "Tot de uiterste datum is er ongeveer plaats voor {0} afspraken; 1 uitgenodigde heeft nog geen afspraak.";
    public const string RoomOneEach = "Tot de uiterste datum is er ongeveer plaats voor 1 afspraak; 1 uitgenodigde heeft nog geen afspraak.";
    public const string RoomWarning = "Let op: er zijn minder vrije plekken dan uitgenodigden zonder afspraak. Overweeg meer plekken, een latere uiterste datum of minder deelnemers.";

    /// <param name="places">N: about how many appointments still fit.</param>
    /// <param name="waiting">M: invited (or to be invited) without an appointment.</param>
    public static string RoomText(int places, int waiting) => string.Format(Culture,
        places == 1 ? Plural.Pick(waiting, RoomOneEach, RoomOneAppointment) : Plural.Pick(waiting, RoomOneInvited, Room), places, waiting);

    public static bool RoomShort(int places, int waiting) => waiting > places;

    // ---- the tab Deelnemers ----
    /// <summary>Waiting in a campaign that has ended: no mail will ever come. Only how it is shown; the
    /// stored state stays Waiting, and "niet gereageerd" and the counts do not change.</summary>
    public const string WaitingEnded = "Niet uitgenodigd (campagne beëindigd)";

    /// <param name="ended">The campaign is Beëindigd.</param>
    public static string State(CampaignPersonState s, bool ended = false) => s switch
    {
        CampaignPersonState.Waiting when ended => WaitingEnded,
        CampaignPersonState.Waiting => "Wacht op de uitnodiging",
        CampaignPersonState.Invited => "Uitgenodigd, nog geen afspraak",
        CampaignPersonState.Booked => "Geboekt",
        CampaignPersonState.BookedLate => "Geboekt (na de uiterste datum)",
        CampaignPersonState.Dropped => "Afgevallen",
        CampaignPersonState.Failed => "Mislukt",
        _ => s.ToString()
    };

    public static string FilterLabel(string? code, bool ended = false) => code switch
    {
        null or "" => "alle",
        CampaignFollowUp.NoResponseFilter => "niet gereageerd",
        _ when Enum.TryParse<CampaignPersonState>(code, out var s) => State(s, ended).ToLower(Culture),
        _ => code
    };

    public const string BadFilter = "Kies een geldige stand.";
    public const string BadPage = "Deze pagina bestaat niet.";
    public const string BadFormat = "Kies Excel of CSV.";
    public const string TooManyRows = "Deze selectie heeft {0} rijen; een export kan hooguit {1} rijen hebben. Kies een smallere selectie.";
    public const string SheetName = "Deelnemers";

    // ---- Nieuwe deelnemers zoeken (C) ----
    public const string SearchNotLive = "Nieuwe deelnemers zoeken kan alleen bij een campagne die loopt of gepauzeerd is.";
    public const string SearchDeadlinePassed = "De uiterste datum is voorbij: er komen geen nieuwe deelnemers meer bij.";
    public const string SearchStarting = "Bezig met zoeken naar nieuwe deelnemers: TOPdesk wordt gelezen.";
    public const string AddNeedsSearch = "Zoek eerst naar nieuwe deelnemers; Toevoegen leest TOPdesk daarna opnieuw.";
    public const string AddNobody = "Er zijn geen nieuwe deelnemers om toe te voegen.";
    public const string Adding = "De nieuwe deelnemers worden toegevoegd: TOPdesk wordt opnieuw gelezen.";
    public const string AddedOne = "1 nieuwe deelnemer is toegevoegd; de uitnodiging gaat mee in de gewone verzending.";
    public const string Added = "{0} nieuwe deelnemers zijn toegevoegd; de uitnodigingen gaan mee in de gewone verzending.";
}
