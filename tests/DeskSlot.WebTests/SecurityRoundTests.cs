using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// A running local admin session ends at its next request when the account changes:
/// another password, another role, not active any more, or a reset with --create-admin. A lockout does not end it.
/// </summary>
[Collection(WebCollection.Name)]
public class LocalSessionStampTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public LocalSessionStampTests(ProductionApp app) => _app = app;

    private const string Password = "Proef-wachtwoord-2026!";
    private const string NewPassword = "Nieuw-proef-wachtwoord-2026!";
    private const string Third = "Derde-proef-wachtwoord-2026!";

    private HttpClient Browser() => _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    // Every login from its own address, so the login limit per address (10 per minute) does not interfere.
    private static int _address;
    private static Task<HttpResponseMessage> Login(HttpClient c, string name, string password) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = name, password }, $"192.0.2.{100 + Interlocked.Increment(ref _address)}"));

    private static async Task<HttpStatusCode> Rules(HttpClient c) =>
        (await c.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).StatusCode;

    /// <summary>Two browsers with a session of the same account, both with rights (the password changed once).</summary>
    private async Task<(HttpClient First, HttpClient Second)> TwoSessionsAsync(string name, string role = Roles.Admin)
    {
        Assert.Null((await _app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync(name, name, "", role, Password)).Error);
        var first = Browser();
        Assert.Equal(HttpStatusCode.OK, (await Login(first, name, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", new { old = Password, @new = NewPassword }, AdminSession.Address))).StatusCode);
        var second = Browser();
        Assert.Equal(HttpStatusCode.OK, (await Login(second, name, NewPassword)).StatusCode);
        return (first, second);
    }

    private async Task ChangeAsync(string name, Action<LocalUser> change)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        change(await db.LocalUsers.SingleAsync(u => u.Username == name));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_password_change_in_one_browser_ends_the_session_in_the_other_but_not_its_own()
    {
        var (first, second) = await TwoSessionsAsync("stempelww");
        Assert.Equal(HttpStatusCode.OK, await Rules(first));
        Assert.Equal(HttpStatusCode.OK, (await second.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", new { old = NewPassword, @new = Third }, AdminSession.Address))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Rules(second));          // the browser that changed it keeps working
        Assert.Equal(HttpStatusCode.Unauthorized, await Rules(first)); // the other one is signed out
        Assert.Equal(HttpStatusCode.Unauthorized, await Rules(first)); // and stays signed out
        var line = (await Limits.AuditAsync(_app, AuditTexts.SessionEndedText)).Last(a => a.Who == "stempelww");
        Assert.Equal(AuditTexts.SessionAccountChanged, line.Details);
        // A new session with the new password works.
        Assert.Equal(HttpStatusCode.OK, (await Login(first, "stempelww", Third)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Rules(first));
    }

    [Fact]
    public async Task A_reset_with_create_admin_ends_every_running_session()
    {
        var (first, second) = await TwoSessionsAsync("stempelreset");
        Assert.Null((await _app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync("stempelreset", "stempelreset", "", Roles.Admin, Password)).Error);
        Assert.Equal(HttpStatusCode.Unauthorized, await Rules(first));
        Assert.Equal(HttpStatusCode.Unauthorized, await Rules(second));
    }

    [Fact]
    public async Task A_role_change_ends_the_session()
    {
        var (first, _) = await TwoSessionsAsync("stempelrol", Roles.Desk);
        Assert.Equal(HttpStatusCode.OK, (await first.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day", address: AdminSession.Address))).StatusCode);
        // --create-admin gives the account the admin role (and a new stamp): the desk session ends.
        Assert.Equal(Roles.Desk, (await _app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync("stempelrol", "stempelrol", "", Roles.Admin, Password)).PreviousRole);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day", address: AdminSession.Address))).StatusCode);
    }

    [Fact]
    public async Task A_role_or_status_changed_in_the_database_also_ends_the_session()
    {
        // There is no screen for this yet (local user management), so the database is changed directly:
        // the session check compares role and status too, not only the stamp.
        var (first, second) = await TwoSessionsAsync("stempelstatus");
        await ChangeAsync("stempelstatus", u => u.Role = Roles.Desk);
        Assert.Equal(HttpStatusCode.Unauthorized, await Rules(first));

        var (third, _) = await TwoSessionsAsync("stempelactief");
        await ChangeAsync("stempelactief", u => u.Active = false);
        Assert.Equal(HttpStatusCode.Unauthorized, await Rules(third));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(third, "stempelactief", NewPassword)).StatusCode);
    }

    [Fact]
    public async Task A_lockout_after_wrong_passwords_does_not_end_a_running_session()
    {
        // Anyone can cause a lockout by typing a wrong password; that must not let anybody end the session of an admin.
        var (first, _) = await TwoSessionsAsync("stempelslot");
        var stranger = Browser();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(stranger, "stempelslot", "fout-wachtwoord-1234")).StatusCode);
        Assert.Contains(await Limits.AuditAsync(_app, AuditTexts.LoginLockedText), a => a.Who == "stempelslot");
        Assert.Equal(HttpStatusCode.OK, await Rules(first));
    }

    [Fact]
    public async Task Each_password_change_gives_a_new_random_stamp()
    {
        var accounts = _app.Services.GetRequiredService<LocalAccounts>();
        Assert.Null((await accounts.CreateOrResetAsync("stempelwaarde", "stempelwaarde", "", Roles.Admin, Password)).Error);
        var a = (await accounts.FindAsync("stempelwaarde"))!.SecurityStamp;
        Assert.Null(await accounts.ChangePasswordAsync("stempelwaarde", Password, NewPassword));
        var b = (await accounts.FindAsync("stempelwaarde"))!.SecurityStamp;
        Assert.Matches("^[0-9A-F]{32}$", a);
        Assert.Matches("^[0-9A-F]{32}$", b);
        Assert.NotEqual(a, b);
    }
}

/// <summary>For SSO users rights follow the app at the next request: also taking a role away.</summary>
[Collection(WebCollection.Name)]
public class SsoRoleRemovedTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoRoleRemovedTests(SsoApp app) => _app = app;

    [Fact]
    public async Task Taking_the_admin_role_away_counts_at_the_next_request()
    {
        var (sso, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZrolweg0AAECAwQFBgc="));
        var admin = await AdminSession.LoginAsync(_app, "rolwegbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.User)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        // still an ordinary user of the booking screens
        Assert.NotNull(await UserAdmin.Me(sso));
    }
}

/// <summary>
/// The name of an SSO admin is the user name plus the internal id; the limits per admin count
/// per internal id. Two users with the same user name (two forests) stay apart, and a new user name keeps the counter.
/// </summary>
[Collection(WebCollection.Name)]
public class SsoAdminNameTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoAdminNameTests(SsoApp app) => _app = app;

    private static Task<HttpResponseMessage> Preview(HttpClient c) => UserAdmin.Send(c, HttpMethod.Get, "/api/admin/retention/preview");

    [Fact]
    public async Task Same_user_name_two_ids_apart_in_the_audit_log_and_in_the_limits()
    {
        // Same samaccountname "cZZdu" (the user name) for two different keys: as with two forests.
        var claimsA = UserAdmin.Claims("ZZdubbelA0AAECAwQ=");
        var claimsB = UserAdmin.Claims("ZZdubbelB0AAECAwQ=");
        var (a, idA) = await UserAdmin.SsoUser(_app, claimsA);
        var (b, idB) = await UserAdmin.SsoUser(_app, claimsB);
        Assert.NotEqual(idA, idB);
        var admin = await AdminSession.LoginAsync(_app, "dubbelbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, idA, Roles.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, idB, Roles.Admin)).StatusCode);

        // The audit log: user name plus internal id, so the two are told apart.
        var (_, target) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZdoelwit0AAECAwQ="));
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(a, target, Roles.Desk)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(b, target, Roles.User)).StatusCode);
        var who = (await UserAdmin.Audit(_app, AuditTexts.UserRoleChangedText)).TakeLast(2).Select(x => x.Who).ToList();
        Assert.Equal(new[] { $"sso:cZZdu (id {idA})", $"sso:cZZdu (id {idB})" }, who);

        // The limit per admin counts per internal id: A uses it up, B with the same user name is not affected.
        for (var i = 0; i < RateLimits.RetentionPreviewsPerAdmin; i++) Assert.Equal(HttpStatusCode.OK, (await Preview(a)).StatusCode);
        await Limits.AssertTooMany(await Preview(a));
        Assert.Equal(HttpStatusCode.OK, (await Preview(b)).StatusCode);

        // A new user name for A (signed in again): still the same counter, and the new name in the audit log.
        claimsA["samaccountname"] = "nieuwenaam";
        var (renamed, sameId) = await UserAdmin.SsoUser(_app, claimsA);
        Assert.Equal(idA, sameId);
        await Limits.AssertTooMany(await Preview(renamed));
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(renamed, target, Roles.Desk)).StatusCode);
        Assert.Equal($"sso:nieuwenaam (id {idA})", (await UserAdmin.Audit(_app, AuditTexts.UserRoleChangedText)).Last().Who);
    }

    [Fact]
    public void Without_a_user_name_the_name_is_the_id_only()
    {
        Assert.Equal("sso:(id abc)", AppUserRules.AdminName(null, "abc"));
        Assert.Equal("sso:(id abc)", AppUserRules.AdminName("  ", "abc"));
        Assert.Equal("sso:jan.jansen (id abc)", AppUserRules.AdminName("jan.jansen", "abc"));
    }
}

/// <summary>The limit of the SSO sign-in route: per address, sliding, /sso/login and the return together.</summary>
[Collection(WebCollection.Name)]
public class SsoLoginLimitTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public SsoLoginLimitTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Above_the_limit_the_sign_in_route_gives_429_with_a_page_and_another_address_is_not_affected()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        HttpRequestMessage Get(string path, string address) => Limits.Request(HttpMethod.Get, path, address: address);
        // SSO is off in this app, so every request gets the page "staat uit" (404); the limit comes first and counts them.
        // Half to /sso/login and half to the return address, from one address (behind the ZTNA firewall: everybody).
        const int workers = 8;
        var wrong = await Task.WhenAll(Enumerable.Range(0, workers).Select(async w =>
        {
            var n = 0;
            for (var i = w; i < RateLimits.SsoLoginPerAddress; i += workers)
            {
                using var r = await client.SendAsync(Get(i % 2 == 0 ? Sso.LoginPath + "?returnUrl=%2F" : Sso.CallbackPath, "192.0.2.40"));
                if (r.StatusCode == HttpStatusCode.TooManyRequests) n++;
            }
            return n;
        }));
        Assert.Equal(0, wrong.Sum());
        var refused = await client.SendAsync(Get(Sso.LoginPath, "192.0.2.40"));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("60", refused.Headers.RetryAfter?.ToString());
        Assert.Contains(System.Net.WebUtility.HtmlEncode(OidcTexts.TooMany), await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Get(Sso.CallbackPath, "192.0.2.40"))).StatusCode);
        // another address, and the rest of the app from the same address, are not affected
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.SendAsync(Get(Sso.LoginPath, "192.0.2.41"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get("/api/organization", "192.0.2.40"))).StatusCode);
        Assert.Contains("Limiet sso-login-per-address geraakt", Assert.Single(_app.Logs.Messages(Limits.Category)));
    }
}

/// <summary>One signed-in user with a loop cannot use up the shared ceiling per address.</summary>
[Collection(WebCollection.Name)]
public class UserApiPerUserLimitTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public UserApiPerUserLimitTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task One_user_is_limited_and_another_user_from_the_same_address_is_not()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        for (var i = 0; i < RateLimits.UserApiPerUser; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", address: "192.0.2.50", sam: "LUSA"))).StatusCode);
        await Limits.AssertTooMany(await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/services", address: "192.0.2.50", sam: "LUSA")));
        // another user from the same address goes on
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", address: "192.0.2.50", sam: "LUSB"))).StatusCode);
        Assert.Contains("Limiet user-api-per-user geraakt", Assert.Single(_app.Logs.Messages(Limits.Category)));
    }
}

/// <summary>Outside Development there is no automatic test user: visitors without a session are not under the limit per user.</summary>
[Collection(WebCollection.Name)]
public class UserApiPerUserVisitorTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public UserApiPerUserVisitorTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Requests_without_a_user_do_not_share_one_counter_of_the_limit_per_user()
    {
        // Behind the ZTNA firewall that one counter would be every visitor of the choice screen together.
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        for (var i = 0; i < RateLimits.UserApiPerUser + 10; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/organization", address: "192.0.2.51"))).StatusCode);
        Assert.Empty(_app.Logs.Messages(Limits.Category));
    }
}

/// <summary>The app never trusts X-Forwarded-For: a forged header changes nothing.</summary>
[Collection(WebCollection.Name)]
public class ForwardedHeaderTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public ForwardedHeaderTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task A_forged_forwarded_address_does_not_pass_the_ip_restriction_and_is_not_logged()
    {
        var set = await _app.Services.GetRequiredService<PortalSettings>().SetIpRestrictionAsync(new[] { "127.0.0.1/32" }, "test");
        Assert.True(set.Ok);
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var r = Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = "doorstuur", password = "fout-wachtwoord-1234" }, "198.51.100.7");
        r.Headers.Add("X-Forwarded-For", "127.0.0.1");
        r.Headers.Add("X-Real-IP", "127.0.0.1");
        r.Headers.Add("Forwarded", "for=127.0.0.1");
        var response = await client.SendAsync(r);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("IpNotAllowed", await response.Content.ReadAsStringAsync());
        var line = (await Limits.AuditAsync(_app, AuditTexts.LoginRefusedText)).Last();
        Assert.Contains("198.51.100.7", line.Details);
        Assert.DoesNotContain("127.0.0.1", line.Details);
        // also the settings tab shows the address of the connection
        var settings = (await (await (await AdminSessionFrom(client)).SendAsync(Forwarded(Limits.Request(HttpMethod.Get, "/api/admin/settings", address: "127.0.0.1"), "192.0.2.99"))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("127.0.0.1", (string)settings["clientIp"]!);
    }

    private async Task<HttpClient> AdminSessionFrom(HttpClient _) => await AdminSession.LoginAsync(_app, "doorstuurbeheer");

    private static HttpRequestMessage Forwarded(HttpRequestMessage r, string address)
    {
        r.Headers.Add("X-Forwarded-For", address);
        return r;
    }
}
