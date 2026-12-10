using System.Globalization;

namespace DeskSlot.Core;

// "Opnieuw uitnodigen": after Niet verschenen the desk can send the colleague one mail from
// the desk mailbox with a link to the booking page. The same building block as the appointment and the reminder:
// frame, cleaned template, placeholders filled in once. Neutral (no EWS types), like Reminders.cs.

/// <summary>
/// One row per appointment that the desk invited again. The key is the reservation, so an appointment
/// can be invited at most once. No personal data: only the state, times and a Dutch reason without names or addresses.
/// The states are those of a reminder (Pending, Sent, Failed, Skipped).
/// </summary>
public class Invitation
{
    public Guid ReservationId { get; set; }
    public ReminderState State { get; set; } = ReminderState.Pending;
    /// <summary>When the desk asked for it.</summary>
    public DateTime RequestedUtc { get; set; }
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

/// <summary>The text of the invitation (block Opnieuw uitnodigen on the tab Agenda en e-mail), JSON under the Settings key "invitation".</summary>
public sealed class InvitationOptions
{
    /// <summary>Cleaned HTML; empty = the text in the code.</summary>
    public string Text { get; set; } = "";

    public InvitationOptions Copy() => (InvitationOptions)MemberwiseClone();
}

public static class InvitationRules
{
    /// <summary>Invitations read per round (like the reminders).</summary>
    public const int BatchSize = 100;

    public static InvitationOptions Clean(InvitationOptions o) => new() { Text = RichText.Clean(o.Text) };

    public static List<string> Validate(InvitationOptions o) =>
        RichTextLimits.Check(o.Text, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, InvitationTexts.TextTooLong, InvitationTexts.TextHtmlTooLong).ToList();

    /// <summary>"[prefix]Nieuwe afspraak maken: {dienst}", the prefix of the reminders, the service cut off like there.</summary>
    public static string Subject(string prefix, string service)
    {
        var s = (service ?? "").Trim();
        if (s.Length > ReminderRules.MaxServiceInSubject) s = s[..(ReminderRules.MaxServiceInSubject - 1)].TrimEnd() + "…";
        return (prefix ?? "") + string.Format(InvitationTexts.Culture, InvitationTexts.Subject, s);
    }

    /// <summary>Can a mail go at all: the EWS address and the desk mailbox filled in, and the web address of the app (the link is the point).</summary>
    public static string? NotPossible(CalendarOptions c, string appUrl) =>
        c.ServiceUrl.Length == 0 || c.Mailbox.Length == 0 ? "MailNotConfigured" : appUrl.Length == 0 ? "NoAppUrl" : null;
}

/// <summary>Builds the invitation with the building block of the appointment.</summary>
public static class InvitationMail
{
    public static string ChooseTemplate(string? text)
    {
        var own = RichText.CleanForMail(text);
        return RichText.VisibleLength(own) > 0 ? own : RichText.CleanForMail(InvitationTexts.DefaultTemplate);
    }

    /// <summary>
    /// Only the date and the service of the missed appointment: {tijd} and {instructies} stay empty, so
    /// the mail says nothing more about it (a paragraph with only {instructies} goes away).
    /// </summary>
    public static (string Subject, string Html) Build(string name, Service svc, DateTime startUtc, string timeZoneId,
        string appUrl, InvitationOptions invitation, string subjectPrefix, MailFrame? frame = null, string? givenName = null)
    {
        var zone = TimeZoneHelper.Find(timeZoneId);
        var start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), zone);
        var service = ServiceNaming.Label(svc.Name, svc.Subtitle);
        var date = start.ToString(CalendarTexts.DateFormat, CalendarTexts.Culture);
        // The standard text says "Je kunt een nieuwe afspraak maken"; its link says so too. An own,
        // saved text keeps the link text it had (the admin wrote the sentence around it).
        var standard = RichText.VisibleLength(RichText.CleanForMail(invitation.Text)) == 0;
        var values = new AppointmentValues(name, service, date, "", "", appUrl, standard ? InvitationTexts.LinkText : null, GivenName: givenName);
        var html = AppointmentHtml.Build(frame ?? MailFrame.Default, ChooseTemplate(invitation.Text), values, InvitationTexts.Footer);
        return (InvitationRules.Subject(subjectPrefix, service), html);
    }
}

/// <summary>Texts of "Opnieuw uitnodigen", in one place. The screen texts are in DAY_TXT and INV_TXT in admin.js.</summary>
public static class InvitationTexts
{
    public static readonly CultureInfo Culture = CalendarTexts.Culture;
    /// <summary>{0} = the service.</summary>
    public const string Subject = "Nieuwe afspraak maken: {0}";
    public const string DefaultTemplate =
        "<p>{aanhef}</p>" +
        "<p>Je had een afspraak voor {dienst} op {datum}, maar we hebben je niet gezien. Je kunt een nieuwe afspraak maken.</p>" +
        "<p>Gebruik deze link: {link}</p>";
    /// <summary>The text of the link in the standard text.</summary>
    public const string LinkText = "Nieuwe afspraak maken";
    public const string Footer = "Deze uitnodiging is verstuurd door de balie via het reserveringssysteem.";
    public const string TextTooLong = "De tekst van de uitnodiging mag maximaal {0} tekens hebben.";
    public const string TextHtmlTooLong = "De tekst van de uitnodiging heeft te veel opmaak (maximaal {0} tekens inclusief opmaak). Maak de tekst korter of gebruik minder opmaak.";

    public static string Message(string error) => error switch
    {
        "NotNoShow" => NotNoShow,
        "AlreadyInvited" => AlreadyInvited,
        "MailNotConfigured" => MailNotConfigured,
        "NoAppUrl" => NoAppUrl,
        "Anonymous" => AttendanceTexts.Anonymous,
        _ => AttendanceTexts.NotFound
    };

    public const string NotNoShow = "Alleen een afspraak met de status Niet verschenen kan opnieuw worden uitgenodigd.";
    public const string AlreadyInvited = "Voor deze afspraak is al een uitnodiging gevraagd; dat kan maar één keer.";
    public const string MailNotConfigured = "E-mail versturen is niet ingesteld (EWS-URL en balie-postbus op de pagina Agenda en e-mail, tabblad Verbinding).";
    public const string NoAppUrl = "Het webadres van de app is niet ingesteld (pagina Instellingen, tabblad Algemeen); zonder link heeft de uitnodiging geen zin.";
    public const string Requested = "De uitnodiging wordt verstuurd.";

    public const string SkippedNotNoShow = "De afspraak staat niet meer op Niet verschenen: de uitnodiging vervalt.";
    public const string SkippedNoAddress = "Geen e-mailadres bekend: geen uitnodiging verstuurd.";
    public const string SkippedDomain = "Het adres valt buiten de toegestane ontvangstdomeinen: geen uitnodiging verstuurd.";
    public const string SkippedNotConfigured = "E-mail versturen is niet (meer) ingesteld: geen uitnodiging verstuurd.";
    /// <summary>{0} = the code of Exchange.</summary>
    public const string ExchangeError = "Exchange weigerde de uitnodiging ({0}).";

    // ---- audit: the id of the appointment, never names or addresses ----
    public const string NoChanges = "geen wijzigingen";

    public const string LogWorkerError = "Onverwachte fout bij de uitnodigingen; de volgende ronde probeert het opnieuw.";
}
