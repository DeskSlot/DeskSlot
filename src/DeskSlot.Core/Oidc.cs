namespace DeskSlot.Core;

/// <summary>
/// Which claim of the identity provider fills which role (Oidc:Claims:*). This is the only place with claim names for
/// the user; the rest of the code reads them through this class. The defaults are generic OpenID Connect; an
/// organisation sets its own names in the configuration (for example a stable directory id as key).
/// </summary>
public sealed class OidcClaimMap
{
    public const string DefaultKey = "sub";
    public const string DefaultEmail = "email";
    public const string DefaultDisplayName = "name";

    public string Key { get; init; } = DefaultKey;
    public string Email { get; init; } = DefaultEmail;
    public string DisplayName { get; init; } = DefaultDisplayName;
    /// <summary>Optional: empty means the provider sends no organisation, and the app works without it.</summary>
    public string Organisation { get; init; } = "";
    /// <summary>Optional, readable user name for admin screens only; never used to recognise a user.</summary>
    public string Username { get; init; } = "";
    /// <summary>Optional department; stored as received (no splitting).</summary>
    public string Department { get; init; } = "";
    /// <summary>Optional first name, only for {aanhef} in the mails; empty = not used.</summary>
    public string GivenName { get; init; } = "";

    /// <summary>An empty or blank value means "not set": the default applies (for the organisation: none).</summary>
    public static OidcClaimMap From(Func<string, string?> read) => new()
    {
        Key = Value(read("Key")) ?? DefaultKey,
        Email = Value(read("Email")) ?? DefaultEmail,
        DisplayName = Value(read("DisplayName")) ?? DefaultDisplayName,
        Organisation = Value(read("Organisation")) ?? "",
        Username = Value(read("Username")) ?? "",
        Department = Value(read("Department")) ?? "",
        GivenName = Value(read("GivenName")) ?? ""
    };

    private static string? Value(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>For every role: the configured claim and the values found in the received claims (in their order).</summary>
    public IReadOnlyList<OidcClaimRole> Resolve(IEnumerable<(string Type, string Value)> claims)
    {
        var list = claims.ToList();
        OidcClaimRole Role(OidcRole role, string type) => new(role, type == "" ? null : type,
            type == "" ? Array.Empty<string>() : list.Where(c => c.Type == type).Select(c => c.Value).ToArray());
        return new[]
        {
            Role(OidcRole.Key, Key), Role(OidcRole.Email, Email), Role(OidcRole.DisplayName, DisplayName), Role(OidcRole.Organisation, Organisation),
            Role(OidcRole.Username, Username), Role(OidcRole.Department, Department), Role(OidcRole.GivenName, GivenName)
        };
    }

    /// <summary>
    /// What the app keeps of a sign-in: the key (opaque text, never converted or decoded) and the few details it needs.
    /// Null when the key claim is missing or empty. Other claims (SID, UPN, ...) are never read here.
    /// </summary>
    public SsoProfile? Profile(IEnumerable<(string Type, string Value)> claims)
    {
        var list = claims.ToList();
        string? First(string type) => type == "" ? null
            : list.Where(c => c.Type == type).Select(c => c.Value.Trim()).FirstOrDefault(v => v != "");
        var key = list.Where(c => c.Type == Key).Select(c => c.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        if (key is null) return null;
        return new SsoProfile(key, First(DisplayName) ?? "", First(Email) ?? "", First(Organisation) ?? "", First(Department) ?? "", First(Username), First(GivenName) ?? "");
    }
}

/// <summary>Username is null when no claim is configured or none was sent; the other details are empty then.</summary>
public sealed record SsoProfile(string Key, string DisplayName, string Email, string Organisation, string Department, string? Username,
    string GivenName = "");

public enum OidcRole { Key, Email, DisplayName, Organisation, Username, Department, GivenName }

/// <summary>ClaimType null: no claim configured for this role (only possible for the optional roles).</summary>
public sealed record OidcClaimRole(OidcRole Role, string? ClaimType, IReadOnlyList<string> Values);

/// <summary>Standard claim names of the id_token itself (OpenID Connect Core 1.0), shown on the development page.</summary>
public static class OidcProtocolClaims
{
    public const string Issuer = "iss";
    public const string Audience = "aud";
    public const string Expires = "exp";
}

/// <summary>
/// Settings for signing in with OpenID Connect (Oidc:*), read from the .NET configuration. In this step only for the
/// development page: in Development they come from dotnet user-secrets. The client secret is never shown or logged;
/// ToString leaves it out on purpose.
/// </summary>
public sealed class OidcSettings
{
    public const string Section = "Oidc";
    public static readonly string[] DefaultScopes = { "openid", "profile", "email" };

    public string Authority { get; private init; } = "";
    public string ClientId { get; private init; } = "";
    public string ClientSecret { get; private init; } = "";
    public IReadOnlyList<string> Scopes { get; private init; } = DefaultScopes;
    /// <summary>PKCE is on by default; switch it off (Oidc:UsePkce=false) only for a provider that refuses it.</summary>
    public bool UsePkce { get; private init; } = true;
    public OidcClaimMap Claims { get; private init; } = new();
    /// <summary>Oidc:SignInMode: a choice screen (default) or straight to SSO for a page without a session.</summary>
    public SignInMode SignInMode { get; private init; } = SignInMode.Choice;
    /// <summary>Oidc:SessionHours: maximum length of a session of the app after signing in with SSO (1 to 24).</summary>
    public int SessionHours { get; private init; } = DefaultSessionHours;
    public const int DefaultSessionHours = 8;
    public const int MaxSessionHours = 24;
    /// <summary>
    /// Oidc:PrivilegedSessionHours: how long after signing in a role with rights (desk, admin) counts (1 to 24, default
    /// 8). Never longer than SessionHours; after it the user is an ordinary user again until the next sign-in.
    /// </summary>
    public int PrivilegedSessionHours { get; private init; } = DefaultSessionHours;
    public int EffectivePrivilegedHours => Math.Min(PrivilegedSessionHours, SessionHours);
    /// <summary>Oidc:RequireEmail (default true): without an e-mail address nobody is signed in.</summary>
    public bool RequireEmail { get; private init; } = true;
    /// <summary>
    /// Oidc:IdleMinutes: a role with rights (desk, admin) ends after this many minutes without a request, like a
    /// local admin session (SessionLimit.Idle, 30). 5 to 240; the ordinary session of a user is not affected.
    /// </summary>
    public int IdleMinutes { get; private init; } = (int)SessionLimit.Idle.TotalMinutes;
    public const int MinIdleMinutes = 5;
    public const int MaxIdleMinutes = 240;
    /// <summary>
    /// Oidc:ProviderSignOut (default true): signing out also ends the session at the provider (RP-initiated logout),
    /// when the provider advertises an end_session_endpoint. Off: only the session of the app ends.
    /// </summary>
    public bool ProviderSignOut { get; private init; } = true;

    /// <summary>Names (never values) of the required settings that are missing.</summary>
    public IReadOnlyList<string> Missing { get; private init; } = Array.Empty<string>();
    public bool IsComplete => Missing.Count == 0;

    /// <summary>read gets the key below Oidc, for example "Authority" or "Claims:Key".</summary>
    public static OidcSettings From(Func<string, string?> read)
    {
        string Get(string key) => (read(key) ?? "").Trim();
        var authority = Get("Authority");
        var clientId = Get("ClientId");
        // A secret of only spaces counts as none (also in the state shown on the SSO tab).
        var secret = read("ClientSecret") is { } given && !string.IsNullOrWhiteSpace(given) ? given : "";
        var missing = new List<string>();
        if (authority == "") missing.Add($"{Section}:Authority");
        if (clientId == "") missing.Add($"{Section}:ClientId");
        if (string.IsNullOrWhiteSpace(secret)) missing.Add($"{Section}:ClientSecret");
        return new OidcSettings
        {
            Authority = authority,
            ClientId = clientId,
            ClientSecret = secret,
            Scopes = ParseScopes(read("Scopes")),
            UsePkce = !bool.TryParse(Get("UsePkce"), out var pkce) || pkce,
            Claims = OidcClaimMap.From(k => read("Claims:" + k)),
            SignInMode = ParseSignInMode(read("SignInMode")),
            SessionHours = int.TryParse(Get("SessionHours"), out var hours) && hours is >= 1 and <= MaxSessionHours ? hours : DefaultSessionHours,
            PrivilegedSessionHours = int.TryParse(Get("PrivilegedSessionHours"), out var p) && p is >= 1 and <= MaxSessionHours ? p : DefaultSessionHours,
            RequireEmail = !bool.TryParse(Get("RequireEmail"), out var requireEmail) || requireEmail,
            IdleMinutes = int.TryParse(Get("IdleMinutes"), out var idle) && idle is >= MinIdleMinutes and <= MaxIdleMinutes ? idle : (int)SessionLimit.Idle.TotalMinutes,
            ProviderSignOut = !bool.TryParse(Get("ProviderSignOut"), out var providerSignOut) || providerSignOut,
            Missing = missing
        };
    }

    /// <summary>"Keuzescherm" (or "Choice") and "Automatisch" (or "Automatic"), case-insensitive; anything else: the choice screen.</summary>
    public static SignInMode ParseSignInMode(string? text) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "automatisch" or "automatic" => SignInMode.Automatic,
        _ => SignInMode.Choice
    };

    /// <summary>Scopes separated by spaces or commas; openid is always included (without it there is no id_token).</summary>
    public static IReadOnlyList<string> ParseScopes(string? text)
    {
        var scopes = (text ?? "").Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal).ToList();
        if (scopes.Count == 0) return DefaultScopes;
        if (!scopes.Contains("openid")) scopes.Insert(0, "openid");
        return scopes;
    }

    public override string ToString() => $"{Section}: Authority={(Authority == "" ? "-" : "ingesteld")}, ClientId={(ClientId == "" ? "-" : "ingesteld")}, ClientSecret={(ClientSecret == "" ? "-" : "ingesteld")}";
}

/// <summary>
/// The state of the sign-in with SSO: On, or off for a reason. Off never touches the local login or the rest of
/// the app. Incomplete: a required setting is missing; Off: switched off in admin; SecretUnreadable: the stored client
/// secret can no longer be decrypted (enter it again); Invalid: the settings could not be used (see the message).
/// </summary>
public enum OidcState { On, Incomplete, Off, SecretUnreadable, Invalid }

public enum SignInMode { Choice, Automatic }

/// <summary>Rules of the sign-in with SSO that need no web code.</summary>
public static class OidcRules
{
    /// <summary>Settings from the configuration (the initial values while the admin portal is empty): On when complete.</summary>
    public static OidcState Decide(OidcSettings settings) => settings.IsComplete ? OidcState.On : OidcState.Incomplete;

    public const int MaxReturnUrlLength = 512;

    /// <summary>
    /// Only a path on this site may be the address after signing in (no open redirect): it starts with one "/", not
    /// "//" or "/\" (browsers treat both as another host), and contains no control characters or backslashes.
    /// </summary>
    public static bool IsLocalReturnUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url.Length <= MaxReturnUrlLength && url[0] == '/'
        && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'))
        && !url.Any(ch => char.IsControl(ch) || ch == '\\');
}

/// <summary>How signing out ended; kept in the cookie sp_signedout, so the choice screen can say it.</summary>
public enum SignOutOutcome { App, Provider, Unsupported, Unavailable }

/// <summary>
/// Signing out at the provider (OpenID Connect RP-Initiated Logout 1.0). Generic: only the
/// end_session_endpoint from the discovery document, never an address of a known provider. The address to come back
/// to is fixed (the start page of the app) and never comes from a parameter of a request.
/// </summary>
public static class OidcSignOut
{
    /// <summary>
    /// A larger id_token is not kept in the session cookie (the cookie and all headers stay far below the limits of
    /// IIS, 16 KB, and Kestrel, 32 KB); signing out then goes without id_token_hint.
    /// </summary>
    public const int MaxIdTokenLength = 4096;
    /// <summary>How long signing out waits for the discovery document of the provider; then only the app signs out.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static bool MayKeep(string? idToken) => idToken is { Length: > 0 and <= MaxIdTokenLength };

    /// <summary>Only an absolute https address without fragment counts as an end_session_endpoint.</summary>
    public static bool IsEndpoint(string? endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Length > 0 && u.Fragment.Length == 0;

    /// <summary>The address to send the browser to, or null when the endpoint is not usable.</summary>
    public static string? EndSessionUrl(string? endpoint, string clientId, string postLogoutRedirectUri, string? idToken)
    {
        if (!IsEndpoint(endpoint)) return null;
        var query = new List<string>();
        if (MayKeep(idToken)) query.Add("id_token_hint=" + Uri.EscapeDataString(idToken!));
        query.Add("client_id=" + Uri.EscapeDataString(clientId));
        query.Add("post_logout_redirect_uri=" + Uri.EscapeDataString(postLogoutRedirectUri));
        return endpoint + (endpoint!.Contains('?') ? "&" : "?") + string.Join("&", query);
    }

    public static string CookieValue(SignOutOutcome outcome) => outcome switch
    {
        SignOutOutcome.Provider => "provider",
        SignOutOutcome.Unsupported => "unsupported",
        SignOutOutcome.Unavailable => "unavailable",
        _ => "app"
    };
}

/// <summary>All texts of the sign-in with OpenID Connect and the development page, in one place.</summary>
public static class OidcTexts
{
    public static string LogIncomplete(IEnumerable<string> missing) =>
        $"Aanmelden met SSO (OpenID Connect) staat uit: deze instellingen ontbreken: {string.Join(", ", missing)}.";
    public const string LogOn = "Aanmelden met SSO (OpenID Connect) staat aan.";
    public const string LogOnFromConfiguration = "Aanmelden met SSO (OpenID Connect) staat aan, met de beginwaarden uit de configuratie (het beheerportaal is nog leeg).";
    public const string LogOff = "Aanmelden met SSO (OpenID Connect) staat uit (beheerportaal, tab SSO).";
    public const string LogSecretUnreadable = "Aanmelden met SSO staat uit: het opgeslagen clientgeheim is niet meer te ontsleutelen. Voer het opnieuw in op de pagina SSO, tabblad Verbinding.";
    public static string LogInvalid(string problem) => $"Aanmelden met SSO staat uit: de instellingen zijn niet bruikbaar ({problem}).";
    public const string LogConfigurationIgnored = "De Oidc-instellingen uit de configuratie worden genegeerd: het beheerportaal (pagina SSO) is leidend.";

    public const string OffTitle = "Aanmelden met SSO staat uit";
    /// <summary>The limit of the sign-in route.</summary>
    public const string TooManyTitle = "Te veel aanmeldingen";
    public const string TooMany = "Er worden op dit moment te veel aanmeldingen tegelijk gestart. Wacht een minuut en probeer het dan opnieuw.";
    public const string OffNotConfigured = "Aanmelden met SSO is (nog) niet ingesteld of staat uit. Een beheerder stelt het in op de pagina SSO in het beheer.";

    public const string HttpsOnlyTitle = "Alleen via https";
    public const string HttpsOnly = "Aanmelden met SSO werkt alleen via https (in ontwikkeling: https://localhost:5443), omdat de cookie van deze aanmelding alleen over https gaat.";

    public const string BadReturnUrlTitle = "Ongeldig terugkeeradres";
    public const string BadReturnUrl = "Na het aanmelden kan de app alleen terugkeren naar een pagina van deze site (een adres dat met één / begint).";

    public const string FailedTitle = "Aanmelden met SSO is mislukt";
    /// <summary>The page after a failed sign-in: a fixed sentence, never the text of the provider or
    /// the token check; that goes to the log with the same moment, so the admin can find the line.</summary>
    public const string Failed = "Het aanmelden is niet gelukt. Probeer het opnieuw. Lukt het weer niet, sluit dan alle vensters van de browser en probeer het daarna nog een keer. Blijft het misgaan, neem dan contact op met de Servicedesk.";
    public static string FailedMoment(string moment) => $"Tijdstip: {moment}. Noem dit tijdstip als je contact opneemt; de beheerder vindt de oorzaak dan in het logboek van de server.";
    public static string LogFailed(string moment, string type, string reason) =>
        $"Aanmelden met SSO is mislukt om {moment} ({type}): {reason}. Weigert de aanbieder PKCE, zet dan PKCE gebruiken uit op de pagina SSO, tabblad Verbinding.";
    public const string FailedUnknown = "onbekend";

    public const string PageTitle = "Ontvangen claims (ontwikkelpagina)";
    public const string PageIntro = "Alleen in de omgeving Development. Een aanmelding met SSO geeft alleen een gewone gebruikerssessie, nooit beheer of balie. De app bewaart alleen de toegewezen gegevens (sleutel, naam, e-mail, organisatie, afdeling, gebruikersnaam), logt geen claimwaarden en toont geen tokens.";
    public const string TokenHeading = "Uit het id_token";
    public const string IssuerLabel = "Uitgever (iss)";
    public const string AudienceLabel = "Bestemd voor (aud)";
    public const string ExpiresLabel = "Verloopt (exp)";
    public static string ExpiresValue(string raw, string utc) => $"{raw} ({utc} UTC)";
    public const string RolesHeading = "Toewijzing van de claims";
    public const string RoleColumn = "Rol";
    public const string ClaimColumn = "Claim";
    public const string ValueColumn = "Gevonden waarde";
    public const string NotFound = "niet gevonden";
    public const string NotConfigured = "niet ingesteld (optioneel)";
    public const string Empty = "(leeg)";
    public static string MoreValues(int count) => $"Let op: deze claim komt {count} keer voor.";
    public const string SubWarning = "Let op: de claim sub is bij sommige aanbieders (zoals ADFS) per applicatie anders (pairwise). Kies hem alleen als gebruikerssleutel als hij bij deze aanbieder voor alle applicaties gelijk en vast is.";
    public const string KeyIsSub = "De gebruikerssleutel staat nu op sub (de standaardwaarde).";
    public const string AllHeading = "Alle ontvangen claims (ruw)";
    public const string TypeColumn = "Type";
    public const string RawValueColumn = "Waarde";
    public const string NotPresent = "niet aanwezig";

    public static string RoleName(OidcRole role) => role switch
    {
        OidcRole.Key => "Gebruikerssleutel",
        OidcRole.Email => "E-mailadres",
        OidcRole.DisplayName => "Naam",
        OidcRole.Organisation => "Organisatie",
        OidcRole.Username => "Gebruikersnaam (alleen weergave)",
        OidcRole.GivenName => "Voornaam (aanhef)",
        _ => "Afdeling"
    };

    // Signing in as a user of the app
    public const string RefusedTitle = "Aanmelden is niet gelukt";
    public const string RefusedNoKey = "De aanbieder stuurde niet het gegeven waaraan de app je herkent. Je bent niet aangemeld. Neem contact op met de Servicedesk.";
    public const string RefusedNoEmail = "Aanmelden is niet gelukt: er is geen e-mailadres bekend voor je account. Neem contact op met de Servicedesk.";
    public const string RefusedOrganization = "Je organisatie heeft op dit moment geen toegang tot deze dienst. Neem contact op met de Servicedesk.";
    public const string RefusedBlocked = "Je account heeft op dit moment geen toegang tot deze dienst. Neem contact op met de Servicedesk.";
    public const string RefusedDevHint = "Ontwikkelomgeving: controleer de claimtoewijzing (Oidc:Claims:…) met de ontwikkelpagina /dev/claims.";
    public const string LogIdTokenTooLarge = "Het id_token van een aanmelding is groter dan de grens voor de sessiecookie en is niet bewaard; afmelden bij de aanbieder gebeurt dan zonder id_token_hint (de aanbieder stuurt de gebruiker daarna mogelijk niet terug naar de app).";
    public const string LogProviderUnavailable = "Afmelden bij de aanbieder is niet gelukt: het discovery-document was niet op tijd op te halen. Alleen de sessie van de app is beëindigd.";
}
