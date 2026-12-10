namespace DeskSlot.Core;

/// <summary>Texts of the clean-up task for the retention period on the server (one place; whole
/// sentences with placeholders). The texts of the screen are in RET_TXT in admin.js.</summary>
public static class RetentionTexts
{
    // Validation
    public const string InvalidTime = "Vul het tijdstip in als uu:mm, bijvoorbeeld 02:30.";
    public const string InvalidMonths = "De bewaartermijn van afspraken en gebruikers moet tussen {0} en {1} maanden liggen.";
    public const string InvalidAuditMonths = "De bewaartermijn van de auditlog moet tussen {0} en {1} maanden liggen.";
    public const string InvalidCampaignMonths = "De bewaartermijn van de deelnemers van campagnes moet tussen {0} en {1} maanden liggen.";
    public const string ConfirmRequired = "Bevestig eerst dat je het opschonen nu wilt uitvoeren.";

    // Why a run did not start or failed (screen); the raw text of the system goes to the log only.
    public const string AlreadyRunning = "Het opschonen loopt al. Wacht tot het klaar is en kijk daarna naar de uitkomst.";
    public const string RemindersRunning = "De herinneringen worden nu verstuurd. Het opschonen loopt nooit tegelijk daarmee; probeer het over een minuut opnieuw.";
    public const string BackupRunning = "Er wordt nu een back-up gemaakt. Het opschonen loopt nooit tegelijk met een back-up; probeer het over een paar minuten opnieuw.";
    public const string Failed = "Het opschonen is niet helemaal gelukt. Wat al klaar was, blijft zo; de rest volgt bij de volgende run. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).";
    public const string UnexpectedServer = "Er ging iets onverwachts mis op de server. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).";

    // Audit (action and details): only numbers, never names or ids.
    /// <summary>{0} months, {1} months of the audit log, {2} reservations ({3} of them first set to Unregistered),
    /// {4} holds, {5} outbox rows ({6} waiting, kept), {7} People, {8} users, {9} audit lines.</summary>
    public const string NoChanges = "geen wijzigingen";

    // Log
    public const string LogDone = "Opschonen voor de bewaartermijn klaar: {Details}";
    public const string LogFailed = "Opschonen voor de bewaartermijn mislukt; wat al klaar was, blijft staan en de app werkt gewoon door.";
    public const string LogApiError = "Onverwachte fout op het tabblad Bewaartermijn van het beheer.";
    public const string LogWorkerError = "Fout in de taak voor de bewaartermijn; de app werkt gewoon door.";

}
