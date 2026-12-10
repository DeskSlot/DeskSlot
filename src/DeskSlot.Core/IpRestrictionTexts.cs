namespace DeskSlot.Core;

/// <summary>
/// Texts of --set-ip-restriction and --show-ip-restriction (one place, whole sentences with placeholders).
/// The deployment script (tools/Install-DeskSlot.ps1) reads only the exit codes, never these texts.
/// </summary>
public static class IpRestrictionTexts
{
    public const string Unrestricted =
        "Deze waarde heft de IP-beperking op (0.0.0.0 of een lege lijst). Gebruik daarvoor --reset-ip-restriction; dit commando stelt alleen een beperking in. Er is niets gewijzigd.";
    public const string Refused = "De IP-beperking is niet ingesteld. Er is niets gewijzigd.";
    public static string Done(string ranges) =>
        $"De IP-beperking voor lokaal inloggen is ingesteld: {ranges}. Dit staat in de auditlog (bron: opdrachtregel). Draait de app al, dan geldt het meteen.";
    public static string Unchanged(string ranges) => $"De IP-beperking was al {ranges}. Er is niets gewijzigd.";

    public static string Current(string ranges, bool localLoginEnabled) =>
        localLoginEnabled
            ? $"IP-beperking voor lokaal inloggen: {ranges}. Lokale login staat aan."
            : $"IP-beperking voor lokaal inloggen: {ranges}. Lokale login staat uit.";
    public const string Restricted = "De pagina Instellingen toont geen waarschuwing over de IP-beperking.";
    public const string NotRestricted =
        "Er is geen IP-beperking ingesteld: lokaal inloggen kan vanaf elk adres, en de pagina Instellingen toont buiten Development een waarschuwing. Stel de IP-range van het beheernetwerk in vóór de ingebruikname (--set-ip-restriction of de pagina Instellingen, tabblad Algemeen).";
    public const string NoRanges = "(geen, dus vanaf elk adres)";
}
