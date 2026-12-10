using System.Text.Json.Nodes;

namespace DeskSlot.Core;

// The audit lines of local login and admin sessions (LocalAccounts, LocalAuth).

public static partial class AuditKeys
{
    public const string LoginSucceeded = "login.succeeded";
    public const string LoginFailed = "login.failed";
    public const string LoginRefused = "login.refused";
    public const string LoginLocked = "login.locked";
    public const string LoginRateLimited = "login.rate-limited";
    public const string LoginAuditLimit = "login.audit-limit";
    public const string LoginAuditSummary = "login.audit-summary";
    public const string SessionEnded = "session.ended";
    public const string PasswordChanged = "password.changed";
    public const string AccountRoleChanged = "account.role-changed";
    public const string AccountCreatedOrReset = "account.created-or-reset";
}

/// <summary>The reasons and limits as codes in the parameters (never the Dutch sentence).</summary>
public static class AuditLoginCodes
{
    public const string OutsideRanges = "outside-ranges";
    public const string LocalLoginOff = "local-login-off";
    public const string TooOld = "too-old";
    public const string NoLoginTime = "no-login-time";
    public const string NoStamp = "no-stamp";
    public const string AccountChanged = "account-changed";
    public const string PerAddress = "address";
    public const string Total = "total";
    public const string PerAccount = "account";
    public const string PerAccountAndAddress = "account-address";
}

public static partial class AuditEvents
{
    public static AuditEvent LoginSucceeded() => AuditEvent.Of(AuditKeys.LoginSucceeded);
    public static AuditEvent LoginFailed(int attempt, int max) => AuditEvent.Of(AuditKeys.LoginFailed, ("attempt", attempt), ("max", max));
    /// <summary>No active account with this name (the same line as before: no attempt number).</summary>
    public static AuditEvent LoginFailedUnknownUser() => AuditEvent.Of(AuditKeys.LoginFailed);
    /// <summary>Refused before the password check: "IpNotAllowed" (with the address) or local login off.</summary>
    public static AuditEvent LoginRefused(string reasonCode, string? address) => AuditEvent.Of(AuditKeys.LoginRefused, LoginReason(reasonCode, address));
    public static AuditEvent LoginLocked(double minutes) => AuditEvent.Of(AuditKeys.LoginLocked, ("minutes", minutes));
    /// <summary>A request limit; <paramref name="address"/> null when the address is unknown.</summary>
    public static AuditEvent LoginRateLimited(string scope, string? address, int perMinute) =>
        AuditEvent.Of(AuditKeys.LoginRateLimited, ("limit", scope), ("address", address), ("perMinute", perMinute));
    public static AuditEvent LoginAuditLimit(int perMinute) => AuditEvent.Of(AuditKeys.LoginAuditLimit, ("perMinute", perMinute));
    public static AuditEvent LoginAuditSummary(int count) => AuditEvent.Of(AuditKeys.LoginAuditSummary, ("count", count));
    public static AuditEvent SessionTooOld(int hours) => AuditEvent.Of(AuditKeys.SessionEnded, ("reason", AuditLoginCodes.TooOld), ("hours", hours));
    public static AuditEvent SessionEnded(string reasonCode) => AuditEvent.Of(AuditKeys.SessionEnded, ("reason", reasonCode));
    public static AuditEvent SessionRefused(string reasonCode, string? address) => AuditEvent.Of(AuditKeys.SessionEnded, LoginReason(reasonCode, address));
    public static AuditEvent PasswordChanged() => AuditEvent.Of(AuditKeys.PasswordChanged);
    public static AuditEvent AccountRoleChanged(string user, string oldRole, string newRole) =>
        AuditEvent.Of(AuditKeys.AccountRoleChanged, ("user", user), ("old", oldRole), ("new", newRole));
    public static AuditEvent AccountCreatedOrReset(string user) => AuditEvent.Of(AuditKeys.AccountCreatedOrReset, ("user", user));

    private static (string, object?)[] LoginReason(string reasonCode, string? address) => reasonCode == "IpNotAllowed"
        ? new (string, object?)[] { ("reason", AuditLoginCodes.OutsideRanges), ("address", address) }
        : new (string, object?)[] { ("reason", AuditLoginCodes.LocalLoginOff) };
}

public static partial class AuditTexts
{
    // ---- local login (formerly LoginTexts) ----
    public const string LoginFailedText = "lokale login mislukt";
    public const string LoginRefusedText = "lokale login geweigerd";
    public const string LoginLockedText = "account geblokkeerd";
    public const string LoginSucceededText = "lokale login";
    public const string SessionEndedText = "beheersessie beëindigd";
    public const string PasswordChangedText = "wachtwoord gewijzigd";
    public const string CreatedOrResetText = "lokale gebruiker aangemaakt of wachtwoord gereset";
    public const string RoleChangedText = "rol gewijzigd";
    /// <summary>{0} = user name, {1} = old role, {2} = new role (Dutch names).</summary>
    public const string RoleChangedDetails = "{0}: rol gewijzigd van {1} naar {2} (opdrachtregel)";
    public const string LimitReachedText = "limiet loginregels bereikt";
    public const string SummaryText = "loginregels samengevat";
    public const string TooManyAttemptsText = "te veel inlogpogingen";
    public const string UnknownUser = "onbekende of inactieve gebruiker";
    /// <summary>{0} = attempt, {1} = maximum.</summary>
    public const string Attempt = "poging {0} van {1}";
    /// <summary>{0} = minutes.</summary>
    public const string LockedFor = "{0} minuten";
    /// <summary>{0} = client address.</summary>
    public const string OutsideRanges = "adres {0} valt buiten de toegestane IP-ranges";
    public const string LocalLoginOff = "lokale login staat uit";
    public const string UnknownAddress = "onbekend";
    /// <summary>{0} = limit per minute.</summary>
    public const string LimitReachedDetails = "meer dan {0} pogingen van onbekende gebruikers of van buiten de toegestane IP-ranges binnen een minuut; verdere pogingen worden deze minuut niet apart vastgelegd";
    public const string SummaryDetails = "{0} pogingen niet apart vastgelegd";
    public const string SummaryDetailsOne = "1 poging niet apart vastgelegd";
    /// <summary>{0} = maximum duration in hours.</summary>
    public const string SessionTooOld = "maximale sessieduur van {0} uur na het inloggen bereikt; opnieuw inloggen nodig";
    public const string SessionAccountChanged = "het account is gewijzigd (wachtwoord, rol of status) of bestaat niet meer; opnieuw inloggen nodig";
    public const string SessionWithoutStamp = "sessie zonder beveiligingsstempel (van vóór deze versie); opnieuw inloggen nodig";
    public const string SessionWithoutLoginTime = "sessie zonder inlogtijd (van vóór de maximale sessieduur); opnieuw inloggen nodig";
    /// <summary>{0} = address, {1} = number of attempts per minute.</summary>
    public const string TooManyFromAddress = "adres {0}: meer dan {1} inlogpogingen per minuut vanaf dit adres; verdere pogingen worden geweigerd (hooguit één regel per adres per 15 minuten)";
    public const string TooManyInTotal = "adres {0}: meer dan {1} inlogpogingen per minuut van alle adressen samen; verdere pogingen worden geweigerd (hooguit één regel per adres per 15 minuten)";
    /// <summary>Never the account name.</summary>
    public const string TooManyForAccount = "adres {0}: meer dan {1} inlogpogingen per minuut voor één gebruikersnaam (van alle adressen samen); verdere pogingen met die naam worden geweigerd, andere namen niet (hooguit één regel per adres per 15 minuten)";
    public const string TooManyForAccountFromAddress = "adres {0}: meer dan {1} inlogpogingen per minuut voor één gebruikersnaam vanaf dit adres; verdere pogingen met die naam worden geweigerd, andere namen niet (hooguit één regel per adres per 15 minuten)";

    private static string Address(AuditParams p) => p.OptS("address") ?? UnknownAddress;

    private static string LoginReasonText(AuditParams p) => p.S("reason") switch
    {
        AuditLoginCodes.OutsideRanges => F(OutsideRanges, Address(p)),
        AuditLoginCodes.LocalLoginOff => LocalLoginOff,
        AuditLoginCodes.TooOld => F(SessionTooOld, p.I("hours")),
        AuditLoginCodes.NoLoginTime => SessionWithoutLoginTime,
        AuditLoginCodes.NoStamp => SessionWithoutStamp,
        AuditLoginCodes.AccountChanged => SessionAccountChanged,
        var x => throw new AuditParamException("reason=" + x)
    };

    private static void AreaLogin(Dictionary<string, Kind> d)
    {
        d[AuditKeys.LoginSucceeded] = K(LoginSucceededText);
        d[AuditKeys.LoginFailed] = K(LoginFailedText, p => p.Has("attempt") ? F(Attempt, p.I("attempt"), p.I("max")) : UnknownUser);
        d[AuditKeys.LoginRefused] = K(LoginRefusedText, LoginReasonText);
        d[AuditKeys.LoginLocked] = K(LoginLockedText, p => F(LockedFor, p.D("minutes")));
        d[AuditKeys.LoginRateLimited] = K(TooManyAttemptsText, p => F(p.S("limit") switch
        {
            AuditLoginCodes.PerAddress => TooManyFromAddress,
            AuditLoginCodes.Total => TooManyInTotal,
            AuditLoginCodes.PerAccount => TooManyForAccount,
            AuditLoginCodes.PerAccountAndAddress => TooManyForAccountFromAddress,
            var x => throw new AuditParamException("limit=" + x)
        }, Address(p), p.I("perMinute")));
        d[AuditKeys.LoginAuditLimit] = K(LimitReachedText, p => F(LimitReachedDetails, p.I("perMinute")));
        d[AuditKeys.LoginAuditSummary] = K(SummaryText, p => F(Plural.Pick(p.I("count"), SummaryDetailsOne, SummaryDetails), p.I("count")));
        d[AuditKeys.SessionEnded] = K(SessionEndedText, LoginReasonText);
        d[AuditKeys.PasswordChanged] = K(PasswordChangedText);
        d[AuditKeys.AccountRoleChanged] = K(RoleChangedText, p => F(RoleChangedDetails, p.S("user"), RoleTexts.Name(p.S("old")), RoleTexts.Name(p.S("new"))));
        d[AuditKeys.AccountCreatedOrReset] = K(CreatedOrResetText, p => p.S("user"));
    }
}
