using System.Globalization;
using System.Net;

namespace DeskSlot.Core;

// Alerts by e-mail: a mail to a few internal addresses when a
// problem of the event log starts, every 4 hours while it lasts, and when it is over. The moment comes from
// ProblemTracker (the same as the Windows event log), never from an own count. Now only for event 1008 (TOPdesk); a new
// kind is a row in AlertKinds, keyed on the number of the event. Neutral (no EWS types), like Reminders.cs.

/// <summary>The tab Meldingen on the page Agenda en e-mail: JSON under the Settings key "alerts".</summary>
public sealed class AlertOptions
{
    public bool Enabled { get; set; }
    /// <summary>Internal addresses, each within the allowed recipient domains (the same check as the day report).</summary>
    public List<string> Recipients { get; set; } = new();
    /// <summary>The numbers of the kinds that are switched off; every kind is on unless it is here (so a new kind starts on).</summary>
    public List<int> Off { get; set; } = new();

    public bool IsOn(int eventId) => !Off.Contains(eventId);

    public AlertOptions Copy() => new() { Enabled = Enabled, Recipients = new List<string>(Recipients), Off = new List<int>(Off) };
}

/// <summary>
/// One kind of alert: the event of the problem, the name on the tab and the fixed sentences of the mail. The sentence
/// of the kind of fault comes from the arguments of the event (for 1008 the code, as a Dutch sentence).
/// </summary>
public sealed record AlertKind(OperationalEvent Event, string Label, string SubjectStarted, string SubjectRepeated, string SubjectRecovered,
    string Since, string Consequence, string RecoveredText, Func<IReadOnlyList<object?>, string?> Reason);

public static class AlertKinds
{
    /// <summary>Event 1008: TOPdesk gives no usable answer.</summary>
    public static readonly AlertKind Topdesk = new(OperationalEvents.TopdeskDown, AlertTexts.TopdeskLabel,
        AlertTexts.TopdeskSubjectStarted, AlertTexts.TopdeskSubjectRepeated, AlertTexts.TopdeskSubjectRecovered,
        AlertTexts.TopdeskSince, AlertTexts.TopdeskConsequence, AlertTexts.TopdeskRecovered,
        args => args.Count > 0 && args[0] is string code && code.Length > 0 && code != OperationalEvents.Unknown ? TopdeskReason(code) : null);

    /// <summary>The sentence of the connection test for this code (the same as the page Auditlog); an unknown code never as itself.</summary>
    private static string TopdeskReason(string code)
    {
        var s = AuditTexts.TopdeskTestReason("", code);
        return s == code ? AlertTexts.UnknownFault : s;
    }

    public static readonly IReadOnlyList<AlertKind> All = [Topdesk];

    public static AlertKind? Find(int eventId) => All.FirstOrDefault(k => k.Event.Id == eventId);
}

public static class AlertRules
{
    /// <summary>At most this many recipients, like the day report: a few internal addresses, not a list.</summary>
    public const int MaxRecipients = DayReportMailRules.MaxRecipients;
    /// <summary>A failed alert is tried this many times in all: the first try and three retries after 1, 5 and 15 minutes (the schedule of the outbox).</summary>
    public const int MaxAttempts = 4;
    /// <summary>The fixed word in the hidden property of the draft: only these drafts are ever cleaned up.</summary>
    public const string DraftMarker = "melding";

    public static AlertOptions Clean(AlertOptions o) => new()
    {
        Enabled = o.Enabled,
        Recipients = MailRecipients.Clean(o.Recipients),
        Off = (o.Off ?? new()).Where(id => AlertKinds.Find(id) is not null).Distinct().Order().ToList()
    };

    /// <summary>The errors of the tab: 1 to 10 recipients when switched on, each valid and within the allowed domains.</summary>
    public static List<string> Validate(AlertOptions o, IReadOnlyList<string> allowedDomains)
    {
        var e = new List<string>();
        MailRecipients.Validate(o.Recipients, allowedDomains, MaxRecipients, e);
        if (o.Enabled && o.Recipients.Count == 0) e.Add(AlertTexts.NoRecipients);
        return e;
    }

    /// <summary>The changed settings for the audit line: the recipients only as a number, never the addresses.</summary>
    public static AuditChanges Changes(AlertOptions old, AlertOptions now)
    {
        var c = new AuditChanges().Set(AuditAlertFields.Enabled, old.Enabled, now.Enabled);
        if (!old.Recipients.SequenceEqual(now.Recipients))
        {
            if (old.Recipients.Count == now.Recipients.Count) c.Note(AuditAlertFields.RecipientsChanged, now.Recipients.Count);
            else c.Change(AuditAlertFields.Recipients, old.Recipients.Count, now.Recipients.Count);
        }
        foreach (var k in AlertKinds.All) c.Set(AuditAlertFields.Kind(k.Event.Id), old.IsOn(k.Event.Id), now.IsOn(k.Event.Id));
        return c;
    }

    /// <summary>Mail can go: the EWS address and the desk mailbox are filled in (the calendar link need not be on, like the day report).</summary>
    public static bool CanSend(CalendarOptions c) => !string.IsNullOrWhiteSpace(c.ServiceUrl) && !string.IsNullOrWhiteSpace(c.Mailbox);

    /// <summary>"1 minuut", "40 minuten", "2 uur", "5 uur en 1 minuut": whole minutes, at least one.</summary>
    public static string Duration(TimeSpan d)
    {
        var minutes = (int)Math.Max(1, Math.Floor(d.TotalMinutes));
        var m = string.Format(AlertTexts.Culture, Plural.Pick(minutes % 60, AlertTexts.MinuteOne, AlertTexts.Minutes), minutes % 60);
        if (minutes < 60) return m;
        var h = string.Format(AlertTexts.Culture, AlertTexts.Hours, minutes / 60);
        return minutes % 60 == 0 ? h : string.Format(AlertTexts.Culture, AlertTexts.HoursAndMinutes, h, m);
    }
}

/// <summary>Builds the mail of an alert with the frame of the other mails: fixed Dutch sentences, no editor.</summary>
public static class AlertMail
{
    /// <param name="runningCampaigns">The number of running campaigns (their mails wait while TOPdesk is down), or null when not known.</param>
    /// <param name="test">A test of the tab: "(test)" in the subject and a sentence that there is no fault now.</param>
    public static (string Subject, string Html) Build(AlertKind kind, AlertPhase phase, DateTime sinceUtc, DateTime atUtc, IReadOnlyList<object?> args,
        TimeZoneInfo zone, string appUrl, string prefix, MailFrame frame, int? runningCampaigns, bool test = false)
    {
        var c = AlertTexts.Culture;
        var since = ReportTexts.DateAndTime(sinceUtc, zone);
        var lasted = AlertRules.Duration(atUtc - sinceUtc);
        var p = new List<string>();
        if (test) p.Add(AlertTexts.TestNote);
        if (phase == AlertPhase.Recovered)
        {
            p.Add(string.Format(c, kind.RecoveredText, since, lasted));
        }
        else
        {
            p.Add(string.Format(c, kind.Since, since));
            if (phase == AlertPhase.Repeated) p.Add(string.Format(c, AlertTexts.StillGoing, lasted));
            if (kind.Reason(args) is { } reason) p.Add(string.Format(c, AlertTexts.KindOfFault, reason));
            p.Add(kind.Consequence);
            if (kind == AlertKinds.Topdesk && runningCampaigns is { } n)
                p.Add(n == 0 ? AlertTexts.NoCampaigns : string.Format(c, Plural.Pick(n, AlertTexts.CampaignsWaitOne, AlertTexts.CampaignsWait), n));
        }
        // The link to the admin pages (the one web address); empty: the paragraph is left out.
        p.Add(AlertTexts.SeePage + " {link}");
        var template = string.Concat(p.Select(x => "<p>" + WebUtility.HtmlEncode(x) + "</p>"));
        var adminUrl = appUrl.Length == 0 ? "" : appUrl.TrimEnd('/') + "/admin/";
        var values = new AppointmentValues("", "", "", "", "", adminUrl, AlertTexts.LinkText, Salutation: false);
        var subject = (prefix ?? "") + (phase switch
        {
            AlertPhase.Started => kind.SubjectStarted,
            AlertPhase.Repeated => kind.SubjectRepeated,
            _ => kind.SubjectRecovered
        }) + (test ? AlertTexts.TestSuffix : "");
        return (subject, AppointmentHtml.Build(frame, template, values, AlertTexts.Footer));
    }
}

/// <summary>Texts of the alerts by e-mail, in one place. The screen texts are in NTF_TXT in admin.js.</summary>
public static class AlertTexts
{
    public static readonly CultureInfo Culture = CalendarTexts.Culture;

    // ---- TOPdesk (event 1008) ----
    public const string TopdeskLabel = "Storing van TOPdesk";
    public const string TopdeskSubjectStarted = "Storing: TOPdesk geeft geen antwoord";
    public const string TopdeskSubjectRepeated = "Nog steeds een storing: TOPdesk geeft geen antwoord";
    public const string TopdeskSubjectRecovered = "Opgelost: TOPdesk geeft weer antwoord";
    /// <summary>{0} = the start, written out in the time zone of the app.</summary>
    public const string TopdeskSince = "TOPdesk geeft sinds {0} geen bruikbaar antwoord: twee pogingen op rij zijn mislukt.";
    public const string TopdeskConsequence = "Gebruikers zien zolang alle tegels, niet alleen de diensten die bij hun apparaten passen.";
    /// <summary>{0} = the start, {1} = how long it lasted.</summary>
    public const string TopdeskRecovered = "TOPdesk geeft weer antwoord. De storing begon op {0} en duurde {1}. Gebruikers zien weer de diensten die bij hun apparaten passen, en de mails van lopende campagnes gaan weer.";

    // ---- shared ----
    /// <summary>{0} = how long it lasts now.</summary>
    public const string StillGoing = "De storing duurt nu {0}.";
    /// <summary>{0} = the kind of fault as a Dutch sentence (never the raw code).</summary>
    public const string KindOfFault = "Soort fout: {0}.";
    public const string UnknownFault = "een fout die de app niet nader kan benoemen";
    public const string NoCampaigns ="Er loopt nu geen uitnodigingscampagne.";
    public const string CampaignsWaitOne = "Er loopt 1 uitnodigingscampagne; de mails ervan wachten tot TOPdesk weer antwoordt.";
    /// <summary>{0} = the number of running campaigns.</summary>
    public const string CampaignsWait = "Er lopen {0} uitnodigingscampagnes; de mails ervan wachten tot TOPdesk weer antwoordt.";
    public const string SeePage = "Meer staat in het beheer op de pagina TOPdesk, tabblad Verbinding:";
    public const string LinkText = "Het beheer openen";
    public const string Footer = "Deze melding is automatisch verstuurd door het reserveringssysteem.";
    public const string TestNote = "Dit is een testmelding van de pagina Agenda en e-mail, tabblad Meldingen. Er is nu geen storing.";
    public const string TestSuffix = " (test)";
    public const string MinuteOne = "1 minuut";
    /// <summary>{0} = minutes.</summary>
    public const string Minutes = "{0} minuten";
    /// <summary>{0} = whole hours.</summary>
    public const string Hours = "{0} uur";
    /// <summary>{0} = the hours, {1} = the minutes.</summary>
    public const string HoursAndMinutes = "{0} en {1}";

    // ---- the tab ----
    public const string NoRecipients = "Vul minstens één ontvanger in om de meldingen aan te zetten.";
    public const string NotConfigured = "E-mail versturen is niet ingesteld: vul de EWS-URL en de balie-postbus in op de pagina Agenda en e-mail, tabblad Verbinding.";
    public const string TestNoRecipients = "Sla eerst minstens één ontvanger op.";
    public const string TestSent = "De testmelding is verstuurd.";
    /// <summary>{0} = the reason.</summary>
    public const string TestFailed = "De testmelding is niet verstuurd: {0}";
    /// <summary>{0} = the code of Exchange.</summary>
    public const string ExchangeError = "Exchange weigerde de melding ({0}).";
    public const string SkippedOff = "De meldingen per e-mail staan uit: niets verstuurd.";
    public const string SkippedKindOff = "Deze soort melding staat uit: niets verstuurd.";
    public const string SkippedNoRecipients = "Er is geen ontvanger (meer) binnen de toegestane ontvangstdomeinen: niets verstuurd.";
    public const string Replaced = "Een nieuwere melding van dezelfde soort is gekomen: deze vervalt.";
    public const string NoChanges = "geen wijzigingen";
    public const string LogQueueFull = "De wachtrij van de meldingen per e-mail is vol; een melding is niet per e-mail verstuurd (het Windows-logboek heeft hem wel).";
    public const string LogFailed = "Melding per e-mail niet verstuurd na de herhaalpogingen ({Event}, {Code}).";
    public const string LogWorkerError = "Onverwachte fout bij de meldingen per e-mail; de volgende ronde probeert het opnieuw.";
}
