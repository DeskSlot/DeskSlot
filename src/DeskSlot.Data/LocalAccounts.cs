using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>Local accounts (emergency access and first setup): password check, lockout and logging. No web code, so it can be tested.</summary>
public class LocalAccounts
{
    private const int MaxFailures = 5;
    private const int MaxNameLength = 64;
    /// <summary>Audit lines per minute for attempts anyone can cause without an account (unknown users, refused addresses).</summary>
    public const int UnauthenticatedLinesPerMinute = 20;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);
    private static readonly string DummyHash = PasswordHasher.Hash("dummy-wachtwoord-voor-gelijke-rekentijd");

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly TimeProvider _time;
    private readonly AuditThrottle _throttle = new(UnauthenticatedLinesPerMinute, TimeSpan.FromMinutes(1));
    /// <summary>Login refused by a request limit: at most one audit line per address per 15 minutes.</summary>
    public static readonly TimeSpan TooManyAttemptsInterval = TimeSpan.FromMinutes(15);
    private const int TooManyAttemptsMaxAddresses = 1000;
    private readonly OncePerKey _tooManyAttempts = new(TooManyAttemptsInterval, TooManyAttemptsMaxAddresses);
    /// <summary>
    /// An ended admin session gives one audit line, also when the refreshing page sends two requests at
    /// once. Key: the name, the old stamp from the cookie and the reason; one line per key per minute.
    /// </summary>
    public static readonly TimeSpan SessionEndedInterval = TimeSpan.FromMinutes(1);
    private readonly OncePerKey _sessionEnded = new(SessionEndedInterval, 1000);
    /// <summary>
    /// One lock per existing account: a login attempt reads the lockout, checks the password and raises
    /// the counter as one step, so simultaneous wrong attempts cannot overwrite each other and pass the lockout after 5.
    /// In memory, like the booking lock: correct with one process. Keyed by the id of an account
    /// that exists (at most 10), so unknown names never add a lock.
    /// </summary>
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _accountLocks = new();

    public LocalAccounts(IDbContextFactory<AppDbContext> factory, TimeProvider time)
    {
        _factory = factory;
        _time = time;
    }

    /// <summary>Login refused before the password check (local login off, address outside the ranges). Throttled.</summary>
    public async Task LogRefusedAsync(string? username, string reason, IPAddress? ip)
    {
        await using var db = await _factory.CreateDbContextAsync();
        if (AddThrottled(db, AuditName(username), AuditEvents.LoginRefused(reason, ip?.ToString()))) await db.SaveChangesAsync();
    }

    /// <summary>
    /// Login refused by a request limit (per address, or all addresses together). At most one line per address per
    /// 15 minutes, and within the limit of lines per minute for attempts without an account.
    /// </summary>
    public async Task LogTooManyAttemptsAsync(IPAddress? ip, bool allAddresses, int perMinute)
    {
        var address = ip?.ToString();
        if (!_tooManyAttempts.ShouldLog(address ?? "", _time.GetUtcNow().UtcDateTime)) return;
        var e = AuditEvents.LoginRateLimited(allAddresses ? AuditLoginCodes.Total : AuditLoginCodes.PerAddress, address, perMinute);
        await using var db = await _factory.CreateDbContextAsync();
        if (AddThrottled(db, AuditWho.System, e)) await db.SaveChangesAsync();
    }

    /// <summary>
    /// A limit per account name refused an attempt. The same throttle as above (one line per address per 15
    /// minutes); never the account name, so the audit log holds no more personal data than before.
    /// </summary>
    public async Task LogTooManyForAccountAsync(IPAddress? ip, bool fromThisAddress, int perMinute)
    {
        var address = ip?.ToString();
        if (!_tooManyAttempts.ShouldLog(address ?? "", _time.GetUtcNow().UtcDateTime)) return;
        var e = AuditEvents.LoginRateLimited(fromThisAddress ? AuditLoginCodes.PerAccountAndAddress : AuditLoginCodes.PerAccount, address, perMinute);
        await using var db = await _factory.CreateDbContextAsync();
        if (AddThrottled(db, AuditWho.System, e)) await db.SaveChangesAsync();
    }

    /// <summary>Admin session ended because of the maximum duration (or no login time: a session from before that rule).</summary>
    public async Task LogSessionTooOldAsync(string? username, bool noLoginTime, int maxHours, string? stamp = null)
    {
        if (!FirstForSession(username, stamp, noLoginTime ? AuditLoginCodes.NoLoginTime : AuditLoginCodes.TooOld)) return;
        await using var db = await _factory.CreateDbContextAsync();
        Audit.Add(db, AuditName(username), noLoginTime ? AuditEvents.SessionEnded(AuditLoginCodes.NoLoginTime) : AuditEvents.SessionTooOld(maxHours));
        await db.SaveChangesAsync();
    }

    public async Task LogSessionEndedAsync(string? username, string reason, IPAddress? ip, string? stamp = null)
    {
        if (!FirstForSession(username, stamp, reason)) return;
        await using var db = await _factory.CreateDbContextAsync();
        Audit.Add(db, AuditName(username), AuditEvents.SessionRefused(reason, ip?.ToString()));
        await db.SaveChangesAsync();
    }

    private bool FirstForSession(string? username, string? stamp, string reason) =>
        _sessionEnded.ShouldLog(CleanName(username) + "|" + (stamp ?? "") + "|" + reason, _time.GetUtcNow().UtcDateTime);

    /// <summary>The name in the audit log: the cleaned name, or the key for unknown when there is none.</summary>
    public static string AuditName(string? username) => username is null ? AuditWho.Unknown : AuditWho.Name(CleanName(username));

    /// <summary>A user name as it may appear in the audit log: lower case, no control characters, at most 64 characters.</summary>
    public static string CleanName(string? name)
    {
        var s = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim().ToLowerInvariant();
        return s.Length > MaxNameLength ? s[..MaxNameLength] : s;
    }

    /// <summary>
    /// Adds an audit line for an attempt without a known account, within the limit per minute: first a summary of
    /// what the previous minute did not log, then the line itself, or once a "limit reached" line. False = nothing added.
    /// </summary>
    private bool AddThrottled(AppDbContext db, string who, AuditEvent e)
    {
        var d = _throttle.Next(_time.GetUtcNow().UtcDateTime);
        if (d.SuppressedBefore > 0)
            Audit.Add(db, AuditWho.System, AuditEvents.LoginAuditSummary(d.SuppressedBefore));
        if (d.Log) Audit.Add(db, who, e);
        else if (d.LimitReached)
            Audit.Add(db, AuditWho.System, AuditEvents.LoginAuditLimit(UnauthenticatedLinesPerMinute));
        return d.SuppressedBefore > 0 || d.Log || d.LimitReached;
    }

    /// <summary>A new random security stamp: 128 bits, as hexadecimal text.</summary>
    public static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>
    /// Is a running session of this account still valid? Only when the account exists, is active, has
    /// the same role and the same security stamp as the session. A lockout after wrong passwords does not end a
    /// running session: anyone can cause a lockout by typing a wrong password, so that would let anybody end the
    /// session of an admin. Read fresh from the database on every request.
    /// </summary>
    public async Task<LocalSessionCheck> CheckSessionAsync(string? username, string? role, string? stamp)
    {
        if (string.IsNullOrEmpty(stamp)) return LocalSessionCheck.NoStamp;
        await using var db = await _factory.CreateDbContextAsync();
        var key = (username ?? "").Trim().ToLowerInvariant();
        var user = await db.LocalUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Username == key);
        if (user is null || !user.Active || user.Role != role || user.SecurityStamp == ""
            || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(user.SecurityStamp), System.Text.Encoding.ASCII.GetBytes(stamp)))
            return LocalSessionCheck.Changed;
        return LocalSessionCheck.Valid;
    }

    /// <summary>Admin session ended because the account changed, or because it has no stamp yet.</summary>
    public async Task LogSessionChangedAsync(string? username, LocalSessionCheck check, string? stamp = null)
    {
        if (!FirstForSession(username, stamp, check.ToString())) return;
        await using var db = await _factory.CreateDbContextAsync();
        Audit.Add(db, AuditName(username), AuditEvents.SessionEnded(check == LocalSessionCheck.NoStamp ? AuditLoginCodes.NoStamp : AuditLoginCodes.AccountChanged));
        await db.SaveChangesAsync();
    }

    public async Task<LocalUser?> FindAsync(string username)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var key = username.Trim().ToLowerInvariant();
        return await db.LocalUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Username == key);
    }

    /// <summary>
    /// Checks a local login. Error "Invalid" for a wrong combination, an unknown user and a locked account alike,
    /// so the answer does not reveal whether a user name exists.
    /// </summary>
    public async Task<(LocalUser? User, string? Error)> LoginAsync(string username, string password)
    {
        var key = username.Trim().ToLowerInvariant();
        var who = AuditName(username);
        int? id;
        await using (var lookup = await _factory.CreateDbContextAsync())
            id = await lookup.LocalUsers.AsNoTracking().Where(u => u.Username == key && u.Active).Select(u => (int?)u.Id).FirstOrDefaultAsync();
        if (id is null)
        {
            await using var db = await _factory.CreateDbContextAsync();
            PasswordHasher.Verify(password, DummyHash);   // same computing time, so you cannot tell whether the user exists
            if (AddThrottled(db, who, AuditEvents.LoginFailedUnknownUser())) await db.SaveChangesAsync();
            return (null, "Invalid");
        }

        var gate = _accountLocks.GetOrAdd(id.Value, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try { return await LoginLockedAsync(id.Value, password, who); }
        finally { gate.Release(); }
    }

    /// <summary>The attempt itself, inside the lock of the account: read fresh, check, count and save as one step.</summary>
    private async Task<(LocalUser? User, string? Error)> LoginLockedAsync(int id, string password, string who)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        await using var db = await _factory.CreateDbContextAsync();
        var user = await db.LocalUsers.FirstOrDefaultAsync(u => u.Id == id);
        if (user is null || !user.Active)
        {
            PasswordHasher.Verify(password, DummyHash);
            if (AddThrottled(db, who, AuditEvents.LoginFailedUnknownUser())) await db.SaveChangesAsync();
            return (null, "Invalid");
        }
        if (user.LockedUntilUtc > now)
        {
            // Logged once when the lock started ("account geblokkeerd"); further attempts add no lines.
            PasswordHasher.Verify(password, DummyHash);
            return (null, "Invalid");
        }
        if (!PasswordHasher.Verify(password, user.PasswordHash))
        {
            user.FailedCount++;
            Audit.Add(db, who, AuditEvents.LoginFailed(user.FailedCount, MaxFailures));
            if (user.FailedCount >= MaxFailures)
            {
                user.LockedUntilUtc = now + LockTime;
                user.FailedCount = 0;
                Audit.Add(db, who, AuditEvents.LoginLocked(LockTime.TotalMinutes));
            }
            await db.SaveChangesAsync();
            return (null, "Invalid");
        }

        user.FailedCount = 0;
        user.LockedUntilUtc = null;
        user.LastLoginUtc = now;
        if (user.SecurityStamp == "") user.SecurityStamp = NewStamp();   // a row from before the security stamp
        Audit.Add(db, who, AuditEvents.LoginSucceeded());
        await db.SaveChangesAsync();
        return (user, null);
    }

    /// <summary>The user changes their own password. Returns a Dutch message or null.</summary>
    public async Task<string?> ChangePasswordAsync(string username, string oldPassword, string newPassword)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var key = username.Trim().ToLowerInvariant();
        var user = await db.LocalUsers.FirstOrDefaultAsync(u => u.Username == key && u.Active);
        if (user is null || !PasswordHasher.Verify(oldPassword, user.PasswordHash)) return "Het huidige wachtwoord klopt niet.";
        if (oldPassword == newPassword) return "Kies een ander wachtwoord dan het huidige.";
        var policy = PasswordHasher.CheckPolicy(newPassword, key);
        if (policy != null) return policy;

        user.PasswordHash = PasswordHasher.Hash(newPassword);
        user.MustChangePassword = false;
        user.SecurityStamp = NewStamp();   // other sessions of this account end
        Audit.Add(db, AuditWho.Name(key), AuditEvents.PasswordChanged());
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>The refusal for this name before the password is asked: only for an account that does not exist yet.</summary>
    public async Task<string?> CheckNewNameAsync(string username)
    {
        var key = username.Trim().ToLowerInvariant();
        if (CommandLine.CheckNewAccountName(key) is not { } refused) return null;
        await using var db = await _factory.CreateDbContextAsync();
        return await db.LocalUsers.AnyAsync(u => u.Username == key) ? null : refused;
    }

    /// <summary>Creates a local user or resets the password (command line); it must be changed at the first login.</summary>
    public async Task<CreateOrResetResult> CreateOrResetAsync(string username, string displayName, string email, string role, string password)
    {
        var key = username.Trim().ToLowerInvariant();
        var policy = PasswordHasher.CheckPolicy(password, key);
        if (policy != null) return new CreateOrResetResult(policy, null);

        await using var db = await _factory.CreateDbContextAsync();
        var user = await db.LocalUsers.FirstOrDefaultAsync(u => u.Username == key);
        string? previousRole = null;
        if (user is null)
        {
            // Only a new account: an existing one with such a name keeps working.
            if (CommandLine.CheckNewAccountName(key) is { } refused) return new CreateOrResetResult(refused, null);
            user = new LocalUser { Username = key, DisplayName = displayName, Email = email, Role = role };
            db.LocalUsers.Add(user);
        }
        else if (user.Role != role)
        {
            // The command is the emergency way in: the account gets the requested role, and the audit log says so.
            previousRole = user.Role;
            user.Role = role;
            Audit.Add(db, AuditWho.CommandLine, AuditEvents.AccountRoleChanged(key, previousRole, role));
        }
        user.PasswordHash = PasswordHasher.Hash(password);
        user.MustChangePassword = true;
        user.Active = true;
        user.FailedCount = 0;
        user.LockedUntilUtc = null;
        // New password, perhaps another role or active again: every running session of this account ends.
        user.SecurityStamp = NewStamp();
        Audit.Add(db, AuditWho.CommandLine, AuditEvents.AccountCreatedOrReset(key));
        await db.SaveChangesAsync();
        return new CreateOrResetResult(null, previousRole);
    }
}

/// <summary>Outcome of the check of a running local session against the account.</summary>
public enum LocalSessionCheck { Valid, Changed, NoStamp }

/// <summary>Outcome of CreateOrResetAsync: an error text, or success with the old role if it was changed.</summary>
public record CreateOrResetResult(string? Error, string? PreviousRole);
