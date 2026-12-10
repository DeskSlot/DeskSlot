namespace DeskSlot.Core;

/// <summary>Texts of the daily backup on the server (one place; whole sentences with placeholders).
/// The texts of the screen are in BKP_TXT in admin.js.</summary>
public static class BackupTexts
{
    // Validation
    public const string InvalidTime = "Vul het tijdstip in als uu:mm, bijvoorbeeld 01:30.";
    public const string InvalidDailyRetention = "De bewaartermijn van de dagelijkse back-ups moet tussen {0} en {1} dagen liggen.";
    public const string InvalidCopyRetention = "De bewaartermijn van de kopieën vóór een migratie of update moet tussen {0} en {1} dagen liggen.";

    // Reasons of a failed run (shown on the tab and in the log)
    public const string AlreadyRunning = "Er wordt al een back-up gemaakt. Wacht tot die klaar is en probeer het daarna opnieuw.";
    public const string RemindersRunning = "De herinneringen worden nu verstuurd. Een back-up loopt nooit tegelijk daarmee; probeer het over een minuut opnieuw.";
    public const string RetentionRunning = "Het opschonen voor de bewaartermijn loopt nu. Een back-up loopt nooit tegelijk daarmee; probeer het over een paar minuten opnieuw.";
    public const string NoDatabase = "De database {0} is niet gevonden.";
    // The raw text of Windows (with the name of the test file) goes to the log only, not to the screen or the audit log.
    public const string CannotWrite = "De app kan geen bestanden maken in de map {0} (account {1}). Geef dat account het recht wijzigen op die map (zie de handleiding installatie, kopje 6. Installeren).";
    public const string CannotRead = "De app kan de map {0} niet lezen (account {1}). Daardoor ontbreekt de lijst met back-ups en kan de app geen oude kopieën opruimen. Geef dat account het recht wijzigen op die map (zie de handleiding installatie, kopje 6. Installeren).";
    public const string CleanupSkipped = "De map kon daarna niet worden gelezen, dus er is niets opgeruimd.";
    public const string NotEnoughSpace = "Te weinig vrije schijfruimte in {0}: {1} MB vrij, minstens {2} MB nodig (twee keer de database, en altijd minstens 50 MB). Er is geen back-up gemaakt.";
    // The raw text of Windows or SQLite only in the log (BackupTexts.LogRaw), never in the database, the
    // audit log or on the screen (the promise of the data overview).
    public const string CopyFailed = "De kopie van de database is mislukt. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).";
    public const string CheckFailed = "De controle van de kopie is mislukt: {0} De kopie is verwijderd.";
    public const string CheckIntegrity = "de controle van SQLite gaf '{0}'.";
    public const string CheckTables = "de kopie heeft andere tabellen dan de database.";
    public const string CheckRows = "de tabel {0} heeft in de kopie {1} rijen en in de database {2}.";
    public const string CheckUnreadable = "de kopie is niet te lezen (de oorzaak staat in het logboek van de server).";
    public const string RenameFailed = "De kopie kon niet onder de definitieve naam worden gezet. De kopie is verwijderd. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).";
    public const string Unexpected = "Onverwachte fout bij de back-up. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).";
    public const string UnexpectedServer = "Er ging iets onverwachts mis op de server. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).";

    // Audit (action and details)
    public const string AuditDeleteProblemsOne = "; 1 bestand kon niet worden verwijderd (zie het log)";
    public const string AuditDeleteProblemsMany = "; {0} bestanden konden niet worden verwijderd (zie het log)";
    public const string AuditCleanupSkipped = "; de map kon niet worden gelezen, dus er is niets opgeruimd (zie het log)";
    public const string AuditFailedAfterRetries = "{0} (na {1} pogingen, met een uur ertussen)";
    public const string NoChanges = "geen wijzigingen";

    // Log
    public const string LogFailed = "Back-up mislukt: {Reason}";
    public const string LogRetry = "Back-up mislukt (poging {Attempt} van {Max}): {Reason} De app probeert het opnieuw om {RetryAt} (UTC).";
    public const string LogMade = "Back-up gemaakt: {File}; {Deleted} oude kopieën verwijderd.";
    public const string LogDeleteFailed = "Een oude back-up kon niet worden verwijderd: {File}: {Error}";
    public const string LogCannotWrite = "De app kan geen bestanden maken in de map {Folder} (account {Account}): {Error}";
    public const string LogCannotRead = "De app kan de map {Folder} niet lezen (account {Account}): {Error}";
    public const string LogUnexpected = "Onverwachte fout bij de back-up; de app werkt gewoon door.";
    public const string LogCopyFailed = "De kopie van de database is mislukt: {Error}";
    public const string LogRenameFailed = "De kopie kon niet onder de definitieve naam worden gezet: {Error}";
    public const string LogCheckUnreadable = "De kopie van de database is niet te lezen: {Error}";
    public const string LogApiError = "Onverwachte fout op het tabblad Back-up van het beheer.";
    public const string LogWorkerError = "Fout in de taak van de dagelijkse back-up; de app werkt gewoon door.";
}
