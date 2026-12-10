using System.Globalization;
using System.Text;

namespace DeskSlot.Core;

// Cancelling by the desk: a desk user or admin cancels a Booked appointment that has not
// started yet, with a reason. The colleague gets the cancellation of Exchange (the calendar outbox, as when cancelling
// themselves) and a short mail from the desk mailbox with the reason and a link to book again. The mail is the building
// block of the appointment, sent like "Opnieuw uitnodigen". Neutral (no EWS types).

/// <summary>
/// One row per appointment that the desk cancelled. The key is the reservation, so at most one mail per
/// appointment. The reason is plain text that the colleague reads (possibly a personal detail): it stays as long as the
/// appointment itself and goes with the anonymisation of the clean-up task. The states are those of a reminder.
/// </summary>
public class DeskCancellation
{
    public Guid ReservationId { get; set; }
    /// <summary>The reason the desk typed, cleaned (CancellationRules.CleanReason), at most 200 characters.</summary>
    public string Reason { get; set; } = "";
    /// <summary>When the desk cancelled.</summary>
    public DateTime RequestedUtc { get; set; }
    public ReminderState State { get; set; } = ReminderState.Pending;
    public int Attempts { get; set; }
    public DateTime? FirstFailureUtc { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public string? LastErrorCode { get; set; }
    /// <summary>A Dutch reason of the app, never a text of Exchange (that can hold an address).</summary>
    public string? LastErrorText { get; set; }
    /// <summary>The draft in the desk mailbox, kept when sending failed, so a retry sends that same draft.</summary>
    public string? DraftId { get; set; }
    public DateTime? SentUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>The mail at a cancellation by the desk (tab Annuleren door de balie on the page Agenda en e-mail), JSON under the Settings key "cancellation".</summary>
public sealed class CancellationOptions
{
    /// <summary>Send the colleague a mail (standard on).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Cleaned HTML; empty = the text in the code.</summary>
    public string Text { get; set; } = "";

    public CancellationOptions Copy() => (CancellationOptions)MemberwiseClone();
}

public static class CancellationRules
{
    /// <summary>The reason: at most this many characters after cleaning.</summary>
    public const int MaxReason = 200;
    /// <summary>At most this many appointments in one "Alle afspraken van deze dag annuleren" (the maximum of one day overview).</summary>
    public const int MaxBulk = DayReportRules.MaxAppointments;
    /// <summary>Mails read per round (like the invitations).</summary>
    public const int BatchSize = 100;

    /// <summary>
    /// The reason as plain text on one line: control characters and line breaks become one space, runs of white space
    /// one space, trimmed at both ends. The 200 characters count after cleaning.
    /// </summary>
    public static string CleanReason(string? reason)
    {
        var sb = new StringBuilder();
        var space = false;
        foreach (var c in reason ?? "")
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Null, or the error code of a reason that is already cleaned: NoReason or ReasonTooLong.</summary>
    public static string? CheckReason(string clean) => clean.Length == 0 ? "NoReason" : clean.Length > MaxReason ? "ReasonTooLong" : null;

    /// <summary>
    /// Can the desk cancel this appointment? Null, or an error code: Cancelled, NotBooked, Anonymous or Started. Only
    /// Booked and not yet started; the change deadline of the service is for the colleague, not for the desk.
    /// </summary>
    public static string? Check(ReservationStatus status, bool anonymous, DateTime startUtc, DateTime nowUtc)
    {
        if (status == ReservationStatus.Cancelled) return "Cancelled";
        if (status != ReservationStatus.Booked) return "NotBooked";
        if (anonymous) return "Anonymous";
        return startUtc <= nowUtc ? "Started" : null;
    }

    public static bool CanCancel(ReservationStatus status, bool anonymous, DateTime startUtc, DateTime nowUtc) => Check(status, anonymous, startUtc, nowUtc) is null;

    public static CancellationOptions Clean(CancellationOptions o) => new() { Enabled = o.Enabled, Text = RichText.Clean(o.Text) };

    public static List<string> Validate(CancellationOptions o) =>
        RichTextLimits.Check(o.Text, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, CancellationTexts.TextTooLong, CancellationTexts.TextHtmlTooLong).ToList();

    /// <summary>
    /// Why no mail goes at a cancellation, decided at the moment of cancelling: Off (the switch), MailNotConfigured
    /// (no EWS address or desk mailbox); null = the mail is sent. Without the web address of the app the mail still
    /// goes, without the sentence with the link (the reason is the point, unlike the invitation).
    /// </summary>
    public static string? NoMail(CancellationOptions o, CalendarOptions c) =>
        !o.Enabled ? "Off" : c.ServiceUrl.Length == 0 || c.Mailbox.Length == 0 ? "MailNotConfigured" : null;

    /// <summary>"[prefix]Afspraak geannuleerd: {dienst} op {datum}", the prefix of the reminders, the service cut off like there.</summary>
    public static string Subject(string prefix, string service, string date)
    {
        var s = (service ?? "").Trim();
        if (s.Length > ReminderRules.MaxServiceInSubject) s = s[..(ReminderRules.MaxServiceInSubject - 1)].TrimEnd() + "…";
        return (prefix ?? "") + string.Format(CancellationTexts.Culture, CancellationTexts.Subject, s, date);
    }
}

/// <summary>Builds the mail with the building block of the appointment.</summary>
public static class CancellationMail
{
    public static string ChooseTemplate(string? text)
    {
        var own = RichText.CleanForMail(text);
        return RichText.VisibleLength(own) > 0 ? own : RichText.CleanForMail(CancellationTexts.DefaultTemplate);
    }

    /// <summary>{aanhef}, {naam}, {dienst}, {datum}, {tijd}, {reden} and {link}; {instructies} stays empty (a paragraph with only {instructies} goes away).</summary>
    public static (string Subject, string Html) Build(string name, Service svc, DateTime startUtc, string timeZoneId, string reason,
        string appUrl, CancellationOptions options, string subjectPrefix, MailFrame? frame = null, string? givenName = null)
    {
        var zone = TimeZoneHelper.Find(timeZoneId);
        var start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), zone);
        var service = ServiceNaming.Label(svc.Name, svc.Subtitle);
        var date = start.ToString(CalendarTexts.DateFormat, CalendarTexts.Culture);
        var time = start.ToString(CalendarTexts.TimeFormat, CalendarTexts.Culture);
        var standard = RichText.VisibleLength(RichText.CleanForMail(options.Text)) == 0;
        var values = new AppointmentValues(name, service, date, time, "", appUrl, standard ? CancellationTexts.LinkText : null,
            Reason: CancellationRules.CleanReason(reason), GivenName: givenName);
        var html = AppointmentHtml.Build(frame ?? MailFrame.Default, ChooseTemplate(options.Text), values, CancellationTexts.Footer);
        return (CancellationRules.Subject(subjectPrefix, service, date), html);
    }
}

/// <summary>Texts of cancelling by the desk, in one place. The screen texts are in DAY_TXT and CAN_TXT in admin.js.</summary>
public static class CancellationTexts
{
    public static readonly CultureInfo Culture = CalendarTexts.Culture;
    /// <summary>{0} = the service, {1} = the date.</summary>
    public const string Subject = "Afspraak geannuleerd: {0} op {1}";
    public const string DefaultTemplate =
        "<p>{aanhef}</p>" +
        "<p>Je afspraak voor {dienst} op {datum} om {tijd} is geannuleerd door de balie.</p>" +
        "<p>Reden: {reden}</p>" +
        "<p>Je kunt een nieuwe afspraak maken via deze link: {link}</p>";
    /// <summary>The text of the link in the standard text.</summary>
    public const string LinkText = "Nieuwe afspraak maken";
    public const string Footer = "Dit bericht is verstuurd door de balie via het reserveringssysteem.";
    public const string TextTooLong = "De tekst van de e-mail bij annuleren mag maximaal {0} tekens hebben.";
    public const string TextHtmlTooLong = "De tekst van de e-mail bij annuleren heeft te veel opmaak (maximaal {0} tekens inclusief opmaak). Maak de tekst korter of gebruik minder opmaak.";
    /// <summary>The reason filled in in the preview.</summary>
    public const string PreviewReason = "De balie is op deze dag gesloten.";

    public static string Message(string error) => error switch
    {
        "Cancelled" => Cancelled,
        "NotBooked" => NotBooked,
        "Anonymous" => AttendanceTexts.Anonymous,
        "Started" => Started,
        "NoReason" => NoReason,
        "ReasonTooLong" => string.Format(Culture, ReasonTooLong, CancellationRules.MaxReason),
        "TooMany" => string.Format(Culture, TooMany, CancellationRules.MaxBulk),
        "NoneToCancel" => NoneToCancel,
        "NotFailed" => NotFailed,
        _ => AttendanceTexts.NotFound
    };

    public const string Cancelled = "Deze afspraak is al geannuleerd.";
    public const string NotBooked = "Alleen een afspraak met de status Geboekt kan worden geannuleerd.";
    public const string Started = "Deze afspraak is al begonnen; leg in plaats daarvan de aanwezigheid vast.";
    /// <summary>Neutral: the screen has its own sentence for each state of the mail.</summary>
    public const string NoReason = "Vul een reden in.";
    public const string ReasonTooLong = "De reden mag maximaal {0} tekens hebben.";
    public const string TooMany = "Er kunnen maximaal {0} afspraken tegelijk worden geannuleerd.";
    public const string NoneToCancel = "Er zijn op deze dag geen afspraken (meer) die nog niet zijn begonnen en op Geboekt staan.";
    public const string NotFailed = "Alleen een mislukte e-mail kan opnieuw worden geprobeerd.";
    public const string CancelledOne = "De afspraak is geannuleerd.";
    public const string CancelledMany = "{0} afspraken zijn geannuleerd.";
    public const string Retried = "De e-mail wordt opnieuw verstuurd.";

    /// <summary>The fixed sentences why no mail went (stored in the row; never a text of Exchange).</summary>
    public const string SkippedOff = "De e-mail bij annuleren staat uit (pagina Agenda en e-mail, tabblad Annuleren door de balie).";
    public const string SkippedNotConfigured = "E-mail versturen is niet ingesteld (EWS-URL en balie-postbus op de pagina Agenda en e-mail, tabblad Verbinding).";
    public const string SkippedNoAddress = "Geen e-mailadres bekend: geen e-mail verstuurd.";
    public const string SkippedDomain = "Het adres valt buiten de toegestane ontvangstdomeinen: geen e-mail verstuurd.";
    /// <summary>{0} = the code of Exchange.</summary>
    public const string ExchangeError = "Exchange weigerde de e-mail ({0}).";

    public static string NoMailText(string code) => code == "Off" ? SkippedOff : SkippedNotConfigured;

    /// <summary>Shown on the tab Afspraken and in the dialog when no mail goes.</summary>
    public const string NoteOff = "De e-mail bij annuleren staat uit: de gebruiker krijgt alleen de afzegging in de agenda (als de agendakoppeling aan staat).";
    public const string NoteNotConfigured = "E-mail versturen is niet ingesteld: de gebruiker krijgt alleen de afzegging in de agenda (als de agendakoppeling aan staat).";

    public static string Note(string code) => code == "Off" ? NoteOff : NoteNotConfigured;

    public const string NoChanges = "geen wijzigingen";

    public const string LogWorkerError = "Onverwachte fout bij de e-mails bij annuleren; de volgende ronde probeert het opnieuw.";
}
