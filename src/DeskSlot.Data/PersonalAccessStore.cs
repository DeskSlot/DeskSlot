using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>A personal exception for the admin list: the person as known now, and whether it has expired.</summary>
public sealed record PersonalRow(PersonalAccess Item, string Name, string Email, string Organization, bool Linked, bool Expired);

/// <summary>What an admin sends. Person: UserId (a known user) or Email; on a change the person stays the same.</summary>
public sealed record PersonalInput(string? UserId, string? Email, string? Kind, string? Remark, string? EndDate);

/// <summary>
/// The outcome of a change: Error (Dutch) when refused; Impact when future appointments would lose access and the
/// admin has not confirmed yet (nothing saved); otherwise saved.
/// </summary>
public sealed record PersonalResult(string? Error = null, AccessImpact? Impact = null)
{
    public bool Saved => Error is null && Impact is null;
}

/// <summary>A known user for the search box: name, address and organisation.</summary>
public sealed record PersonSuggestion(string Id, string Name, string Email, string Organization);

/// <summary>
/// Personal exceptions to the access rules: list, add, change and remove per service
/// (each saved at once, with an audit line and, when appointments lose access, a confirmation first), expiry, and
/// linking an open exception (only an e-mail address) at sign-in. Never copied with a service.
/// </summary>
public sealed class PersonalAccessStore
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly BookingService _booking;
    private readonly TimeProvider _time;

    public PersonalAccessStore(IDbContextFactory<AppDbContext> factory, BookingService booking, TimeProvider time)
    {
        _factory = factory;
        _booking = booking;
        _time = time;
    }

    public async Task<List<PersonalRow>> ListAsync(int serviceId)
    {
        await LogExpiredAsync();
        await using var db = await _factory.CreateDbContextAsync();
        var items = await db.PersonalAccess.AsNoTracking().Where(p => p.ServiceId == serviceId).ToListAsync();
        var ids = items.Where(p => p.UserId != null).Select(p => p.UserId!).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
        var today = _booking.Today;
        return items.Select(p => p.UserId is { } id && users.TryGetValue(id, out var u)
                ? new PersonalRow(p, u.DisplayName, u.Email, u.Organization, true, !PersonalAccessRules.IsActive(p, today))
                : new PersonalRow(p, "", p.Email ?? "", "", p.UserId != null, !PersonalAccessRules.IsActive(p, today)))
            .OrderBy(r => r.Expired).ThenBy(r => r.Name.Length > 0 ? r.Name : r.Email, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Known users whose name or e-mail address contains the text (ignoring case); from MinSearch characters.</summary>
    public async Task<List<PersonSuggestion>> SuggestAsync(string? text)
    {
        var term = (text ?? "").Trim();
        if (term.Length < PersonalAccessLimits.MinSearch) return new();
        await using var db = await _factory.CreateDbContextAsync();
        var all = await db.Users.AsNoTracking().Select(u => new PersonSuggestion(u.Id, u.DisplayName, u.Email, u.Organization)).ToListAsync();
        return all.Where(u => u.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase) || u.Email.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).Take(PersonalAccessLimits.MaxSuggestions).ToList();
    }

    public async Task<PersonalResult> AddAsync(int serviceId, PersonalInput input, string who, bool confirmImpact)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var svc = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId);
        if (svc is null) return new(PersonalAccessTexts.ServiceNotFound);
        if (Check(input, null) is { } error) return new(error);

        var item = new PersonalAccess { ServiceId = serviceId, CreatedBy = who, CreatedUtc = _time.GetUtcNow().UtcDateTime };
        Fill(item, input);
        AppUser? user = null;
        if (!string.IsNullOrWhiteSpace(input.UserId))
        {
            user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == input.UserId);
            if (user is null) return new(PersonalAccessTexts.UserNotFound);
        }
        else
        {
            var email = (input.Email ?? "").Trim();
            if (email.Length == 0) return new(PersonalAccessTexts.NoPerson);
            if (!AddressRules.IsLookupAddress(email)) return new(PersonalAccessTexts.BadEmail);
            item.Email = email;
            // An address of exactly one known user: linked at once (that address also came from the provider).
            var key = email.ToLowerInvariant();
            var same = (await db.Users.AsNoTracking().Where(u => u.Email != "").ToListAsync()).Where(u => u.Email.Trim().ToLowerInvariant() == key).ToList();
            if (same.Count == 1) user = same[0];
        }
        item.UserId = user?.Id;
        item.PersonKey = user is null ? PersonalAccessRules.EmailKey(item.Email!) : PersonalAccessRules.UserKey(user.Id);

        var existing = await db.PersonalAccess.AsNoTracking().Where(p => p.ServiceId == serviceId).ToListAsync();
        if (existing.Count >= PersonalAccessLimits.MaxPerService) return new(PersonalAccessTexts.TooMany(PersonalAccessLimits.MaxPerService));
        // Also an open exception for the address of this user counts as "already one" (it could never be linked).
        var keys = new HashSet<string> { item.PersonKey };
        if (user is not null && user.Email.Trim().Length > 0) keys.Add(PersonalAccessRules.EmailKey(user.Email));
        if (existing.Any(p => keys.Contains(p.PersonKey))) return new(PersonalAccessTexts.Duplicate);

        if (!confirmImpact && await ImpactAsync(serviceId, existing.Append(item).ToList()) is { } impact) return new(null, impact);
        db.PersonalAccess.Add(item);
        Audit.Add(db, who, AuditEvents.ExceptionAdded(Label(svc), item.Kind, Person(item, user), item.EndDate));
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return new(PersonalAccessTexts.Duplicate); }   // the same person at the same moment
        return new();
    }

    public async Task<PersonalResult> UpdateAsync(int serviceId, int id, PersonalInput input, string who, bool confirmImpact)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var svc = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId);
        var item = await db.PersonalAccess.FirstOrDefaultAsync(p => p.Id == id && p.ServiceId == serviceId);
        if (svc is null || item is null) return new(PersonalAccessTexts.NotFound);
        if (Check(input, item.EndDate) is { } error) return new(error);

        var before = (item.Kind, item.EndDate, item.Remark);
        var changed = new PersonalAccess { Id = item.Id, ServiceId = item.ServiceId, UserId = item.UserId, PersonKey = item.PersonKey };
        Fill(changed, input);
        if (before == (changed.Kind, changed.EndDate, changed.Remark)) return new();
        var others = await db.PersonalAccess.AsNoTracking().Where(p => p.ServiceId == serviceId && p.Id != id).ToListAsync();
        if (!confirmImpact && await ImpactAsync(serviceId, others.Append(changed).ToList()) is { } impact) return new(null, impact);

        var person = await PersonAsync(db, item);
        item.Kind = changed.Kind;
        item.Remark = changed.Remark;
        if (item.EndDate != changed.EndDate) item.ExpiryLogged = false;
        item.EndDate = changed.EndDate;
        var label = ServiceNaming.Label(svc.Name, svc.Subtitle);
        Audit.Add(db, who, (before.Kind, before.EndDate) == (item.Kind, item.EndDate)
            ? AuditEvents.ExceptionRemarkChanged(label, person, item.Kind, item.EndDate)
            : AuditEvents.ExceptionChanged(label, person, before.Kind, before.EndDate, item.Kind, item.EndDate));
        await db.SaveChangesAsync();
        return new();
    }

    public async Task<PersonalResult> DeleteAsync(int serviceId, int id, string who, bool confirmImpact)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var svc = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId);
        var item = await db.PersonalAccess.FirstOrDefaultAsync(p => p.Id == id && p.ServiceId == serviceId);
        if (svc is null || item is null) return new(PersonalAccessTexts.NotFound);
        var others = await db.PersonalAccess.AsNoTracking().Where(p => p.ServiceId == serviceId && p.Id != id).ToListAsync();
        if (!confirmImpact && await ImpactAsync(serviceId, others) is { } impact) return new(null, impact);
        Audit.Add(db, who, AuditEvents.ExceptionDeleted(Label(svc), item.Kind, await PersonAsync(db, item), item.EndDate));
        db.PersonalAccess.Remove(item);
        await db.SaveChangesAsync();
        return new();
    }

    /// <summary>One audit line per exception whose end date has passed (once). Run by PersonalAccessExpiryWorker and before every list.</summary>
    public async Task<int> LogExpiredAsync()
    {
        var today = _booking.Today;
        await using var db = await _factory.CreateDbContextAsync();
        var expired = (await db.PersonalAccess.Where(p => p.EndDate != null && !p.ExpiryLogged).ToListAsync())
            .Where(p => !PersonalAccessRules.IsActive(p, today)).ToList();
        if (expired.Count == 0) return 0;
        var serviceIds = expired.Select(p => p.ServiceId).Distinct().ToList();
        var services = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        foreach (var p in expired)
        {
            p.ExpiryLogged = true;
            Audit.Add(db, AuditWho.System, AuditEvents.ExceptionExpired(Label(services[p.ServiceId]), p.Kind, await PersonAsync(db, p), p.EndDate));
        }
        await db.SaveChangesAsync();
        return expired.Count;
    }

    /// <summary>
    /// At sign-in, in the transaction of SsoUsers: open exceptions for the e-mail address the provider gave (ignoring
    /// case) are linked to this user. Never from an address the user typed. An exception for a service where this user
    /// already has one stays open.
    /// </summary>
    public static async Task LinkAtSignInAsync(AppDbContext db, AppUser user, string providerEmail)
    {
        if (string.IsNullOrWhiteSpace(providerEmail)) return;
        var key = PersonalAccessRules.EmailKey(providerEmail);
        var open = await db.PersonalAccess.Where(p => p.PersonKey == key && p.UserId == null).ToListAsync();
        if (open.Count == 0) return;
        var userKey = PersonalAccessRules.UserKey(user.Id);
        var taken = await db.PersonalAccess.Where(p => p.PersonKey == userKey).Select(p => p.ServiceId).ToListAsync();
        var serviceIds = open.Select(p => p.ServiceId).Distinct().ToList();
        var services = await db.Services.AsNoTracking().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        foreach (var p in open.Where(p => !taken.Contains(p.ServiceId)))
        {
            p.UserId = user.Id;
            p.PersonKey = userKey;
            Audit.Add(db, AuditWho.System, AuditEvents.ExceptionLinked(Label(services[p.ServiceId]), p.Kind, p.Email ?? "", p.EndDate));
        }
    }

    // ---------- helpers ----------

    private async Task<AccessImpact?> ImpactAsync(int serviceId, List<PersonalAccess> after)
    {
        var impact = await _booking.GetAccessImpactAsync(serviceId, null, after);
        return impact.Count > 0 ? impact : null;
    }

    /// <summary>Kind, remark and end date; previousEnd: an unchanged end date in the past stays allowed (an expired one).</summary>
    private string? Check(PersonalInput input, DateOnly? previousEnd)
    {
        if (!PersonalAccessRules.TryParse(input.Kind, out _)) return PersonalAccessTexts.UnknownKind;
        if (PersonalAccessRules.RemarkError(input.Remark) is { } remark) return remark;
        if (string.IsNullOrWhiteSpace(input.EndDate)) return null;
        if (!DateOnly.TryParseExact(input.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)) return PersonalAccessTexts.BadEndDate;
        return end < _booking.Today && end != previousEnd ? PersonalAccessTexts.EndDateInPast : null;
    }

    private static void Fill(PersonalAccess item, PersonalInput input)
    {
        PersonalAccessRules.TryParse(input.Kind, out var kind);
        item.Kind = kind;
        item.Remark = (input.Remark ?? "").Trim();
        item.EndDate = string.IsNullOrWhiteSpace(input.EndDate) ? null : DateOnly.ParseExact(input.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>The person in the audit log: the least sensitive identification that still works (user name, otherwise e-mail address).</summary>
    private static string Person(PersonalAccess p, AppUser? user) =>
        user is null ? p.Email ?? "" : !string.IsNullOrWhiteSpace(user.Username) ? user.Username! : user.Email.Length > 0 ? user.Email : user.Id;

    private static async Task<string> PersonAsync(AppDbContext db, PersonalAccess p) =>
        Person(p, p.UserId is null ? null : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == p.UserId));

    private static string Label(Service svc) => ServiceNaming.Label(svc.Name, svc.Subtitle);
}

/// <summary>Writes the audit line of expired personal exceptions: at the start and then every hour.</summary>
public sealed class PersonalAccessExpiryWorker : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private readonly PersonalAccessStore _store;
    private readonly ILogger<PersonalAccessExpiryWorker> _log;

    public PersonalAccessExpiryWorker(PersonalAccessStore store, ILogger<PersonalAccessExpiryWorker> log)
    {
        _store = store;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await _store.LogExpiredAsync(); }
            catch (Exception e) when (e is not OperationCanceledException) { _log.LogError(e, "{Message}", PersonalAccessTexts.WorkerError); }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
