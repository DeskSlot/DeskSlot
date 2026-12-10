using System.Text.Json.Nodes;

namespace DeskSlot.Core;

// The audit lines of reports, the export, the backup, the retention task, the announcement, the logo and
// the start page.

public static partial class AuditKeys
{
    public const string ReportDay = "report.day";
    public const string ReportPeriod = "report.period";
    public const string BookingsExported = "bookings.exported";
    public const string BackupMade = "backup.made";
    public const string BackupFailed = "backup.failed";
    public const string BackupSettingsChanged = "backup.settings-changed";
    public const string RetentionDone = "retention.done";
    public const string RetentionFailed = "retention.failed";
    public const string RetentionSettingsChanged = "retention.settings-changed";
    public const string AnnouncementChanged = "announcement.changed";
    public const string LogoAdded = "logo.added";
    public const string LogoReplaced = "logo.replaced";
    public const string LogoRemoved = "logo.removed";
    public const string StartPageSaved = "startpage.saved";
    public const string StartPageRestored = "startpage.restored";
    public const string StartPageStandard = "startpage.standard";
}

/// <summary>The period reports by code.</summary>
public static class AuditReports
{
    public const string Week = "week";
    public const string Progress = "progress";
    public const string NoShow = "noshow";
    public const string Conflicts = "conflicts";
}

/// <summary>Field codes of the blocks Back-up, Bewaartermijn and Mededeling.</summary>
public static class AuditMaintenanceFields
{
    public const string BackupEnabled = "backup.enabled";
    public const string BackupTime = "backup.time";
    public const string BackupDaily = "backup.daily";
    public const string BackupCopies = "backup.copies";
    public const string RetentionEnabled = "retention.enabled";
    public const string RetentionTime = "retention.time";
    public const string RetentionMonths = "retention.months";
    public const string RetentionAuditMonths = "retention.audit-months";
    public const string RetentionCampaignMonths = "retention.campaign-months";
    public const string AnnouncementEnabled = "announcement.enabled";
    public const string AnnouncementLevel = "announcement.level";
    public const string AnnouncementText = "announcement.text";
    public const string AnnouncementFrom = "announcement.from";
    public const string AnnouncementUntil = "announcement.until";
}

public static partial class AuditEvents
{
    /// <summary><paramref name="services"/>: the labels of the chosen services, or null for all.</summary>
    public static AuditEvent ReportDay(DateOnly date, IReadOnlyList<string>? services, int count) =>
        AuditEvent.Of(AuditKeys.ReportDay, ("date", date), ("services", services), ("count", count));
    public static AuditEvent ReportPeriod(string report, DateOnly from, DateOnly to, int rows) =>
        AuditEvent.Of(AuditKeys.ReportPeriod, ("report", report), ("from", from), ("to", to), ("rows", rows));
    /// <summary>Null period: all appointments; null services or statuses: all. Never the search text, only whether there was one.</summary>
    public static AuditEvent BookingsExported(DateOnly? from, DateOnly? to, IReadOnlyList<string>? services, IReadOnlyList<ReservationStatus>? statuses,
        bool search, int rows, string format) =>
        AuditEvent.Of(AuditKeys.BookingsExported, ("from", from), ("to", to), ("services", services),
            ("statuses", statuses?.Select(s => s.ToString()).ToList()), ("search", search), ("rows", rows), ("format", format));
    public static AuditEvent BackupMade(string file, int deleted, bool cleanupSkipped, int deleteProblems) =>
        AuditEvent.Of(AuditKeys.BackupMade, ("file", file), ("deleted", deleted), ("cleanupSkipped", cleanupSkipped), ("deleteProblems", deleteProblems));
    /// <summary><paramref name="reason"/>: the sentence of the backup (kept as it is shown); <paramref name="attempts"/>: after the retries, else null.</summary>
    public static AuditEvent BackupFailed(string reason, int? attempts) => AuditEvent.Of(AuditKeys.BackupFailed, ("reason", reason), ("attempts", attempts));
    public static AuditEvent BackupSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.BackupSettingsChanged, ("changes", changes.Node));
    public static AuditEvent RetentionRun(bool ok, RetentionCounts c, RetentionOptions o) => AuditEvent.Of(ok ? AuditKeys.RetentionDone : AuditKeys.RetentionFailed,
        ("months", o.Months), ("auditMonths", o.AuditMonths), ("reservations", c.Reservations), ("markedUnregistered", c.MarkedUnregistered),
        ("holds", c.Holds), ("calendarRows", c.CalendarRows), ("calendarPending", c.CalendarPending), ("people", c.People), ("users", c.Users), ("auditLines", c.AuditLines),
        ("campaignMonths", RetentionRules.CampaignPeriod(o)), ("campaignPeople", c.CampaignPeople));
    public static AuditEvent RetentionSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.RetentionSettingsChanged, ("changes", changes.Node));
    public static AuditEvent AnnouncementChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.AnnouncementChanged, ("changes", changes.Node));
    public static AuditEvent LogoSaved(bool replaced, LogoType type, int kb, int width, int height) => AuditEvent.Of(replaced ? AuditKeys.LogoReplaced : AuditKeys.LogoAdded,
        ("type", type), ("kb", kb), ("width", width), ("height", height));
    public static AuditEvent LogoRemoved() => AuditEvent.Of(AuditKeys.LogoRemoved);
    public static AuditEvent StartPageSaved(int version, string title) => AuditEvent.Of(AuditKeys.StartPageSaved, ("version", version), ("title", title));
    public static AuditEvent StartPageRestored(int from, int version, string title) =>
        AuditEvent.Of(AuditKeys.StartPageRestored, ("from", from), ("version", version), ("title", title));
    public static AuditEvent StartPageStandard(int version, string title) => AuditEvent.Of(AuditKeys.StartPageStandard, ("version", version), ("title", title));
}

public static partial class AuditTexts
{
    public const string ReportMadeText = "rapport gemaakt";
    public const string ReportDayName = "Afspraken per dag";
    public const string ReportDayDetailsOne = "{0}; datum {1}; diensten: {2}; 1 afspraak";
    public const string ReportDayDetails = "{0}; datum {1}; diensten: {2}; {3} afspraken";
    public const string ReportAll = "alle";
    public const string ReportPeriodDetailsOne = "{0}; periode {1} tot en met {2}; 1 regel";
    public const string ReportPeriodDetails = "{0}; periode {1} tot en met {2}; {3} regels";
    public const string BookingsExportedText = "afspraken geëxporteerd";
    public const string ExportDetails = "periode: {0}; diensten: {1}; statussen: {2}{3}; {4} rijen; {5}";
    public const string ExportDetailsOne = "periode: {0}; diensten: {1}; statussen: {2}{3}; 1 rij; {5}";
    public const string ExportAll = "alle afspraken";
    public const string ExportPeriod = "{0} tot en met {1}";
    public const string ExportAllServices = "alle diensten";
    public const string ExportAllStatuses = "alle statussen";
    public const string ExportWithSearch = "; met zoekterm";
    public const string ExportCsv = "CSV";
    public const string ExportXlsx = "Excel (.xlsx)";
    public const string BackupMadeText = "back-up gemaakt";
    public const string BackupMadeDetails = "bestand {0}; verwijderd: {1}";
    public const string BackupDeletedNone = "geen oude kopieën";
    public const string BackupDeletedOne = "1 oude kopie";
    public const string BackupDeletedMany = "{0} oude kopieën";
    public const string BackupDeleteProblemsOne = "; 1 bestand kon niet worden verwijderd (zie het log)";
    public const string BackupDeleteProblemsMany = "; {0} bestanden konden niet worden verwijderd (zie het log)";
    public const string BackupCleanupSkipped = "; de map kon niet worden gelezen, dus er is niets opgeruimd (zie het log)";
    public const string BackupFailedText = "back-up mislukt";
    public const string BackupAfterRetries = "{0} (na {1} pogingen, met een uur ertussen)";
    public const string BackupSettingsText = "back-up-instellingen gewijzigd";
    public const string RetentionDoneText = "bewaartermijn: opgeschoond";
    public const string RetentionFailedText = "bewaartermijn: opschonen mislukt";
    public const string RetentionSettingsText = "bewaartermijn-instellingen gewijzigd";
    public const string RetentionCampaignDetails = "; deelnemers van campagnes ({0} maanden na beëindigen) verwijderd: {1}";
    public const string RetentionDetails = "termijn {0} maanden, auditlog {1} maanden; reserveringen geanonimiseerd: {2} (waarvan eerst op ‘niet geregistreerd’ gezet: {3}); verlopen holds verwijderd: {4}; afgehandelde rijen van de agenda-koppeling verwijderd: {5} (wachtend, blijven staan: {6}); e-mailadressen (People) verwijderd: {7}; gebruikers verwijderd: {8}; auditregels verwijderd: {9}";
    public const string AnnouncementChangedText = "mededeling gewijzigd";
    public const string LogoChangedText = "logo gewijzigd";
    public const string LogoAdded = "toegevoegd; {0}; {1} KB; {2} × {3} pixels";
    public const string LogoReplaced = "vervangen; {0}; {1} KB; {2} × {3} pixels";
    public const string LogoRemoved = "verwijderd";
    public const string StartPageChangedText = "startpagina gewijzigd";
    public const string StartPageRestoredText = "startpagina versie {0} teruggezet";
    public const string StartPageStandardText = "startpagina standaardtekst hersteld";
    public const string StartPageDetails = "versie {0}; titel: {1}";

    private static string Report(string code) => code switch
    {
        AuditReports.Week => PeriodReportTexts.WeekName,
        AuditReports.Progress => PeriodReportTexts.ProgressName,
        AuditReports.NoShow => PeriodReportTexts.NoShowName,
        AuditReports.Conflicts => PeriodReportTexts.ConflictName,
        _ => code
    };

    private static string Day(JsonNode? n) { var s = Plain(n); return s.Length == 0 ? Empty : s; }

    private static string Quote(JsonNode? n) { var s = Plain(n); return s.Length == 0 ? Empty : "\"" + s.Replace("\n", " / ") + "\""; }

    private static void AreaMaintenance(Dictionary<string, Kind> d)
    {
        d[AuditKeys.ReportDay] = K(ReportMadeText, p => F(Plural.Pick(p.I("count"), ReportDayDetailsOne, ReportDayDetails), ReportDayName, p.S("date"),
            p.Has("services") ? string.Join(", ", p.List("services")) : ReportAll, p.I("count")));
        d[AuditKeys.ReportPeriod] = K(ReportMadeText, p => F(Plural.Pick(p.I("rows"), ReportPeriodDetailsOne, ReportPeriodDetails), Report(p.S("report")),
            p.S("from"), p.S("to"), p.I("rows")));
        d[AuditKeys.BookingsExported] = K(BookingsExportedText, p => F(Plural.Pick(p.I("rows"), ExportDetailsOne, ExportDetails),
            p.Has("from") ? F(ExportPeriod, p.S("from"), p.S("to")) : ExportAll,
            p.Has("services") ? string.Join(", ", p.List("services")) : ExportAllServices,
            p.Has("statuses") ? string.Join(", ", p.List("statuses").Select(s => ReportTexts.Status(Enum.Parse<ReservationStatus>(s)))) : ExportAllStatuses,
            p.B("search") ? ExportWithSearch : "", p.I("rows"), p.S("format") == "xlsx" ? ExportXlsx : ExportCsv));
        d[AuditKeys.BackupMade] = K(BackupMadeText, p =>
        {
            var n = p.I("deleted");
            var deleted = n == 0 ? BackupDeletedNone : Plural.Pick(n, BackupDeletedOne, F(BackupDeletedMany, n));
            var problems = p.I("deleteProblems");
            var note = p.B("cleanupSkipped") ? BackupCleanupSkipped
                : problems > 0 ? Plural.Pick(problems, BackupDeleteProblemsOne, F(BackupDeleteProblemsMany, problems)) : "";
            return F(BackupMadeDetails, p.S("file"), deleted) + note;
        });
        d[AuditKeys.BackupFailed] = K(BackupFailedText, p => p.Has("attempts") ? F(BackupAfterRetries, p.S("reason"), p.I("attempts")) : p.S("reason"));
        d[AuditKeys.BackupSettingsChanged] = K(BackupSettingsText, p => Changes(p.Array("changes")));
        // The participants of campaigns; older lines (without them) are shown as they were.
        Kind Retention(string action) => K(action, p => F(RetentionDetails, p.I("months"), p.I("auditMonths"), p.I("reservations"), p.I("markedUnregistered"),
            p.I("holds"), p.I("calendarRows"), p.I("calendarPending"), p.I("people"), p.I("users"), p.I("auditLines"))
            + (p.Has("campaignPeople") ? F(RetentionCampaignDetails, p.I("campaignMonths"), p.I("campaignPeople")) : ""));
        d[AuditKeys.RetentionDone] = Retention(RetentionDoneText);
        d[AuditKeys.RetentionFailed] = Retention(RetentionFailedText);
        d[AuditKeys.RetentionSettingsChanged] = K(RetentionSettingsText, p => Changes(p.Array("changes")));
        d[AuditKeys.AnnouncementChanged] = K(AnnouncementChangedText, p => Changes(p.Array("changes")));
        string Logo(string format, AuditParams p) => F(format, LogoTexts.TypeName(Enum.Parse<LogoType>(p.S("type"))), p.I("kb"), p.I("width"), p.I("height"));
        d[AuditKeys.LogoAdded] = K(LogoChangedText, p => Logo(LogoAdded, p));
        d[AuditKeys.LogoReplaced] = K(LogoChangedText, p => Logo(LogoReplaced, p));
        d[AuditKeys.LogoRemoved] = K(LogoChangedText, LogoRemoved);
        d[AuditKeys.StartPageSaved] = K(StartPageChangedText, p => F(StartPageDetails, p.I("version"), p.S("title")));
        d[AuditKeys.StartPageRestored] = new Kind(p => F(StartPageRestoredText, p.I("from")), p => F(StartPageDetails, p.I("version"), p.S("title")));
        d[AuditKeys.StartPageStandard] = K(StartPageStandardText, p => F(StartPageDetails, p.I("version"), p.S("title")));

        Field(AuditMaintenanceFields.BackupEnabled, "dagelijkse back-up: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditMaintenanceFields.BackupTime, "tijdstip: {0} → {1}", Plain);
        Field(AuditMaintenanceFields.BackupDaily, "bewaartermijn dagelijkse back-ups: {0} → {1} dagen", Plain);
        Field(AuditMaintenanceFields.BackupCopies, "bewaartermijn kopieën vóór migratie en update: {0} → {1} dagen", Plain);
        Field(AuditMaintenanceFields.RetentionEnabled, "automatisch opruimen: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditMaintenanceFields.RetentionTime, "tijdstip: {0} → {1}", Plain);
        Field(AuditMaintenanceFields.RetentionMonths, "bewaartermijn afspraken en gebruikers: {0} → {1} maanden", Plain);
        Field(AuditMaintenanceFields.RetentionAuditMonths, "bewaartermijn auditlog: {0} → {1} maanden", Plain);
        Field(AuditMaintenanceFields.RetentionCampaignMonths, "bewaartermijn deelnemers van campagnes: {0} → {1} maanden", Plain);
        Field(AuditMaintenanceFields.AnnouncementEnabled, "tonen: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditMaintenanceFields.AnnouncementLevel, "niveau: {0} → {1}", n => AnnouncementRules.LevelName(Plain(n)));
        Field(AuditMaintenanceFields.AnnouncementText, "tekst: {0} → {1}", Quote);
        Field(AuditMaintenanceFields.AnnouncementFrom, "tonen vanaf: {0} → {1}", Day);
        Field(AuditMaintenanceFields.AnnouncementUntil, "tonen tot en met: {0} → {1}", Day);
    }
}
