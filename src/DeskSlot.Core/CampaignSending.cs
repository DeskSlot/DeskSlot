using System.Globalization;

namespace DeskSlot.Core;

// The invitation campaign: the participants, one row per mail, the spreading over
// the send window, the reminders and the mails themselves. Neutral (no EWS or TOPdesk types), like Reminders.cs.

/// <summary>
/// Waiting: not yet invited. Invited: at least one mail went (reminders follow). Booked: an appointment for the service
/// of the participant; BookedLate: booked after the deadline. Dropped: at the check just before a mail the person no
/// longer fitted (with the reason). Failed: the mail failed for good (with the reason).
/// </summary>
public enum CampaignPersonState { Waiting = 0, Invited = 1, Booked = 2, BookedLate = 3, Dropped = 4, Failed = 5 }

public enum CampaignMailKind { Invitation = 0, Reminder = 1 }

/// <summary>
/// One invited person of a campaign (table CampaignPeople, 15): its own processing in the data
/// inventory. Only what the sending and the follow-up need; never the organisation, department or first name (those
/// are read at the selection and the mail, not kept). Unique on campaign and TOPdesk id.
/// </summary>
public class CampaignPerson
{
    public int Id { get; set; }
    public int CampaignId { get; set; }
    /// <summary>The id of the person in TOPdesk (an opaque text).</summary>
    public string TopdeskId { get; set; } = "";
    /// <summary>The user name (TOPdesk field networkLoginName), as TOPdesk gave it.</summary>
    public string Username { get; set; } = "";
    /// <summary>The user name in lower case, to recognise a booking (13).</summary>
    public string UsernameKey { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>The address of the last mail (lower case), else the address of the selection.</summary>
    public string Email { get; set; } = "";
    /// <summary>The service of the invitation (can change at the check before a mail, within the campaign).</summary>
    public int ServiceId { get; set; }
    /// <summary>The assets of the invitation as a small JSON list (<see cref="BookedAssets"/>).</summary>
    public string? Assets { get; set; }
    public CampaignPersonState State { get; set; } = CampaignPersonState.Waiting;
    public DateTime AddedUtc { get; set; }
    public DateTime? LastMailUtc { get; set; }
    public int RemindersSent { get; set; }
    /// <summary>The internal id of the user in the app, when known (a booking).</summary>
    public string? UserId { get; set; }
    /// <summary>The reservation that counts as booked; null after a cancellation.</summary>
    public Guid? ReservationId { get; set; }
    /// <summary>For Dropped or Failed: a fixed code (<see cref="CampaignSendTexts.Reason"/>), never a text of Exchange or TOPdesk.</summary>
    public string? Reason { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>
/// One mail of a campaign (table CampaignMails): unique on participant, kind and number (0 for the invitation, 1, 2, …
/// for the reminders), so a mail never goes twice. Only the state of sending, no personal data.
/// </summary>
public class CampaignMail
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public int CampaignId { get; set; }
    public CampaignMailKind Kind { get; set; }
    public int Number { get; set; }
    public ReminderState State { get; set; } = ReminderState.Pending;
    public DateTime CreatedUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime? FirstFailureUtc { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public string? LastErrorCode { get; set; }
    /// <summary>A Dutch reason of the app, never a text of Exchange.</summary>
    public string? LastErrorText { get; set; }
    /// <summary>The draft in the desk mailbox, kept when sending failed, so a retry sends that same draft.</summary>
    public string? DraftId { get; set; }
    public DateTime? SentUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

public static class CampaignPauseReasons
{
    public const string Admin = "Admin";
    public const string SendAs = "SendAs";
}

/// <summary>Where the population comes from (the real TOPdesk, or in Development the made-up one); the Web project decides.</summary>
public interface IPopulationSource
{
    Task<IAssetPopulation> GetAsync();
}

/// <summary>The rules of the sending (5 to 8), in one place, without a database.</summary>
public static class CampaignSendRules
{
    /// <summary>A ceiling for all mails of the app on one day, far below the limit of Exchange (6): fixed.</summary>
    public const int DailyCap = 8000;
    /// <summary>30 days after the deadline the campaign ends by itself.</summary>
    public const int EndAfterDeadlineDays = 30;
    /// <summary>Participants that are looked at per round of the worker.</summary>
    public const int BatchSize = 100;
    /// <summary>TOPdesk gave no answer at the check: the mail waits this long (no attempt is counted).</summary>
    public static readonly TimeSpan TopdeskWait = TimeSpan.FromMinutes(5);
    /// <summary>
    /// The codes with which Exchange says the mailbox reached a sending limit (from the documentation of Microsoft; not yet
    /// seen in practice): the campaign stops for the rest of the day, no attempt counts.
    /// </summary>
    public static readonly IReadOnlySet<string> LimitCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "ErrorMessageSubmissionBlocked", "ErrorQuotaExceeded", "ErrorSubmissionQuotaExceeded"
    };

    /// <summary>The code on a mail that waits because TOPdesk did not answer at the check (shown on the tab Verzending).</summary>
    public const string TopdeskWaitCode = "TopdeskWait";

    public static int Iso(DateOnly day) => day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;

    /// <summary>A send day: from the start to the deadline, a chosen day of the week, and an open day of the desk.</summary>
    public static bool IsSendDay(Campaign c, DateOnly day, IReadOnlySet<DateOnly> closedDates) =>
        day >= c.StartDate && day <= c.Deadline && CampaignRules.ParseDays(c.SendDays).Contains(Iso(day)) && SlotGenerator.IsOpenDay(day, closedDates);

    /// <summary>
    /// How many mails of today may have started by now: spread evenly over the window in whole minutes (mail k, from 0,
    /// at minute ceil(k × window / N), see <see cref="SlotMinute"/>), so the first goes at the start, half at the
    /// middle, and all N at the latest in the last minute of the window. Outside the window or on another day: 0.
    /// The count does not depend on when the campaign was started, paused or resumed: a mail that missed its moment
    /// may go at once, as long as the window lasts.
    /// </summary>
    public static int AllowedByNow(Campaign c, DateOnly today, TimeOnly now, IReadOnlySet<DateOnly> closedDates)
    {
        if (c.PerSendDay <= 0 || !IsSendDay(c, today, closedDates) || Window(c) is not { } w) return 0;
        if (now < w.From || now >= w.Until) return 0;
        var minutes = WindowMinutes(w);
        var elapsed = (int)Math.Floor((now - w.From).TotalMinutes);
        if (elapsed >= minutes - 1) return c.PerSendDay;   // the last minute: everything of the day may go
        return Math.Min(c.PerSendDay, (int)((long)c.PerSendDay * elapsed / minutes) + 1);
    }

    /// <summary>The minute (from the start of the window) at which mail number k (from 0) of the day may go; never after the last minute.</summary>
    public static int SlotMinute(Campaign c, int k)
    {
        if (Window(c) is not { } w || c.PerSendDay <= 0) return 0;
        var minutes = WindowMinutes(w);
        var at = (int)(((long)k * minutes + c.PerSendDay - 1) / c.PerSendDay);   // ceil(k × window / N)
        return Math.Clamp(at, 0, minutes - 1);
    }

    /// <summary>The window of a campaign, or null when it is not valid.</summary>
    public static (TimeOnly From, TimeOnly Until)? Window(Campaign c) =>
        CampaignRules.ParseTime(c.SendFrom) is { } from && CampaignRules.ParseTime(c.SendUntil) is { } until && until > from ? (from, until) : null;

    private static int WindowMinutes((TimeOnly From, TimeOnly Until) w) => Math.Max(1, (int)Math.Round((w.Until - w.From).TotalMinutes));

    /// <summary>
    /// The persons that may get a fresh mail today, longest waiting first: due by today, no mail that waits for a retry,
    /// and no mail today yet (never more than one mail per person per day, also over campaigns, on the
    /// user name and otherwise the address). One rule for the sender and the tab Verzending, so the
    /// tab never counts persons who already had a mail that day.
    /// </summary>
    public static IReadOnlyList<CampaignPerson> DueNow(Campaign c, IEnumerable<CampaignPerson> people, DateOnly today, TimeZoneInfo zone,
        IReadOnlySet<int> withOpenMail, MailedToday mailed) =>
        people.Where(p => !withOpenMail.Contains(p.Id) && !mailed.Blocks(p))
            .Select(p => (Person: p, Due: DueDate(c, p, zone)))
            .Where(x => x.Due is { } d && d <= today)
            .OrderBy(x => x.Due).ThenBy(x => x.Person.LastMailUtc ?? x.Person.AddedUtc).ThenBy(x => x.Person.Id)
            .Select(x => x.Person).ToList();

    /// <summary>
    /// The next sending as the tab Verzending shows it: today while the window lasts and there is something to send
    /// (retries, or a due person within the number of the day), otherwise the next send day with something due. Never
    /// "today, 0 mails". <paramref name="usedToday"/> = the mails of today that count for the number of the day;
    /// <paramref name="dueToday"/> = persons due today without a mail today; <paramref name="dueOn"/> = persons due by a
    /// later day; <paramref name="retries"/> = mails that wait for a retry (they go regardless of the number), with the
    /// earliest local time one of them may go today. <paramref name="todayStopped"/>: nothing more goes today (the daily
    /// ceiling of the app, or a sending limit of Exchange), so the next sending is a later send day.
    /// <paramref name="dueToday"/> comes from <see cref="DueNow"/>, the same rule as the sender.
    /// </summary>
    public static NextSending? Next(Campaign c, DateOnly today, TimeOnly now, IReadOnlySet<DateOnly> closedDates, int usedToday, int dueToday,
        Func<DateOnly, int> dueOn, int retries, TimeOnly? retryFrom, bool todayStopped = false)
    {
        if (Window(c) is not { } w || c.PerSendDay <= 0) return null;
        if (!todayStopped && IsSendDay(c, today, closedDates) && now < w.Until)
        {
            var fresh = Math.Min(dueToday, Math.Max(0, c.PerSendDay - usedToday));
            if (fresh + retries > 0)
            {
                TimeOnly at;
                var slot = w.From.AddMinutes(SlotMinute(c, Math.Min(usedToday, c.PerSendDay - 1)));
                var retry = retryFrom is { } r && r > w.From ? r : w.From;
                at = fresh == 0 ? retry : retries == 0 ? slot : (retry < slot ? retry : slot);
                if (at >= w.Until) at = w.Until.AddMinutes(-1);
                return new NextSending(today, at <= now ? null : at, fresh + retries);
            }
        }
        var day = today < c.StartDate ? c.StartDate : today.AddDays(1);
        for (; day <= c.Deadline; day = day.AddDays(1))
        {
            if (!IsSendDay(c, day, closedDates)) continue;
            var count = Math.Min(dueOn(day), c.PerSendDay) + retries;
            if (count > 0) return new NextSending(day, w.From, count);
        }
        return null;
    }

    /// <summary>
    /// The day the next mail of this participant is due: the start for an invitation; the day of the last mail plus
    /// the term for a reminder (the term as it is now, so a change counts at once), while the maximum allows it. Null:
    /// nothing more (booked, dropped, failed, all reminders sent). After the deadline nothing goes.
    /// </summary>
    public static DateOnly? DueDate(Campaign c, CampaignPerson p, TimeZoneInfo zone)
    {
        DateOnly? due = p.State switch
        {
            CampaignPersonState.Waiting => c.StartDate,
            CampaignPersonState.Invited when p.LastMailUtc is { } last && p.RemindersSent < c.MaxReminders =>
                LocalDay(last, zone).AddDays(c.ReminderEveryDays),
            _ => null
        };
        return due is { } d && d <= c.Deadline ? d : null;
    }

    /// <summary>True when nothing more goes today: the daily ceiling of the app is reached.</summary>
    public static bool CapReached(int appMailsToday) => appMailsToday >= DailyCap;

    public static DateOnly LocalDay(DateTime utc, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));

    /// <summary>The next send day from today (today only while the window has not ended), or null within the deadline.</summary>
    public static DateOnly? NextSendDay(Campaign c, DateOnly today, TimeOnly now, IReadOnlySet<DateOnly> closedDates)
    {
        var until = CampaignRules.ParseTime(c.SendUntil);
        var day = today < c.StartDate ? c.StartDate : today;
        if (day == today && until is { } u && now >= u) day = day.AddDays(1);
        for (; day <= c.Deadline; day = day.AddDays(1))
            if (IsSendDay(c, day, closedDates)) return day;
        return null;
    }

    /// <summary>The campaign ends by itself 30 days after the deadline.</summary>
    public static bool EndsBySelf(Campaign c, DateOnly today) => today > c.Deadline.AddDays(EndAfterDeadlineDays);

    /// <summary>A booking counts as "after the deadline" when it is made after that day.</summary>
    public static CampaignPersonState BookedState(Campaign c, DateOnly today) => today > c.Deadline ? CampaignPersonState.BookedLate : CampaignPersonState.Booked;

    /// <summary>Back after a cancellation: invited again when a mail went, otherwise waiting.</summary>
    public static CampaignPersonState AfterCancel(CampaignPerson p) => p.LastMailUtc is null ? CampaignPersonState.Waiting : CampaignPersonState.Invited;

    /// <summary>The link of the mail: the web address of the app with the service (BookingLink); empty without a web address.</summary>
    public static string Link(string appUrl, int serviceId)
    {
        var u = (appUrl ?? "").Trim();
        return u.Length == 0 ? "" : u.TrimEnd('/') + BookingLink.PathFor(serviceId);
    }

    public static List<string> ValidateTexts(CampaignTextsInput t)
    {
        var e = new List<string>();
        if ((t.SubjectPrefix ?? "").Length > ReminderRules.MaxPrefixLength) e.Add(F(CampaignSendTexts.PrefixTooLong, ReminderRules.MaxPrefixLength));
        if ((t.InvitationSubject ?? "").Length > MaxSubjectLength || (t.ReminderSubject ?? "").Length > MaxSubjectLength) e.Add(F(CampaignSendTexts.SubjectTooLong, MaxSubjectLength));
        e.AddRange(RichTextLimits.Check(t.InvitationText, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, CampaignSendTexts.TextTooLong, CampaignSendTexts.TextHtmlTooLong));
        e.AddRange(RichTextLimits.Check(t.ReminderText, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, CampaignSendTexts.TextTooLong, CampaignSendTexts.TextHtmlTooLong));
        return e;
    }

    public const int MaxSubjectLength = 150;

    /// <summary>The texts as stored: the prefix like the reminders, subjects on one line without control characters, the HTML cleaned.</summary>
    public static CampaignTextsInput Clean(CampaignTextsInput t) => new(
        (t.SubjectPrefix ?? "").TrimStart().Replace("\r", "").Replace("\n", ""),
        OneLine(t.InvitationSubject), RichText.Clean(t.InvitationText ?? ""), OneLine(t.ReminderSubject), RichText.Clean(t.ReminderText ?? ""));

    private static string OneLine(string? s) => new string((s ?? "").Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray()).Trim();

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}

/// <summary>The next sending: the day, the moment (null = now) and about how many mails.</summary>
public sealed record NextSending(DateOnly Day, TimeOnly? At, int Count);

/// <summary>The texts of a campaign as the admin enters them (tab Teksten).</summary>
public sealed record CampaignTextsInput(string? SubjectPrefix, string? InvitationSubject, string? InvitationText, string? ReminderSubject, string? ReminderText);

/// <summary>Builds the mail of a campaign with the building block of the appointment: same frame, cleaned template, placeholders once.</summary>
public static class CampaignMailBuilder
{
    public static string ChooseTemplate(CampaignMailKind kind, Campaign c)
    {
        var own = RichText.CleanForMail(kind == CampaignMailKind.Invitation ? c.InvitationText : c.ReminderText);
        return RichText.VisibleLength(own) > 0 ? own
            : RichText.CleanForMail(kind == CampaignMailKind.Invitation ? CampaignSendTexts.InvitationTemplate : CampaignSendTexts.ReminderTemplate);
    }

    /// <summary>
    /// The subject: the prefix and the subject of the campaign (or of the app) with {naam}, {dienst}, {middelen} and
    /// {uiterlijk} as plain text. Without assets {middelen} becomes the service.
    /// </summary>
    public static string Subject(CampaignMailKind kind, Campaign c, string name, string service, IReadOnlyList<BookedAsset> assets, DateOnly deadline)
    {
        var own = (kind == CampaignMailKind.Invitation ? c.InvitationSubject : c.ReminderSubject) ?? "";
        var subject = own.Trim().Length > 0 ? own.Trim() : kind == CampaignMailKind.Invitation ? CampaignSendTexts.InvitationSubject : CampaignSendTexts.ReminderSubject;
        var list = BookedAssets.Enumeration(assets);
        var filled = subject.Replace("{naam}", name ?? "").Replace("{dienst}", service ?? "")
            .Replace("{middelen}", list.Length > 0 ? list : service ?? "").Replace("{uiterlijk}", ReportTexts.LongDate(deadline));
        return (c.SubjectPrefix ?? "") + OneLine(filled);
    }

    private static string OneLine(string s) => new string(s.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray()).Trim();

    public static (string Subject, string Html) Build(CampaignMailKind kind, Campaign c, string name, string? givenName, string service, int serviceId,
        IReadOnlyList<BookedAsset> assets, string appUrl, MailFrame? frame = null)
    {
        var values = new AppointmentValues(name, service, "", "", "", CampaignSendRules.Link(appUrl, serviceId), CampaignSendTexts.LinkText,
            GivenName: givenName, Assets: assets, Deadline: ReportTexts.LongDate(c.Deadline), AssetsPlain: true);
        var html = AppointmentHtml.Build(frame ?? MailFrame.Default, ChooseTemplate(kind, c), values,
            kind == CampaignMailKind.Invitation ? CampaignSendTexts.Footer : CampaignSendTexts.ReminderFooter);
        return (Subject(kind, c, name, service, assets, c.Deadline), html);
    }
}

/// <summary>Texts of the sending of a campaign, in one place. The screen texts are in CMP_TXT in admin.js.</summary>
public static class CampaignSendTexts
{
    // ---- the mails (the variable parts after a colon or as a label, no
    // paragraph about phones (it only held for one environment); without assets the paragraph with {middelen} goes) ----
    public const string InvitationSubject = "Kies een tijd voor de vervanging van: {middelen}";
    public const string ReminderSubject = "Herinnering: kies een tijd voor de vervanging van: {middelen}";
    public const string InvitationTemplate =
        "<p>{aanhef}</p>" +
        "<p>Het is tijd om deze apparaten te vervangen: {middelen}.</p>" +
        "<p>Kies een tijd waarop je bij de Servicedesk langskomt: {link}</p>" +
        "<p>Afspraak: {dienst}</p>" +
        "<p>Kies uiterlijk: {uiterlijk}</p>";
    public const string ReminderTemplate =
        "<p>{aanhef}</p>" +
        "<p>We hebben nog geen afspraak van je gezien voor de vervanging van: {middelen}.</p>" +
        "<p>Kies hier een tijd: {link}</p>" +
        "<p>Afspraak: {dienst}</p>" +
        "<p>Kies uiterlijk: {uiterlijk}</p>";
    public const string LinkText = "Een tijd kiezen";
    public const string Footer = "Deze uitnodiging is automatisch verstuurd door het reserveringssysteem.";
    public const string ReminderFooter = "Deze herinnering is automatisch verstuurd door het reserveringssysteem.";

    public const string PrefixTooLong = "Het voorvoegsel mag hooguit {0} tekens hebben.";
    public const string SubjectTooLong = "Een onderwerp mag hooguit {0} tekens hebben.";
    public const string TextTooLong = "De tekst van de mail mag maximaal {0} tekens hebben.";
    public const string TextHtmlTooLong = "De tekst van de mail heeft te veel opmaak (maximaal {0} tekens inclusief opmaak). Maak de tekst korter of gebruik minder opmaak.";
    public const string TextsSaved = "De teksten zijn opgeslagen.";
    public const string TextsUnchanged = "Er is niets gewijzigd.";

    // ---- starting, pausing, ending ----
    public const string StartNeedsPreview = "Maak eerst een voorbeeld (tabblad Voorbeeld); Starten leest TOPdesk daarna opnieuw.";
    public const string StartNotConcept = "Alleen een campagne die nog een concept is, kan worden gestart.";
    public const string StartNeedsFilter = "Zet eerst het TOPdesk-filter aan (pagina TOPdesk, tabblad Filter): anders ziet een gebruiker andere tegels dan de mail belooft.";
    public const string StartMailNotConfigured = "E-mail versturen is niet ingesteld (EWS-URL en balie-postbus op de pagina Agenda en e-mail, tabblad Verbinding).";
    public const string StartNoAppUrl = "Het webadres van de app is niet ingesteld (pagina Instellingen, tabblad Algemeen); zonder link heeft de uitnodiging geen zin.";
    public const string StartDeadlinePassed = "De uiterste datum ligt in het verleden.";
    public const string StartNobody = "Er is niemand om uit te nodigen; de campagne blijft een concept.";
    public const string Starting = "De campagne wordt gestart: TOPdesk wordt opnieuw gelezen.";
    public const string StartedOne = "De campagne is gestart met 1 deelnemer.";
    public const string Started = "De campagne is gestart met {0} deelnemers.";
    public const string Paused = "De campagne is gepauzeerd. Er gaan geen mails meer uit tot je op Hervatten klikt.";
    public const string Resumed = "De campagne is hervat.";
    public const string Ended = "De campagne is beëindigd. Er gaan geen mails meer uit.";
    public const string NotRunning = "Deze campagne loopt niet.";
    public const string NotPaused = "Deze campagne is niet gepauzeerd.";
    public const string AlreadyEnded = "Deze campagne is al beëindigd.";
    public const string FixedWhileRunning = "Tijdens een lopende campagne liggen de diensten en de startdatum vast.";
    public const string DeadlineInPast = "De uiterste datum mag niet vóór vandaag liggen.";
    public const string EndedNoChanges = "Een beëindigde campagne kan niet meer worden gewijzigd.";
    public const string PausedSendAs = "De campagne is vanzelf gepauzeerd: het serviceaccount mag niet versturen als de balie-postbus (Send As ontbreekt). Er is niets verloren. Los het op en klik op Hervatten.";
    public const string LimitToday = "Exchange meldde een verzendlimiet: de campagne verstuurt vandaag niets meer en gaat morgen verder.";
    public const string CapToday = "Vandaag zijn al {0} mails van de app verstuurd (het dagplafond): de campagne gaat morgen verder.";
    /// <summary>{0} = the time of the next attempt (HH:mm).</summary>
    public const string TopdeskWaiting = "Er gaan nu geen mails uit: TOPdesk geeft geen antwoord. De app probeert het opnieuw na {0}.";

    // ---- the test mail ----
    public const string TestNoAddress = "Vul een geldig e-mailadres in.";
    public const string TestDomain = "Dit adres valt buiten de toegestane ontvangstdomeinen (pagina Agenda en e-mail, tabblad Verbinding).";
    public const string TestSent = "De testmail is verstuurd.";
    public const string TestFailed = "De testmail is niet verstuurd: {0}";

    // ---- the reasons of a participant (fixed codes; the reasons of the selection come from CampaignTexts.Reason) ----
    public const string NotInTopdesk = "NotInTopdesk";
    public const string MailFailed = "MailFailed";

    public static string Reason(string? code) => code switch
    {
        null or "" => "",
        NotInTopdesk => "Niet (meer) in TOPdesk",
        MailFailed => "De mail kon niet worden verstuurd",
        _ when Enum.TryParse<CampaignReason>(code, out var r) => CampaignTexts.Reason(r),
        _ => code
    };

    public static string State(CampaignPersonState s) => s switch
    {
        CampaignPersonState.Waiting => "Wacht op de uitnodiging",
        CampaignPersonState.Invited => "Uitgenodigd",
        CampaignPersonState.Booked => "Geboekt",
        CampaignPersonState.BookedLate => "Geboekt (na de uiterste datum)",
        CampaignPersonState.Dropped => "Afgevallen",
        CampaignPersonState.Failed => "Mislukt",
        _ => s.ToString()
    };

    public const string LogWorkerError = "Onverwachte fout bij het versturen van een campagne; de volgende ronde probeert het opnieuw.";
}

/// <summary>
/// Who had a campaign mail today, over all campaigns (8): the participant, his user name and his address.
/// The sender and the tab Verzending read it in the same way (<c>CampaignSender</c>).
/// </summary>
public sealed class MailedToday
{
    private readonly HashSet<int> _persons = new();
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _emails = new(StringComparer.Ordinal);

    public MailedToday() { }

    public MailedToday(IEnumerable<(int PersonId, string UsernameKey, string Email)> mails)
    {
        foreach (var m in mails) Add(m.PersonId, m.UsernameKey, m.Email);
    }

    public bool Blocks(CampaignPerson p) =>
        _persons.Contains(p.Id) || (p.UsernameKey.Length > 0 && _keys.Contains(p.UsernameKey)) || (p.Email.Length > 0 && _emails.Contains(p.Email));

    public void Add(CampaignPerson p) => Add(p.Id, p.UsernameKey, p.Email);

    private void Add(int id, string key, string email)
    {
        _persons.Add(id);
        if (key.Length > 0) _keys.Add(key);
        if (email.Length > 0) _emails.Add(email);
    }
}
