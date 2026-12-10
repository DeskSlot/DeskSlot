using System.Net;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

public class AuditThrottleTests
{
    private static readonly DateTime T0 = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void After_the_limit_one_limit_line_then_a_summary_in_the_next_window()
    {
        var t = new AuditThrottle(3, TimeSpan.FromMinutes(1));
        var first = Enumerable.Range(0, 6).Select(i => t.Next(T0.AddSeconds(i))).ToList();
        Assert.Equal(3, first.Count(d => d.Log));
        Assert.Single(first, d => d.LimitReached);
        var next = t.Next(T0.AddMinutes(1));
        Assert.True(next.Log);
        Assert.Equal(3, next.SuppressedBefore);
    }

    [Fact]
    public async Task Simultaneous_attempts_never_exceed_the_limit()
    {
        var t = new AuditThrottle(20, TimeSpan.FromMinutes(1));
        var results = await Task.WhenAll(Enumerable.Range(0, 500).Select(_ => Task.Run(() => t.Next(T0))));
        Assert.Equal(20, results.Count(d => d.Log));
        Assert.Single(results, d => d.LimitReached);
    }
}

public class LocalAccountsTests
{
    private const string Password = "Proef-wachtwoord-2026!";
    private const int Limit = 20;   // audit lines per minute for unknown users and refused addresses together

    private static async Task<LocalAccounts> WithUser(TestEnv e, string name = "beheerder")
    {
        var accounts = new LocalAccounts(e.Factory, e.Time);
        Assert.Null((await accounts.CreateOrResetAsync(name, name, "", Roles.Admin, Password)).Error);
        return accounts;
    }

    private static List<AuditEntry> Audit(TestEnv e)
    {
        using var db = e.Factory.CreateDbContext();
        return db.AuditLog.OrderBy(a => a.Id).ToList().Select(a => a.Shown()).ToList();
    }

    private static int LoginLines(TestEnv e) => Audit(e).Count(a => a.Who != AuditWho.CommandLine);

    [Fact]
    public async Task Unknown_user_is_refused_with_one_audit_line()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        var (user, error) = await accounts.LoginAsync("bestaatniet", Password);
        Assert.Null(user);
        Assert.Equal("Invalid", error);
        var line = Assert.Single(Audit(e));
        Assert.Equal("bestaatniet", line.Who);
        Assert.Equal("lokale login mislukt", line.Action);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_until_the_lock_time_has_passed()
    {
        using var e = new TestEnv();
        var accounts = await WithUser(e);
        for (var i = 1; i <= 5; i++) Assert.Equal("Invalid", (await accounts.LoginAsync("beheerder", "fout-wachtwoord-123456")).Error);
        Assert.Contains(Audit(e), a => a.Action == "lokale login mislukt" && a.Details == "poging 5 van 5");
        Assert.Single(Audit(e), a => a.Action == "account geblokkeerd");

        // Locked: even the right password does not work, and the answer is the same as for a wrong combination.
        var (locked, error) = await accounts.LoginAsync("beheerder", Password);
        Assert.Null(locked);
        Assert.Equal("Invalid", error);

        e.Time.Now = e.Time.Now.AddMinutes(15);
        var (user, error2) = await accounts.LoginAsync("beheerder", Password);
        Assert.Null(error2);
        Assert.NotNull(user);
    }

    [Fact]
    public async Task Attempts_during_a_lock_write_no_new_audit_lines()
    {
        using var e = new TestEnv();
        var accounts = await WithUser(e);
        for (var i = 1; i <= 5; i++) await accounts.LoginAsync("beheerder", "fout-wachtwoord-123456");
        var before = Audit(e).Count;
        for (var i = 0; i < 10; i++) await accounts.LoginAsync("beheerder", i % 2 == 0 ? Password : "fout-wachtwoord-123456");
        Assert.Equal(before, Audit(e).Count);
    }

    [Fact]
    public async Task A_long_user_name_with_control_characters_is_cleaned_in_every_login_audit_line()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        var name = "aan\u0007val\r\n" + new string('x', 500);
        await accounts.LoginAsync(name, Password);
        await accounts.LogRefusedAsync(name, "IpNotAllowed", IPAddress.Parse("198.51.100.7"));
        var lines = Audit(e);
        Assert.Equal(2, lines.Count);
        Assert.All(lines, a =>
        {
            Assert.True(a.Who.Length <= 64, $"Who is {a.Who.Length} tekens");
            Assert.DoesNotContain(a.Who, c => char.IsControl(c));
            Assert.StartsWith("aanval", a.Who);
        });
    }

    [Fact]
    public async Task Unknown_users_and_refused_addresses_are_throttled_with_a_summary()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        for (var i = 0; i < 15; i++) await accounts.LoginAsync($"onbekend{i}", Password);
        for (var i = 0; i < 10; i++) await accounts.LogRefusedAsync($"buiten{i}", "IpNotAllowed", IPAddress.Parse("198.51.100.7"));

        var lines = Audit(e);
        Assert.Equal(Limit + 1, lines.Count);   // 20 attempts plus one "limit reached" line
        Assert.Contains("limiet", lines.Last().Action);

        // Next minute: first a summary with the number of attempts that were not logged, then normal lines again.
        e.Time.Now = e.Time.Now.AddMinutes(1);
        await accounts.LoginAsync("weer-een", Password);
        var after = Audit(e).Skip(lines.Count).ToList();
        Assert.Equal(2, after.Count);
        Assert.Contains("5 pogingen niet apart vastgelegd", after[0].Details);
        Assert.Equal("weer-een", after[1].Who);
    }

    [Fact]
    public async Task Attempts_for_an_existing_user_are_always_logged_even_after_the_limit()
    {
        using var e = new TestEnv();
        var accounts = await WithUser(e);
        for (var i = 0; i < Limit + 5; i++) await accounts.LoginAsync($"onbekend{i}", Password);
        var before = LoginLines(e);

        await accounts.LoginAsync("beheerder", "fout-wachtwoord-123456");
        await accounts.LoginAsync("beheerder", Password);

        var after = Audit(e).Skip(Audit(e).Count - 2).ToList();
        Assert.Equal(before + 2, LoginLines(e));
        Assert.Equal("poging 1 van 5", after[0].Details);
        Assert.Equal("lokale login", after[1].Action);
    }

    [Fact]
    public async Task Create_admin_on_a_desk_account_makes_it_admin_with_an_audit_line()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        Assert.Null((await accounts.CreateOrResetAsync("balie", "balie", "", Roles.Desk, Password)).Error);

        var result = await accounts.CreateOrResetAsync(" Balie ", "balie", "", Roles.Admin, Password);

        Assert.Null(result.Error);
        Assert.Equal(Roles.Desk, result.PreviousRole);
        Assert.Equal(Roles.Admin, (await accounts.FindAsync("balie"))!.Role);
        var line = Assert.Single(Audit(e), a => a.Action == "rol gewijzigd");
        Assert.Equal(AuditWho.CommandLine, line.Who);
        Assert.Equal("balie: rol gewijzigd van Baliemedewerker naar Beheerder (opdrachtregel)", line.Details);
    }

    [Theory]
    [InlineData("sso:jan")]
    [InlineData("jan (id 1a2b)")]
    [InlineData("beheer)")]
    public async Task A_new_account_with_a_colon_or_brackets_is_refused_before_the_password(string name)
    {
        // Such a name looks like an SSO admin in the audit log ("sso:jan (id …)").
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);

        Assert.Equal(CommandLine.NameRefusedText, await accounts.CheckNewNameAsync(name));
        Assert.Equal(CommandLine.NameRefusedText, (await accounts.CreateOrResetAsync(name, name, "", Roles.Admin, Password)).Error);
        Assert.Null(await accounts.FindAsync(name));
        Assert.Empty(Audit(e));
    }

    [Theory]
    [InlineData("beheerder")]
    [InlineData("beheer-nood_2")]
    [InlineData("noodaccount@voorbeeld.nl")]
    public void Ordinary_names_are_allowed(string name) => Assert.Null(CommandLine.CheckNewAccountName(name));

    [Fact]
    public async Task An_existing_account_with_such_a_name_keeps_working()
    {
        // Made before this rule: a reset and a login still work.
        using var e = new TestEnv();
        using (var db = e.Factory.CreateDbContext())
        {
            db.LocalUsers.Add(new LocalUser { Username = "sso:oud", DisplayName = "sso:oud", Role = Roles.Admin, PasswordHash = PasswordHasher.Hash(Password) });
            db.SaveChanges();
        }
        var accounts = new LocalAccounts(e.Factory, e.Time);

        Assert.Null(await accounts.CheckNewNameAsync("sso:oud"));
        Assert.Null((await accounts.CreateOrResetAsync("sso:oud", "sso:oud", "", Roles.Admin, Password)).Error);
        Assert.NotNull(await accounts.FindAsync("sso:oud"));
    }

    [Fact]
    public async Task Create_admin_without_a_role_change_has_no_role_line()
    {
        using var e = new TestEnv();
        var accounts = await WithUser(e);
        var result = await accounts.CreateOrResetAsync("beheerder", "beheerder", "", Roles.Admin, Password);
        Assert.Null(result.PreviousRole);
        Assert.DoesNotContain(Audit(e), a => a.Action == "rol gewijzigd");
    }
    [Fact]
    public async Task Too_many_attempts_gives_one_audit_line_per_address_per_15_minutes()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        var a = IPAddress.Parse("192.0.2.10");
        await accounts.LogTooManyAttemptsAsync(a, false, 10);
        await accounts.LogTooManyAttemptsAsync(a, false, 10);
        await accounts.LogTooManyAttemptsAsync(IPAddress.Parse("192.0.2.11"), true, 100);
        e.Time.Now = e.Time.Now.AddMinutes(14);
        await accounts.LogTooManyAttemptsAsync(a, false, 10);
        var lines = Audit(e).Where(x => x.Action == AuditTexts.TooManyAttemptsText).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal("adres 192.0.2.10: meer dan 10 inlogpogingen per minuut vanaf dit adres; verdere pogingen worden geweigerd (hooguit één regel per adres per 15 minuten)", lines[0].Details);
        Assert.Contains("adres 192.0.2.11: meer dan 100 inlogpogingen per minuut van alle adressen samen", lines[1].Details);
        Assert.All(lines, x => Assert.Equal(AuditWho.System, x.Who));

        e.Time.Now = e.Time.Now.AddMinutes(1);   // 15 minutes after the first line
        await accounts.LogTooManyAttemptsAsync(a, false, 10);
        Assert.Equal(3, Audit(e).Count(x => x.Action == AuditTexts.TooManyAttemptsText));
    }

    [Fact]
    public async Task Too_many_attempts_lines_stay_within_the_limit_per_minute()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        for (var i = 0; i < Limit + 10; i++)
            await accounts.LogTooManyAttemptsAsync(IPAddress.Parse($"192.0.2.{i}"), false, 10);
        Assert.Equal(Limit, Audit(e).Count(x => x.Action == AuditTexts.TooManyAttemptsText));
        Assert.Single(Audit(e), x => x.Action == AuditTexts.LimitReachedText);
    }
    [Fact]
    public async Task A_session_ended_by_the_maximum_duration_gives_one_audit_line()
    {
        using var e = new TestEnv();
        var accounts = new LocalAccounts(e.Factory, e.Time);
        await accounts.LogSessionTooOldAsync("Beheerder", false, 8);
        await accounts.LogSessionTooOldAsync("beheerder", true, 8);
        var lines = Audit(e).Where(x => x.Action == AuditTexts.SessionEndedText).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, x => Assert.Equal("beheerder", x.Who));
        Assert.Equal("maximale sessieduur van 8 uur na het inloggen bereikt; opnieuw inloggen nodig", lines[0].Details);
        Assert.Equal(AuditTexts.SessionWithoutLoginTime, lines[1].Details);
    }
}
