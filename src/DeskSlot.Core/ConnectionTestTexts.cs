namespace DeskSlot.Core;

/// <summary>Texts of the button "Verbinding testen", in one place.</summary>
public static class ConnectionTestTexts
{
    // Step names, a to h
    public const string StepUrl = "a. EWS-URL";
    public const string StepDns = "b. Naam opzoeken (DNS)";
    public const string StepPort = "c. Poort 443";
    public const string StepCertificate = "d. Certificaat";
    public const string StepKerberos = "e. Kerberos-ticket";
    public const string StepLogin = "f. Aanmelden bij EWS";
    public const string StepMailbox = "g. Agenda van de balie-postbus";
    public const string StepDirectory = "h. Adres opzoeken in de adreslijst";

    public const string NotRun = "Niet uitgevoerd, omdat een eerdere stap mislukte.";
    public const string Overall = "geslaagd";
    public const string OverallFailed = "mislukt bij {0}: {1}";
    public const string OverallNtlm = "; Kerberos niet gelukt, NTLM toegestaan";
    public const string OverallDirectory = "; adres opzoeken in de adreslijst niet gelukt";
    public const string SendAsNote = "Uitnodigingen hebben geen Send As nodig. Herinneringen per e-mail wel; deze test verstuurt niets en kan dat niet controleren. Test het met de knop Testmail versturen op het tabblad Herinneringen.";

    // a
    public const string UrlMissing = "Er is nog geen EWS-URL opgeslagen. Sla eerst de instellingen op; de test gebruikt de opgeslagen instellingen.";
    public const string UrlOk = "{0}";
    // b
    public const string DnsOk = "{0} gevonden: {1}.";
    public const string DnsNotFound = "De naam {0} is niet gevonden in DNS. Gebruikt deze computer de domeincontroller als DNS?";
    public const string DnsTimeout = "Geen antwoord van DNS binnen {0} seconden.";
    public const string DnsFailed = "Naam opzoeken mislukt: {0}.";
    // c
    public const string PortOk = "Poort 443 op {0} is bereikbaar.";
    public const string PortFailed = "Poort 443 op {0} is niet bereikbaar ({1}). Staat er een firewall tussen?";
    public const string PortTimeout = "Geen verbinding met poort 443 op {0} binnen {1} seconden. Staat er een firewall tussen?";
    // d
    public const string CertificateOk = "Vertrouwd certificaat voor {0}, uitgegeven door {1}, geldig tot {2}.";
    public const string CertificateNameMismatch = "De naam {0} staat niet in het certificaat van de server (onderwerp {1}). Gebruik in de URL een naam uit het certificaat.";
    public const string CertificateUntrusted = "Het certificaat van {0} wordt niet vertrouwd ({1}). Staat het root-certificaat van de uitgever ({2}) in Vertrouwde basiscertificeringsinstanties van de computer?";
    public const string CertificateMissing = "De server stuurde geen certificaat.";
    public const string CertificateFailed = "De beveiligde verbinding (TLS) met {0} is mislukt. De details staan in het log van de app.";
    // e
    public const string KerberosOk = "Kerberos-ticket voor HTTP/{0} gekregen.";
    public const string KerberosNoSpn = "Geen Kerberos-ticket voor HTTP/{0}: de domeincontroller kent deze SPN niet. Controleer met setspn -Q HTTP/{0} en gebruik in de URL de naam waarvoor de SPN bestaat.";
    public const string KerberosNoCredentials = "Geen Kerberos-ticket voor HTTP/{0}: het account waaronder de app draait, heeft geen bruikbare domeinaanmelding ({1}). Bij runas /netonly: controleer de gebruikersnaam in UPN-vorm en het wachtwoord.";
    public const string KerberosUnsupported = "Kerberos is op deze computer niet beschikbaar.";
    public const string KerberosFailed = "Geen Kerberos-ticket voor HTTP/{0} ({1}). Mogelijke oorzaken: geen verbinding met de domeincontroller, een klokverschil, of een lokaal account in plaats van een domeinaccount.";
    public const string KerberosRequired = "Niet uitgevoerd: zonder Kerberos-ticket doet de app geen enkele aanroep, omdat \"Alleen Kerberos\" aanstaat.";
    public const string KerberosNtlmAllowed = " \"Alleen Kerberos\" staat uit: de app mag nu NTLM gebruiken.";
    // f
    public const string LoginOk = "Aangemeld bij EWS.";
    public const string LoginRefused = "Aanmelden geweigerd (401). Heeft het account waaronder de app draait, toegang tot EWS? Biedt de server Negotiate aan? (Basic gebruikt de app nooit.)";
    public const string LoginForbidden = "Toegang geweigerd (403).";
    public const string LoginRedirect = "Exchange verwijst door naar een ander adres. Doorverwijzingen worden niet gevolgd; controleer de EWS-URL. Het adres staat in het log van de app.";
    public const string LoginNotFound = "Op dit adres is geen EWS gevonden (404). Meestal is het https://<server>/EWS/Exchange.asmx.";
    public const string LoginHttpError = "Exchange gaf een fout ({0}).";
    public const string LoginTimeout = "Geen antwoord van EWS binnen {0} seconden.";
    public const string LoginCertificate = "De beveiligde verbinding werd geweigerd (certificaat). Controleer het certificaat van Exchange met Verbinding testen; de details staan in het log van de app.";
    public const string LoginNetwork = "Verbinding met EWS mislukt. Controleer de netwerkverbinding naar Exchange; de details staan in het log van de app.";
    public const string LoginTooLarge = "Het antwoord van EWS was groter dan toegestaan en is niet gelezen.";
    public const string LoginInvalidXml = "Het antwoord van EWS kon niet veilig worden gelezen. De details staan in het log van de app.";
    public const string LoginBlocked = "Niet uitgevoerd: geen Kerberos-ticket ({0}).";
    // g
    public const string MailboxMissing = "Er is nog geen adres van de balie-postbus opgeslagen.";
    public const string MailboxOk = "De agenda van {0} is bereikbaar voor het serviceaccount.";
    public const string MailboxNotFound = "De postbus {0} bestaat niet (ErrorNonExistentMailbox). Controleer het adres.";
    public const string MailboxNoAccess = "Geen toegang tot de postbus. Controleer of het serviceaccount FullAccess heeft op {0}.";
    public const string MailboxConnectionFailed = "Exchange kon de postbus nu niet openen ({0}). Probeer het later opnieuw.";
    public const string SendAsDenied = ReminderTexts.SendAsDenied;
    /// <summary>ErrorItemNotFound without the text of Exchange.</summary>
    public const string ItemNotFound = "De afspraak bestaat niet meer in Exchange (ErrorItemNotFound).";
    public const string MailboxOther = "Exchange antwoordde {0}. De details staan in het log van de app.";
    public const string Fault = "Exchange gaf een SOAP-fout. De details staan in het log van de app.";
    // h: never a failure of the link; the app then uses the last known address
    public const string DirectoryOk = "Opzoeken in de adreslijst werkt: {0} gevonden.";
    public const string DirectoryNotFound = "{0} staat niet in de adreslijst (verborgen?). Opzoeken lijkt wel te werken; een gebruiker die niet gevonden wordt, krijgt de uitnodiging op het laatst bekende adres.";
    public const string DirectoryAmbiguous = "{0} is meer dan eens gevonden in de adreslijst. Bij een gebruiker met meer dan één treffer gebruikt de app het laatst bekende adres, met een opmerking op het tabblad Overzicht.";
    public const string DirectoryFailed = "Opzoeken in de adreslijst lukt niet: {0} De koppeling werkt wel: de app gebruikt dan het laatst bekende adres van de gebruiker en zet een opmerking op het tabblad Overzicht.";
}
