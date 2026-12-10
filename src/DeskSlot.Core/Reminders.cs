using System.Globalization;

namespace DeskSlot.Core;

// The reminder mail: a few days before the appointment a mail from the desk mailbox,
// in the same frame as the appointment. The first separate mail the app sends; it needs Send As.
// Everything in this file is neutral (no EWS types), like Calendar.cs.

/// <summary>Where the reminder of one appointment stands. Skipped: not sent on purpose (no allowed address, cancelled, too late).</summary>
public enum ReminderState { Pending = 0, Sent = 1, Failed = 2, Skipped = 3 }

/// <summary>
/// One row per appointment that gets a reminder, made by the worker when the moment has come. The key is
/// the reservation, so a reminder can never be sent twice for the same appointment (and so for the same day: moving
/// an appointment makes a new reservation). No personal data: only the state, times and a Dutch reason without names
/// or addresses.
/// </summary>
public class Reminder
{
    public Guid ReservationId { get; set; }
    public ReminderState State { get; set; } = ReminderState.Pending;
    /// <summary>The planned moment (UTC) at the time the row was made.</summary>
    public DateTime PlannedUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime? FirstFailureUtc { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public string? LastErrorCode { get; set; }
    /// <summary>A Dutch reason of the app, never a text of Exchange (that can hold an address).</summary>
    public string? LastErrorText { get; set; }
    /// <summary>The draft in the desk mailbox (opaque text), kept when sending failed, so a retry sends that same draft.</summary>
    public string? DraftId { get; set; }
    public DateTime? SentUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>Settings of the reminders (block Herinneringen on the tab Agenda en e-mail), as JSON under the Settings key "reminders".</summary>
public sealed class ReminderOptions
{
    /// <summary>Off by default: the admin switches it on. Only works with the calendar link on as well.</summary>
    public bool Enabled { get; set; }
    /// <summary>"HH:mm" in the time zone of the app.</summary>
    public string Time { get; set; } = ReminderRules.DefaultTime;
    public int PerMinute { get; set; } = ReminderRules.DefaultPerMinute;
    /// <summary>Before the subject, a handle for rules in Outlook and the mail gateway; empty is allowed.</summary>
    public string SubjectPrefix { get; set; } = ReminderRules.DefaultPrefix;
    /// <summary>The text of the reminder (cleaned HTML); empty = the text in the code.</summary>
    public string Text { get; set; } = "";

    public ReminderOptions Copy() => (ReminderOptions)MemberwiseClone();
    public TimeOnly GetTime() => TimeOnly.ParseExact(Time, "HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>The rules and fixed values of the reminders, in one place.</summary>
public static class ReminderRules
{
    public const string DefaultTime = "09:00";
    public const int DefaultPerMinute = 30;
    public const int MinPerMinute = 1, MaxPerMinute = 60;
    /// <summary>
    /// Empty: the mails go to users, who do not know the name of the app. An organisation sets a name its users know
    /// (for example "[Servicedesk] "); a saved prefix stays as it is.
    /// </summary>
    public const string DefaultPrefix = "";
    public const int MaxPrefixLength = 40;
    /// <summary>A longer service label is cut off in the subject (with "…").</summary>
    public const int MaxServiceInSubject = 80;
    /// <summary>
    /// A missed reminder (app off, link off or paused) is still sent while the appointment is at least this far ahead;
    /// after that never.
    /// </summary>
    public static readonly TimeSpan CatchUpMargin = TimeSpan.FromHours(1);
    /// <summary>Reminders read and planned per portion.</summary>
    public const int BatchSize = 100;
    /// <summary>How far back from the appointment the app looks for an open day (weekends and closed days).</summary>
    public const int MaxDaysBack = 60;
    /// <summary>A failing reminder (not Send As) is tried again on the schedule of the outbox, then Failed after this long.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(24);
    /// <summary>After "Send As missing" all reminders wait; one try again after this long.</summary>
    public static readonly TimeSpan SendAsRetry = TimeSpan.FromMinutes(15);

    public static ReminderOptions Clean(ReminderOptions o) => new()
    {
        Enabled = o.Enabled,
        Time = (o.Time ?? "").Trim(),
        PerMinute = o.PerMinute,
        // Only leading spaces go; a space at the end belongs to the prefix ("[Servicedesk] Herinnering…").
        SubjectPrefix = (o.SubjectPrefix ?? "").TrimStart().Replace("\r", "").Replace("\n", ""),
        Text = RichText.Clean(o.Text)
    };

    public static List<string> Validate(ReminderOptions o)
    {
        var e = new List<string>();
        if (!TimeOnly.TryParseExact(o.Time ?? "", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) e.Add(ReminderTexts.InvalidTime);
        if (o.PerMinute is < MinPerMinute or > MaxPerMinute) e.Add(F(ReminderTexts.InvalidPerMinute, MinPerMinute, MaxPerMinute));
        if ((o.SubjectPrefix ?? "").Length > MaxPrefixLength) e.Add(F(ReminderTexts.PrefixTooLong, MaxPrefixLength));
        e.AddRange(RichTextLimits.Check(o.Text, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, ReminderTexts.TextTooLong, ReminderTexts.TextHtmlTooLong));
        return e;
    }

    /// <summary>
    /// The day of the reminder: <paramref name="reminderDays"/> days before the appointment day; on a weekend or a
    /// closed day the last open day before it (FO 10.2), with the same rule for open days as booking
    /// (SlotGenerator.IsOpenDay). Null when no reminder (0 days, or no open day found).
    /// </summary>
    public static DateOnly? Day(DateOnly appointmentDay, int reminderDays, SchedulingOptions opt)
    {
        if (reminderDays <= 0) return null;
        var closed = opt.GetClosedDates();
        var day = appointmentDay.AddDays(-reminderDays);
        for (var i = 0; i < MaxDaysBack; i++, day = day.AddDays(-1))
            if (SlotGenerator.IsOpenDay(day, closed)) return day;
        return null;
    }

    /// <summary>The planned moment in UTC: the reminder day at the time of the settings, in the time zone of the app
    /// (summer and winter time like the backup: BackupSchedule.MomentUtc). Null when no reminder.</summary>
    public static DateTime? MomentUtc(DateTime appointmentStartUtc, int reminderDays, TimeOnly time, SchedulingOptions opt, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(appointmentStartUtc, DateTimeKind.Utc), zone);
        return Day(DateOnly.FromDateTime(local), reminderDays, opt) is { } day ? BackupSchedule.MomentUtc(day, time, zone) : null;
    }

    /// <summary>
    /// Is the reminder due now? Only when the moment was still ahead when the appointment was booked or moved (a moment
    /// that had already passed gives no reminder), the moment has come, and the appointment is still at
    /// least <see cref="CatchUpMargin"/> ahead (a missed reminder is caught up until then).
    /// </summary>
    public static bool IsDue(DateTime momentUtc, DateTime bookedUtc, DateTime startUtc, DateTime nowUtc) =>
        momentUtc > bookedUtc && momentUtc <= nowUtc && InTime(startUtc, nowUtc);

    /// <summary>The appointment is far enough ahead to still send a reminder.</summary>
    public static bool InTime(DateTime startUtc, DateTime nowUtc) => startUtc - nowUtc >= CatchUpMargin;

    /// <summary>"[prefix]Herinnering: {dienst} op {datum}", the service cut off at <see cref="MaxServiceInSubject"/> characters.</summary>
    public static string Subject(string prefix, string service, string date)
    {
        var s = (service ?? "").Trim();
        if (s.Length > MaxServiceInSubject) s = s[..(MaxServiceInSubject - 1)].TrimEnd() + "…";
        return (prefix ?? "") + string.Format(ReminderTexts.Culture, ReminderTexts.Subject, s, date);
    }

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}

/// <summary>A mail to one colleague: no Cc, no Bcc, no attachments. The body is HTML.</summary>
/// <summary>
/// One mail from the desk mailbox. MoreTo: further recipients in To (the day report); Attachments: files
/// added to the draft before it is sent (the PDF of the day report). Both empty for the reminders and invitations.
/// Marker: a fixed word in a hidden property of the draft, so drafts of this kind that were left behind
/// can be found and removed without ever touching another draft of the desk mailbox. Never personal data.
/// </summary>
public sealed record MailData(string To, string ToName, string Subject, string HtmlBody,
    IReadOnlyList<string>? MoreTo = null, IReadOnlyList<MailAttachment>? Attachments = null, string? Marker = null);

/// <summary>A file attached to a mail: made in memory, never kept.</summary>
public sealed record MailAttachment(string Name, string ContentType, byte[] Content);

/// <summary>
/// Outcome of sending. DraftId: the draft that was made but not yet sent (keep it for the next try). DraftLeft: a draft
/// that should have been removed could not be (SendOnceAsync). Cleaned: older drafts of the same kind
/// that were left behind and are now removed.
/// </summary>
public sealed record MailSendResult(CalendarOutcome Outcome, string? DraftId = null, string? ErrorCode = null, string? ErrorText = null,
    bool DraftLeft = false, int Cleaned = 0)
{
    public static readonly MailSendResult Sent = new(CalendarOutcome.Ok);
}

/// <summary>Sends a mail from the desk mailbox (EWS now, Graph later). Never throws for expected failures.</summary>
public interface IMailService
{
    /// <param name="draftId">The draft of an earlier try that was made but not sent: that one is sent (never a second draft).</param>
    Task<MailSendResult> SendAsync(MailData mail, string? draftId, CancellationToken ct);
    /// <summary>Removes a draft that will not be sent any more (best effort).</summary>
    Task DeleteDraftAsync(string draftId, CancellationToken ct);

    /// <summary>
    /// Sends a mail whose draft is never kept (the day report and Nu mailen): whatever goes wrong after the
    /// draft was made (the attachment, reading it again, sending, a time-out, the app stopping), the draft is removed.
    /// Could it not be removed, DraftLeft says so. A next try always makes a new, complete draft. This default is for
    /// implementations without their own; EwsMailService also removes older drafts of the same kind (Marker).
    /// </summary>
    async Task<MailSendResult> SendOnceAsync(MailData mail, CancellationToken ct)
    {
        MailSendResult r;
        try { r = await SendAsync(mail, null, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new MailSendResult(CalendarOutcome.Transient, null, MailFailure.Cancelled); }
        if (r.Outcome == CalendarOutcome.Ok || r.DraftId is not { } draft) return r with { DraftId = null };
        try { await DeleteDraftAsync(draft, CancellationToken.None); return r with { DraftId = null }; }
        catch (Exception) { return r with { DraftId = null, DraftLeft = true }; }
    }
}

/// <summary>
/// A short sentence for the admin about a failed mail, for the status, the message on the screen and
/// the audit line, next to the code of Exchange. Never the text of Exchange itself (that can hold an address).
/// </summary>
public static class MailFailure
{
    /// <summary>The code of a send that stopped because the app stopped (no answer of Exchange).</summary>
    public const string Cancelled = "Cancelled";
    /// <summary>The code of a time-out of EWS (EwsCalendarService.Map).</summary>
    public const string Timeout = "Timeout";
    public const string IrresolvableConflict = "ErrorIrresolvableConflict";

    public const string ConflictText = "Exchange weigerde het concept van de e-mail (ErrorIrresolvableConflict). Controleer of het serviceaccount Send As heeft op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange. Dit gebeurt vaak in de minuten nadat Send As is gegeven of ingetrokken.";
    public const string TimeoutText = "Exchange reageerde niet op tijd; probeer het opnieuw.";
    public const string TimeoutRetryText = "Exchange reageerde niet op tijd; de app probeert het straks opnieuw.";
    public const string CancelledText = "De app werd gestopt tijdens het versturen; er is niets verstuurd.";
    public const string CancelledRetryText = "De app werd gestopt tijdens het versturen; de app probeert het na de start opnieuw.";

    /// <summary>The sentence for a known code, or null. Retry: the app tries again by itself (the planned day report).</summary>
    public static string? Explain(string? code, bool retry = false) => code switch
    {
        "ErrorSendAsDenied" => ReminderTexts.SendAsDenied,
        IrresolvableConflict => ConflictText,
        Timeout => retry ? TimeoutRetryText : TimeoutText,
        Cancelled => retry ? CancelledRetryText : CancelledText,
        _ => null
    };

    /// <summary>The detail of an audit line: the code and the sentence for the admin, never more.</summary>
    public static string Audit(string code, string? sentence) => sentence is null || sentence.Length == 0 ? code : code + ": " + sentence;
}

/// <summary>
/// At most N per minute: a sliding window of one minute over the moments of sending. In memory, one
/// instance for the app; the worker asks before every mail.
/// </summary>
public sealed class SendRateLimiter
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Queue<DateTime> _sent = new();
    private readonly object _lock = new();

    /// <summary>True (and counted) when one more may go now.</summary>
    public bool TryTake(DateTime nowUtc, int perMinute)
    {
        lock (_lock)
        {
            while (_sent.Count > 0 && nowUtc - _sent.Peek() >= Window) _sent.Dequeue();
            if (_sent.Count >= perMinute) return false;
            _sent.Enqueue(nowUtc);
            return true;
        }
    }
}

/// <summary>Builds the reminder mail with the building block of the appointment: same frame, same placeholders.</summary>
public static class ReminderMail
{
    /// <summary>The text of the settings, otherwise the text in the code.</summary>
    public static string ChooseTemplate(string? text)
    {
        var own = RichText.CleanForMail(text);
        return RichText.VisibleLength(own) > 0 ? own : RichText.CleanForMail(ReminderTexts.DefaultTemplate);
    }

    public static (string Subject, string Html) Build(string name, Service svc, DateTime startUtc, string timeZoneId,
        string appUrl, ReminderOptions reminder, MailFrame? frame = null, string? givenName = null, IReadOnlyList<BookedAsset>? assets = null)
    {
        var zone = TimeZoneHelper.Find(timeZoneId);
        var start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), zone);
        var c = CalendarTexts.Culture;
        var service = ServiceNaming.Label(svc.Name, svc.Subtitle);
        var date = start.ToString(CalendarTexts.DateFormat, c);
        var values = new AppointmentValues(name, service, date, start.ToString(CalendarTexts.TimeFormat, c), svc.Instructions, appUrl, GivenName: givenName,
            Assets: assets ?? Array.Empty<BookedAsset>());
        var html = AppointmentHtml.Build(frame ?? MailFrame.Default, ChooseTemplate(reminder.Text), values, ReminderTexts.Footer);
        return (ReminderRules.Subject(reminder.SubjectPrefix, service, date), html);
    }
}

/// <summary>Texts of the reminders, in one place. The screen texts are in REM_TXT in admin.js.</summary>
public static class ReminderTexts
{
    public static readonly CultureInfo Culture = CalendarTexts.Culture;
    /// <summary>{0} = the service, {1} = the day written out.</summary>
    public const string Subject = "Herinnering: {0} op {1}";
    /// <summary>The text in the code; the user looks at the final text later and changes it on the tab.</summary>
    public const string DefaultTemplate =
        "<p>{aanhef} dit is een herinnering aan je afspraak voor {dienst} op {datum} om {tijd}.</p>" +
        "<p>{instructies}</p>" +
        "<p>{middelen}</p>" +
        "<p>Wil je de afspraak wijzigen of annuleren? Gebruik deze link: {link}</p>";
    public const string Footer = "Deze herinnering is automatisch verstuurd door het reserveringssysteem.";

    public const string InvalidTime = "Vul een geldig tijdstip in voor de herinneringen (uu:mm).";
    public const string InvalidPerMinute = "Het aantal herinneringen per minuut moet tussen {0} en {1} liggen.";
    public const string PrefixTooLong = "Het voorvoegsel van het onderwerp mag maximaal {0} tekens hebben.";
    public const string TextTooLong = "De tekst van de herinnering mag maximaal {0} tekens hebben.";
    public const string TextHtmlTooLong = "De tekst van de herinnering heeft te veel opmaak (maximaal {0} tekens inclusief opmaak). Maak de tekst korter of gebruik minder opmaak.";

    /// <summary>ErrorSendAsDenied: the text of the user, also on the tab and in event 1005.</summary>
    public const string SendAsDenied = "Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.";
    public const string SkippedNoAddress = "Geen e-mailadres bekend: geen herinnering verstuurd.";
    public const string SkippedDomain = "Het adres valt buiten de toegestane ontvangstdomeinen: geen herinnering verstuurd.";
    public const string SkippedCancelled = "De afspraak is geannuleerd of verzet: deze herinnering vervalt.";
    public const string SkippedTooLate = "De afspraak begint binnen een uur: de herinnering is niet meer verstuurd.";
    public const string GaveUp = "Na 24 uur herhaalpogingen niet verstuurd: {0}";
    /// <summary>A failure of Exchange, without its own text (that can hold an address). {0} = the code.</summary>
    public const string ExchangeError = "Exchange weigerde de herinnering ({0}).";
    public const string Transient = "Exchange was tijdelijk niet bereikbaar of druk ({0}); de app probeert het opnieuw.";

    public const string NoChanges = "geen wijzigingen";

    public const string TestMailNoAddress = "Vul een geldig e-mailadres in voor de testmail.";
    public const string TestMailDomain = "Dit adres valt buiten de toegestane ontvangstdomeinen op de pagina Agenda en e-mail, tabblad Verbinding.";
    public const string TestMailNoLink = "De agendakoppeling is niet ingesteld (EWS-URL en balie-postbus). Vul die eerst in en sla op.";
    public const string TestMailNoService = "Kies een dienst voor de testmail.";
    public const string TestMailSent = "De testmail is verstuurd. Kijk in de postbus van het adres dat je hebt ingevuld.";
    public const string TestMailFailed = "De testmail is niet verstuurd: {0}";

    public const string LogWorkerError = "Onverwachte fout bij de herinneringen; de volgende ronde probeert het opnieuw.";
    public const string LogSendAs = "Herinneringen wachten: Send As ontbreekt. Volgende poging om {0:HH:mm} UTC.";
}
