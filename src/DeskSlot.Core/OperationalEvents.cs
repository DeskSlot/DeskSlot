using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskSlot.Core;

public enum OperationalEventLevel { Error, Warning, Information }

/// <summary>
/// One fixed event of the Windows event log: number, level and Dutch text. A counted
/// argument is replaced by one of two whole phrases, for exactly 1 and for any other number (Plural.Pick).
/// </summary>
public sealed record OperationalEvent(int Id, OperationalEventLevel Level, string Text, IReadOnlyList<CountedPhrase>? Counts = null);

/// <summary>Argument <paramref name="Arg"/> is a number; it becomes <paramref name="One"/> for 1, otherwise <paramref name="Other"/> with {0} = the number.</summary>
public sealed record CountedPhrase(int Arg, string One, string Other);

/// <summary>Writes a fixed event; the Windows implementation in the web project, a fake in the tests. Never throws.</summary>
public interface IOperationalEventLog
{
    void Write(OperationalEvent e, string message);
}

/// <summary>
/// All events of the source "DeskSlot" in the event log Application, in one table (like RateLimits), with the fixed
/// Dutch text per number. A test fixes the numbers and texts. The texts hold no personal data: only the
/// kind of fault, numbers and durations; arguments pass through <see cref="Message"/>, which drops anything else.
/// </summary>
public static class OperationalEvents
{
    public const string Source = "DeskSlot";
    public const string LogName = "Application";
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");

    /// <summary>The one interval: the calendar link counts as down after this long, and a lasting problem is reported again after this long.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(4);

    /// <summary>{0} = the kind of fault (a fixed name, such as CopyFailed).</summary>
    public static readonly OperationalEvent BackupFailed = new(1001, OperationalEventLevel.Error,
        "De automatische back-up is mislukt, ook na de herhaalpogingen. Soort fout: {0}. De oorzaak staat in het log van de applicatie en op de pagina Instellingen, tabblad Back-up.");
    /// <summary>{0} = the kind of fault (the type of the exception).</summary>
    public static readonly OperationalEvent RetentionFailed = new(1002, OperationalEventLevel.Error,
        "De opschoontaak voor de bewaartermijn is mislukt. Soort fout: {0}. De oorzaak staat in het log van de applicatie en op de pagina Instellingen, tabblad Bewaartermijn.");
    /// <summary>{0} = one of the fixed reasons of <see cref="HealthTexts"/>.</summary>
    public static readonly OperationalEvent DataUnavailable = new(1003, OperationalEventLevel.Error,
        "De database of de datamap is niet beschikbaar: {0}. /health antwoordt 503.");
    /// <summary>{0} = whole hours, {1} = waiting appointments, {2} = failed appointments (each a number; whole phrases per count).</summary>
    public static readonly OperationalEvent CalendarDown = new(1004, OperationalEventLevel.Warning,
        "De agendakoppeling werkt al {0} uur niet: {1} en {2}. Zie de pagina Agenda en e-mail.",
        [new(1, "1 afspraak wacht op Exchange", "{0} afspraken wachten op Exchange"), new(2, "1 afspraak is mislukt", "{0} afspraken zijn mislukt")]);
    /// <summary>{0} = waiting reminders (a number; whole phrases per count). Reported when the service account lacks Send As.</summary>
    public static readonly OperationalEvent ReminderSendAs = new(1005, OperationalEventLevel.Warning,
        "Herinneringen per e-mail worden niet verstuurd: het serviceaccount mag niet versturen als de balie-postbus (Send As ontbreekt). {0}. Zie de pagina Agenda en e-mail, tabblad Herinneringen, en de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.",
        [new(0, "1 herinnering wacht", "{0} herinneringen wachten")]);
    /// <summary>{0} = the date of the report (yyyy-MM-dd), {1} = the kind of fault (a code). Reported after the retries, or at once without Send As.</summary>
    public static readonly OperationalEvent DayReportFailed = new(1006, OperationalEventLevel.Error,
        "Het dagrapport per e-mail voor {0} is niet verstuurd. Soort fout: {1}. Zie de pagina Agenda en e-mail, tabblad Dagrapport, en de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.");
    /// <summary>
    /// {0} = the date of the report (yyyy-MM-dd), {1} = the kind of fault (a code). A draft of the day report
    /// stayed in the Drafts folder of the desk mailbox because removing it failed; the next send removes it after ten minutes.
    /// </summary>
    public static readonly OperationalEvent DayReportDraftLeft = new(1007, OperationalEventLevel.Warning,
        "Een concept van het dagrapport per e-mail voor {0} kon niet worden verwijderd uit de map Concepten van de balie-postbus. Soort fout: {1}. De app verwijdert het bij een volgende verzending als het ouder is dan tien minuten; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.");
    /// <summary>
    /// {0} = the kind of fault (a code such as http-401 or timeout). Reported after two failed attempts in a row
    /// (a lookup for a user or the light check every 5 minutes); users then see all tiles.
    /// </summary>
    public static readonly OperationalEvent TopdeskDown = new(1008, OperationalEventLevel.Warning,
        "TOPdesk geeft geen bruikbaar antwoord: twee pogingen op rij zijn mislukt. Soort fout: {0}. Gebruikers zien zolang alle tegels, en de mails van lopende campagnes wachten. Zie de pagina TOPdesk, tabblad Verbinding.");
    /// <summary>
    /// A campaign paused by itself because the service account lacks Send As on the desk mailbox;
    /// nothing is lost. {0} = the number of campaigns paused that way (whole phrases per count). 1900 at the next mail that goes.
    /// </summary>
    public static readonly OperationalEvent CampaignSendAs = new(1009, OperationalEventLevel.Warning,
        "Uitnodigingscampagnes worden niet verstuurd: het serviceaccount mag niet versturen als de balie-postbus (Send As ontbreekt). {0}. Zie de pagina Campagnes en de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.",
        [new(0, "1 campagne staat vanzelf op pauze", "{0} campagnes staan vanzelf op pauze")]);
    /// <summary>{0} = version, {1} = commit (or "onbekend").</summary>
    public static readonly OperationalEvent Started = new(1100, OperationalEventLevel.Information,
        "DeskSlot is gestart. Versie {0}, commit {1}.");
    /// <summary>{0} = the number of the fault that is over, {1} = how long it lasted in minutes (a number).</summary>
    public static readonly OperationalEvent Recovered = new(1900, OperationalEventLevel.Information,
        "Hersteld: het probleem van melding {0} is voorbij (na {1}).",
        [new(1, "1 minuut", "{0} minuten")]);

    public static readonly IReadOnlyList<OperationalEvent> All = [BackupFailed, RetentionFailed, DataUnavailable, CalendarDown, ReminderSendAs, DayReportFailed, DayReportDraftLeft, TopdeskDown, CampaignSendAs, Started, Recovered];

    /// <summary>A text argument that is not a fixed text is shown as this.</summary>
    public const string Dropped = "(weggelaten)";
    public const string Unknown = "onbekend";

    // A name, a version or a commit: letters, digits and . + _ - only, so no paths, addresses, spaces or sentences.
    private static readonly Regex Token = new(@"^[A-Za-z0-9][A-Za-z0-9.+_-]{0,63}\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// The text of an event with its arguments. Numbers and enum values go in as they are; a text only when it is one of
    /// the fixed texts or a short name without spaces, slashes or @ (a type name, a version, a commit); anything else
    /// (a path, an e-mail address, a message of an exception) becomes "(weggelaten)". So no personal data can slip in.
    /// </summary>
    public static string Message(OperationalEvent e, params object?[] args)
    {
        var safe = args.Select(Safe).ToArray();
        // Singular or plural: the fixed phrase of the table, with the number filled in.
        foreach (var c in e.Counts ?? [])
            if (c.Arg < safe.Length && safe[c.Arg] is int or long or short or byte)
            {
                var number = Convert.ToInt64(safe[c.Arg], CultureInfo.InvariantCulture);
                safe[c.Arg] = string.Format(Culture, Plural.Pick((int)Math.Clamp(number, int.MinValue, int.MaxValue), c.One, c.Other), number);
            }
        return string.Format(Culture, e.Text, safe);
    }

    private static object Safe(object? a) => a switch
    {
        null => Unknown,
        int or long or short or byte => a,
        Enum en => en.ToString(),
        string s when HealthTexts.Reasons.Contains(s) || s == Unknown || Token.IsMatch(s) => s,
        _ => Dropped
    };
}

/// <summary>
/// Remembers which problems are going on (in memory; after a restart it starts again) and writes the events:
/// one at the start of a problem, then again every <see cref="OperationalEvents.Interval"/> while it lasts, and 1900 when
/// it is over. Never throws and never waits: a fault in writing must not stop or slow the background tasks.
/// </summary>
public sealed class ProblemTracker(IOperationalEventLog log, TimeProvider time, IOperationalEventObserver? observer = null)
{
    private readonly object _lock = new();
    private readonly Dictionary<int, (DateTime Since, DateTime Written)> _active = new();

    /// <summary>The problem of this event is going on now (it started now, as far as the tracker knows).</summary>
    public void Problem(OperationalEvent e, params object?[] args) => ProblemSince(e, null, args);

    /// <summary>
    /// The problem of this event is going on now and started at <paramref name="sinceUtc"/> (before the event, when the
    /// event only comes after a threshold: 1004 after 4 hours, 1008 after the second failure). The duration in 1900
    /// counts from there, so it matches what the screen and the event itself say. Null: from the first event.
    /// </summary>
    public void ProblemSince(OperationalEvent e, DateTime? sinceUtc, params object?[] args)
    {
        var now = time.GetUtcNow().UtcDateTime;
        DateTime since;
        bool again;
        lock (_lock)
        {
            if (_active.TryGetValue(e.Id, out var a) && now - a.Written < OperationalEvents.Interval) return;
            again = _active.TryGetValue(e.Id, out var old);
            since = again ? old.Since : sinceUtc is { } s && s < now ? s : now;
            _active[e.Id] = (since, now);
        }
        Write(e, OperationalEvents.Message(e, args));
        Tell(new OperationalNotice(e, again ? AlertPhase.Repeated : AlertPhase.Started, since, now, args));
    }

    /// <summary>The problem of this event is over (or was never there): 1900 only if it was reported.</summary>
    public void Recovered(OperationalEvent e)
    {
        var now = time.GetUtcNow().UtcDateTime;
        DateTime since;
        lock (_lock)
        {
            if (!_active.Remove(e.Id, out var a)) return;
            since = a.Since;
        }
        Write(OperationalEvents.Recovered, OperationalEvents.Message(OperationalEvents.Recovered, e.Id, (int)Math.Max(0, (now - since).TotalMinutes)));
        Tell(new OperationalNotice(e, AlertPhase.Recovered, since, now, []));
    }

    public bool IsActive(OperationalEvent e) { lock (_lock) return _active.ContainsKey(e.Id); }

    /// <summary>A single event without a problem behind it (1100).</summary>
    public void Note(OperationalEvent e, params object?[] args) => Write(e, OperationalEvents.Message(e, args));

    private void Write(OperationalEvent e, string message)
    {
        try { log.Write(e, message); }
        catch (Exception) { /* the event log is extra; the app keeps working without it */ }
    }

    // The observer (the alerts by e-mail) hears what was really written. It must only put the notice in a
    // queue; whatever it does wrong never reaches the tracker, the event log or the caller (a request of a user).
    private void Tell(OperationalNotice notice)
    {
        if (observer is null) return;
        try { observer.Seen(notice); }
        catch (Exception) { /* the alerts are extra, like the event log */ }
    }
}

/// <summary>The moment of an event of a problem: its start, a repetition every 4 hours, or its end (1900).</summary>
public enum AlertPhase { Started, Repeated, Recovered }

/// <summary>
/// One event that <see cref="ProblemTracker"/> really wrote: the event of the problem (also for its end,
/// which wrote 1900), the moment, since when the problem lasts and the arguments of the event (none at the end).
/// </summary>
public sealed record OperationalNotice(OperationalEvent Event, AlertPhase Phase, DateTime SinceUtc, DateTime AtUtc, IReadOnlyList<object?> Args);

/// <summary>
/// Hears every event of a problem that <see cref="ProblemTracker"/> writes. Called in the thread of the
/// caller, sometimes a request of a user: it must never wait or do work, only queue the notice.
/// </summary>
public interface IOperationalEventObserver
{
    void Seen(OperationalNotice notice);
}

/// <summary>The outcome of the health check: null = healthy.</summary>
public enum HealthProblem { DatabaseUnreadable, DatabaseUnwritable, DataFolderUnwritable }

/// <summary>Texts of /health and of event 1003, in one place. /health only ever answers Ok or Fault.</summary>
public static class HealthTexts
{
    public const string Ok = "ok";
    public const string Fault = "fout";
    public const string DatabaseUnreadable = "de database is niet te lezen";
    public const string DatabaseUnwritable = "de database is niet te schrijven";
    public const string DataFolderUnwritable = "de datamap is niet beschrijfbaar";
    public static readonly IReadOnlyCollection<string> Reasons = [DatabaseUnreadable, DatabaseUnwritable, DataFolderUnwritable];

    public static string Reason(HealthProblem p) => p switch
    {
        HealthProblem.DatabaseUnreadable => DatabaseUnreadable,
        HealthProblem.DatabaseUnwritable => DatabaseUnwritable,
        _ => DataFolderUnwritable
    };
}

public static class HealthRules
{
    /// <summary>How long an outcome is remembered, so a monitor that asks every second does not load the database.</summary>
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Only the database and the data folder decide; a failed backup, the calendar link, SSO or the
    /// clean-up task never make /health red. The first problem found counts.
    /// </summary>
    public static HealthProblem? Decide(bool databaseReadable, bool databaseWritable, bool dataFolderWritable) =>
        !databaseReadable ? HealthProblem.DatabaseUnreadable
        : !databaseWritable ? HealthProblem.DatabaseUnwritable
        : !dataFolderWritable ? HealthProblem.DataFolderUnwritable
        : null;
}

/// <summary>
/// When the calendar link counts as down (event 1004): it is on, appointments wait for Exchange, and nothing has
/// succeeded since the oldest of them started waiting, for at least <see cref="OperationalEvents.Interval"/>. Failed
/// appointments (which wait for "Opnieuw proberen") are counted, but alone do not make the link "down".
/// </summary>
public static class CalendarHealthRules
{
    public static TimeSpan? DownFor(bool enabled, DateTime nowUtc, int pending, DateTime? oldestPendingUtc, DateTime? lastSuccessUtc)
    {
        if (!enabled || pending == 0 || oldestPendingUtc is not { } oldest) return null;
        var since = lastSuccessUtc is { } last && last > oldest ? last : oldest;
        var down = nowUtc - since;
        return down >= OperationalEvents.Interval ? down : null;
    }
}
