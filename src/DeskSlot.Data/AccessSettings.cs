using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>
/// Who may sign in with SSO: the list of allowed organisations, in Settings under the key "access" (JSON).
/// Read fresh on every sign-in, so a change works at once; every change gets an audit line with old and new.
/// </summary>
public sealed class AccessSettings
{
    public const string Key = "access";
    private readonly IDbContextFactory<AppDbContext> _factory;

    public AccessSettings(IDbContextFactory<AppDbContext> factory) => _factory = factory;

    /// <summary>DepartmentSeparator: for "begins with" in the access rules per service; null = "/".</summary>
    private sealed record Stored(List<string> AllowedOrganizations, string? DepartmentSeparator = null);

    private static async Task<Stored> ReadAsync(AppDbContext db)
    {
        var json = await db.Settings.AsNoTracking().Where(s => s.Key == Key).Select(s => s.Value).FirstOrDefaultAsync();
        var stored = json is null ? null : JsonSerializer.Deserialize<Stored>(json);
        return new Stored(AccessRules.Normalize(stored?.AllowedOrganizations), stored?.DepartmentSeparator);
    }

    private static async Task WriteAsync(AppDbContext db, Stored value)
    {
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == Key);
        var json = JsonSerializer.Serialize(value);
        if (row is null) db.Settings.Add(new Setting { Key = Key, Value = json }); else row.Value = json;
    }

    public async Task<List<string>> GetAllowedAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return (await ReadAsync(db)).AllowedOrganizations;
    }

    /// <summary>The allowed organisations, read in a given context (the campaign).</summary>
    public static async Task<List<string>> ReadAllowedAsync(AppDbContext db) => (await ReadAsync(db)).AllowedOrganizations;

    /// <summary>The separator of departments, read fresh (also by BookingService, in its own context).</summary>
    public static async Task<string> ReadSeparatorAsync(AppDbContext db) =>
        (await ReadAsync(db)).DepartmentSeparator is { Length: > 0 } s ? s : AccessEvaluator.DefaultSeparator;

    public async Task<string> GetSeparatorAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await ReadSeparatorAsync(db);
    }

    /// <summary>Saves the separator with an audit line (only when it changed); a Dutch error when it is not valid.</summary>
    public async Task<string?> SaveSeparatorAsync(string? separator, string who)
    {
        if (AccessRuleValidator.SeparatorError(separator) is { } error) return error;
        await using var db = await _factory.CreateDbContextAsync();
        var stored = await ReadAsync(db);
        var before = stored.DepartmentSeparator is { Length: > 0 } s ? s : AccessEvaluator.DefaultSeparator;
        if (before == separator) return null;
        await WriteAsync(db, stored with { DepartmentSeparator = separator });
        Audit.Add(db, who, AuditEvents.AccessSeparatorChanged(before, separator ?? ""));
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>The departments the app knows from the sign-ins, grouped by main department (the part before the separator).</summary>
    public async Task<List<(string Main, List<string> Departments)>> GetKnownDepartmentsAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var separator = await ReadSeparatorAsync(db);
        var names = await db.Users.AsNoTracking().Where(u => u.Department != "").Select(u => u.Department).Distinct().ToListAsync();
        return AccessRules.Normalize(names)
            .GroupBy(d => AccessRuleValidator.MainDepartment(d, separator), StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.Key, g.Order(StringComparer.CurrentCultureIgnoreCase).ToList())).ToList();
    }

    /// <summary>The organisations the app knows from the sign-ins of existing users, for the choice list.</summary>
    public async Task<List<string>> GetKnownAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var names = await db.Users.AsNoTracking().Where(u => u.Organization != "").Select(u => u.Organization).Distinct().ToListAsync();
        return AccessRules.Normalize(names).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Outcome of saving. Excluded: users with a role (desk, admin, not blocked) whose organisation the new list leaves
    /// out; then nothing is saved without confirmation. The local emergency access keeps working.
    /// </summary>
    public sealed record SaveResult(List<string> Errors, List<string> Excluded)
    {
        public bool NeedsConfirmation => Errors.Count == 0 && Excluded.Count > 0;
    }

    /// <summary>Saves with an audit line (only when something changed), unless there are errors or a confirmation is needed.</summary>
    public async Task<SaveResult> SaveAsync(IEnumerable<string>? input, string who, bool confirmExclusion = false)
    {
        var list = AccessRules.Normalize(input);
        var errors = AccessRules.Validate(list);
        if (errors.Count > 0) return new(errors, new());
        var before = await GetAllowedAsync();
        if (before.SequenceEqual(list)) return new(errors, new());
        await using var db = await _factory.CreateDbContextAsync();
        if (!confirmExclusion && list.Count > 0)
        {
            var withRights = await db.Users.AsNoTracking().Where(u => (u.Role == Roles.Admin || u.Role == Roles.Desk) && !u.Blocked).ToListAsync();
            var excluded = withRights.Where(u => !AccessRules.IsOrganizationAllowed(list, u.Organization))
                .Select(u => AccessTexts.ExcludedUser(u.DisplayName, u.Role, u.Organization)).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            if (excluded.Count > 0) return new(errors, excluded);
        }
        // Keep the separator of departments, stored under the same key.
        await WriteAsync(db, (await ReadAsync(db)) with { AllowedOrganizations = list });
        Audit.Add(db, who, AuditEvents.AccessOrganizationsChanged(before, list));
        await db.SaveChangesAsync();
        return new(errors, new());
    }
}
