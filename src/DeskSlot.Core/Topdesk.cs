using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>
/// The TOPdesk settings as the admin portal keeps them: the address and the login name
/// of the API account. The application password is stored apart, encrypted (Settings key "topdeskSecret").
/// </summary>
public sealed class TopdeskOptions
{
    /// <summary>"https://&lt;host&gt;", without a path; the app adds /tas/api/... itself.</summary>
    public string Address { get; set; } = "";
    public string LoginName { get; set; } = "";
}

/// <summary>
/// The filter on the tiles, on the page TOPdesk, tab Filter (Settings key "topdeskFilter"):
/// the main switch (only on after a successful connection test), the link "Mijn apparaat staat er niet bij", the asset
/// field with the purchase date, and the year from the asset id as fallback.
/// </summary>
public sealed class TopdeskFilterOptions
{
    public const string DefaultDateField = "purchase-date";
    public bool Enabled { get; set; }
    public bool ShowAllLink { get; set; }
    public string DateField { get; set; } = DefaultDateField;
    public bool YearFallback { get; set; } = true;
    /// <summary>
    /// The person fields of TOPdesk with the organisation and the department: only for the campaign, for a
    /// person who never signed in. Empty by default (no field names in the code); "a" or one level deep "a.b".
    /// </summary>
    public string OrganizationField { get; set; } = "";
    public string DepartmentField { get; set; } = "";
}

/// <summary>
/// One Soort (an asset template of TOPdesk) of a service, with the purchase dates that fit:
/// from (empty = no lower bound) up to and including until. The template id (a GUID of the TOPdesk of the
/// installation) is only in the database of the installation; the name is kept to show it when TOPdesk is down.
/// </summary>
public class ServiceAssetType
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public int SortOrder { get; set; }
    public string TemplateId { get; set; } = "";
    public string TemplateName { get; set; } = "";
    public DateOnly? PurchasedFrom { get; set; }
    public DateOnly PurchasedUntil { get; set; }
}

/// <summary>The rules of the TOPdesk settings and of the values the app sends to TOPdesk, in one place.</summary>
public static partial class TopdeskRules
{
    public const int MaxAddressLength = 200;
    public const int MaxLoginLength = 100;
    public const int MaxPasswordLength = 200;
    /// <summary>The TOPdesk field networkLoginName has at most 20 characters.</summary>
    public const int MaxUsernameLength = 20;
    /// <summary>A name that cannot exist (the pattern allows it, TOPdesk will not know it): the search of step f of the test.</summary>
    public const string TestUsername = "sp-verbindingstest";

    /// <summary>Trimmed, lower case host, without a slash at the end; an empty value stays empty.</summary>
    public static string NormalizeAddress(string? input)
    {
        var s = (input ?? "").Trim().TrimEnd('/');
        if (s.Length == 0) return "";
        if (Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.AbsolutePath is "/" or "" && u.Query.Length == 0 && u.Fragment.Length == 0 && u.UserInfo.Length == 0)
            return "https://" + u.IdnHost.ToLowerInvariant() + (u.IsDefaultPort ? "" : ":" + u.Port.ToString(CultureInfo.InvariantCulture));
        return s;
    }

    /// <summary>Null when the address is usable: https, port 443, a host name with a dot, no IP address, no path, query or user name.</summary>
    public static string? AddressError(string address)
    {
        if (address.Length == 0) return null;
        if (address.Length > MaxAddressLength) return string.Format(CultureInfo.InvariantCulture, TopdeskTexts.AddressTooLong, MaxAddressLength);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return TopdeskTexts.AddressHttps;
        if (u.UserInfo.Length > 0 || u.Query.Length > 0 || u.Fragment.Length > 0 || u.AbsolutePath is not ("/" or "")) return TopdeskTexts.AddressPath;
        if (!u.IsDefaultPort) return TopdeskTexts.AddressPort;
        if (u.HostNameType != UriHostNameType.Dns) return TopdeskTexts.AddressIp;
        if (!u.Host.Contains('.')) return TopdeskTexts.AddressDot;
        return null;
    }

    public static List<string> Validate(TopdeskOptions o)
    {
        var e = new List<string>();
        if (AddressError(o.Address) is { } a) e.Add(a);
        if (o.LoginName.Length > MaxLoginLength) e.Add(string.Format(CultureInfo.InvariantCulture, TopdeskTexts.LoginTooLong, MaxLoginLength));
        if (o.LoginName.Any(char.IsControl) || o.LoginName.Contains(':')) e.Add(TopdeskTexts.LoginInvalid);
        return e;
    }

    /// <summary>Null when the password can be stored; a colon is allowed (Basic splits on the first one, after the login name).</summary>
    public static string? PasswordError(string password) =>
        password.Length > MaxPasswordLength ? string.Format(CultureInfo.InvariantCulture, TopdeskTexts.PasswordTooLong, MaxPasswordLength)
        : password.Any(char.IsControl) ? TopdeskTexts.PasswordInvalid : null;

    /// <summary>
    /// Whether a user name may be sent to TOPdesk in a FIQL query: only letters, digits, dot, hyphen and underscore, at
    /// most 20 characters. Anything else is never sent (no FIQL in the query); the user then counts as unknown.
    /// </summary>
    public static bool IsLookupName(string? name) => name is not null && LookupName().IsMatch(name);

    /// <summary>The id of a TOPdesk object (a person, an asset template): a GUID. Checked before it goes into an address.</summary>
    public static bool IsObjectId(string? id) => id is not null && ObjectId().IsMatch(id);

    /// <summary>The name of a TOPdesk asset field (such as purchase-date): letters, digits, hyphen and underscore.</summary>
    public static bool IsFieldName(string? name) => name is not null && FieldName().IsMatch(name);

    /// <summary>The most Soorten of one service (a combined service has two or more).</summary>
    public const int MaxAssetTypes = 10;
    public const int MaxTemplateNameLength = 100;

    /// <summary>The Soorten of a service as the admin entered them, checked: a known template id, a name, "until", from not after until, no template twice.</summary>
    public static List<string> ValidateAssetTypes(IReadOnlyList<ServiceAssetType> types)
    {
        var e = new List<string>();
        if (types.Count > MaxAssetTypes) e.Add(string.Format(CultureInfo.InvariantCulture, TopdeskTexts.TooManyTypes, MaxAssetTypes));
        foreach (var t in types)
        {
            if (!IsObjectId(t.TemplateId)) { e.Add(TopdeskTexts.TypeTemplate); continue; }
            if (t.TemplateName.Length == 0 || t.TemplateName.Length > MaxTemplateNameLength || t.TemplateName.Any(char.IsControl)) e.Add(TopdeskTexts.TypeName);
            if (t.PurchasedFrom is { } f && f > t.PurchasedUntil) e.Add(string.Format(CultureInfo.InvariantCulture, TopdeskTexts.TypeFromAfterUntil, t.TemplateName));
        }
        if (types.GroupBy(t => t.TemplateId, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) e.Add(TopdeskTexts.TypeTwice);
        return e.Distinct().ToList();
    }

    /// <summary>Null when the filter options can be stored.</summary>
    public static string? FilterError(TopdeskFilterOptions o) =>
        !IsFieldName(o.DateField) ? TopdeskTexts.DateFieldInvalid
        : !IsPersonField(o.OrganizationField) || !IsPersonField(o.DepartmentField) ? TopdeskTexts.PersonFieldInvalid : null;

    /// <summary>A person field: empty, or letters and digits starting with a letter, with at most one dot, at most 60 characters.</summary>
    public static bool IsPersonField(string? name) => name is not null && (name.Length == 0 || name.Length <= 60 && PersonField().IsMatch(name));

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,20}$")]
    private static partial Regex LookupName();
    [GeneratedRegex(@"^[0-9A-Fa-f]{8}-?[0-9A-Fa-f]{4}-?[0-9A-Fa-f]{4}-?[0-9A-Fa-f]{4}-?[0-9A-Fa-f]{12}$")]
    private static partial Regex ObjectId();
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex FieldName();
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*(\.[A-Za-z][A-Za-z0-9]*)?$")]
    private static partial Regex PersonField();
}

/// <summary>A template (Soort) of TOPdesk Asset Management: its id and its name as TOPdesk gives it.</summary>
public sealed record AssetTemplate(string Id, string Name);

/// <summary>One asset of a person: the asset id as TOPdesk shows it (name), the template, and the purchase date as UTC (null: empty).</summary>
public sealed record AssetItem(string Name, string TemplateId, DateTime? PurchasedUtc);

public enum AssetLookupOutcome
{
    /// <summary>The person was found; Assets are the assets of the asked templates (possibly none).</summary>
    Found,
    /// <summary>No person, more than one person, or a user name that may not be sent: the user sees all tiles.</summary>
    PersonUnknown,
    /// <summary>TOPdesk did not answer usably (failure, time-out, 429, waiting after a failure, the ceiling): all tiles.</summary>
    NoAnswer,
    /// <summary>No address, login name or readable password: all tiles.</summary>
    NotConfigured
}

/// <param name="Reason">For NoAnswer: a fixed code (such as "timeout", "http-401"), never a text of TOPdesk.</param>
/// <param name="RetryAfter">For a 429: the waiting time TOPdesk asked for, if any.</param>
public sealed record AssetLookup(AssetLookupOutcome Outcome, IReadOnlyList<AssetItem> Assets, string? Reason = null, TimeSpan? RetryAfter = null)
{
    public static AssetLookup Unknown { get; } = new(AssetLookupOutcome.PersonUnknown, Array.Empty<AssetItem>());
    public static AssetLookup NotConfigured { get; } = new(AssetLookupOutcome.NotConfigured, Array.Empty<AssetItem>());
    public static AssetLookup NoAnswer(string reason, TimeSpan? retryAfter = null) => new(AssetLookupOutcome.NoAnswer, Array.Empty<AssetItem>(), reason, retryAfter);
}

/// <param name="Username">The user name of the user (the TOPdesk field networkLoginName).</param>
/// <param name="TemplateIds">Only the templates of the services: no other assets (no phone numbers or SIM cards) are asked.</param>
/// <param name="DateField">The asset field with the purchase date (default purchase-date); empty: no date asked.</param>
public sealed record AssetQuery(string Username, IReadOnlyCollection<string> TemplateIds, string DateField);

/// <summary>
/// The assets of a user from a source outside the app, without TOPdesk types, like
/// ICalendarService. The real implementation reads the TOPdesk REST API; nothing about assets is stored in the database.
/// </summary>
public interface IAssetDirectory
{
    Task<AssetLookup> FindAsync(AssetQuery query, CancellationToken ct);
    /// <summary>Null: no usable answer (TOPdesk not reachable or not configured).</summary>
    Task<IReadOnlyList<AssetTemplate>?> TemplatesAsync(CancellationToken ct);
}

/// <summary>Texts of the page TOPdesk and its connection test, in one place.</summary>
public static class TopdeskTexts
{
    // Settings
    public const string AddressTooLong = "Het adres mag hooguit {0} tekens hebben.";
    public const string AddressHttps = "Het adres moet beginnen met https:// gevolgd door de naam van de TOPdesk-server, bijvoorbeeld https://topdesk.voorbeeld.nl.";
    public const string AddressPath = "Vul alleen https:// en de naam van de server in, zonder pad (zoals /tas), vraagteken of gebruikersnaam. De app voegt /tas/api zelf toe.";
    public const string AddressPort = "De app gebruikt alleen poort 443; laat het poortnummer weg.";
    public const string AddressIp = "Gebruik de naam van de server, geen IP-adres (het certificaat hoort bij de naam).";
    public const string AddressDot = "Gebruik de volledige naam van de server, met een punt erin (bijvoorbeeld topdesk.voorbeeld.nl).";
    public const string LoginTooLong = "De loginnaam mag hooguit {0} tekens hebben.";
    public const string LoginInvalid = "De loginnaam mag geen dubbele punt of stuurtekens bevatten.";
    public const string PasswordTooLong = "Het applicatiewachtwoord mag hooguit {0} tekens hebben.";
    public const string PasswordInvalid = "Het applicatiewachtwoord mag geen stuurtekens bevatten.";
    public const string NoPasswordToClear = "Er is geen applicatiewachtwoord opgeslagen.";
    public const string NoChanges = "Er is niets gewijzigd.";
    public const string PasswordWipedAddress = "Het adres is gewijzigd: het opgeslagen applicatiewachtwoord is gewist. Vul het wachtwoord voor het nieuwe adres in en test de verbinding opnieuw.";

    // Connection test, steps a to h
    public const string StepAddress = "a. Adres en account";
    public const string StepDns = "b. Naam opzoeken (DNS)";
    public const string StepPort = "c. Poort 443";
    public const string StepCertificate = "d. Certificaat";
    public const string StepLogin = "e. Aanmelden bij de API";
    public const string StepPersons = "f. Personen lezen";
    public const string StepTemplates = "g. Sjablonen (Soorten) lezen";
    public const string StepAssets = "h. Middelen lezen";
    public static readonly string[] Steps = [StepAddress, StepDns, StepPort, StepCertificate, StepLogin, StepPersons, StepTemplates, StepAssets];

    public const string NotRun = "Niet uitgevoerd, omdat een eerdere stap mislukte.";
    public const string Nothing = "De test leest alleen; er wordt niets gewijzigd in TOPdesk.";
    public const string AddressMissing = "Er is nog geen adres opgeslagen. Sla eerst de instellingen op; de test gebruikt de opgeslagen instellingen.";
    public const string LoginMissing = "Er is nog geen loginnaam opgeslagen.";
    public const string PasswordMissing = "Er is nog geen applicatiewachtwoord opgeslagen.";
    public const string PasswordUnreadable = "Het opgeslagen applicatiewachtwoord is niet meer te ontsleutelen. Voer het opnieuw in.";
    public const string AddressOk = "{0}, loginnaam {1}.";
    // Steps b and c per family (a machine can have an IPv6 address without a working IPv6 route).
    public const string DnsOk = "{0} gevonden. IPv4: {1}. IPv6: {2}.";
    public const string DnsNone = "geen";
    public const string PortFamilyOk = "{0}: poort 443 bereikbaar ({1} ms).";
    public const string PortFamilyTimeout = "{0}: poort 443 niet bereikbaar (geen antwoord binnen {1} seconden).";
    public const string PortFamilyFailed = "{0}: poort 443 niet bereikbaar ({1}, na {2} ms).";
    public const string PortNoV6 = "IPv6 is niet bereikbaar; de app gebruikt IPv4.";
    public const string PortNoV4 = "IPv4 is niet bereikbaar; de app gebruikt IPv6.";
    public const string PortNone = "Poort 443 is via geen van beide te bereiken. Staat de firewall naar TOPdesk open?";
    /// <summary>Added to a certificate that is not trusted: a server without internet does not fetch root certificates itself.</summary>
    public const string ChainHint = " De keten van het certificaat is op deze server niet te controleren. Een server zonder internet haalt de basiscertificaten van Windows niet zelf op: zet het basiscertificaat van de uitgever in Vertrouwde basiscertificeringsinstanties van de computer (zie de handleiding installatie, kopje 3a. De verbinding met TOPdesk).";
    public const string LoginOk = "Aangemeld; TOPdesk-API versie {0}.";
    public const string LoginOkNoVersion = "Aangemeld bij de TOPdesk-API.";
    public const string LoginRefused = "Aanmelden geweigerd (401). Controleer de loginnaam en het applicatiewachtwoord (niet het gewone wachtwoord van het account).";
    public const string LoginForbidden = "Aanmelden gelukt, maar het account mag de API niet gebruiken (403). Geef de rechtengroep van het account het recht REST API lezen.";
    public const string PersonsOk = "Personen zoeken werkt (een testnaam die niet bestaat, gaf geen resultaat).";
    public const string PersonsFound = "Personen zoeken werkt.";
    public const string PersonsForbidden = "Het account mag geen personen lezen (403). Geef de rechtengroep het leesrecht op personen.";
    public const string TemplatesOk = "{0} sjablonen gevonden.";
    public const string TemplatesOne = "1 sjabloon gevonden.";
    public const string TemplatesNone = "TOPdesk gaf geen sjablonen. Kijk na of het account leesrecht op Asset Management heeft.";
    public const string TemplatesForbidden = "Het account mag Asset Management niet lezen (403). Geef de rechtengroep het leesrecht op Asset Management.";
    public const string AssetsOk = "Middelen lezen werkt.";
    public const string AssetsForbidden = "Het account mag geen middelen lezen (403). Geef de rechtengroep het leesrecht op Asset Management.";
    public const string HttpError = "TOPdesk gaf een fout ({0}). De details staan in het log van de app.";
    public const string NotFound = "Op dit adres is geen TOPdesk-API gevonden (404). Controleer het adres.";
    public const string NotAcceptable = "TOPdesk weigerde het gevraagde formaat (406). De details staan in het log van de app.";
    public const string TooMany = "TOPdesk weigert nu verzoeken (429, te veel verzoeken). Probeer het later opnieuw.";
    public const string Redirect = "TOPdesk verwijst door naar een ander adres. Doorverwijzingen worden niet gevolgd; controleer het adres. Het adres staat in het log van de app.";
    public const string Timeout = "Geen antwoord van TOPdesk binnen {0} seconden.";
    public const string Certificate = "De beveiligde verbinding werd geweigerd (certificaat). Bekijk stap d; de details staan in het log van de app.";
    public const string Network = "Verbinding met TOPdesk mislukt. Controleer de firewall naar TOPdesk; de details staan in het log van de app.";
    public const string TooLarge = "Het antwoord van TOPdesk was groter dan toegestaan en is niet gelezen.";
    public const string InvalidJson = "Het antwoord van TOPdesk kon niet worden gelezen. De details staan in het log van de app.";
    public const string Busy = "Er lopen nu al twee verzoeken naar TOPdesk; probeer het zo opnieuw.";

    // Soorten per service (tab Middelen) and the filter (tab Filter)
    public const string TooManyTypes = "Een dienst kan hooguit {0} Soorten hebben.";
    public const string TypeTemplate = "Kies bij elke Soort een sjabloon uit TOPdesk.";
    public const string TypeName = "De naam van een Soort ontbreekt of is te lang.";
    public const string TypeFromAfterUntil = "Bij {0} ligt 'Aangeschaft vanaf' na 'Aangeschaft tot en met'.";
    public const string TypeTwice = "Elke Soort mag maar één keer bij een dienst staan.";
    public const string TypeUntilMissing = "Vul bij elke Soort 'Aangeschaft tot en met' in.";
    public const string TypeDateInvalid = "Een datum bij een Soort is ongeldig.";
    public const string PersonFieldInvalid = "Een veld van een persoon in TOPdesk mag alleen letters en cijfers bevatten, beginnen met een letter en hooguit één punt hebben (bijvoorbeeld department of optionalFields1.text1).";
    public const string DateFieldInvalid = "Het veld met de aanschafdatum mag alleen letters, cijfers, - en _ bevatten (bijvoorbeeld purchase-date).";
    public const string FilterNeedsTest = "Het filter kan pas aan na een geslaagde verbindingstest met het huidige adres (tabblad Verbinding).";
    public const string UserTestName = "Vul een gebruikersnaam in van hooguit 20 tekens: letters, cijfers, punt, - of _.";
}
