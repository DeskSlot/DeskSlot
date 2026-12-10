using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>Why a sign-in with SSO gave no session (the page and the audit line follow from it).</summary>
public enum SsoRefusal { None, NoKey, NoEmail, Organization, Blocked }

/// <summary>
/// Users who sign in with SSO: find the user by (provider, key value),
/// create one at the first sign-in, and update the details at every sign-in; and the admin side (list, role, block).
/// The key value is opaque text: never converted. Audit lines never contain claim values or more personal data than needed.
/// </summary>
public sealed class SsoUsers
{
    /// <summary>Audit lines for refused or failed sign-ins that anyone can cause: at most this many per minute.</summary>
    public const int FailureLinesPerMinute = 20;
    /// <summary>The admin list shows at most this many users per search.</summary>
    public const int MaxListed = 500;

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly TimeProvider _time;
    private readonly AuditThrottle _throttle = new(FailureLinesPerMinute, TimeSpan.FromMinutes(1));

    public SsoUsers(IDbContextFactory<AppDbContext> factory, TimeProvider time)
    {
        _factory = factory;
        _time = time;
    }

    public sealed record SignInResult(AppUser? User, bool Created, SsoRefusal Refusal = SsoRefusal.None);

    /// <param name="requireEmail">Oidc:RequireEmail: without an address nobody is signed in.</param>
    /// <param name="allowedOrganizations">Empty: everyone; otherwise only these organisations (AccessRules).</param>
    public async Task<SignInResult> SignInAsync(string provider, SsoProfile profile, bool requireEmail = false, IReadOnlyCollection<string>? allowedOrganizations = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await TrySignInAsync(provider, profile, requireEmail, allowedOrganizations ?? Array.Empty<string>()); }
            // Two first sign-ins of the same person at the same moment: the unique index lets one win; the other
            // then finds that user on the next attempt.
            catch (DbUpdateException) when (attempt == 0) { }
        }
    }

    private async Task<SignInResult> TrySignInAsync(string provider, SsoProfile p, bool requireEmail, IReadOnlyCollection<string> allowed)
    {
        // Checked before anything is created: such a person gets no user in the app.
        if (requireEmail && p.Email.Length == 0) return new(null, false, SsoRefusal.NoEmail);
        if (!AccessRules.IsOrganizationAllowed(allowed, p.Organisation)) return new(null, false, SsoRefusal.Organization);

        var now = _time.GetUtcNow().UtcDateTime;
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var userId = await db.UserIdentities.Where(i => i.Provider == provider && i.Value == p.Key).Select(i => i.UserId).FirstOrDefaultAsync();
        var user = userId is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is not null && !AppUserRules.MaySignIn(user)) return new(user, false, SsoRefusal.Blocked);
        var created = user is null;
        if (user is null)
        {
            user = new AppUser { Id = Guid.NewGuid().ToString("D"), Role = Roles.User, FirstLoginUtc = now };
            db.Users.Add(user);
            db.UserIdentities.Add(new UserIdentity { UserId = user.Id, Provider = provider, Value = p.Key, CreatedUtc = now });
            Audit.Add(db, AuditWho.Sso, AuditEvents.SsoUserCreated(user.Id));
        }
        user.DisplayName = p.DisplayName;
        user.Email = p.Email;
        user.Organization = p.Organisation;
        user.Department = p.Department;
        user.Username = p.Username;
        user.GivenName = p.GivenName;
        user.LastLoginUtc = now;
        await db.SaveChangesAsync();
        // Open personal exceptions for this address: only the address from the provider (p.Email, from the token).
        await PersonalAccessStore.LinkAtSignInAsync(db, user, p.Email);
        await db.SaveChangesAsync();
        // The last known address for invitations (People is updated at every sign-in).
        await PeopleStore.RememberAsync(db, user.Id, user.Email);
        await tx.CommitAsync();
        return new SignInResult(user, created);
    }

    /// <summary>On every request with a session: the user, or null when it no longer exists or may not sign in.</summary>
    public async Task<AppUser?> FindActiveAsync(string userId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        return user is not null && AppUserRules.MaySignIn(user) ? user : null;
    }

    /// <summary>Nobody signed in. Details: the name of a claim (a setting), an organisation name or the internal id; never a claim value.</summary>
    public Task LogRefusedAsync(SsoRefusal refusal, OidcClaimMap claims, string organization = "", string userId = "") =>
        AddThrottledAsync(refusal switch
        {
            SsoRefusal.NoKey => AuditEvents.SsoRefusedNoKey(claims.Key),
            SsoRefusal.NoEmail => AuditEvents.SsoRefusedNoEmail(claims.Email),
            SsoRefusal.Organization => AuditEvents.SsoRefusedOrganization(organization.Trim()),
            _ => AuditEvents.SsoRefusedBlocked(userId)
        });

    /// <summary>
    /// A sign-in with the role Desk or Admin: one line per sign-in, with the name of the
    /// SSO admin as Who. Not throttled: only users with a role can cause it. A user without rights: nothing.
    /// </summary>
    public async Task LogPrivilegedSignInAsync(AppUser user, bool rightsActive)
    {
        if (!AppUserRules.HasRights(user.Role)) return;
        await using var db = await _factory.CreateDbContextAsync();
        Audit.Add(db, AppUserRules.AdminName(user.Username, user.Id), AuditEvents.SsoPrivilegedSignIn(user.Id, user.Role, rightsActive));
        await db.SaveChangesAsync();
    }

    public Task LogFailedAsync() => AddThrottledAsync(AuditEvents.SsoFailed());

    private async Task AddThrottledAsync(AuditEvent e)
    {
        var d = _throttle.Next(_time.GetUtcNow().UtcDateTime);
        await using var db = await _factory.CreateDbContextAsync();
        if (d.SuppressedBefore > 0) Audit.Add(db, AuditWho.Sso, AuditEvents.SsoAuditSummary(d.SuppressedBefore));
        if (d.Log) Audit.Add(db, AuditWho.Sso, e);
        else if (d.LimitReached) Audit.Add(db, AuditWho.Sso, AuditEvents.SsoAuditLimit(FailureLinesPerMinute));
        await db.SaveChangesAsync();
    }

    // ---------------- admin ----------------

    public sealed record UserRow(AppUser User, int Identities);
    public sealed record UserList(List<UserRow> Users, int Total, List<string> Organizations, List<string> Departments);

    /// <summary>
    /// Search (part of name, user name, e-mail, organisation, department or the internal id, ignoring case; the audit
    /// log shows the first characters of the id) and filters on organisation
    /// and department (exact). At most MaxListed rows, sorted by name; Total counts all matches.
    /// </summary>
    /// <param name="role">Exact role code (<see cref="Roles"/>), or empty for all; the caller checks it first.</param>
    public async Task<UserList> ListAsync(string? search, string? organization, string? department, string? role = null)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var all = await db.Users.AsNoTracking().ToListAsync();
        var counts = await db.UserIdentities.AsNoTracking().GroupBy(i => i.UserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        bool Has(string? field, string term) => field is not null && field.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        var term = (search ?? "").Trim();
        var hits = all.Where(u => term.Length == 0 || Has(u.DisplayName, term) || Has(u.Username, term) || Has(u.Email, term) || Has(u.Organization, term) || Has(u.Department, term) || Has(u.Id, term))
            .Where(u => string.IsNullOrEmpty(organization) || string.Equals(u.Organization, organization, StringComparison.CurrentCultureIgnoreCase))
            .Where(u => string.IsNullOrEmpty(department) || string.Equals(u.Department, department, StringComparison.CurrentCultureIgnoreCase))
            .Where(u => string.IsNullOrEmpty(role) || string.Equals(u.Role, role, StringComparison.Ordinal))
            .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        static List<string> Distinct(IEnumerable<string> names) => AccessRules.Normalize(names).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return new UserList(hits.Take(MaxListed).Select(u => new UserRow(u, counts.GetValueOrDefault(u.Id))).ToList(), hits.Count,
            Distinct(all.Select(u => u.Organization)), Distinct(all.Select(u => u.Department)));
    }

    /// <summary>A change by an admin: null when done (with an audit line), otherwise a Dutch error.</summary>
    public Task<string?> SetRoleAsync(string userId, string role, string who) =>
        ChangeAsync(userId, who, (u, _) => AppUserRules.AssignableRoles.Contains(role) ? null : AccessTexts.UnknownRole, role, null);

    /// <param name="selfId">The internal id of the admin doing it, when that admin signed in with SSO (not yourself).</param>
    public Task<string?> SetBlockedAsync(string userId, bool blocked, string who, string? selfId) =>
        ChangeAsync(userId, who, (u, _) => blocked && u.Id == selfId ? AccessTexts.NotYourself : null, null, blocked);

    private async Task<string?> ChangeAsync(string userId, string who, Func<AppUser, AppDbContext, string?> check, string? newRole, bool? newBlocked)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null) return AccessTexts.UserNotFound;
        if (check(user, db) is { } error) return error;
        var role = newRole ?? user.Role;
        var blocked = newBlocked ?? user.Blocked;
        if (role == user.Role && blocked == user.Blocked) return null;
        // Never without an admin: local admins (active) plus users with the role Admin who are not blocked.
        var localAdmins = await db.LocalUsers.CountAsync(l => l.Active && l.Role == Roles.Admin);
        var ssoAdmins = await db.Users.CountAsync(u => u.Role == Roles.Admin && !u.Blocked);
        if (AppUserRules.LeavesNoAdmin(user, role, blocked, localAdmins, ssoAdmins)) return AccessTexts.LastAdmin;
        if (role != user.Role) Audit.Add(db, who, AuditEvents.UserRoleChanged(user.Id, user.Role, role));
        if (blocked != user.Blocked) Audit.Add(db, who, AuditEvents.UserBlocked(user.Id, blocked));
        user.Role = role;
        user.Blocked = blocked;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }
}
