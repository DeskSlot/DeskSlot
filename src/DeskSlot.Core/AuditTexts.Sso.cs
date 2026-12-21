namespace DeskSlot.Core;

// The audit lines of SSO, users and access (SsoUsers, AccessSettings, SsoSettings).

public static partial class AuditKeys
{
    public const string SsoUserCreated = "sso.user-created";
    public const string SsoRefused = "sso.refused";
    /// <summary>A user with the role Desk or Admin signed in with SSO.</summary>
    public const string SsoPrivilegedSignIn = "sso.privileged-sign-in";
    public const string SsoFailed = "sso.failed";
    public const string SsoAuditLimit = "sso.audit-limit";
    public const string UserRoleChanged = "user.role-changed";
    public const string UserBlocked = "user.blocked";
    public const string UserUnblocked = "user.unblocked";
    public const string AccessOrganizationsChanged = "access.organizations-changed";
    public const string AccessSeparatorChanged = "access.separator-changed";
    public const string SsoSettingsChanged = "sso.settings-changed";
    public const string SsoSecretChanged = "sso.secret-changed";
    public const string SsoSecretCleared = "sso.secret-cleared";
    public const string SsoSecretUnreadable = "sso.secret-unreadable";
    public const string SsoIdentityChanged = "sso.identity-changed";
    public const string SsoTested = "sso.tested";
}

/// <summary>Field codes of the SSO settings; the labels are in <see cref="AuditTexts"/>.</summary>
public static class AuditSsoFields
{
    public const string FirstSave = "sso.first-save";
    public const string TurnedOffNoSecret = "sso.turned-off-no-secret";
    public const string SecretWipedAddress = "sso.secret-wiped-address";
    public const string TurnedOffAddress = "sso.turned-off-address";
    public const string Enabled = "sso.enabled";
    public const string Authority = "sso.authority";
    public const string ClientId = "sso.client-id";
    public const string Scopes = "sso.scopes";
    public const string Pkce = "sso.pkce";
    public const string ClaimKey = "sso.claim-key";
    public const string ClaimEmail = "sso.claim-email";
    public const string ClaimName = "sso.claim-name";
    public const string ClaimOrganisation = "sso.claim-organisation";
    public const string ClaimDepartment = "sso.claim-department";
    public const string ClaimUsername = "sso.claim-username";
    public const string ClaimGivenName = "sso.claim-given-name";
    public const string RequireEmail = "sso.require-email";
    public const string SessionHours = "sso.session-hours";
    public const string PrivilegedHours = "sso.privileged-hours";
    public const string IdleMinutes = "sso.idle-minutes";
    public const string SignInMode = "sso.sign-in-mode";
    public const string ProviderSignOut = "sso.provider-sign-out";
}

public static partial class AuditEvents
{
    public static AuditEvent SsoUserCreated(string userId) => AuditEvent.Of(AuditKeys.SsoUserCreated, ("user", userId));
    public static AuditEvent SsoRefusedNoKey(string claim) => AuditEvent.Of(AuditKeys.SsoRefused, ("reason", "no-key"), ("claim", claim));
    public static AuditEvent SsoRefusedNoEmail(string claim) => AuditEvent.Of(AuditKeys.SsoRefused, ("reason", "no-email"), ("claim", claim));
    /// <summary>Empty organisation: the user has none while there is a list.</summary>
    public static AuditEvent SsoRefusedOrganization(string organization) => AuditEvent.Of(AuditKeys.SsoRefused, ("reason", "organization"), ("organization", organization));
    public static AuditEvent SsoRefusedBlocked(string userId) => AuditEvent.Of(AuditKeys.SsoRefused, ("reason", "blocked"), ("user", userId));
    /// <summary>
    /// A sign-in of a user with rights (Desk or Admin): the role, the internal id and whether the rights
    /// count now (false: outside the IP restriction for admin). No address, claims or token.
    /// </summary>
    public static AuditEvent SsoPrivilegedSignIn(string userId, string role, bool rightsActive) =>
        AuditEvent.Of(AuditKeys.SsoPrivilegedSignIn, ("user", userId), ("role", role), ("rights", rightsActive));
    public static AuditEvent SsoFailed() => AuditEvent.Of(AuditKeys.SsoFailed);
    public static AuditEvent SsoAuditLimit(int perMinute) => AuditEvent.Of(AuditKeys.SsoAuditLimit, ("perMinute", perMinute));
    public static AuditEvent SsoAuditSummary(int count) => AuditEvent.Of(AuditKeys.SsoAuditLimit, ("suppressed", count));
    public static AuditEvent UserRoleChanged(string userId, string oldRole, string newRole) =>
        AuditEvent.Of(AuditKeys.UserRoleChanged, ("user", userId), ("old", oldRole), ("new", newRole));
    public static AuditEvent UserBlocked(string userId, bool blocked) => AuditEvent.Of(blocked ? AuditKeys.UserBlocked : AuditKeys.UserUnblocked, ("user", userId));
    public static AuditEvent AccessOrganizationsChanged(IEnumerable<string> before, IEnumerable<string> after) =>
        AuditEvent.Of(AuditKeys.AccessOrganizationsChanged, ("old", before.ToList()), ("new", after.ToList()));
    public static AuditEvent AccessSeparatorChanged(string before, string after) => AuditEvent.Of(AuditKeys.AccessSeparatorChanged, ("old", before), ("new", after));
    public static AuditEvent SsoSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.SsoSettingsChanged, ("changes", changes.Node));
    public static AuditEvent SsoSecretChanged() => AuditEvent.Of(AuditKeys.SsoSecretChanged);
    public static AuditEvent SsoSecretCleared() => AuditEvent.Of(AuditKeys.SsoSecretCleared);
    public static AuditEvent SsoSecretUnreadable() => AuditEvent.Of(AuditKeys.SsoSecretUnreadable);
    public static AuditEvent SsoIdentityChanged(int linked) => AuditEvent.Of(AuditKeys.SsoIdentityChanged, ("linked", linked));
    public static AuditEvent SsoTestOk(string authority) => AuditEvent.Of(AuditKeys.SsoTested, ("ok", true), ("authority", authority));
    /// <summary><paramref name="text"/>: the sentence of the failed step, made by the connection test (kept as it is shown).</summary>
    public static AuditEvent SsoTestFailed(string step, string text) => AuditEvent.Of(AuditKeys.SsoTested, ("ok", false), ("step", step), ("text", text));
}

public static partial class AuditTexts
{
    public const string SsoUserCreatedText = "gebruiker aangemaakt via SSO";
    public const string SsoRefusedText = "aanmelding met SSO geweigerd";
    public const string SsoPrivilegedSignInText = "aangemeld met SSO met rechten";
    public const string SsoPrivilegedActive = "als {0}; rechten actief";
    public const string SsoPrivilegedOutside = "als {0}; geen rechten (buiten de IP-beperking voor beheer)";
    public const string SsoFailedText = "aanmelding met SSO mislukt";
    public const string SsoFailedDetails = "fout van de aanbieder of bij de controle van het antwoord";
    public const string SsoAuditLimitText = "limiet auditregels SSO bereikt";
    public const string User = "gebruiker {0}";
    public const string RefusedNoKey = "de sleutelclaim {0} ontbreekt of is leeg";
    public const string RefusedNoEmail = "de e-mailclaim {0} ontbreekt of is leeg";
    public const string RefusedNoOrganization = "geen organisatie, en er is een lijst met toegestane organisaties";
    public const string RefusedOrganization = "organisatie {0} staat niet in de lijst";
    public const string RefusedBlocked = "gebruiker {0} is geblokkeerd";
    public const string SsoLimitDetails = "meer dan {0} per minuut; de rest van deze minuut niet apart vastgelegd";
    public const string SsoSuppressedOne = "1 mislukte of geweigerde aanmelding met SSO niet apart vastgelegd";
    public const string SsoSuppressed = "{0} mislukte of geweigerde aanmeldingen met SSO niet apart vastgelegd";
    public const string UserRoleChangedText = "rol van gebruiker gewijzigd";
    public const string UserRoleChangedDetails = "gebruiker {0}: {1} → {2}";
    public const string UserBlockedText = "gebruiker geblokkeerd";
    public const string UserUnblockedText = "gebruiker gedeblokkeerd";
    public const string OrganizationsChangedText = "toegestane organisaties gewijzigd";
    public const string Everyone = "(iedereen)";
    public const string SeparatorChangedText = "scheidingsteken van afdelingen gewijzigd";
    public const string SeparatorDetails = "\"{0}\" → \"{1}\"";
    public const string SsoChangedText = "instellingen SSO gewijzigd";
    public const string SsoSecretChangedText = "clientgeheim SSO gewijzigd";
    public const string SsoSecretClearedText = "clientgeheim SSO gewist";
    public const string SsoSecretUnreadableText = "clientgeheim SSO onleesbaar";
    public const string SsoSecretUnreadableDetails = "het opgeslagen geheim kan niet worden ontsleuteld; SSO staat uit tot het opnieuw is ingevoerd";
    public const string SsoIdentityChangedText = "sleutelclaim of aanbieder SSO gewijzigd met gekoppelde gebruikers";
    public const string SsoIdentityChangedDetails = "{0} gekoppelde gebruikers; bevestigd";
    public const string SsoTestedText = "verbinding SSO getest";
    public const string SsoTestOk = "gelukt voor {0}";
    public const string SsoTestFailed = "mislukt bij {0}: {1}";
    public const string SsoFirstSave = "eerste keer opgeslagen in het beheerportaal (beginwaarden uit de configuratie)";
    public const string SsoTurnedOffNoSecret = "aan/uit: aan → uit (geen clientgeheim meer)";
    public const string SsoSecretWipedAddress = "clientgeheim gewist (ander adres)";
    public const string SsoTurnedOffAddress = "aan/uit: aan → uit (ander adres)";
    public const string On = "aan";
    public const string Off = "uit";
    public const string Empty = "(leeg)";

    private static string OnOff(bool b) => b ? On : Off;

    /// <summary>The label of a step of the SSO connection test from its letter.</summary>
    private static string SsoStep(string letter) => new[]
    {
        SsoPortalTexts.StepAddress, SsoPortalTexts.StepReach, SsoPortalTexts.StepCertificate, SsoPortalTexts.StepDiscovery,
        SsoPortalTexts.StepIssuer, SsoPortalTexts.StepCodeFlow, SsoPortalTexts.StepEndSession, SsoPortalTexts.StepPostLogout
    }.FirstOrDefault(s => s.StartsWith(letter + ".", StringComparison.Ordinal)) ?? letter;

    private static void SsoField(string code, string label, bool onOff = false) => Field(code, o =>
    {
        string V(System.Text.Json.Nodes.JsonNode? n) { var s = onOff ? OnOff(Bool(n)) : Plain(n); return s.Length == 0 ? Empty : s; }
        return $"{label}: {V(o["o"])} → {V(o["n"])}";
    });

    private static void AreaSso(Dictionary<string, Kind> d)
    {
        d[AuditKeys.SsoUserCreated] = K(SsoUserCreatedText, p => F(User, p.S("user")));
        d[AuditKeys.SsoRefused] = K(SsoRefusedText, p => p.S("reason") switch
        {
            "no-key" => F(RefusedNoKey, p.S("claim")),
            "no-email" => F(RefusedNoEmail, p.S("claim")),
            "organization" => p.S("organization").Length == 0 ? RefusedNoOrganization : F(RefusedOrganization, p.S("organization")),
            "blocked" => F(RefusedBlocked, p.S("user")),
            var x => throw new AuditParamException("reason=" + x)
        });
        d[AuditKeys.SsoPrivilegedSignIn] = K(SsoPrivilegedSignInText, p =>
            F(p.B("rights") ? SsoPrivilegedActive : SsoPrivilegedOutside, RoleTexts.Name(p.S("role"))));
        d[AuditKeys.SsoFailed] = K(SsoFailedText, SsoFailedDetails);
        d[AuditKeys.SsoAuditLimit] = K(SsoAuditLimitText, p => p.Has("suppressed")
            ? F(Plural.Pick(p.I("suppressed"), SsoSuppressedOne, SsoSuppressed), p.I("suppressed"))
            : F(SsoLimitDetails, p.I("perMinute")));
        d[AuditKeys.UserRoleChanged] = K(UserRoleChangedText, p => F(UserRoleChangedDetails, p.S("user"), RoleTexts.Name(p.S("old")), RoleTexts.Name(p.S("new"))));
        d[AuditKeys.UserBlocked] = K(UserBlockedText, p => F(User, p.S("user")));
        d[AuditKeys.UserUnblocked] = K(UserUnblockedText, p => F(User, p.S("user")));
        d[AuditKeys.AccessOrganizationsChanged] = K(OrganizationsChangedText, p =>
        {
            static string L(IReadOnlyList<string> x) => x.Count > 0 ? string.Join(", ", x) : Everyone;
            return $"{L(p.List("old"))} → {L(p.List("new"))}";
        });
        d[AuditKeys.AccessSeparatorChanged] = K(SeparatorChangedText, p => F(SeparatorDetails, p.S("old"), p.S("new")));
        d[AuditKeys.SsoSettingsChanged] = K(SsoChangedText, p => Changes(p.Array("changes")));
        d[AuditKeys.SsoSecretChanged] = K(SsoSecretChangedText);
        d[AuditKeys.SsoSecretCleared] = K(SsoSecretClearedText);
        d[AuditKeys.SsoSecretUnreadable] = K(SsoSecretUnreadableText, SsoSecretUnreadableDetails);
        d[AuditKeys.SsoIdentityChanged] = K(SsoIdentityChangedText, p => F(SsoIdentityChangedDetails, p.I("linked")));
        d[AuditKeys.SsoTested] = K(SsoTestedText, p => p.B("ok") ? F(SsoTestOk, p.S("authority")) : F(SsoTestFailed, SsoStep(p.S("step")), p.S("text")));

        Field(AuditSsoFields.FirstSave, _ => SsoFirstSave);
        Field(AuditSsoFields.TurnedOffNoSecret, _ => SsoTurnedOffNoSecret);
        Field(AuditSsoFields.SecretWipedAddress, _ => SsoSecretWipedAddress);
        Field(AuditSsoFields.TurnedOffAddress, _ => SsoTurnedOffAddress);
        SsoField(AuditSsoFields.Enabled, "aan/uit", onOff: true);
        SsoField(AuditSsoFields.Authority, "adres van de aanbieder");
        SsoField(AuditSsoFields.ClientId, "client-ID");
        SsoField(AuditSsoFields.Scopes, "scopes");
        SsoField(AuditSsoFields.Pkce, "PKCE", onOff: true);
        SsoField(AuditSsoFields.ClaimKey, "claim sleutel");
        SsoField(AuditSsoFields.ClaimEmail, "claim e-mail");
        SsoField(AuditSsoFields.ClaimName, "claim naam");
        SsoField(AuditSsoFields.ClaimOrganisation, "claim organisatie");
        SsoField(AuditSsoFields.ClaimDepartment, "claim afdeling");
        SsoField(AuditSsoFields.ClaimUsername, "claim gebruikersnaam");
        SsoField(AuditSsoFields.ClaimGivenName, "claim voornaam");
        SsoField(AuditSsoFields.RequireEmail, "e-mail verplicht", onOff: true);
        SsoField(AuditSsoFields.SessionHours, "sessieduur (uur)");
        SsoField(AuditSsoFields.PrivilegedHours, "sessieduur rechten (uur)");
        SsoField(AuditSsoFields.IdleMinutes, "inactiviteit rechten (min.)");
        SsoField(AuditSsoFields.SignInMode, "aanmelden");
        SsoField(AuditSsoFields.ProviderSignOut, "afmelden bij de aanbieder", onOff: true);
    }
}
