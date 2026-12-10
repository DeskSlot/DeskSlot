using System.Text.Json.Nodes;

namespace DeskSlot.Core;

// The audit lines of bookings, attendance, the calendar link, reminders, invitations and the day report.

public static partial class AuditKeys
{
    public const string BookingUnregistered = "booking.unregistered";
    public const string AttendanceSet = "attendance.set";
    public const string AttendanceAll = "attendance.all";
    public const string CalendarSettingsChanged = "calendar.settings-changed";
    public const string CalendarRetried = "calendar.retried";
    public const string ReminderRun = "reminder.run";
    public const string ReminderRetried = "reminder.retried";
    public const string ReminderTestSent = "reminder.test-sent";
    public const string ReminderTestFailed = "reminder.test-failed";
    public const string ReminderSettingsChanged = "reminder.settings-changed";
    public const string InvitationTextChanged = "invitation.text-changed";
    public const string InvitationRequested = "invitation.requested";
    public const string InvitationRetried = "invitation.retried";
    public const string InvitationSent = "invitation.sent";
    public const string InvitationFailed = "invitation.failed";
    public const string InvitationSkipped = "invitation.skipped";
    public const string DayReportSettingsChanged = "dayreport.settings-changed";
    public const string DayReportSent = "dayreport.sent";
    public const string DayReportFailed = "dayreport.failed";
    public const string DayReportSkipped = "dayreport.skipped";
    public const string DayReportNowSent = "dayreport.now-sent";
    public const string DayReportNowFailed = "dayreport.now-failed";
    public const string DayReportDraftLeft = "dayreport.draft-left";
    public const string DayReportDraftsCleaned = "dayreport.drafts-cleaned";
}

/// <summary>Field codes of the tab Agenda en e-mail.</summary>
public static class AuditMailFields
{
    public const string CalendarEnabled = "calendar.enabled";
    public const string CalendarKind = "calendar.kind";
    public const string CalendarUrl = "calendar.url";
    public const string CalendarMailbox = "calendar.mailbox";
    public const string CalendarKerberos = "calendar.kerberos";
    public const string CalendarDomains = "calendar.domains";
    public const string CalendarLocation = "calendar.location";
    public const string CalendarCategory = "calendar.category";
    public const string CalendarDevDomain = "calendar.dev-domain";
    /// <summary>Only in lines of older versions (the web address now lives in the settings: AuditSettingsFields.AppUrl); kept so they still show.</summary>
    public const string CalendarAppUrl = "calendar.app-url";
    public const string CalendarAppointmentText = "calendar.appointment-text";
    public const string CalendarSwitchedOff = "calendar.switched-off";
    /// <summary>Count: the future appointments that are still sent after switching on (confirmed).</summary>
    public const string CalendarPending = "calendar.pending";
    public const string ReminderEnabled = "reminder.enabled";
    public const string ReminderTime = "reminder.time";
    public const string ReminderPerMinute = "reminder.per-minute";
    public const string ReminderPrefix = "reminder.prefix";
    public const string ReminderText = "reminder.text";
    public const string DayReportEnabled = "dayreport.enabled";
    public const string DayReportRecipients = "dayreport.recipients";
    /// <summary>Count: the same number of recipients, other addresses.</summary>
    public const string DayReportRecipientsChanged = "dayreport.recipients-changed";
    public const string DayReportTime = "dayreport.time";
    public const string DayReportFor = "dayreport.for";
    public const string DayReportSubject = "dayreport.subject";
    public const string DayReportText = "dayreport.text";
}

public static partial class AuditEvents
{
    public static AuditEvent BookingUnregistered(IEnumerable<Guid> ids) => AuditEvent.Of(AuditKeys.BookingUnregistered, ("reservations", ids.ToList()));
    public static AuditEvent AttendanceSet(Guid id, ReservationStatus old, ReservationStatus @new) =>
        AuditEvent.Of(AuditKeys.AttendanceSet, ("reservation", id), ("old", old), ("new", @new));
    public static AuditEvent AttendanceAll(IEnumerable<Guid> ids) => AuditEvent.Of(AuditKeys.AttendanceAll, ("reservations", ids.ToList()));
    public static AuditEvent CalendarSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.CalendarSettingsChanged, ("changes", changes.Node));
    /// <summary><paramref name="previous"/>: the stored reason of the failed row (a fixed sentence or a code), shown as it is.</summary>
    public static AuditEvent CalendarRetried(Guid id, string previous) => AuditEvent.Of(AuditKeys.CalendarRetried, ("reservation", id), ("previous", previous));
    public static AuditEvent ReminderRun(int sent, int failed, int skipped) => AuditEvent.Of(AuditKeys.ReminderRun, ("sent", sent), ("failed", failed), ("skipped", skipped));
    public static AuditEvent ReminderRetried(string code) => AuditEvent.Of(AuditKeys.ReminderRetried, ("code", code));
    public static AuditEvent ReminderTestSent(string service) => AuditEvent.Of(AuditKeys.ReminderTestSent, ("service", service));
    /// <summary><paramref name="reason"/>: the sentence the screen shows for the failure (MailFailure), never an address.</summary>
    public static AuditEvent ReminderTestFailed(string service, string code, string? reason) =>
        AuditEvent.Of(AuditKeys.ReminderTestFailed, ("service", service), ("code", code), ("reason", reason));
    public static AuditEvent ReminderSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.ReminderSettingsChanged, ("changes", changes.Node));
    public static AuditEvent InvitationTextChanged() => AuditEvent.Of(AuditKeys.InvitationTextChanged);
    public static AuditEvent InvitationRequested(Guid id) => AuditEvent.Of(AuditKeys.InvitationRequested, ("reservation", id));
    public static AuditEvent InvitationRetried(Guid id) => AuditEvent.Of(AuditKeys.InvitationRetried, ("reservation", id));
    public static AuditEvent InvitationSent(Guid id) => AuditEvent.Of(AuditKeys.InvitationSent, ("reservation", id));
    public static AuditEvent InvitationFailed(Guid id, string? code) => AuditEvent.Of(AuditKeys.InvitationFailed, ("reservation", id), ("code", code));
    /// <summary><paramref name="reason"/>: the fixed sentence why the invitation was not sent.</summary>
    public static AuditEvent InvitationSkipped(Guid id, string reason) => AuditEvent.Of(AuditKeys.InvitationSkipped, ("reservation", id), ("reason", reason));
    public static AuditEvent DayReportSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.DayReportSettingsChanged, ("changes", changes.Node));
    public static AuditEvent DayReportSent(DateOnly date, int recipients) => AuditEvent.Of(AuditKeys.DayReportSent, ("date", date), ("recipients", recipients));
    public static AuditEvent DayReportFailed(DateOnly date, int recipients, string code, string? reason) =>
        AuditEvent.Of(AuditKeys.DayReportFailed, ("date", date), ("recipients", recipients), ("code", code), ("reason", reason));
    /// <summary><paramref name="reason"/>: the fixed sentence why nothing was sent (closed day, no appointments, ...).</summary>
    public static AuditEvent DayReportSkipped(DateOnly date, int recipients, string reason) =>
        AuditEvent.Of(AuditKeys.DayReportSkipped, ("date", date), ("recipients", recipients), ("reason", reason));
    public static AuditEvent DayReportNowSent(DateOnly date) => AuditEvent.Of(AuditKeys.DayReportNowSent, ("date", date), ("recipients", 1));
    public static AuditEvent DayReportNowFailed(DateOnly date, string code, string? reason) =>
        AuditEvent.Of(AuditKeys.DayReportNowFailed, ("date", date), ("recipients", 1), ("code", code), ("reason", reason));
    public static AuditEvent DayReportDraftLeft(DateOnly date, string code) => AuditEvent.Of(AuditKeys.DayReportDraftLeft, ("date", date), ("code", code));
    public static AuditEvent DayReportDraftsCleaned(int count) => AuditEvent.Of(AuditKeys.DayReportDraftsCleaned, ("count", count));
}

public static partial class AuditTexts
{
    public const string BookingUnregisteredText = "verstreken afspraak niet geregistreerd";
    public const string BookingUnregisteredDetails = "{0} zonder registratie van aanwezigheid op ‘niet geregistreerd’ gezet bij een nieuwe boeking voor dezelfde dienst; reservering {1}";
    public const string AppointmentsOne = "1 verstreken afspraak";
    public const string AppointmentsMany = "{0} verstreken afspraken";
    public const string AttendanceSetText = "aanwezigheid vastgelegd";
    public const string AttendanceSetDetails = "afspraak {0}: {1} → {2}";
    public const string AttendanceAllText = "alles verschenen vastgelegd";
    public const string AttendanceAllOne = "1 afspraak: {1} → {2}; {3}";
    public const string AttendanceAll = "{0} afspraken: {1} → {2}; {3}";
    public const string CalendarChangedText = "agendakoppeling gewijzigd";
    public const string CalendarRetriedText = "afspraak opnieuw geprobeerd";
    public const string CalendarRetriedDetails = "reservering {0}; vorige reden: {1}";
    public const string CalendarSwitchedOff = "koppeling uitgezet, omdat de EWS-URL of de balie-postbus is gewijzigd";
    public const string CalendarPendingOne = "1 toekomstige afspraak wordt alsnog verstuurd (bevestigd)";
    public const string CalendarPending = "{0} toekomstige afspraken worden alsnog verstuurd (bevestigd)";
    public const string CalendarAppointmentText = "standaardtekst van de afspraak gewijzigd";
    public const string ReminderRunText = "herinneringen verstuurd";
    public const string ReminderRunDetails = "verstuurd: {0}; mislukt: {1}; overgeslagen: {2}";
    public const string ReminderRetriedText = "herinnering opnieuw geprobeerd";
    public const string ReminderTestSentText = "testmail herinnering verstuurd";
    public const string ReminderTestFailedText = "testmail herinnering mislukt";
    public const string ReminderSettingsText = "herinneringen gewijzigd";
    public const string ReminderTextChanged = "tekst van de herinnering gewijzigd";
    public const string InvitationTextChangedText = "tekst van de uitnodiging gewijzigd";
    public const string InvitationRequestedText = "opnieuw uitnodigen gevraagd";
    public const string InvitationRetriedText = "uitnodiging opnieuw geprobeerd";
    public const string InvitationSentText = "uitnodiging verstuurd";
    public const string InvitationFailedText = "uitnodiging mislukt";
    public const string InvitationSkippedText = "uitnodiging overgeslagen";
    public const string InvitationDetails = "afspraak {0}";
    public const string InvitationDetailsReason = "afspraak {0}; {1}";
    public const string DayReportSettingsText = "dagrapport-instellingen gewijzigd";
    public const string DayReportSentText = "dagrapport verstuurd";
    public const string DayReportFailedText = "dagrapport mislukt";
    public const string DayReportSkippedText = "dagrapport niet verstuurd";
    public const string DayReportNowText = "dagrapport gemaild (Nu mailen)";
    public const string DayReportNowFailedText = "dagrapport mailen mislukt (Nu mailen)";
    public const string DayReportDetails = "datum {0}; {1} ontvangers";
    public const string DayReportDetailsOne = "datum {0}; 1 ontvanger";
    public const string DayReportDetailsReason = "datum {0}; {1} ontvangers; {2}";
    public const string DayReportDetailsReasonOne = "datum {0}; 1 ontvanger; {2}";
    public const string DraftLeftText = "concept niet verwijderd";
    public const string DraftLeftDetails = "dagrapport datum {0}; {1}; het concept staat nog in Concepten van de balie-postbus";
    public const string DraftsCleanedText = "achtergebleven concepten verwijderd";
    public const string DraftsCleanedOne = "dagrapport: 1 concept ouder dan tien minuten verwijderd uit Concepten van de balie-postbus";
    public const string DraftsCleaned = "dagrapport: {0} concepten ouder dan tien minuten verwijderd uit Concepten van de balie-postbus";
    public const string RecipientsChanged = "ontvangers: {0} gewijzigd";
    public const string FieldChanged = "{0}: gewijzigd";

    private static string OrEmpty(JsonNode? n) { var s = Plain(n); return s.Length == 0 ? Empty : s; }

    private static string Status(AuditParams p, string name) => ReportTexts.Status(Enum.Parse<ReservationStatus>(p.S(name)));

    private static string DayReport(AuditParams p, string? reason) => reason is null
        ? F(Plural.Pick(p.I("recipients"), DayReportDetailsOne, DayReportDetails), p.S("date"), p.I("recipients"))
        : F(Plural.Pick(p.I("recipients"), DayReportDetailsReasonOne, DayReportDetailsReason), p.S("date"), p.I("recipients"), reason);

    private static void AreaMail(Dictionary<string, Kind> d)
    {
        d[AuditKeys.BookingUnregistered] = K(BookingUnregisteredText, p =>
        {
            var ids = p.List("reservations");
            return F(BookingUnregisteredDetails, Plural.Pick(ids.Count, AppointmentsOne, F(AppointmentsMany, ids.Count)), string.Join(", ", ids));
        });
        d[AuditKeys.AttendanceSet] = K(AttendanceSetText, p => F(AttendanceSetDetails, p.S("reservation"), Status(p, "old"), Status(p, "new")));
        d[AuditKeys.AttendanceAll] = K(AttendanceAllText, p =>
        {
            var ids = p.List("reservations");
            return F(Plural.Pick(ids.Count, AttendanceAllOne, AttendanceAll), ids.Count, ReportTexts.Status(ReservationStatus.Booked),
                ReportTexts.Status(ReservationStatus.Attended), string.Join(", ", ids));
        });
        d[AuditKeys.CalendarSettingsChanged] = K(CalendarChangedText, p => Changes(p.Array("changes")));
        d[AuditKeys.CalendarRetried] = K(CalendarRetriedText, p => F(CalendarRetriedDetails, p.S("reservation"), p.S("previous")));
        d[AuditKeys.ReminderRun] = K(ReminderRunText, p => F(ReminderRunDetails, p.I("sent"), p.I("failed"), p.I("skipped")));
        d[AuditKeys.ReminderRetried] = K(ReminderRetriedText, p => p.S("code"));
        d[AuditKeys.ReminderTestSent] = K(ReminderTestSentText, p => p.S("service"));
        d[AuditKeys.ReminderTestFailed] = K(ReminderTestFailedText, p => p.S("service") + "; " + MailFailure.Audit(p.S("code"), p.OptS("reason")));
        d[AuditKeys.ReminderSettingsChanged] = K(ReminderSettingsText, p => Changes(p.Array("changes")));
        d[AuditKeys.InvitationTextChanged] = K(InvitationTextChangedText);
        d[AuditKeys.InvitationRequested] = K(InvitationRequestedText, p => F(InvitationDetails, p.S("reservation")));
        d[AuditKeys.InvitationRetried] = K(InvitationRetriedText, p => F(InvitationDetails, p.S("reservation")));
        d[AuditKeys.InvitationSent] = K(InvitationSentText, p => F(InvitationDetails, p.S("reservation")));
        d[AuditKeys.InvitationFailed] = K(InvitationFailedText, p => F(InvitationDetailsReason, p.S("reservation"), p.OptS("code") ?? "-"));
        d[AuditKeys.InvitationSkipped] = K(InvitationSkippedText, p => F(InvitationDetailsReason, p.S("reservation"), p.S("reason")));
        d[AuditKeys.DayReportSettingsChanged] = K(DayReportSettingsText, p => Changes(p.Array("changes")));
        d[AuditKeys.DayReportSent] = K(DayReportSentText, p => DayReport(p, null));
        d[AuditKeys.DayReportFailed] = K(DayReportFailedText, p => DayReport(p, MailFailure.Audit(p.S("code"), p.OptS("reason"))));
        d[AuditKeys.DayReportSkipped] = K(DayReportSkippedText, p => DayReport(p, p.S("reason")));
        d[AuditKeys.DayReportNowSent] = K(DayReportNowText, p => DayReport(p, null));
        d[AuditKeys.DayReportNowFailed] = K(DayReportNowFailedText, p => DayReport(p, MailFailure.Audit(p.S("code"), p.OptS("reason"))));
        d[AuditKeys.DayReportDraftLeft] = K(DraftLeftText, p => F(DraftLeftDetails, p.S("date"), p.S("code")));
        d[AuditKeys.DayReportDraftsCleaned] = K(DraftsCleanedText, p => F(Plural.Pick(p.I("count"), DraftsCleanedOne, DraftsCleaned), p.I("count")));

        Field(AuditMailFields.CalendarEnabled, "koppeling: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditMailFields.CalendarKind, "soort: {0} → {1}", Plain);
        Field(AuditMailFields.CalendarUrl, "EWS-URL: {0} → {1}", OrEmpty);
        Field(AuditMailFields.CalendarMailbox, "balie-postbus: {0} → {1}", OrEmpty);
        Field(AuditMailFields.CalendarKerberos, "alleen Kerberos: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditMailFields.CalendarDomains, "toegestane ontvangstdomeinen: {0} → {1}", n => { var s = string.Join(", ", Strings(n)); return s.Length == 0 ? Empty : s; });
        Field(AuditMailFields.CalendarLocation, "locatie: '{0}' → '{1}'", Plain);
        Field(AuditMailFields.CalendarCategory, "categorie: '{0}' → '{1}'", Plain);
        Field(AuditMailFields.CalendarDevDomain, "e-maildomein voor testgebruikers: {0} → {1}", OrEmpty);
        Field(AuditMailFields.CalendarAppUrl, "webadres van de app: {0} → {1}", OrEmpty);
        Field(AuditMailFields.CalendarAppointmentText, _ => CalendarAppointmentText);
        Field(AuditMailFields.CalendarSwitchedOff, _ => CalendarSwitchedOff);
        Field(AuditMailFields.CalendarPending, o => F(Plural.Pick(Int(o["c"]), CalendarPendingOne, CalendarPending), Int(o["c"])));
        Field(AuditMailFields.ReminderEnabled, "herinneringen: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditMailFields.ReminderTime, "tijdstip: {0} → {1}", Plain);
        Field(AuditMailFields.ReminderPerMinute, "per minuut: {0} → {1}", Plain);
        Field(AuditMailFields.ReminderPrefix, "voorvoegsel onderwerp: '{0}' → '{1}'", Plain);
        Field(AuditMailFields.ReminderText, _ => ReminderTextChanged);
        Field(AuditMailFields.DayReportEnabled, "aan: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditMailFields.DayReportRecipients, "ontvangers: {0} → {1}", Plain);
        Field(AuditMailFields.DayReportRecipientsChanged, o => F(RecipientsChanged, Int(o["c"])));
        Field(AuditMailFields.DayReportTime, "tijdstip: {0} → {1}", Plain);
        Field(AuditMailFields.DayReportFor, "voor: {0} → {1}", n => DayReportMailRules.ForText(Enum.Parse<DayReportTarget>(Plain(n))));
        Field(AuditMailFields.DayReportSubject, _ => F(FieldChanged, "onderwerp"));
        Field(AuditMailFields.DayReportText, _ => F(FieldChanged, "tekst"));
    }
}
