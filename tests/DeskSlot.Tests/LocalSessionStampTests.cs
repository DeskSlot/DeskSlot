using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// The security stamp of a local account: a running session stays valid only while
/// the account has the same stamp, role and status. Every change of password, role or status ends it; a new session works.
/// </summary>
public class LocalSessionStampTests
{
    private const string Password = "Proef-wachtwoord-2026!";
    private const string NewPassword = "Nieuw-proef-wachtwoord-2026!";

    /// <summary>A logged-in account: the stamp and role the session would carry.</summary>
    private static async Task<(LocalAccounts Accounts, string Stamp, string Role)> SessionAsync(TestEnv e, string name, string role = Roles.Admin)
    {
        var accounts = new LocalAccounts(e.Factory, e.Time);
        Assert.Null((await accounts.CreateOrResetAsync(name, name, "", role, Password)).Error);
        var (user, error) = await accounts.LoginAsync(name, Password);
        Assert.Null(error);
        return (accounts, user!.SecurityStamp, user.Role);
    }

    private static async Task ChangeAsync(TestEnv e, string name, Action<LocalUser> change)
    {
        using var db = e.Factory.CreateDbContext();
        change(await db.LocalUsers.SingleAsync(u => u.Username == name));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task An_unchanged_account_keeps_its_session()
    {
        using var e = new TestEnv();
        var (a, stamp, role) = await SessionAsync(e, "ongewijzigd");
        Assert.Equal(LocalSessionCheck.Valid, await a.CheckSessionAsync("ongewijzigd", role, stamp));
        Assert.Equal(LocalSessionCheck.Valid, await a.CheckSessionAsync("  ONGEWIJZIGD ", role, stamp));   // the name as stored
    }

    [Fact]
    public async Task A_password_change_ends_the_session_and_a_new_session_works()
    {
        using var e = new TestEnv();
        var (a, stamp, role) = await SessionAsync(e, "wwwissel");
        Assert.Null(await a.ChangePasswordAsync("wwwissel", Password, NewPassword));
        Assert.Equal(LocalSessionCheck.Changed, await a.CheckSessionAsync("wwwissel", role, stamp));
        var (user, _) = await a.LoginAsync("wwwissel", NewPassword);
        Assert.Equal(LocalSessionCheck.Valid, await a.CheckSessionAsync("wwwissel", user!.Role, user.SecurityStamp));
    }

    [Fact]
    public async Task A_reset_or_a_role_change_with_the_command_ends_the_session()
    {
        using var e = new TestEnv();
        var (a, stamp, role) = await SessionAsync(e, "reset");
        Assert.Null((await a.CreateOrResetAsync("reset", "reset", "", Roles.Admin, Password)).Error);
        Assert.Equal(LocalSessionCheck.Changed, await a.CheckSessionAsync("reset", role, stamp));

        var (b, deskStamp, deskRole) = await SessionAsync(e, "balierol", Roles.Desk);
        Assert.Equal(Roles.Desk, (await b.CreateOrResetAsync("balierol", "balierol", "", Roles.Admin, Password)).PreviousRole);
        Assert.Equal(LocalSessionCheck.Changed, await b.CheckSessionAsync("balierol", deskRole, deskStamp));
    }

    [Fact]
    public async Task Another_role_or_not_active_in_the_database_ends_the_session_even_with_the_same_stamp()
    {
        using var e = new TestEnv();
        var (a, stamp, role) = await SessionAsync(e, "status");
        await ChangeAsync(e, "status", u => u.Role = Roles.Desk);
        Assert.Equal(LocalSessionCheck.Changed, await a.CheckSessionAsync("status", role, stamp));
        await ChangeAsync(e, "status", u => { u.Role = Roles.Admin; u.Active = false; });
        Assert.Equal(LocalSessionCheck.Changed, await a.CheckSessionAsync("status", role, stamp));
    }

    [Fact]
    public async Task A_removed_account_a_session_without_stamp_and_an_empty_stamp_are_refused()
    {
        using var e = new TestEnv();
        var (a, stamp, role) = await SessionAsync(e, "weg");
        Assert.Equal(LocalSessionCheck.NoStamp, await a.CheckSessionAsync("weg", role, null));
        Assert.Equal(LocalSessionCheck.NoStamp, await a.CheckSessionAsync("weg", role, ""));
        Assert.Equal(LocalSessionCheck.Changed, await a.CheckSessionAsync("weg", role, stamp + "0"));
        // A row from before the stamp (empty): no session matches it, and the next login gives it one.
        await ChangeAsync(e, "weg", u => u.SecurityStamp = "");
        Assert.Equal(LocalSessionCheck.Changed, await a.CheckSessionAsync("weg", role, stamp));
        var (user, _) = await a.LoginAsync("weg", Password);
        Assert.Matches("^[0-9A-F]{32}$", user!.SecurityStamp);
        using (var db = e.Factory.CreateDbContext())
        {
            db.LocalUsers.Remove(await db.LocalUsers.SingleAsync(u => u.Username == "weg"));
            await db.SaveChangesAsync();
        }
        Assert.Equal(LocalSessionCheck.Changed, await a.CheckSessionAsync("weg", role, user.SecurityStamp));
    }

    [Fact]
    public async Task A_lockout_after_wrong_passwords_keeps_the_session()
    {
        using var e = new TestEnv();
        var (a, stamp, role) = await SessionAsync(e, "slot");
        for (var i = 0; i < 5; i++) await a.LoginAsync("slot", "fout-wachtwoord-1234");
        Assert.NotNull((await a.FindAsync("slot"))!.LockedUntilUtc);
        Assert.Equal(LocalSessionCheck.Valid, await a.CheckSessionAsync("slot", role, stamp));
    }

    [Fact]
    public async Task Ending_a_session_writes_one_audit_line_with_the_reason()
    {
        using var e = new TestEnv();
        var a = new LocalAccounts(e.Factory, e.Time);
        await a.LogSessionChangedAsync("Beheer", LocalSessionCheck.Changed);
        await a.LogSessionChangedAsync("beheer", LocalSessionCheck.NoStamp);
        using var db = e.Factory.CreateDbContext();
        var lines = db.AuditLog.Where(x => x.Action == AuditKeys.SessionEnded).OrderBy(x => x.Id).ToList();
        Assert.Equal(new[] { AuditTexts.SessionAccountChanged, AuditTexts.SessionWithoutStamp }, lines.Select(x => x.Text()));
        Assert.All(lines, x => Assert.Equal("beheer", x.Who));
    }

    /// <summary>Two simultaneous requests of one ended session give one audit line; another session
    /// (another stamp) and the same session after a minute each give their own line.</summary>
    [Fact]
    public async Task An_ended_session_gives_one_audit_line_also_with_simultaneous_requests()
    {
        using var e = new TestEnv();
        var a = new LocalAccounts(e.Factory, e.Time);
        var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(async () => { start.Wait(); await a.LogSessionChangedAsync("Beheer", LocalSessionCheck.Changed, "STEMPEL1"); })).ToList();
        start.Set();
        await Task.WhenAll(tasks);
        await a.LogSessionEndedAsync("beheer", "IpNotAllowed", null, "STEMPEL1");
        await a.LogSessionEndedAsync("beheer", "IpNotAllowed", null, "STEMPEL1");
        await a.LogSessionChangedAsync("beheer", LocalSessionCheck.Changed, "STEMPEL2");
        e.Time.Now += LocalAccounts.SessionEndedInterval;
        await a.LogSessionChangedAsync("beheer", LocalSessionCheck.Changed, "STEMPEL1");
        using var db = e.Factory.CreateDbContext();
        var lines = db.AuditLog.Where(x => x.Action == AuditKeys.SessionEnded).ToList();
        Assert.Equal(4, lines.Count);
        Assert.Equal(3, lines.Count(x => x.Text() == AuditTexts.SessionAccountChanged));
    }
}
