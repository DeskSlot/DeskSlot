namespace DeskSlot.Core;

/// <summary>
/// The SSO settings as the admin portal keeps them: everything except the client secret,
/// which is stored apart and encrypted. Generic OpenID Connect; nothing specific to one provider.
/// </summary>
public sealed class SsoPortalOptions
{
    public bool Enabled { get; set; }
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string Scopes { get; set; } = string.Join(" ", OidcSettings.DefaultScopes);
    public bool UsePkce { get; set; } = true;
    public string ClaimKey { get; set; } = OidcClaimMap.DefaultKey;
    public string ClaimEmail { get; set; } = OidcClaimMap.DefaultEmail;
    public string ClaimDisplayName { get; set; } = OidcClaimMap.DefaultDisplayName;
    public string ClaimOrganisation { get; set; } = "";
    public string ClaimDepartment { get; set; } = "";
    public string ClaimUsername { get; set; } = "";
    /// <summary>Optional first name; empty = not used.</summary>
    public string ClaimGivenName { get; set; } = "";
    public bool RequireEmail { get; set; } = true;
    public int SessionHours { get; set; } = OidcSettings.DefaultSessionHours;
    public int PrivilegedSessionHours { get; set; } = OidcSettings.DefaultSessionHours;
    public int IdleMinutes { get; set; } = (int)SessionLimit.Idle.TotalMinutes;
    /// <summary>"Keuzescherm" or "Automatisch".</summary>
    public string SignInMode { get; set; } = SsoPortalRules.ChoiceMode;
    /// <summary>"Ook afmelden bij de aanbieder": works only when the provider advertises an end_session_endpoint.</summary>
    public bool ProviderSignOut { get; set; } = true;

    /// <summary>The values in the form the sign-in uses, with the client secret (null: none).</summary>
    public OidcSettings ToSettings(string? clientSecret)
    {
        var values = new Dictionary<string, string?>
        {
            ["Authority"] = Authority, ["ClientId"] = ClientId, ["ClientSecret"] = clientSecret, ["Scopes"] = Scopes,
            ["UsePkce"] = UsePkce ? "true" : "false", ["RequireEmail"] = RequireEmail ? "true" : "false",
            ["SessionHours"] = SessionHours.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PrivilegedSessionHours"] = PrivilegedSessionHours.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["IdleMinutes"] = IdleMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["SignInMode"] = SignInMode, ["ProviderSignOut"] = ProviderSignOut ? "true" : "false",
            ["Claims:Key"] = ClaimKey, ["Claims:Email"] = ClaimEmail, ["Claims:DisplayName"] = ClaimDisplayName,
            ["Claims:Organisation"] = ClaimOrganisation, ["Claims:Department"] = ClaimDepartment, ["Claims:Username"] = ClaimUsername,
            ["Claims:GivenName"] = ClaimGivenName
        };
        return OidcSettings.From(k => values.TryGetValue(k, out var v) ? v : null);
    }

    /// <summary>The initial values from the configuration (while the portal is empty), without the secret.</summary>
    public static SsoPortalOptions FromSettings(OidcSettings s) => new()
    {
        Enabled = s.IsComplete,
        Authority = s.Authority, ClientId = s.ClientId, Scopes = string.Join(" ", s.Scopes), UsePkce = s.UsePkce,
        ClaimKey = s.Claims.Key, ClaimEmail = s.Claims.Email, ClaimDisplayName = s.Claims.DisplayName,
        ClaimOrganisation = s.Claims.Organisation, ClaimDepartment = s.Claims.Department, ClaimUsername = s.Claims.Username,
        ClaimGivenName = s.Claims.GivenName,
        RequireEmail = s.RequireEmail, SessionHours = s.SessionHours, PrivilegedSessionHours = s.PrivilegedSessionHours,
        IdleMinutes = s.IdleMinutes, SignInMode = s.SignInMode == Core.SignInMode.Automatic ? SsoPortalRules.AutomaticMode : SsoPortalRules.ChoiceMode,
        ProviderSignOut = s.ProviderSignOut
    };

    /// <summary>Every setting with a Dutch label and its value, for the audit line (old and new). Never the secret.</summary>
    /// <summary>The values for the audit line: a field code and a neutral value (the labels are in AuditTexts).</summary>
    public IEnumerable<(string Field, object Value)> AuditValues()
    {
        yield return (AuditSsoFields.Enabled, Enabled);
        yield return (AuditSsoFields.Authority, Authority);
        yield return (AuditSsoFields.ClientId, ClientId);
        yield return (AuditSsoFields.Scopes, Scopes);
        yield return (AuditSsoFields.Pkce, UsePkce);
        yield return (AuditSsoFields.ClaimKey, ClaimKey);
        yield return (AuditSsoFields.ClaimEmail, ClaimEmail);
        yield return (AuditSsoFields.ClaimName, ClaimDisplayName);
        yield return (AuditSsoFields.ClaimOrganisation, ClaimOrganisation);
        yield return (AuditSsoFields.ClaimDepartment, ClaimDepartment);
        yield return (AuditSsoFields.ClaimUsername, ClaimUsername);
        yield return (AuditSsoFields.ClaimGivenName, ClaimGivenName);
        yield return (AuditSsoFields.RequireEmail, RequireEmail);
        yield return (AuditSsoFields.SessionHours, SessionHours);
        yield return (AuditSsoFields.PrivilegedHours, PrivilegedSessionHours);
        yield return (AuditSsoFields.IdleMinutes, IdleMinutes);
        yield return (AuditSsoFields.SignInMode, SignInMode);
        yield return (AuditSsoFields.ProviderSignOut, ProviderSignOut);
    }
}

/// <summary>Checks of the portal form, in one place and without web code.</summary>
public static class SsoPortalRules
{
    public const string ChoiceMode = "Keuzescherm";
    public const string AutomaticMode = "Automatisch";
    public const int MaxLength = 512;

    /// <summary>The address of the provider without a final slash, so the same provider is always written the same way.</summary>
    public static string NormalizeAuthority(string? authority) => (authority ?? "").Trim().TrimEnd('/');

    /// <summary>The issuer in the discovery document must be the configured address (ignoring a final slash and case).</summary>
    public static bool IssuerMatches(string authority, string? issuer) =>
        string.Equals(NormalizeAuthority(authority), NormalizeAuthority(issuer), StringComparison.OrdinalIgnoreCase);

    /// <summary>Only https, an absolute address with a host, no user name, query or fragment.</summary>
    public static string? AuthorityError(string authority)
    {
        if (authority.Length == 0) return SsoPortalTexts.AuthorityMissing;
        if (authority.Length > MaxLength || !Uri.TryCreate(authority, UriKind.Absolute, out var u)) return SsoPortalTexts.AuthorityInvalid;
        if (u.Scheme != Uri.UriSchemeHttps) return SsoPortalTexts.AuthorityHttps;
        if (u.UserInfo.Length > 0 || u.Query.Length > 0 || u.Fragment.Length > 0 || u.Host.Length == 0) return SsoPortalTexts.AuthorityInvalid;
        return null;
    }

    /// <summary>All Dutch errors of the form; empty when it can be saved.</summary>
    public static List<string> Validate(SsoPortalOptions o)
    {
        var e = new List<string>();
        var authority = NormalizeAuthority(o.Authority);
        // Off may be saved half-filled; switching on needs everything.
        if (authority.Length > 0 || o.Enabled) { if (AuthorityError(authority) is { } a) e.Add(a); }
        if (o.Enabled && o.ClientId.Trim().Length == 0) e.Add(SsoPortalTexts.ClientIdMissing);
        if (o.ClientId.Length > MaxLength) e.Add(SsoPortalTexts.TooLong(SsoPortalTexts.ClientIdLabel, MaxLength));
        if (o.Scopes.Length > MaxLength || o.Scopes.Any(c => !(char.IsLetterOrDigit(c) || c is ' ' or ',' or ';' or '_' or '-' or '.' or ':' or '/')))
            e.Add(SsoPortalTexts.ScopesInvalid);
        foreach (var (label, value, required) in new[]
        {
            ("sleutel", o.ClaimKey, true), ("e-mail", o.ClaimEmail, true), ("naam", o.ClaimDisplayName, true),
            ("organisatie", o.ClaimOrganisation, false), ("afdeling", o.ClaimDepartment, false), ("gebruikersnaam", o.ClaimUsername, false),
            ("voornaam", o.ClaimGivenName, false)
        })
        {
            if (required && value.Trim().Length == 0) e.Add(SsoPortalTexts.ClaimMissing(label));
            if (value.Length > MaxLength || value.Any(char.IsControl)) e.Add(SsoPortalTexts.ClaimInvalid(label));
        }
        if (o.SessionHours is < 1 or > OidcSettings.MaxSessionHours) e.Add(SsoPortalTexts.HoursRange(SsoPortalTexts.SessionLabel));
        if (o.PrivilegedSessionHours is < 1 or > OidcSettings.MaxSessionHours) e.Add(SsoPortalTexts.HoursRange(SsoPortalTexts.PrivilegedLabel));
        if (o.IdleMinutes is < OidcSettings.MinIdleMinutes or > OidcSettings.MaxIdleMinutes) e.Add(SsoPortalTexts.IdleRange);
        if (o.SignInMode is not (ChoiceMode or AutomaticMode)) e.Add(SsoPortalTexts.ModeInvalid);
        return e;
    }

    /// <summary>
    /// Changes that make every linked user a new user at the next sign-in: another key claim, or another provider
    /// (the issuer is part of the identity).
    /// </summary>
    public static bool ChangesIdentity(SsoPortalOptions before, SsoPortalOptions after) =>
        !string.Equals(before.ClaimKey.Trim(), after.ClaimKey.Trim(), StringComparison.Ordinal)
        || !string.Equals(NormalizeAuthority(before.Authority), NormalizeAuthority(after.Authority), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Texts of the SSO tab and its connection test (one place).</summary>
public static class SsoPortalTexts
{
    public const string AuthorityMissing = "Vul het adres van de aanbieder in.";
    public const string AuthorityInvalid = "Het adres van de aanbieder is geen geldig webadres.";
    public const string AuthorityHttps = "Het adres van de aanbieder moet met https:// beginnen.";
    public const string ClientIdLabel = "client-ID";
    public const string ClientIdMissing = "Vul de client-ID in.";
    public static string TooLong(string label, int max) => $"De {label} mag hooguit {max} tekens hebben.";
    public const string ScopesInvalid = "De scopes mogen alleen letters, cijfers, spaties en de tekens , ; _ - . : / bevatten.";
    public static string ClaimMissing(string label) => $"Vul de claim voor {label} in.";
    public static string ClaimInvalid(string label) => $"De claim voor {label} is te lang of bevat stuurtekens.";
    public const string SessionLabel = "sessieduur";
    public const string PrivilegedLabel = "sessieduur voor rechten";
    public static string HoursRange(string label) => $"De {label} moet tussen 1 en {OidcSettings.MaxSessionHours} uur liggen.";
    public static string IdleRange => $"De inactiviteit voor rechten moet tussen {OidcSettings.MinIdleMinutes} en {OidcSettings.MaxIdleMinutes} minuten liggen.";
    public const string ModeInvalid = "Kies Keuzescherm of Automatisch.";
    public const string SecretMissing = "Er is nog geen clientgeheim ingevoerd. Zonder geheim kan SSO niet aan.";
    public const string SecretUnreadable = "Het opgeslagen clientgeheim is niet meer te ontsleutelen (bijvoorbeeld na het verlies van de sleutels in de map keys). Voer het opnieuw in; tot die tijd staat SSO uit. Lokaal inloggen werkt gewoon.";
    public const string SecretWipedAddress = "Het adres van de aanbieder is gewijzigd: het opgeslagen clientgeheim is gewist. Vul het clientgeheim voor het nieuwe adres in en test de verbinding opnieuw.";
    public const string NeedsTest = "SSO kan pas aan na een geslaagde verbindingstest met dit adres van de aanbieder. Klik eerst op Verbinding testen.";
    public static string IdentityChange(int linked) => Plural.Pick(linked,
        "Let op: 1 gebruiker is gekoppeld aan de huidige sleutelclaim en aanbieder. Na deze wijziging wordt die bij de volgende aanmelding een nieuwe gebruiker; de oude rol en afspraken horen bij de oude gebruiker.",
        $"Let op: {linked} gebruikers zijn gekoppeld aan de huidige sleutelclaim en aanbieder. Na deze wijziging wordt iedereen bij de volgende aanmelding een nieuwe gebruiker; oude rollen en afspraken horen bij de oude gebruikers.");

    public const string NoSecretToClear = "Er is geen opgeslagen clientgeheim om te wissen.";
    public const string NoChanges = "geen wijzigingen";

    // Connection test, one line per step
    public const string StepAddress = "a. Adres van de aanbieder";
    public const string StepReach = "b. Bereikbaar";
    public const string StepCertificate = "c. Certificaat vertrouwd";
    public const string StepDiscovery = "d. Discovery-document";
    public const string StepIssuer = "e. Uitgever klopt";
    public const string StepCodeFlow = "f. Code-flow beschikbaar";
    public const string StepEndSession = "g. Afmelden bij de aanbieder";
    public const string StepPostLogout = "h. Terugkeeradres na afmelden";
    public const string EndSessionOk = "De aanbieder ondersteunt afmelden (end_session_endpoint in het discovery-document).";
    public const string EndSessionOff = "De aanbieder ondersteunt afmelden, maar 'Ook afmelden bij de aanbieder' staat uit: Afmelden beëindigt alleen de sessie van de app.";
    public const string NoEndSession = "Let op: de aanbieder ondersteunt geen afmelden; gebruikers blijven bij de aanbieder aangemeld.";
    public static string PostLogoutKnown(string uri) => $"Het vaste terugkeeradres is {uri}. Registreer het bij de aanbieder (zoals het terugkeeradres voor aanmelden). Of de aanbieder het kent, kan deze test niet zien; dat blijkt bij het eerste afmelden.";
    public const string PostLogoutNotNeeded = "Niet nodig: Afmelden beëindigt alleen de sessie van de app.";
    public const string Ok = "In orde.";
    public const string NotRun = "Niet uitgevoerd (een eerdere stap mislukte).";
    public static string NotReachable(string reason) => $"Het discovery-document is niet op te halen: {reason}";
    public const string ReasonTimeout = "geen antwoord binnen de tijd.";
    public static string ReasonDns(string host) => $"de naam {host} is niet gevonden in DNS.";
    public static string ReasonConnect(string host) => $"geen verbinding met {host} op poort 443.";
    // Any other network error; its raw text goes to the log only (it can name hosts or addresses).
    public const string ReasonOther = "de verbinding mislukte. De oorzaak staat in het logboek van de server (Logboeken › Toepassing).";
    public const string LogNotReachable = "Het discovery-document van de aanbieder is niet op te halen: {Error}";
    public const string CertificateNotTrusted = "Het certificaat van de aanbieder wordt niet vertrouwd. Zet het root-certificaat van de CA in het archief van de computer.";
    public static string HttpStatus(int status) => $"De aanbieder antwoordde met HTTP {status} in plaats van het discovery-document.";
    public const string NotJson = "Het antwoord is geen geldig discovery-document (JSON).";
    public const string TooLarge = "Het antwoord is te groot voor een discovery-document.";
    public static string IssuerMismatch(string issuer) => $"De uitgever in het discovery-document is {issuer}; dat moet gelijk zijn aan het ingestelde adres van de aanbieder.";
    public static string MissingEndpoints(string names) => $"Ontbrekend in het discovery-document: {names}.";
    public const string NoCodeFlow = "De aanbieder biedt de code-flow (response type code) niet aan.";
    public const string NoPkce = "De aanbieder vermeldt PKCE niet in zijn discovery-document. Veel aanbieders, waaronder ADFS, ondersteunen het toch. PKCE blijft aan; zet het alleen uit als aanmelden daardoor mislukt.";
    public const string TestNothingSignedIn = "Er wordt niemand aangemeld; alleen het openbare discovery-document wordt opgehaald.";
}
