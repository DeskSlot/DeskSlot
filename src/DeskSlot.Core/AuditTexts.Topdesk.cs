namespace DeskSlot.Core;

// The audit lines of the TOPdesk link (TopdeskSettings, the connection test). Never the password.

public static partial class AuditKeys
{
    public const string TopdeskSettingsChanged = "topdesk.settings-changed";
    public const string TopdeskPasswordChanged = "topdesk.password-changed";
    public const string TopdeskPasswordCleared = "topdesk.password-cleared";
    public const string TopdeskTested = "topdesk.tested";
    public const string TopdeskFilterChanged = "topdesk.filter-changed";
    public const string TopdeskUserTested = "topdesk.user-tested";
}

/// <summary>Field codes of the TOPdesk settings; the labels are in <see cref="AuditTexts"/>.</summary>
public static class AuditTopdeskFields
{
    public const string Address = "topdesk.address";
    public const string LoginName = "topdesk.login-name";
    /// <summary>Another address wiped the stored password.</summary>
    public const string PasswordWiped = "topdesk.password-wiped";
    /// <summary>Another address switched the filter off: switching it on again needs a test with the new address.</summary>
    public const string FilterOff = "topdesk.filter-off";
    // The tab Filter.
    public const string FilterEnabled = "topdesk.filter-enabled";
    public const string ShowAllLink = "topdesk.show-all-link";
    public const string DateField = "topdesk.date-field";
    public const string YearFallback = "topdesk.year-fallback";
    // The fields for the campaign.
    public const string OrganizationField = "topdesk.organization-field";
    public const string DepartmentField = "topdesk.department-field";
}

public static partial class AuditEvents
{
    public static AuditEvent TopdeskSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.TopdeskSettingsChanged, ("changes", changes.Node));
    public static AuditEvent TopdeskPasswordChanged() => AuditEvent.Of(AuditKeys.TopdeskPasswordChanged);
    public static AuditEvent TopdeskPasswordCleared() => AuditEvent.Of(AuditKeys.TopdeskPasswordCleared);
    public static AuditEvent TopdeskTestOk(string address) => AuditEvent.Of(AuditKeys.TopdeskTested, ("ok", true), ("address", address));
    /// <summary><paramref name="step"/>: the step name ("e. Aanmelden bij de API"), stored as its letter; <paramref name="code"/>: a fixed code.</summary>
    public static AuditEvent TopdeskTestFailed(string step, string code) => AuditEvent.Of(AuditKeys.TopdeskTested, ("ok", false), ("step", step[..1]), ("code", code));
    public static AuditEvent TopdeskFilterChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.TopdeskFilterChanged, ("changes", changes.Node));
    /// <summary>"Test een gebruiker": who tested (the Who of the line) and the user name tested; never the assets or the outcome.</summary>
    public static AuditEvent TopdeskUserTested(string username) => AuditEvent.Of(AuditKeys.TopdeskUserTested, ("username", username));
}

public static partial class AuditTexts
{
    public const string TopdeskChangedText = "instellingen TOPdesk gewijzigd";
    public const string TopdeskPasswordChangedText = "applicatiewachtwoord TOPdesk gewijzigd";
    public const string TopdeskPasswordClearedText = "applicatiewachtwoord TOPdesk gewist";
    public const string TopdeskTestedText = "verbinding TOPdesk getest";
    public const string TopdeskTestOk = "gelukt voor {0}";
    public const string TopdeskTestFailed = "mislukt bij {0}: {1}";
    public const string TopdeskPasswordWiped = "applicatiewachtwoord gewist (ander adres)";
    public const string TopdeskFilterOff = "TOPdesk-filter uitgezet (ander adres)";
    public const string TopdeskFilterChangedText = "filter TOPdesk gewijzigd";
    public const string TopdeskUserTestedText = "TOPdesk getest voor een gebruiker";
    public const string TopdeskUserTestedDetails = "gebruikersnaam {0}";

    /// <summary>
    /// The sentence for the code of a failed connection test (the code alone, such as
    /// "no-password" or "http-401", is not clear on the page Auditlog). The code is stored; the sentence
    /// is made when shown. An unknown code (such as a Windows socket error or the flags of a certificate chain) is
    /// shown with a general sentence of its step, with the code in brackets.
    /// </summary>
    public static string TopdeskTestReason(string letter, string code)
    {
        if (code.StartsWith("http-3", StringComparison.Ordinal)) return "TOPdesk verwees door naar een ander adres; doorverwijzingen worden niet gevolgd";
        return code switch
        {
            "no-address" => "er is geen adres opgeslagen",
            "invalid-address" => "het opgeslagen adres is ongeldig",
            "no-login" => "er is geen loginnaam opgeslagen",
            "no-password" => "er is geen applicatiewachtwoord ingevuld",
            "password-unreadable" => "het opgeslagen applicatiewachtwoord is niet meer te ontsleutelen",
            "niet gevonden" => "de naam van de server is niet gevonden in DNS",
            "time-out" => "er kwam geen antwoord op tijd",
            "geen certificaat" => "de server gaf geen certificaat",
            "naam past niet" => "het certificaat past niet bij de naam van de server",
            "TLS" => "de beveiligde verbinding mislukte",
            "http-401" => "TOPdesk weigerde de aanmelding (401): de loginnaam of het applicatiewachtwoord klopt niet",
            "http-403" => letter switch
            {
                "e" => "het account mag de API niet gebruiken (403)",
                "f" => "het account mag geen personen lezen (403)",
                "g" => "het account mag Asset Management niet lezen (403)",
                "h" => "het account mag geen middelen lezen (403)",
                _ => "TOPdesk weigerde het verzoek (403)"
            },
            "http-404" => "op dit adres is geen TOPdesk-API gevonden (404)",
            "http-406" => "TOPdesk weigerde het gevraagde formaat (406)",
            "http-429" => "TOPdesk weigerde verzoeken (429, te veel verzoeken)",
            "timeout" => "er kwam geen antwoord van TOPdesk op tijd",
            "certificate" => "de beveiligde verbinding werd geweigerd (certificaat)",
            "dns" or "network" => "de verbinding met TOPdesk mislukte",
            "too-large" => "het antwoord van TOPdesk was groter dan toegestaan",
            "invalid-json" => "het antwoord van TOPdesk kon niet worden gelezen",
            "waiting" or "ceiling" => "er liepen al twee verzoeken naar TOPdesk",
            _ when code.StartsWith("http-", StringComparison.Ordinal) => F("TOPdesk gaf een fout ({0})", code["http-".Length..]),
            _ => letter switch
            {
                "b" => F("de naam kon niet worden opgezocht ({0})", code),
                "c" => F("poort 443 is niet bereikbaar ({0})", code),
                "d" => F("de keten van het certificaat is op deze server niet te controleren ({0})", code),
                _ => code
            }
        };
    }

    private static string TopdeskStep(string letter) =>
        TopdeskTexts.Steps.FirstOrDefault(s => s.StartsWith(letter + ".", StringComparison.Ordinal)) ?? letter;

    private static void TopdeskField(string code, string label) => Field(code, o =>
    {
        static string V(System.Text.Json.Nodes.JsonNode? n) { var s = Plain(n); return s.Length == 0 ? Empty : s; }
        return $"{label}: {V(o["o"])} → {V(o["n"])}";
    });

    private static void AreaTopdesk(Dictionary<string, Kind> d)
    {
        d[AuditKeys.TopdeskSettingsChanged] = K(TopdeskChangedText, p => Changes(p.Array("changes")));
        d[AuditKeys.TopdeskPasswordChanged] = K(TopdeskPasswordChangedText);
        d[AuditKeys.TopdeskPasswordCleared] = K(TopdeskPasswordClearedText);
        d[AuditKeys.TopdeskTested] = K(TopdeskTestedText, p => p.B("ok") ? F(TopdeskTestOk, p.S("address")) : F(TopdeskTestFailed, TopdeskStep(p.S("step")), TopdeskTestReason(p.S("step"), p.S("code"))));

        TopdeskField(AuditTopdeskFields.Address, "adres");
        TopdeskField(AuditTopdeskFields.LoginName, "loginnaam");
        Field(AuditTopdeskFields.PasswordWiped, _ => TopdeskPasswordWiped);
        Field(AuditTopdeskFields.FilterOff, _ => TopdeskFilterOff);
        d[AuditKeys.TopdeskFilterChanged] = K(TopdeskFilterChangedText, p => Changes(p.Array("changes")));
        d[AuditKeys.TopdeskUserTested] = K(TopdeskUserTestedText, p => F(TopdeskUserTestedDetails, p.S("username")));
        Field(AuditTopdeskFields.FilterEnabled, "filter: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditTopdeskFields.ShowAllLink, "link Mijn apparaat staat er niet bij: {0} → {1}", n => OnOff(Bool(n)));
        TopdeskField(AuditTopdeskFields.DateField, "veld met de aanschafdatum");
        Field(AuditTopdeskFields.YearFallback, "jaar uit de Middel-ID als terugval: {0} → {1}", n => OnOff(Bool(n)));
        TopdeskField(AuditTopdeskFields.OrganizationField, "veld voor de organisatie");
        TopdeskField(AuditTopdeskFields.DepartmentField, "veld voor de afdeling");
    }
}
