using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Topdesk;

/// <summary>Whether an application password is stored, and whether it can be read. The value never goes to the screen or a log.</summary>
public enum TopdeskPasswordStatus { NotSet, Set, Unreadable }

public sealed record TopdeskState(TopdeskOptions Options, TopdeskPasswordStatus Password);

/// <summary>What a call needs: the address, the login name and the readable password.</summary>
public sealed record TopdeskConnection(string Address, string LoginName, string Password);

public sealed record TopdeskTestRecord(string Address, DateTime Utc);

/// <summary>FilterOff: another address switched the TOPdesk filter off.</summary>
public sealed record TopdeskSaveResult(bool Ok, List<string> Errors, bool PasswordWiped = false, string Changes = "", bool FilterOff = false);

/// <summary>
/// The TOPdesk settings of the admin portal: the options as JSON under the Settings key
/// "topdesk", the application password apart under "topdeskSecret", encrypted with SecretProtector (write only, never
/// returned, never logged, never in an audit line), and the last successful connection test under "topdeskTest".
/// Read fresh every time. Another address wipes the stored password (it must not go to another server).
/// </summary>
public sealed class TopdeskSettings
{
    public const string OptionsKey = "topdesk";
    public const string SecretKey = "topdeskSecret";
    public const string TestKey = "topdeskTest";
    /// <summary>The filter on the tiles (tab Filter).</summary>
    public const string FilterKey = "topdeskFilter";
    private const string SecretName = "topdesk-application-password";

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly SecretProtector _protector;
    private readonly TimeProvider _time;

    public TopdeskSettings(IDbContextFactory<AppDbContext> factory, SecretProtector protector, TimeProvider time)
    {
        _factory = factory;
        _protector = protector;
        _time = time;
    }

    public async Task<TopdeskState> GetAsync()
    {
        var (options, secret) = await ReadAsync();
        return new(options, secret.Status switch
        {
            SecretStatus.Readable => TopdeskPasswordStatus.Set,
            SecretStatus.Unreadable => TopdeskPasswordStatus.Unreadable,
            _ => TopdeskPasswordStatus.NotSet
        });
    }

    /// <summary>Null when the address, the login name or a readable password is missing.</summary>
    public async Task<TopdeskConnection?> GetConnectionAsync()
    {
        var (options, secret) = await ReadAsync();
        if (options.Address.Length == 0 || options.LoginName.Length == 0 || secret.Status != SecretStatus.Readable || string.IsNullOrEmpty(secret.Value)) return null;
        return new(options.Address, options.LoginName, secret.Value);
    }

    public async Task<TopdeskTestRecord?> TestedAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var json = await db.Settings.AsNoTracking().Where(s => s.Key == TestKey).Select(s => s.Value).FirstOrDefaultAsync();
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<TopdeskTestRecord>(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>After a connection test: the audit line, and on success the tested address.</summary>
    public async Task RecordTestAsync(string address, bool ok, AuditEvent outcome, string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        if (ok) await Upsert(db, TestKey, JsonSerializer.Serialize(new TopdeskTestRecord(address, _time.GetUtcNow().UtcDateTime)));
        Audit.Add(db, who, outcome);
        await db.SaveChangesAsync();
    }

    /// <param name="newPassword">Empty: keep the stored password (unless the address changes).</param>
    public async Task<TopdeskSaveResult> SaveAsync(TopdeskOptions input, string? newPassword, string who)
    {
        input.Address = TopdeskRules.NormalizeAddress(input.Address);
        input.LoginName = (input.LoginName ?? "").Trim();
        var errors = TopdeskRules.Validate(input);
        newPassword = string.IsNullOrEmpty(newPassword) ? null : newPassword;
        if (newPassword is not null && TopdeskRules.PasswordError(newPassword) is { } pe) errors.Add(pe);
        if (errors.Count > 0) return new(false, errors);

        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == OptionsKey);
        var before = Parse(row?.Value);
        var secretRow = await db.Settings.FirstOrDefaultAsync(s => s.Key == SecretKey);

        var changes = new AuditChanges()
            .Set(AuditTopdeskFields.Address, before.Address, input.Address)
            .Set(AuditTopdeskFields.LoginName, before.LoginName, input.LoginName);
        // Another address: the stored password must never go to that other server. A new password in
        // the same save replaces it; without one, the old one is wiped.
        var addressChanged = !string.Equals(before.Address, input.Address, StringComparison.OrdinalIgnoreCase);
        var wiped = addressChanged && before.Address.Length > 0 && secretRow is not null && newPassword is null;
        if (wiped) { db.Settings.Remove(secretRow!); changes.Note(AuditTopdeskFields.PasswordWiped); }
        // Another address also switches the filter off, in the same
        // transaction; switching it on again needs a successful test with the new address (SaveFilterAsync). Another
        // login name or a new password leaves it on (a fault then gives event 1008 and the mail).
        var filterRow = await db.Settings.FirstOrDefaultAsync(s => s.Key == FilterKey);
        TopdeskFilterOptions? filter = null;
        if (addressChanged && before.Address.Length > 0 && !string.IsNullOrEmpty(filterRow?.Value))
        {
            try { filter = JsonSerializer.Deserialize<TopdeskFilterOptions>(filterRow.Value); } catch (JsonException) { }
        }
        var filterOff = filter is { Enabled: true };
        if (filterOff)
        {
            filter!.Enabled = false;
            filterRow!.Value = JsonSerializer.Serialize(filter);
            changes.Note(AuditTopdeskFields.FilterOff);
        }

        if (changes.Count == 0 && newPassword is null) return new(true, new(), Changes: TopdeskTexts.NoChanges);

        var json = JsonSerializer.Serialize(input);
        if (row is null) db.Settings.Add(new Setting { Key = OptionsKey, Value = json }); else row.Value = json;
        if (newPassword is not null)
        {
            var value = _protector.Protect(SecretName, newPassword);
            if (secretRow is null) db.Settings.Add(new Setting { Key = SecretKey, Value = value }); else secretRow.Value = value;
            Audit.Add(db, who, AuditEvents.TopdeskPasswordChanged());
        }
        // A test counts only for the settings it was done with.
        await RemoveTestAsync(db);
        var e = AuditEvents.TopdeskSettingsChanged(changes);
        if (changes.Count > 0) Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(true, new(), wiped, changes.Count > 0 ? e.Text : TopdeskTexts.NoChanges, filterOff);
    }

    /// <summary>The filter options; a damaged value counts as the defaults (filter off).</summary>
    public async Task<TopdeskFilterOptions> GetFilterAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await ReadFilterAsync(db);
    }

    public static async Task<TopdeskFilterOptions> ReadFilterAsync(AppDbContext db)
    {
        var json = await db.Settings.AsNoTracking().Where(s => s.Key == FilterKey).Select(s => s.Value).FirstOrDefaultAsync();
        if (string.IsNullOrEmpty(json)) return new();
        try { return JsonSerializer.Deserialize<TopdeskFilterOptions>(json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    /// <summary>
    /// The tab Filter: switching the filter on needs a configured link and a successful connection test with the
    /// current address (like SSO); switching it off always works. One audit line with what changed.
    /// <paramref name="requireTest"/> false: only for the made-up TOPdesk of Development (there is no real one to test).
    /// </summary>
    public async Task<TopdeskSaveResult> SaveFilterAsync(TopdeskFilterOptions input, string who, bool requireTest = true)
    {
        input.DateField = (input.DateField ?? "").Trim();
        input.OrganizationField = (input.OrganizationField ?? "").Trim();
        input.DepartmentField = (input.DepartmentField ?? "").Trim();
        if (TopdeskRules.FilterError(input) is { } e) return new(false, new() { e });
        var before = await GetFilterAsync();
        if (requireTest && input.Enabled && !before.Enabled)
        {
            var state = await GetAsync();
            var tested = await TestedAsync();
            if (await GetConnectionAsync() is null || tested is null || !string.Equals(tested.Address, state.Options.Address, StringComparison.OrdinalIgnoreCase))
                return new(false, new() { TopdeskTexts.FilterNeedsTest });
        }
        var changes = new AuditChanges()
            .Set(AuditTopdeskFields.FilterEnabled, before.Enabled, input.Enabled)
            .Set(AuditTopdeskFields.ShowAllLink, before.ShowAllLink, input.ShowAllLink)
            .Set(AuditTopdeskFields.DateField, before.DateField, input.DateField)
            .Set(AuditTopdeskFields.YearFallback, before.YearFallback, input.YearFallback)
            .Set(AuditTopdeskFields.OrganizationField, before.OrganizationField, input.OrganizationField)
            .Set(AuditTopdeskFields.DepartmentField, before.DepartmentField, input.DepartmentField);
        if (changes.Count == 0) return new(true, new(), Changes: TopdeskTexts.NoChanges);
        await using var db = await _factory.CreateDbContextAsync();
        await Upsert(db, FilterKey, JsonSerializer.Serialize(input));
        var ev = AuditEvents.TopdeskFilterChanged(changes);
        Audit.Add(db, who, ev);
        await db.SaveChangesAsync();
        return new(true, new(), Changes: ev.Text);
    }

    /// <summary>"Wachtwoord wissen": removes the stored password, with an audit line without value. False: there was none.</summary>
    public async Task<bool> ClearPasswordAsync(string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var secret = await db.Settings.FirstOrDefaultAsync(s => s.Key == SecretKey);
        if (secret is null) return false;
        db.Settings.Remove(secret);
        await RemoveTestAsync(db);
        Audit.Add(db, who, AuditEvents.TopdeskPasswordCleared());
        await db.SaveChangesAsync();
        return true;
    }

    private async Task<(TopdeskOptions Options, SecretReadResult Secret)> ReadAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var rows = await db.Settings.AsNoTracking().Where(s => s.Key == OptionsKey || s.Key == SecretKey).ToDictionaryAsync(s => s.Key, s => s.Value);
        return (Parse(rows.GetValueOrDefault(OptionsKey)), _protector.Unprotect(SecretName, rows.GetValueOrDefault(SecretKey)));
    }

    /// <summary>A damaged value counts as empty settings (the link is then not configured), never as an error on every page.</summary>
    private static TopdeskOptions Parse(string? json)
    {
        if (string.IsNullOrEmpty(json)) return new();
        try { return JsonSerializer.Deserialize<TopdeskOptions>(json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private static async Task RemoveTestAsync(AppDbContext db)
    {
        var test = await db.Settings.FirstOrDefaultAsync(s => s.Key == TestKey);
        if (test is not null) db.Settings.Remove(test);
    }

    private static async Task Upsert(AppDbContext db, string key, string value)
    {
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == key);
        if (row is null) db.Settings.Add(new Setting { Key = key, Value = value }); else row.Value = value;
    }
}
