using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>Helpers for the rate limit tests. Every test class has its own app: the limits count per app.</summary>
internal static class Limits
{
    public const string Category = "DeskSlot.RateLimits";

    public static HttpRequestMessage Request(HttpMethod method, string path, object? body = null, string? address = null, string? sam = null)
    {
        var r = new HttpRequestMessage(method, path);
        if (body != null) r.Content = JsonContent.Create(body);
        if (method != HttpMethod.Get) r.Headers.Add(CsrfProtection.HeaderName, CsrfProtection.HeaderValue);
        if (address != null) r.Headers.Add(AppFactory.ClientAddressHeader, address);
        if (sam != null) r.Headers.Add("Cookie", "dev_sam=" + sam);
        return r;
    }

    public static async Task AssertTooMany(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("60", response.Headers.RetryAfter?.ToString());
        Assert.Contains("TooManyRequests", await response.Content.ReadAsStringAsync());
    }

    public static async Task<List<AuditEntry>> AuditAsync(AppFactory app, string action)
    {
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        // As the tab shows them; action is a key or the Dutch text of the tab.
        return (await db.AuditLog.ToListAsync()).Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }
}

[Collection(WebCollection.Name)]
public class LoginLimitTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    private readonly HttpClient _client;

    public LoginLimitTests(ProductionApp app)
    {
        _app = app;
        _client = app.CreateClient();
    }

    private Task<HttpResponseMessage> Login(string address, string username = "bestaat-niet") =>
        _client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username, password = "fout-wachtwoord" }, address));

    [Fact]
    public async Task The_11th_attempt_for_one_name_from_one_address_gives_429_also_from_localhost()
    {
        // 127.0.0.1 on purpose: there is no exception for local requests. The limit is per name and address.
        for (var i = 1; i <= RateLimits.LoginPerAccountAndAddress; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login("127.0.0.1")).StatusCode);
        await Limits.AssertTooMany(await Login("127.0.0.1"));
        await Limits.AssertTooMany(await Login("127.0.0.1"));
        await Limits.AssertTooMany(await Login("127.0.0.1", "  BESTAAT-NIET ")); // the same name after normalising

        // another name from the same address, and the same name from another address, are not affected
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("127.0.0.1", "iemand-anders")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("192.0.2.11")).StatusCode);

        // one audit line for this address (not one per refused attempt), without the name, and one warning in the log
        var line = Assert.Single(await Limits.AuditAsync(_app, AuditTexts.TooManyAttemptsText));
        Assert.Contains("adres 127.0.0.1", line.Details);
        Assert.Contains("10 inlogpogingen per minuut voor één gebruikersnaam vanaf dit adres", line.Details);
        Assert.DoesNotContain("bestaat-niet", line.Details);
        Assert.Contains("Limiet login-per-account-and-address geraakt", Assert.Single(_app.Logs.Messages(Limits.Category)));
    }
}

/// <summary>
/// Behind the ZTNA firewall every colleague has the same address. One person with wrong
/// attempts must not close local login for another account on that address, and the emergency account stays usable.
/// </summary>
[Collection(WebCollection.Name)]
public class SharedAddressLoginTests : IClassFixture<ProductionApp>
{
    private const string Shared = "192.0.2.77";
    private const string Password = "Proef-wachtwoord-2026!";
    private readonly ProductionApp _app;
    public SharedAddressLoginTests(ProductionApp app) => _app = app;

    private async Task<HttpResponseMessage> Login(HttpClient c, string username, string password) =>
        await c.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username, password }, Shared));

    [Fact]
    public async Task Wrong_attempts_of_one_account_do_not_block_another_account_on_the_same_address()
    {
        var accounts = _app.Services.GetRequiredService<LocalAccounts>();
        Assert.Null((await accounts.CreateOrResetAsync("nood-beheer", "Noodtoegang", "", Roles.Admin, Password)).Error);
        Assert.Null((await accounts.CreateOrResetAsync("collega-a", "Collega A", "", Roles.Admin, Password)).Error);
        var other = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var emergency = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        // One colleague types a wrong password ten times (and is locked after five), and then tries a few more times.
        for (var i = 0; i < RateLimits.LoginPerAccountAndAddress; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(other, "collega-a", "fout-wachtwoord")).StatusCode);
        await Limits.AssertTooMany(await Login(other, "collega-a", "fout-wachtwoord"));

        // The emergency account on the same address logs in at once.
        Assert.Equal(HttpStatusCode.OK, (await Login(emergency, "nood-beheer", Password)).StatusCode);

        // Many different wrong names from that address: only above the shared limit per address does it close.
        var refused = 0;
        for (var i = 0; i < RateLimits.LoginPerAddress; i++)
            if ((await Login(other, "naam-" + i, "fout-wachtwoord")).StatusCode == HttpStatusCode.TooManyRequests) refused++;
        Assert.True(refused <= 2 + RateLimits.LoginPerAccountAndAddress, $"{refused} pogingen geweigerd voor de grens per adres");
        Assert.True(RateLimits.LoginPerAddress >= 5 * RateLimits.LoginPerAccountAndAddress, "ruimte voor meerdere mensen op één adres");
    }
}

/// <summary>
/// The emergency access: attempts from an address outside the IP restriction never may try a password, so they
/// must not use up a limit that counts per account or for all addresses together.
/// </summary>
internal static class EmergencyAccess
{
    public const string Password = "Proef-wachtwoord-2026!";
    public const string Allowed = "192.0.2.0/24";

    public static async Task<HttpClient> PrepareAsync(ProductionApp app, string account)
    {
        Assert.True((await app.Services.GetRequiredService<PortalSettings>().SetIpRestrictionAsync(new[] { Allowed }, "test")).Ok);
        Assert.Null((await app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync(account, "Noodtoegang", "", Roles.Admin, Password)).Error);
        return app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
    }

    public static Task<HttpResponseMessage> Login(HttpClient c, string address, string username, string password = "fout-wachtwoord") =>
        c.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username, password }, address));
}

[Collection(WebCollection.Name)]
public class OutsideAddressAccountLimitTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public OutsideAddressAccountLimitTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Attempts_from_outside_the_ip_restriction_with_the_name_of_an_admin_do_not_close_his_login()
    {
        var c = await EmergencyAccess.PrepareAsync(_app, "nood-beheer");
        for (var i = 0; i < RateLimits.LoginPerAccount + 5; i++)
            Assert.Equal(HttpStatusCode.Forbidden, (await EmergencyAccess.Login(c, "198.51.100.10", "nood-beheer")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EmergencyAccess.Login(c, "192.0.2.10", "nood-beheer", EmergencyAccess.Password)).StatusCode);
    }
}

[Collection(WebCollection.Name)]
public class RefusedAttemptUsesNoOtherLimitTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public RefusedAttemptUsesNoOtherLimitTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task An_attempt_refused_per_account_and_address_does_not_use_up_the_limit_per_account()
    {
        var c = await EmergencyAccess.PrepareAsync(_app, "nood-beheer");
        // A name that does not exist, so the lockout after five wrong passwords plays no part.
        for (var i = 0; i < RateLimits.LoginPerAccountAndAddress; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await EmergencyAccess.Login(c, "192.0.2.20", "bestaat-niet")).StatusCode);
        for (var i = 0; i < RateLimits.LoginPerAccount - RateLimits.LoginPerAccountAndAddress; i++)
            await Limits.AssertTooMany(await EmergencyAccess.Login(c, "192.0.2.20", "bestaat-niet"));
        // Only ten attempts were let through, so the limit per account (twenty) still has room on another address.
        Assert.Equal(HttpStatusCode.Unauthorized, (await EmergencyAccess.Login(c, "192.0.2.21", "bestaat-niet")).StatusCode);
    }
}

[Collection(WebCollection.Name)]
public class OutsideAddressTotalLimitTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public OutsideAddressTotalLimitTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Attempts_from_two_addresses_outside_the_ip_restriction_do_not_close_local_login_for_everyone()
    {
        var c = await EmergencyAccess.PrepareAsync(_app, "nood-beheer");
        foreach (var address in new[] { "198.51.100.31", "198.51.100.32" })
            for (var i = 0; i < RateLimits.LoginPerAddress; i++)
                Assert.Equal(HttpStatusCode.Forbidden, (await EmergencyAccess.Login(c, address, "naam-" + i)).StatusCode);
        Assert.True(2 * RateLimits.LoginPerAddress > RateLimits.LoginTotal, "samen meer dan de grens van alle adressen");
        Assert.Equal(HttpStatusCode.OK, (await EmergencyAccess.Login(c, "192.0.2.40", "nood-beheer", EmergencyAccess.Password)).StatusCode);
    }
}

[Collection(WebCollection.Name)]
public class LoginTotalLimitTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;

    public LoginTotalLimitTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Above_100_login_attempts_per_minute_from_all_addresses_together_gives_429()
    {
        var client = _app.CreateClient();
        // Without an IP restriction every address may try. Ten addresses of ten attempts, each with its own name,
        // stay within the limits per address and per account; together they reach the limit of all addresses.
        HttpRequestMessage Attempt(string address, string name) =>
            Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = name, password = "fout-wachtwoord" }, address);
        for (var a = 0; a < RateLimits.LoginTotal / 10; a++)
            for (var i = 0; i < 10; i++)
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Attempt($"192.0.2.{100 + a}", $"naam-{a}-{i}"))).StatusCode);

        await Limits.AssertTooMany(await client.SendAsync(Attempt("192.0.2.200", "nog-een-naam")));
        Assert.Contains("Limiet login-total geraakt", Assert.Single(_app.Logs.Messages(Limits.Category)));
        // The hundred wrong attempts without an account already fill the lines per minute for such attempts, so the
        // audit log grows no faster than that limit (its text is checked in LocalAccountsTests).
        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.True(await db.AuditLog.CountAsync(a => a.Action.StartsWith("login.")) <= LocalAccounts.UnauthenticatedLinesPerMinute + 2);
    }
}

[Collection(WebCollection.Name)]
public class UserLimitTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    private readonly HttpClient _client;

    public UserLimitTests(DevelopmentApp app)
    {
        _app = app;
        _client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string path, string sam, object? body = null) =>
        _client.SendAsync(Limits.Request(method, path, body, sam: sam));

    [Fact]
    public async Task The_booking_limit_counts_per_user_not_per_address()
    {
        // Both users come from the same address; an unknown hold gives 400, but every attempt counts.
        var unknownHold = new { holdId = Guid.NewGuid() };
        for (var i = 0; i < RateLimits.BookingPerUser; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/book", "LIMA", unknownHold)).StatusCode);
        await Limits.AssertTooMany(await Send(HttpMethod.Post, "/api/book", "LIMA", unknownHold));
        // cancelling falls under the same limit
        await Limits.AssertTooMany(await Send(HttpMethod.Post, $"/api/reservations/{Guid.NewGuid()}/cancel", "LIMA"));

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/book", "LIMB", unknownHold)).StatusCode);
        // reading still works for the user who hit the booking limit
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/my-reservations", "LIMA")).StatusCode);
    }

    [Fact]
    public async Task The_hold_limit_counts_per_user()
    {
        var bad = new { serviceId = -1, startUtc = DateTime.UtcNow, replaceReservationId = (Guid?)null };
        for (var i = 0; i < RateLimits.HoldPerUser; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await Send(HttpMethod.Post, "/api/hold", "HOLA", bad)).StatusCode);
        await Limits.AssertTooMany(await Send(HttpMethod.Post, "/api/hold", "HOLA", bad));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await Send(HttpMethod.Post, "/api/hold", "HOLB", bad)).StatusCode);
    }

    [Fact]
    public async Task Normal_booking_and_cancelling_still_work()
    {
        const string sam = "BOEK";
        var services = (await (await Send(HttpMethod.Get, "/api/services", sam)).Content.ReadFromJsonAsync<JsonObject>())!["tiles"]!.AsArray();
        var serviceId = (int)services[0]!["id"]!;
        // the last free day in the window, so cancelling is not refused by the change deadline (24 hours)
        string? date = null;
        var month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        for (var m = 0; m < 4; m++, month = month.AddMonths(1))
        {
            var response = await Send(HttpMethod.Get, $"/api/availability?serviceId={serviceId}&year={month.Year}&month={month.Month}", sam);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            date = (await response.Content.ReadFromJsonAsync<JsonObject>())!["days"]!.AsArray().Select(d => (string?)d).LastOrDefault() ?? date;
        }
        Assert.NotNull(date);
        var slots = (await (await Send(HttpMethod.Get, $"/api/slots?serviceId={serviceId}&date={date}", sam)).Content.ReadFromJsonAsync<JsonArray>())!;
        var hold = await Send(HttpMethod.Post, "/api/hold", sam, new { serviceId, startUtc = (string)slots[0]!["startUtc"]!, replaceReservationId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, hold.StatusCode);
        var holdId = (string)(await hold.Content.ReadFromJsonAsync<JsonObject>())!["holdId"]!;
        var book = await Send(HttpMethod.Post, "/api/book", sam, new { holdId });
        Assert.Equal(HttpStatusCode.OK, book.StatusCode);
        var id = (string)(await book.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/reservations/{id}/cancel", sam)).StatusCode);
    }
}

[Collection(WebCollection.Name)]
public class UserApiCeilingTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;

    public UserApiCeilingTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task Above_the_ceiling_of_user_api_requests_per_minute_from_one_address_gives_429()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        // Many different users behind one address (as behind the ZTNA firewall): together they hit the ceiling. Eight at
        // a time, so all requests fall well within one minute (the window of the limit).
        const int workers = 8;
        var statuses = await Task.WhenAll(Enumerable.Range(0, workers).Select(async w =>
        {
            var wrong = 0;
            for (var i = w; i < RateLimits.UserApiPerAddress; i += workers)
            {
                using var response = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", address: "192.0.2.20", sam: "U" + (char)('A' + i % 26) + (char)('A' + i / 26 % 26)));
                if (response.StatusCode != HttpStatusCode.OK) wrong++;
            }
            return wrong;
        }));
        Assert.Equal(0, statuses.Sum());
        await Limits.AssertTooMany(await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/services", address: "192.0.2.20", sam: "NIEUW")));
        // another address is not affected
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", address: "192.0.2.21", sam: "NIEUW"))).StatusCode);
        Assert.Contains("Limiet user-api-per-address geraakt", Assert.Single(_app.Logs.Messages(Limits.Category)));
    }
}

[Collection(WebCollection.Name)]
public class PasswordLimitTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;

    public PasswordLimitTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task The_6th_password_change_in_a_minute_gives_429()
    {
        const string password = "Proef-wachtwoord-2026!";
        var accounts = _app.Services.GetRequiredService<LocalAccounts>();
        Assert.Null((await accounts.CreateOrResetAsync("limiettest", "Limiet Test", "", Roles.Admin, password)).Error);
        var client = _app.CreateClient();   // keeps the login cookie
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = "limiettest", password }))).StatusCode);

        var wrong = new { old = "fout-oud-wachtwoord", @new = "Nieuw-wachtwoord-2026!" };
        for (var i = 0; i < RateLimits.PasswordPerUser; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", wrong))).StatusCode);
        await Limits.AssertTooMany(await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", wrong)));
    }
}

/// <summary>The values of the limits, so a change is always deliberate (and the documentation is updated).</summary>
public class RateLimitValuesTests
{
    [Fact]
    public void The_limits_are_the_agreed_values()
    {
        int PerMinute(string name) => RateLimits.All.Single(l => l.Name == name).PerMinute;
        Assert.Equal(60, PerMinute("login-per-address"));
        Assert.True(RateLimits.All.Single(l => l.Name == "login-per-address").Sliding);
        Assert.Equal(100, PerMinute("login-total"));
        Assert.Equal(20, PerMinute("login-per-account"));
        Assert.Equal(10, PerMinute("login-per-account-and-address"));
        // After the IP restriction, in this order: per account and address, per account, all addresses together.
        Assert.Equal(["login-per-account-and-address", "login-per-account", "login-total"],
            RateLimits.All.Where(l => l.Group == RateLimits.LoginAccount).Select(l => l.Name).ToArray());
        Assert.Equal(["login-per-address"], RateLimits.All.Where(l => l.Group == RateLimits.Login).Select(l => l.Name).ToArray());
        Assert.True(RateLimits.All.Where(l => l.Key is RateLimits.Key.Account or RateLimits.Key.AccountAndAddress).All(l => l.Sliding));
        Assert.Equal(5, PerMinute("password-per-user"));
        Assert.Equal(30, PerMinute("hold-per-user"));
        Assert.Equal(10, PerMinute("booking-per-user"));
        Assert.Equal(120, PerMinute("lookup-per-user"));
        Assert.Equal(20000, PerMinute("user-api-per-address"));   // 3000 until 31 October 2026 (56)
        Assert.Equal(20, PerMinute("csp-report-per-address"));
        Assert.Equal(200, PerMinute("csp-report-total"));
        Assert.Equal(10, PerMinute("calendar-test-per-admin"));
        Assert.Equal(30, PerMinute("calendar-retry-per-admin"));
        Assert.Equal(10, PerMinute("sso-test-per-admin"));
        Assert.Equal(10, PerMinute("topdesk-test-per-admin"));
        Assert.Equal(10, PerMinute("topdesk-usertest-per-admin"));
        Assert.Equal(20, PerMinute("topdesk-templates-per-admin"));
        Assert.Equal(6, PerMinute("report-pdf-per-user"));
        Assert.Equal(3, PerMinute("backup-run-per-admin"));
        Assert.Equal(10, PerMinute("retention-preview-per-admin"));
        Assert.Equal(3, PerMinute("retention-run-per-admin"));
        Assert.Equal(60, PerMinute("health-per-address"));
        Assert.Equal(6, PerMinute("bookings-export-per-admin"));
        Assert.Equal(6, PerMinute("auditlog-export-per-admin"));
        Assert.Equal(6, PerMinute("campaign-export-per-admin"));
        Assert.Equal(5, PerMinute("campaign-delete-per-admin"));
        Assert.Equal(20, PerMinute("appointment-preview-per-admin"));
        Assert.Equal(20, PerMinute("reminder-preview-per-admin"));
        Assert.Equal(3, PerMinute("reminder-test-per-admin"));
        Assert.Equal(30, PerMinute("reminder-retry-per-admin"));
        Assert.Equal(600, PerMinute("user-api-per-user"));
        Assert.Equal(2000, PerMinute("sso-login-per-address"));
        Assert.Equal(3000, PerMinute("announcement-per-address"));
        Assert.True(RateLimits.All.Single(l => l.Name == "announcement-per-address").Sliding);
        Assert.Equal(3000, PerMinute("favicon-per-address"));
        Assert.True(RateLimits.All.Single(l => l.Name == "favicon-per-address").Sliding);
        Assert.Equal(120, PerMinute("attendance-per-user"));
        Assert.Equal(30, PerMinute("invite-per-user"));
        Assert.Equal(20, PerMinute("invitation-preview-per-admin"));
        Assert.Equal(30, PerMinute("desk-cancel-per-user"));
        Assert.Equal(3, PerMinute("desk-cancel-all-per-user"));
        Assert.Equal(20, PerMinute("cancellation-preview-per-admin"));
        Assert.Equal(12, PerMinute("reports-per-user"));
        Assert.Equal(10, PerMinute("logo-per-admin"));
        Assert.Equal(20, PerMinute("dayreport-preview-per-admin"));
        Assert.Equal(3, PerMinute("alert-test-per-admin"));
        Assert.Equal(3, PerMinute("dayreport-mail-per-user"));
        Assert.Equal(20, PerMinute("service-delete-check-per-admin"));
        Assert.Equal(5, PerMinute("service-delete-per-admin"));
        Assert.True(RateLimits.All.Single(l => l.Name == "sso-login-per-address").Sliding);
        Assert.Equal(TimeSpan.FromMinutes(1), RateLimits.Window);
    }

    [Fact]
    public void Each_limit_counts_per_the_agreed_key_and_the_ceiling_is_checked_last()
    {
        Assert.All(RateLimits.All.Where(l => l.Group is RateLimits.Hold or RateLimits.Booking or RateLimits.Lookup),
            l => Assert.Equal(RateLimits.Key.User, l.Key));
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.Password).Key);
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.CalendarTest).Key);
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.ReportPdf).Key);
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.BackupRun).Key);
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.RetentionPreview).Key);
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.RetentionRun).Key);
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.BookingsExport).Key);
        Assert.Equal(RateLimits.Key.Admin, RateLimits.All.Single(l => l.Group == RateLimits.AppointmentPreview).Key);
        Assert.All(RateLimits.All.Where(l => l.Group is RateLimits.ReminderPreview or RateLimits.ReminderTest or RateLimits.ReminderRetry),
            l => Assert.Equal(RateLimits.Key.Admin, l.Key));
        // Per desk user or admin (the key of a desk session is its own name or SSO id).
        Assert.All(RateLimits.All.Where(l => l.Group is RateLimits.Attendance or RateLimits.Invite or RateLimits.InvitationPreview),
            l => Assert.Equal(RateLimits.Key.Admin, l.Key));
        Assert.Equal(RateLimits.Key.Address, RateLimits.All.Single(l => l.Name == "user-api-per-address").Key);
        Assert.Equal(RateLimits.Key.SignedInUser, RateLimits.All.Single(l => l.Name == "user-api-per-user").Key);
        Assert.Equal(RateLimits.Key.Address, RateLimits.All.Single(l => l.Group == RateLimits.SsoLogin).Key);
        Assert.Equal(RateLimits.Key.Address, RateLimits.All.Single(l => l.Group == RateLimits.Health).Key);
        Assert.Equal(RateLimits.UserApi, RateLimits.All[^1].Group);
        Assert.Equal(RateLimits.All.Count, RateLimits.All.Select(l => l.Name).Distinct().Count());
    }

    /// <summary>
    /// Behind the ZTNA firewall every colleague has the same address. The limits per address must leave room
    /// for a normal peak (tens of users at the same time, at most about 2000 colleagues), and one user must not be able
    /// to use up the ceiling per address alone.
    /// </summary>
    [Fact]
    public void The_limits_fit_one_shared_address_for_all_colleagues()
    {
        const int colleagues = 2000;
        Assert.True(RateLimits.SsoLoginPerAddress >= colleagues / 2 * 2, "ruimte voor de helft van alle collega's in één minuut (twee verzoeken per aanmelding)");
        Assert.True(RateLimits.UserApiPerAddress >= colleagues * 10, "ongeveer 10 verzoeken per collega");
        Assert.True(RateLimits.UserApiPerUser * 10 <= RateLimits.UserApiPerAddress, "één gebruiker kan het plafond per adres niet alleen opmaken");
        Assert.True(RateLimits.UserApiPerUser >= RateLimits.LookupPerUser + RateLimits.HoldPerUser + RateLimits.BookingPerUser,
            "de limiet per gebruiker laat de limieten per stap van de boekflow helemaal toe");
    }
}
