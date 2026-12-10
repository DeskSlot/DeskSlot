namespace DeskSlot.Data;

/// <summary>Messages of the startup checks and key storage, in one place (moves to a language file
/// later). Whole sentences with placeholders.</summary>
public static class StartupText
{
    /// <summary>For a command (--create-admin, ...) the solution is an administrator prompt, not extra rights for the
    /// own account: the data folder is meant for the app pool identity and administrators only.</summary>
    public static string CannotWrite(WriteProblem problem, string account, string dataFolder, bool isCommand) => string.Join(Environment.NewLine,
        isCommand
            ? $"Het commando kan niet schrijven in de map {problem.Folder} en stopt daarom. Er is niets gewijzigd."
            : $"De app kan niet schrijven in de map {problem.Folder} en start daarom niet. Er is niets gewijzigd.",
        $"Account: {account}",
        isCommand
            ? "Oplossing: start het commando opnieuw in PowerShell als administrator. Geef je eigen account geen rechten op de datamap; die is alleen voor de app en voor administrators."
            : $"Oplossing: geef dit account wijzigrechten op de datamap (met de mappen backup en keys erin), in PowerShell als administrator:{Environment.NewLine}  icacls \"{dataFolder}\" /grant \"{account}:(OI)(CI)M\"",
        "Deze controle gebeurt bij elke start, vóór de database wordt geopend.",
        $"Technische oorzaak: {problem.Error}");

    public const string PlatformRefused =
        "De app start niet: buiten Windows kunnen de sleutels (map keys) niet versleuteld worden bewaard. Alleen in de omgeving Development mag dat, met een waarschuwing.";

    public static string PlatformWarning(string keysFolder) =>
        $"Let op: buiten Windows worden de sleutels in {keysFolder} onversleuteld bewaard. Dit is alleen geschikt voor ontwikkelen.";

    public static string WalSwitched(string databasePath, string previous) =>
        $"De database {databasePath} stond in de journaalmodus '{previous}' (bijvoorbeeld na een herstel uit een back-up) en is teruggezet op WAL.";

    public const string WalFailedLog =
        "De database kon niet in de WAL-modus worden gezet ({Error}); de app werkt gewoon, maar lezen en schrijven houden elkaar meer op.";

    public static string KeysUnusable(string keysFolder, string error) =>
        $"De sleutels in {keysFolder} zijn niet te gebruiken en de app start niet. Controleer de rechten op die map. Technische oorzaak: {error}";

    /// <summary>Hint when there is no admin yet: dotnet run on the development pc, the program itself elsewhere.</summary>
    public static string NoAdminYet(bool isDevelopment, string programFolder) => isDevelopment
        ? "Er is nog geen beheerder. Maak er een met: dotnet run -- --create-admin <gebruikersnaam>"
        : $"Er is nog geen beheerder. Maak er een met: \"{Path.Combine(programFolder, "DeskSlot.Web.exe")}\" --create-admin <gebruikersnaam>";

    /// <summary>Log message template for a key file that cannot be read.</summary>
    public const string KeyFileDamaged =
        "Het sleutelbestand {File} is beschadigd of onleesbaar en wordt overgeslagen (het wordt niet verwijderd). Gebruikers moeten mogelijk opnieuw inloggen en versleutelde geheimen mogelijk opnieuw worden ingevoerd. Oorzaak: {Error}";

    /// <summary>Log message template; {Name} is the name of the secret, never its value.</summary>
    public const string SecretUnreadable =
        "Het versleutelde geheim {Name} is niet te ontsleutelen, bijvoorbeeld na een verhuizing naar een andere server of door een ontbrekende of beschadigde map keys. Het geldt als niet ingesteld; voer het opnieuw in via het beheerportaal.";
}
