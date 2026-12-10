using System.Globalization;

namespace DeskSlot.Core;

// The calendar link. Everything in this file is neutral: no EWS or Graph types, so a
// Graph implementation can be added later behind the same interface without a change to the outbox.

/// <summary>Where a reservation stands in the outbox. Pending: the calendar does not yet follow the database.</summary>
public enum CalendarSyncState { Pending = 0, Synced = 1, Failed = 2, NotNeeded = 3 }

/// <summary>
/// One outbox row per reservation: the calendar must follow the reservation. Every change of the reservation raises
/// DesiredVersion; the worker is done when SyncedVersion has caught up. ExternalId and ExternalVersion are opaque text
/// from the calendar system (for EWS: item id and change key).
/// </summary>
public class CalendarSync
{
    public Guid ReservationId { get; set; }
    public CalendarSyncState State { get; set; } = CalendarSyncState.Pending;
    public int DesiredVersion { get; set; } = 1;
    public int SyncedVersion { get; set; }
    public string? ExternalId { get; set; }
    public string? ExternalVersion { get; set; }
    public int Attempts { get; set; }   // failed attempts since the last success
    public DateTime? FirstFailureUtc { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? LockedUntilUtc { get; set; }   // claimed by a worker until then
    public string? LastErrorCode { get; set; }
    public string? LastErrorText { get; set; }
    public string? Warning { get; set; }   // note for the admin: sent without invitation, made again, or already gone
    /// <summary>
    /// The attendee the item was made with: an address, "" for an item without attendee, null when unknown
    /// (made before 10e, or found after a lost answer). Updates and cancellations go to this attendee; never looked up again.
    /// </summary>
    public string? AttendeeEmail { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

public enum CalendarOutcome
{
    Ok,
    Transient,           // try again later (time-out, server busy)
    Permanent,           // stop with a reason (unknown recipient, no access to the mailbox, missing Send As)
    ConnectionProblem,   // the whole link fails (name, certificate, authentication): pause everything
    NotFound             // the item does not exist (any more)
}

/// <summary>Reference to an item in the calendar system; both values are opaque text.</summary>
public sealed record CalendarItemRef(string Id, string? Version);

public sealed record CalendarResult(CalendarOutcome Outcome, CalendarItemRef? Item = null, string? ErrorCode = null, string? ErrorText = null)
{
    public static CalendarResult Done(CalendarItemRef? item = null) => new(CalendarOutcome.Ok, item);
}

public sealed record CalendarAttendee(string Name, string Email);

/// <summary>The appointment as the app wants it; built fresh from the reservation at the moment of sending. Body is HTML.</summary>
public sealed record AppointmentData(
    Guid ReservationId, string Subject, DateTime StartUtc, DateTime EndUtc, string TimeZoneId,
    string Location, string Category, string Body, CalendarAttendee? Attendee);

/// <summary>An agenda link (EWS now, Graph later). Implementations never throw for expected failures; they return an outcome.</summary>
public interface ICalendarService
{
    Task<CalendarResult> CreateAsync(AppointmentData data, CancellationToken ct);
    /// <summary>
    /// Moves an existing item to the times in data and replaces its text (built as when creating); the app owns the
    /// item, so its version is overwritten. The attendee is told only if data has one. Ok with the item's new version,
    /// or NotFound when the item no longer exists.
    /// </summary>
    Task<CalendarResult> UpdateAsync(CalendarItemRef item, AppointmentData data, CancellationToken ct);
    /// <summary>Cancels an existing item (kept in the deleted items of the mailbox); a cancellation goes to the attendee if notifyAttendee. NotFound when already gone.</summary>
    Task<CalendarResult> CancelAsync(CalendarItemRef item, bool notifyAttendee, CancellationToken ct);
    /// <summary>Finds the item made for this reservation (hidden property with the reservation id), near the given time. Ok with Item, or NotFound.</summary>
    Task<CalendarResult> FindByReservationAsync(Guid reservationId, DateTime aroundUtc, CancellationToken ct);
}

/// <summary>Until a real link is built, every call reports that there is no link.</summary>
public sealed class NotConfiguredCalendarService : ICalendarService
{
    private static readonly CalendarResult None = new(CalendarOutcome.ConnectionProblem, null, "NotConfigured", CalendarTexts.NotConfigured);
    public Task<CalendarResult> CreateAsync(AppointmentData data, CancellationToken ct) => Task.FromResult(None);
    public Task<CalendarResult> UpdateAsync(CalendarItemRef item, AppointmentData data, CancellationToken ct) => Task.FromResult(None);
    public Task<CalendarResult> CancelAsync(CalendarItemRef item, bool notifyAttendee, CancellationToken ct) => Task.FromResult(None);
    public Task<CalendarResult> FindByReservationAsync(Guid reservationId, DateTime aroundUtc, CancellationToken ct) => Task.FromResult(None);
}

/// <summary>Kind of calendar link. Only Exchange on-premises for now; Exchange Online via Graph comes later.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum CalendarKind { ExchangeOnPremises = 0 }

/// <summary>Settings of the link (tab "Agenda en e-mail"). Off by default; "Kerberos only" on by default.</summary>
public sealed class CalendarOptions
{
    public bool Enabled { get; set; }
    public CalendarKind Kind { get; set; } = CalendarKind.ExchangeOnPremises;
    public string ServiceUrl { get; set; } = "";   // the EWS URL
    public string Mailbox { get; set; } = "";      // address of the desk mailbox
    public bool KerberosOnly { get; set; } = true;
    public List<string> AllowedDomains { get; set; } = new();   // recipients; independent of the accepted domains of Exchange
    public string Location { get; set; } = "";
    public string Category { get; set; } = CalendarTexts.DefaultCategory;
    /// <summary>Development only: test users get user1@&lt;this domain&gt;, so they belong to the mailboxes of a test environment. Ignored elsewhere.</summary>
    public string DevEmailDomain { get; set; } = "";
    /// <summary>The default text of the appointment for all services (cleaned HTML); empty = the text in the code.</summary>
    public string AppointmentText { get; set; } = "";

    public CalendarOptions Copy() => new()
    {
        Enabled = Enabled, Kind = Kind, ServiceUrl = ServiceUrl, Mailbox = Mailbox, KerberosOnly = KerberosOnly,
        AllowedDomains = new List<string>(AllowedDomains), Location = Location, Category = Category, DevEmailDomain = DevEmailDomain,
        AppointmentText = AppointmentText
    };
}

public interface ICalendarOptionsProvider
{
    Task<CalendarOptions> GetAsync();
}

public sealed class StaticCalendarOptions : ICalendarOptionsProvider
{
    public StaticCalendarOptions(CalendarOptions options) => Current = options;
    public CalendarOptions Current { get; set; }
    public Task<CalendarOptions> GetAsync() => Task.FromResult(Current);
}

/// <summary>Retry schedule of the outbox (TO 7.3): after 1, 5 and 15 minutes, then every hour; Failed after 24 hours.</summary>
public static class CalendarRetry
{
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(24);
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5);

    /// <param name="attempt">Number of failed attempts so far, at least 1.</param>
    public static TimeSpan Delay(int attempt) => attempt switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        _ => TimeSpan.FromHours(1)
    };
}

/// <summary>
/// Builds the appointment from a reservation (FO 10.2): the text as HTML from the template, times
/// in UTC plus the time zone. The same function for creating, moving and the preview on the admin screens.
/// </summary>
public static class CalendarAppointment
{
    /// <param name="appUrl">The web address of the app (IAppUrlProvider, the page Instellingen); empty = no link.</param>
    /// <param name="givenName">The first name of the user; null = {aanhef} falls back on the name of the reservation.</param>
    public static AppointmentData Build(Reservation r, Service svc, string timeZoneId, CalendarOptions o, string appUrl, MailFrame? frame = null,
        string? givenName = null)
    {
        var zone = TimeZoneHelper.Find(timeZoneId);
        var start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(r.StartUtc, DateTimeKind.Utc), zone);
        var c = CalendarTexts.Culture;
        var service = ServiceNaming.Label(svc.Name, svc.Subtitle);
        var values = new AppointmentValues(r.Name, service, start.ToString(CalendarTexts.DateFormat, c), start.ToString(CalendarTexts.TimeFormat, c),
            svc.Instructions, appUrl, GivenName: givenName, Assets: BookedAssets.Parse(r.Assets));
        var body = AppointmentHtml.Build(frame ?? MailFrame.Default, AppointmentHtml.ChooseTemplate(svc.AppointmentText, o.AppointmentText), values);
        var attendee = string.IsNullOrWhiteSpace(r.Email) ? null : new CalendarAttendee(r.Name, r.Email.Trim());
        return new AppointmentData(r.Id, string.Format(c, CalendarTexts.Subject, service, r.Name),
            DateTime.SpecifyKind(r.StartUtc, DateTimeKind.Utc), DateTime.SpecifyKind(r.EndUtc, DateTimeKind.Utc),
            timeZoneId, o.Location, o.Category, body, attendee);
    }
}

/// <summary>Texts of the calendar link, in one place.</summary>
public static class CalendarTexts
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");
    public const string DateFormat = "dddd d MMMM yyyy";
    public const string TimeFormat = "HH:mm";
    public const string DefaultCategory = "Reservering Servicedesk";
    public const string Subject = "{0} – {1}";
    public const string NotConfigured = "Afspraken versturen naar de agenda is in deze versie nog niet gebouwd; alleen de verbindingstest maakt contact.";
    public const string GaveUp = "Afspraak voor reservering {0} na 24 uur opgegeven: {1}";
    public const string FailedPermanently = "Afspraak voor reservering {0} mislukt: {1}";
    public const string Paused = "Agendakoppeling gepauzeerd tot {0:HH:mm} UTC: {1}";
    public const string WorkerError = "Onverwachte fout in de agendakoppeling; de volgende ronde probeert het opnieuw.";
    public const string ReportError = "De stand van de agendakoppeling voor het Windows-logboek kon niet worden bepaald; de volgende ronde probeert het opnieuw.";
    public const string WarningNoAddress = "Geen e-mailadres bekend: de afspraak staat in de balie-agenda, maar er is geen uitnodiging verstuurd.";
    public const string WarningDomain = "Het adres {0} valt buiten de toegestane ontvangstdomeinen: de afspraak staat in de balie-agenda, maar er is geen uitnodiging verstuurd.";
    public const string WarningMadeAgain = "De afspraak was uit de agenda verwijderd en is opnieuw aangemaakt.";
    public const string NoteAlreadyGone = "De afspraak stond al niet meer in de balie-agenda; er is geen afzegging verstuurd.";
    public const string KindNotSupported = "Deze soort koppeling wordt niet ondersteund.";
}
