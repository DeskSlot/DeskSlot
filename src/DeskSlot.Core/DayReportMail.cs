using System.Globalization;

namespace DeskSlot.Core;

// The day report by e-mail (FO 10.2): every workday at a set time the PDF "Afspraken per
// dag" of a chosen day to one or more internal addresses, from the desk mailbox, with the building block of the other
// mails and the sending layer of the reminders. Neutral (no EWS types), like Reminders.cs.

/// <summary>For which day the report is: the next workday (the default: the desk prepares) or today.</summary>
public enum DayReportTarget { NextWorkday = 0, Today = 1 }

/// <summary>The block Dagrapport on the tab Agenda en e-mail: JSON under the Settings key "dayReport".</summary>
public sealed class DayReportMailOptions
{
    public bool Enabled { get; set; }
    /// <summary>Internal addresses, each within the allowed recipient domains of the tab.</summary>
    public List<string> Recipients { get; set; } = new();
    /// <summary>"HH:mm" in the time zone of the app, on workdays.</summary>
    public string SendTime { get; set; } = "16:00";
    public DayReportTarget For { get; set; } = DayReportTarget.NextWorkday;
    /// <summary>Plain text with {dag}, {datum} and {aantal}.</summary>
    public string Subject { get; set; } = DayReportMailTexts.DefaultSubject;
    /// <summary>Cleaned HTML; empty = the text in the code.</summary>
    public string Text { get; set; } = "";

    public DayReportMailOptions Copy() => new()
    {
        Enabled = Enabled, Recipients = new List<string>(Recipients), SendTime = SendTime, For = For, Subject = Subject, Text = Text
    };
}

/// <summary>
/// One row per day that a day report was planned for: the key is the date of the report, so a report goes
/// at most once per date, also after a restart. No names, addresses or content: only the state, the number of
/// recipients, times and a Dutch reason. The states are those of a reminder (Pending, Sent, Failed, Skipped).
/// </summary>
public class DayReportSend
{
    public DateOnly ReportDate { get; set; }
    public ReminderState State { get; set; } = ReminderState.Pending;
    public int Recipients { get; set; }
    public int Attempts { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public string? LastErrorCode { get; set; }
    /// <summary>A Dutch reason of the app, never a text of Exchange (that can hold an address).</summary>
    public string? LastErrorText { get; set; }
    /// <summary>The draft in the desk mailbox when sending failed after the attachment was added: the next try sends it.</summary>
    public string? DraftId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? SentUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

public static class DayReportMailRules
{
    /// <summary>At most this many recipients: a day report goes to a few internal addresses, not a list.</summary>
    public const int MaxRecipients = 10;
    public const int MaxSubject = 150;
    /// <summary>A failed report is tried this many times in all (first try plus three retries after 1; 5 and 15 minutes), then Failed.</summary>
    public const int MaxAttempts = 4;
    /// <summary>The fixed word in the hidden property of a draft of the day report: only these drafts are ever cleaned up.</summary>
    public const string DraftMarker = "dagrapport";

    public static TimeOnly? Time(string? s) =>
        TimeOnly.TryParseExact((s ?? "").Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    public static bool IsWorkday(DateOnly d) => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    /// <summary>The date the report of a sending day is about.</summary>
    public static DateOnly Target(DateOnly sendDay, DayReportTarget target, SchedulingOptions opt) =>
        target == DayReportTarget.Today ? sendDay : DayReportRules.NextWorkday(sendDay, opt);

    /// <summary>
    /// The report that is due now, or null. Only on a workday (Monday to Friday; a closed day of the desk is no reason
    /// not to send: the mail comes from the server, and the next workday still needs its list), from the set time on
    /// (a time that does not exist because of the change to summer time moves to after the jump, like the back-up),
    /// and until the end of that day: a moment missed because the app was not running is caught up the same day, never
    /// a day later. Whether it really goes (not on a closed day or a day without appointments) the caller decides.
    /// </summary>
    public static DateOnly? Due(DateTime nowUtc, DayReportMailOptions o, SchedulingOptions opt, TimeZoneInfo zone)
    {
        if (!o.Enabled || Time(o.SendTime) is not { } time) return null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone));
        if (!IsWorkday(today) || nowUtc < BackupSchedule.MomentUtc(today, time, zone)) return null;
        return Target(today, o.For, opt);
    }

    /// <summary>The next planned moment from now (for the status in the block), or null when off.</summary>
    public static (DateTime AtUtc, DateOnly Report)? Next(DateTime nowUtc, DayReportMailOptions o, SchedulingOptions opt, TimeZoneInfo zone)
    {
        if (!o.Enabled || Time(o.SendTime) is not { } time) return null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone));
        for (var d = today; d <= today.AddDays(7); d = d.AddDays(1))
        {
            if (!IsWorkday(d)) continue;
            var at = BackupSchedule.MomentUtc(d, time, zone);
            if (at > nowUtc) return (at, Target(d, o.For, opt));
        }
        return null;
    }

    /// <summary>Spaces off, empty lines away, lower case, no doubles; the subject on one line.</summary>
    public static DayReportMailOptions Clean(DayReportMailOptions o) => new()
    {
        Enabled = o.Enabled,
        Recipients = MailRecipients.Clean(o.Recipients),
        SendTime = (o.SendTime ?? "").Trim(),
        For = Enum.IsDefined(o.For) ? o.For : DayReportTarget.NextWorkday,
        Subject = string.Join(" ", (o.Subject ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
        Text = RichText.Clean(o.Text)
    };

    /// <summary>The errors of the block; every address valid and within the allowed recipient domains of the tab.</summary>
    public static List<string> Validate(DayReportMailOptions o, IReadOnlyList<string> allowedDomains)
    {
        var e = new List<string>();
        if (Time(o.SendTime) is null) e.Add(DayReportMailTexts.BadTime);
        MailRecipients.Validate(o.Recipients, allowedDomains, MaxRecipients, e);
        if (o.Enabled && o.Recipients.Count == 0) e.Add(DayReportMailTexts.NoRecipients);
        if (o.Subject.Length == 0) e.Add(DayReportMailTexts.NoSubject);
        if (o.Subject.Length > MaxSubject) e.Add(string.Format(DayReportMailTexts.Culture, DayReportMailTexts.SubjectTooLong, MaxSubject));
        e.AddRange(RichTextLimits.Check(o.Text, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, DayReportMailTexts.TextTooLong, DayReportMailTexts.TextHtmlTooLong));
        return e;
    }

    /// <summary>"Ontvangers: 1 → 2"-style changes for the audit line, never the addresses.</summary>
    /// <summary>The changed settings for the audit line: codes and values, never the addresses or the texts.</summary>
    public static AuditChanges Changes(DayReportMailOptions old, DayReportMailOptions now)
    {
        var c = new AuditChanges().Set(AuditMailFields.DayReportEnabled, old.Enabled, now.Enabled);
        if (!old.Recipients.SequenceEqual(now.Recipients))
        {
            if (old.Recipients.Count == now.Recipients.Count) c.Note(AuditMailFields.DayReportRecipientsChanged, now.Recipients.Count);
            else c.Change(AuditMailFields.DayReportRecipients, old.Recipients.Count, now.Recipients.Count);
        }
        c.Set(AuditMailFields.DayReportTime, old.SendTime, now.SendTime).Set(AuditMailFields.DayReportFor, old.For, now.For);
        if (old.Subject != now.Subject) c.Note(AuditMailFields.DayReportSubject);
        if (old.Text != now.Text) c.Note(AuditMailFields.DayReportText);
        return c;
    }
    public static string ForText(DayReportTarget t) => t == DayReportTarget.Today ? DayReportMailTexts.ForToday : DayReportMailTexts.ForNextWorkday;
}

/// <summary>
/// The recipients of a mail of the app to internal addresses (the day report; the alerts), in
/// one place: cleaned the same way, checked the same way (a valid address within the allowed recipient domains of the
/// page Agenda en e-mail, tab Verbinding) and filtered the same way when sending.
/// </summary>
public static class MailRecipients
{
    /// <summary>Spaces off, empty lines away, lower case, no doubles.</summary>
    public static List<string> Clean(IEnumerable<string?>? list) =>
        (list ?? []).Select(r => (r ?? "").Trim().ToLowerInvariant()).Where(r => r.Length > 0).Distinct().ToList();

    /// <summary>Adds the errors of these (cleaned) recipients: too many, not a valid address, outside the allowed domains.</summary>
    public static void Validate(IReadOnlyList<string> recipients, IReadOnlyList<string> allowedDomains, int max, List<string> errors)
    {
        if (recipients.Count > max) errors.Add(string.Format(DayReportMailTexts.Culture, DayReportMailTexts.TooManyRecipients, max));
        foreach (var r in recipients.Take(max))
        {
            if (!AddressRules.IsLookupAddress(r)) errors.Add(string.Format(DayReportMailTexts.Culture, DayReportMailTexts.BadAddress, r.Length > 60 ? r[..60] + "…" : r));
            else if (!CalendarOptionsRules.IsAllowedRecipient(r, allowedDomains)) errors.Add(string.Format(DayReportMailTexts.Culture, DayReportMailTexts.OutsideDomains, r));
        }
    }

    /// <summary>The recipients that are (still) valid and within the allowed recipient domains when sending.</summary>
    public static List<string> Usable(IEnumerable<string> recipients, IReadOnlyList<string> allowedDomains, int max) =>
        recipients.Select(r => r.Trim()).Where(r => AddressRules.IsLookupAddress(r) && CalendarOptionsRules.IsAllowedRecipient(r, allowedDomains))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();
}

/// <summary>The day of the preview: the day the next planned report is for, also while it is off.</summary>
public static class DayReportPreview
{
    public static DateOnly Date(DayReportMailOptions o, SchedulingOptions opt, TimeZoneInfo zone, DateTime nowUtc, DateOnly today, DateOnly nextWorkday)
    {
        var on = o.Copy();
        on.Enabled = true;
        return DayReportMailRules.Next(nowUtc, on, opt, zone)?.Report ?? (o.For == DayReportTarget.Today ? today : nextWorkday);
    }
}

/// <summary>Builds the mail of the day report with the building block of the other mails.</summary>
public static class DayReportMail
{
    public static string ChooseTemplate(string? text)
    {
        var own = RichText.CleanForMail(text);
        return RichText.VisibleLength(own) > 0 ? own : RichText.CleanForMail(DayReportMailTexts.DefaultTemplate);
    }

    /// <summary>{dag} = the weekday, {datum} = the date written out without it, {aantal} = "12 afspraken".</summary>
    public static (string Day, string Date, string Count) Values(DateOnly date, int count) => (
        date.ToString("dddd", ReportTexts.Culture),
        date.ToString("d MMMM yyyy", ReportTexts.Culture),
        string.Format(ReportTexts.Culture, Plural.Pick(count, DayReportMailTexts.CountOne, DayReportMailTexts.Count), count));

    public static string Subject(string subject, DateOnly date, int count)
    {
        var (day, d, n) = Values(date, count);
        var s = (string.IsNullOrWhiteSpace(subject) ? DayReportMailTexts.DefaultSubject : subject).Replace("{dag}", day).Replace("{datum}", d).Replace("{aantal}", n);
        return s.Length <= DayReportMailRules.MaxSubject ? s : s[..(DayReportMailRules.MaxSubject - 1)] + "…";
    }

    /// <param name="note">A plain sentence under the text when there is nothing to report (Nu mailen on a closed or empty day), or null.</param>
    public static (string Subject, string Html) Build(DateOnly date, int count, string? note, DayReportMailOptions o, string appUrl, MailFrame? frame = null)
    {
        var (day, d, n) = Values(date, count);
        var template = ChooseTemplate(o.Text);
        if (note is { Length: > 0 }) template += "<p>" + System.Net.WebUtility.HtmlEncode(note) + "</p>";
        var adminUrl = appUrl.Length == 0 ? "" : appUrl.TrimEnd('/') + "/admin/";
        var values = new AppointmentValues("", "", d, "", "", adminUrl, DayReportMailTexts.LinkText, day, n, Salutation: false);
        return (Subject(o.Subject, date, count), AppointmentHtml.Build(frame ?? MailFrame.Default, template, values, DayReportMailTexts.Footer));
    }
}

/// <summary>Texts of the day report by e-mail, in one place. The screen texts are in DR_TXT in admin.js.</summary>
public static class DayReportMailTexts
{
    public static readonly CultureInfo Culture = CalendarTexts.Culture;
    public const string DefaultSubject = "[DeskSlot] Afspraken voor {dag} {datum}";
    public const string DefaultTemplate =
        "<p>Hierbij de afspraken voor {dag} {datum}: {aantal}. De lijst staat als PDF in de bijlage.</p>" +
        "<p>De actuele stand staat in het beheer: {link}</p>";
    public const string LinkText = "De pagina Afspraken openen";
    public const string Footer = "Dit dagrapport is automatisch verstuurd door het reserveringssysteem.";
    /// <summary>{0} = number of appointments.</summary>
    public const string Count = "{0} afspraken";
    public const string CountOne = "1 afspraak";
    public const string Attachment = "application/pdf";

    // ---- validation ----
    public const string BadTime = "Vul een geldig tijdstip in (uu:mm).";
    /// <summary>{0} = the maximum.</summary>
    public const string TooManyRecipients = "Hooguit {0} ontvangers.";
    /// <summary>{0} = the address.</summary>
    public const string BadAddress = "Geen geldig e-mailadres: {0}.";
    /// <summary>{0} = the address.</summary>
    public const string OutsideDomains = "Het adres {0} valt buiten de toegestane ontvangstdomeinen op het tabblad Verbinding.";
    public const string NoRecipients = "Vul minstens één ontvanger in om het dagrapport aan te zetten.";
    public const string NoSubject = "Vul een onderwerp in.";
    /// <summary>{0} = the maximum.</summary>
    public const string SubjectTooLong = "Het onderwerp mag hooguit {0} tekens hebben.";
    public const string TextTooLong = "De tekst van het dagrapport mag maximaal {0} tekens hebben.";
    public const string TextHtmlTooLong = "De tekst van het dagrapport heeft te veel opmaak (maximaal {0} tekens inclusief opmaak). Maak de tekst korter of gebruik minder opmaak.";

    // ---- states and reasons (no names or addresses) ----
    public const string SkippedClosed = "De balie is die dag gesloten: niets verstuurd.";
    public const string SkippedEmpty = "Er zijn die dag geen afspraken: niets verstuurd.";
    public const string SkippedNoRecipients = "Er is geen ontvanger (meer) binnen de toegestane ontvangstdomeinen: niets verstuurd.";
    public const string SkippedTooMany = "Het rapport zou te veel afspraken bevatten: niets verstuurd.";
    // ---- the preview ----
    public const string PreviewClosed = "De balie is op die dag gesloten: het geplande dagrapport gaat dan niet uit (Nu mailen kan wel).";
    public const string PreviewEmpty = "Er zijn op die dag geen afspraken: het geplande dagrapport gaat dan niet uit (Nu mailen kan wel).";
    public const string NotConfigured = "E-mail versturen is niet ingesteld (de EWS-URL en de balie-postbus op de pagina Agenda en e-mail, tabblad Verbinding, en het webadres van de app op de pagina Instellingen, tabblad Algemeen).";
    /// <summary>{0} = the code of Exchange.</summary>
    public const string ExchangeError = "Exchange weigerde het dagrapport ({0}).";
    /// <summary>{0} = the reason of the last try.</summary>
    public const string GaveUp = "Na de herhaalpogingen niet verstuurd: {0}";
    /// <summary>{0} = the code.</summary>
    public const string Transient = "Tijdelijk probleem ({0}); er volgt een nieuwe poging.";

    // ---- Nu mailen (from the tab Afspraken) ----
    public const string NowSent = "Het dagrapport is verstuurd.";
    /// <summary>{0} = the reason.</summary>
    public const string NowFailed = "Het dagrapport is niet verstuurd: {0}";
    public const string NowBadAddress = "Vul één geldig e-mailadres in.";
    public const string NowOutsideDomains = "Dit adres valt buiten de toegestane ontvangstdomeinen (pagina Agenda en e-mail, tabblad Verbinding).";

    // ---- audit: the date, the number of recipients and the outcome; never the addresses or names ----
    // ---- drafts ----
    public const string ForNextWorkday = "volgende werkdag";
    public const string ForToday = "vandaag";
    public const string NoChanges = "geen wijzigingen";

    public const string LogWorkerError = "Onverwachte fout bij het dagrapport per e-mail; de volgende ronde probeert het opnieuw.";
}
