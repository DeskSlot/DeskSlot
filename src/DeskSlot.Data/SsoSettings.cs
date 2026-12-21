using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>Whether a client secret is stored, and whether it can be read. The value itself never leaves this class except to the sign-in.</summary>
public enum SsoSecretStatus { NotSet, Set, Unreadable }

public sealed record SsoStoredState(SsoPortalOptions Options, SsoSecretStatus Secret, string? SecretValue);

/// <param name="SecretWiped">Another address of the provider wiped the stored secret.</param>
/// <param name="TurnedOff">Another address of the provider switched SSO off.</param>
public sealed record SsoSaveResult(bool Ok, List<string> Errors, bool NeedsIdentityConfirmation = false, int LinkedUsers = 0, string Changes = "",
    bool SecretWiped = false, bool TurnedOff = false);

/// <summary>
/// The SSO settings of the admin portal: the options as JSON under the Settings key
/// "sso", the client secret apart under "ssoSecret", encrypted with SecretProtector, and the last successful
/// connection test under "ssoTest". Read fresh every time. The secret is never returned to the screen or the API,
/// never logged and never in an audit line.
/// </summary>
public sealed class SsoSettings
{
    public const string OptionsKey = "sso";
    public const string SecretKey = "ssoSecret";
    public const string TestKey = "ssoTest";
    private const string SecretName = "sso-client-secret";

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly SecretProtector _protector;
    private readonly TimeProvider _time;

    public SsoSettings(IDbContextFactory<AppDbContext> factory, SecretProtector protector, TimeProvider time)
    {
        _factory = factory;
        _protector = protector;
        _time = time;
    }

    /// <param name="EndSession">Whether the provider advertised an end_session_endpoint (null: tested before that was checked).</param>
    private sealed record TestRecord(string Authority, DateTime Utc, bool? EndSession = null);

    /// <summary>Null while the portal is empty (then the configuration gives the initial values).</summary>
    public async Task<SsoStoredState?> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var rows = await db.Settings.AsNoTracking().Where(s => s.Key == OptionsKey || s.Key == SecretKey).ToDictionaryAsync(s => s.Key, s => s.Value);
        if (!rows.TryGetValue(OptionsKey, out var json)) return null;
        var options = JsonSerializer.Deserialize<SsoPortalOptions>(json) ?? new SsoPortalOptions();
        var secret = _protector.Unprotect(SecretName, rows.GetValueOrDefault(SecretKey));
        return secret.Status switch
        {
            SecretStatus.Readable => new(options, SsoSecretStatus.Set, secret.Value),
            SecretStatus.Unreadable => new(options, SsoSecretStatus.Unreadable, null),
            _ => new(options, SsoSecretStatus.NotSet, null)
        };
    }

    /// <summary>The address of the provider of the last successful connection test, or null.</summary>
    public async Task<string?> TestedAuthorityAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var json = await db.Settings.AsNoTracking().Where(s => s.Key == TestKey).Select(s => s.Value).FirstOrDefaultAsync();
        return json is null ? null : JsonSerializer.Deserialize<TestRecord>(json)?.Authority;
    }

    /// <summary>Whether the provider of the last successful test supports signing out (null: unknown, test again).</summary>
    public async Task<bool?> TestedEndSessionAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var json = await db.Settings.AsNoTracking().Where(s => s.Key == TestKey).Select(s => s.Value).FirstOrDefaultAsync();
        return json is null ? null : JsonSerializer.Deserialize<TestRecord>(json)?.EndSession;
    }

    /// <summary>Linked users: every user with at least one external identity.</summary>
    public async Task<int> LinkedUsersAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.UserIdentities.Select(i => i.UserId).Distinct().CountAsync();
    }

    /// <summary>After a connection test: an audit line, and on success the tested address (needed to switch SSO on).</summary>
    public async Task RecordTestAsync(string authority, bool ok, AuditEvent outcome, string who, bool? endSession = null)
    {
        await using var db = await _factory.CreateDbContextAsync();
        if (ok)
        {
            var json = JsonSerializer.Serialize(new TestRecord(SsoPortalRules.NormalizeAuthority(authority), _time.GetUtcNow().UtcDateTime, endSession));
            var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == TestKey);
            if (row is null) db.Settings.Add(new Setting { Key = TestKey, Value = json }); else row.Value = json;
        }
        Audit.Add(db, who, outcome);
        await db.SaveChangesAsync();
    }

    /// <summary>The secret could no longer be read: one audit line (the caller makes sure it is written once).</summary>
    public async Task LogSecretUnreadableAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        Audit.Add(db, AuditWho.System, AuditEvents.SsoSecretUnreadable());
        await db.SaveChangesAsync();
    }

    /// <param name="newSecret">Empty: keep the secret as it is.</param>
    /// <param name="initialSecret">While the portal is empty: the secret from the configuration (Development only), kept when no new one is given.</param>
    /// <param name="initial">While the portal is empty: the values from the configuration, the "before" of the audit line and of the identity check.</param>
    public async Task<SsoSaveResult> SaveAsync(SsoPortalOptions input, string? newSecret, string who, bool confirmIdentityChange,
        SsoPortalOptions initial, string? initialSecret)
    {
        input.Authority = SsoPortalRules.NormalizeAuthority(input.Authority);
        input.ClientId = input.ClientId.Trim();
        input.ClaimKey = input.ClaimKey.Trim();
        input.ClaimEmail = input.ClaimEmail.Trim(); input.ClaimDisplayName = input.ClaimDisplayName.Trim();
        input.ClaimOrganisation = input.ClaimOrganisation.Trim(); input.ClaimDepartment = input.ClaimDepartment.Trim(); input.ClaimUsername = input.ClaimUsername.Trim(); input.ClaimGivenName = input.ClaimGivenName.Trim();
        input.Scopes = string.Join(" ", OidcSettings.ParseScopes(input.Scopes));
        var errors = SsoPortalRules.Validate(input);
        newSecret = string.IsNullOrWhiteSpace(newSecret) ? null : newSecret.Trim();
        if (newSecret is { Length: > SsoPortalRules.MaxLength }) errors.Add(SsoPortalTexts.TooLong("clientgeheim", SsoPortalRules.MaxLength));

        var stored = await GetAsync();
        var before = stored?.Options ?? initial;
        // Another address of the provider: the stored secret must never go to that other server. Only an address
        // saved before counts (not the first save, not the initial values from the configuration), compared like
        // the issuer check (a final slash and case do not count). Without a new secret the stored one is wiped and SSO
        // goes off; a new secret in the same save is kept, and then the rule below decides as always: SSO is on only
        // after a successful test with the new address.
        var oldAuthority = SsoPortalRules.NormalizeAuthority(stored?.Options.Authority);
        var otherAddress = oldAuthority.Length > 0 && !string.Equals(oldAuthority, input.Authority, StringComparison.OrdinalIgnoreCase);
        var wipe = otherAddress && newSecret is null && stored!.Secret != SsoSecretStatus.NotSet;
        if (otherAddress && newSecret is null) input.Enabled = false;
        initialSecret = string.IsNullOrWhiteSpace(initialSecret) ? null : initialSecret;
        var secretAvailable = newSecret is not null || stored?.Secret == SsoSecretStatus.Set || (stored is null && initialSecret is not null);
        if (input.Enabled && errors.Count == 0)
        {
            if (!secretAvailable) errors.Add(stored?.Secret == SsoSecretStatus.Unreadable ? SsoPortalTexts.SecretUnreadable : SsoPortalTexts.SecretMissing);
            else if (!string.Equals(await TestedAuthorityAsync(), input.Authority, StringComparison.OrdinalIgnoreCase)) errors.Add(SsoPortalTexts.NeedsTest);
        }
        if (errors.Count > 0) return new(false, errors);

        var linked = await LinkedUsersAsync();
        var identityChange = linked > 0 && SsoPortalRules.ChangesIdentity(before, input);
        if (identityChange && !confirmIdentityChange) return new(false, new(), NeedsIdentityConfirmation: true, LinkedUsers: linked);

        var changes = new AuditChanges();
        if (stored is null) changes.Note(AuditSsoFields.FirstSave);
        var turnedOff = otherAddress && before.Enabled && !input.Enabled;
        foreach (var (a, b) in before.AuditValues().Zip(input.AuditValues()))
            if (!Equals(a.Value, b.Value) && !(turnedOff && a.Field == AuditSsoFields.Enabled)) changes.Change(a.Field, a.Value, b.Value);
        if (wipe) changes.Note(AuditSsoFields.SecretWipedAddress);
        if (turnedOff) changes.Note(AuditSsoFields.TurnedOffAddress);

        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        await Upsert(db, OptionsKey, JsonSerializer.Serialize(input));
        var secretToStore = newSecret ?? (stored is null ? initialSecret : null);
        if (!string.IsNullOrEmpty(secretToStore))
        {
            await Upsert(db, SecretKey, _protector.Protect(SecretName, secretToStore));
            if (newSecret is not null) Audit.Add(db, who, AuditEvents.SsoSecretChanged());
        }
        if (wipe && await db.Settings.FirstOrDefaultAsync(s => s.Key == SecretKey) is { } secretRow) db.Settings.Remove(secretRow);
        if (identityChange) Audit.Add(db, who, AuditEvents.SsoIdentityChanged(linked));
        var e = AuditEvents.SsoSettingsChanged(changes);
        var details = changes.Count == 0 ? SsoPortalTexts.NoChanges : e.Text;
        if (changes.Count > 0) Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(true, new(), Changes: details, SecretWiped: wipe, TurnedOff: turnedOff);
    }

    /// <summary>
    /// Removes the stored secret, with an audit line without value. Without a secret SSO cannot be on:
    /// if it was on, it is switched off in the same transaction, with its own audit line. Null: there was no secret.
    /// </summary>
    public async Task<bool?> ClearSecretAsync(string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var secret = await db.Settings.FirstOrDefaultAsync(s => s.Key == SecretKey);
        if (secret is null) return null;
        db.Settings.Remove(secret);
        Audit.Add(db, who, AuditEvents.SsoSecretCleared());
        var turnedOff = false;
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == OptionsKey);
        if (row is not null && JsonSerializer.Deserialize<SsoPortalOptions>(row.Value) is { Enabled: true } options)
        {
            options.Enabled = false;
            row.Value = JsonSerializer.Serialize(options);
            Audit.Add(db, who, AuditEvents.SsoSettingsChanged(new AuditChanges().Note(AuditSsoFields.TurnedOffNoSecret)));
            turnedOff = true;
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return turnedOff;
    }

    private static async Task Upsert(AppDbContext db, string key, string value)
    {
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == key);
        if (row is null) db.Settings.Add(new Setting { Key = key, Value = value }); else row.Value = value;
    }
}
