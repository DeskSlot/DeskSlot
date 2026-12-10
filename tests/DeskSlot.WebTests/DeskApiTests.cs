using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Tests;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>Helpers for the tab "Afspraken": a local session with a role, appointments written directly.</summary>
internal static class Desk
{
    public const string Address = AdminSession.Address;
    private const string Password = "Proef-wachtwoord-2026!";
    private const string NewPassword = "Nieuw-proef-wachtwoord-2026!";

    /// <summary>A local account with this role, logged in, with its password changed (otherwise no rights yet).</summary>
    public static async Task<HttpClient> LoginAsync(AppFactory app, string name, string role)
    {
        Assert.Null((await app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync(name, name, "", role, Password)).Error);
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = name, password = Password }, Address))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", new { old = Password, @new = NewPassword }, Address))).StatusCode);
        return client;
    }

    public static Task<HttpResponseMessage> Day(HttpClient client, string query = "") =>
        client.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day" + query, address: Address));

    public static Task<HttpResponseMessage> Pdf(HttpClient client, string date, params int[] services) =>
        client.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/day/pdf", new { date, services }, Address));

    public static async Task<int> ServiceAsync(AppFactory app, string name)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var s = new Service { Name = name, SlotMinutes = 25, Active = true, SortOrder = 50 };
        db.Services.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    /// <summary>An appointment at a local time (time zone of the settings), straight into the database.</summary>
    public static async Task<Guid> AddAsync(AppFactory app, int service, DateOnly day, string time, string name, int count = 1)
    {
        var tz = TimeZoneHelper.Find(app.Services.GetRequiredService<SchedulingSettings>().Current.TimeZoneId);
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var start = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.Parse(time)), tz);
        var first = Guid.Empty;
        for (var i = 0; i < count; i++)
        {
            var r = new Reservation
            {
                Id = Guid.NewGuid(), Sam = "R" + Guid.NewGuid().ToString("N")[..10], Name = count == 1 ? name : $"{name} {i}", Email = "collega@voorbeeld.nl",
                Organization = "Organisatie A", ServiceId = service, StartUtc = start, EndUtc = start.AddMinutes(25), Status = ReservationStatus.Booked,
                TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = start, ModifiedUtc = start
            };
            if (i == 0) first = r.Id;
            db.Reservations.Add(r);
        }
        await db.SaveChangesAsync();
        return first;
    }

    public static async Task CancelAsync(AppFactory app, Guid id)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        (await db.Reservations.SingleAsync(r => r.Id == id)).Status = ReservationStatus.Cancelled;
        await db.SaveChangesAsync();
    }

    public static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
}

/// <summary>Who may see the day overview, and that a desk user reaches nothing of admin (part A).</summary>
[Collection(WebCollection.Name)]
public class DeskAccessTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public DeskAccessTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task Anonymous_requests_get_nothing()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Desk.Day(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Desk.Pdf(client, "2026-10-22")).StatusCode);
    }

    [Fact]
    public async Task A_test_user_of_the_booking_screens_gets_nothing()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", sam: "USER1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day", sam: "USER1"))).StatusCode);
    }

    [Fact]
    public async Task Desk_staff_and_admins_see_the_day()
    {
        foreach (var (name, role) in new[] { ("baliedag", Roles.Desk), ("beheerdag", Roles.Admin) })
        {
            var client = await Desk.LoginAsync(_app, name, role);
            var r = await Desk.Day(client);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var me = (await (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/auth/me", address: Desk.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Equal(role, (string)me["role"]!);
        }
    }

    [Fact]
    public async Task A_desk_user_reaches_no_admin_endpoint_at_all()
    {
        var desk = await Desk.LoginAsync(_app, "baliegeenbeheer", Roles.Desk);
        var admin = await Desk.LoginAsync(_app, "beheergeenbalie", Roles.Admin);
        var endpoints = _app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/admin", StringComparison.Ordinal)).ToList();
        Assert.True(endpoints.Count > 30, $"{endpoints.Count} eindpunten");
        // also the block "Back-up" of the Settings tab
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/backup/run");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/backup");
        // and the block "Bewaartermijn"
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/retention/run");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/retention/preview");
        // and the data inventory
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/privacy");
        // and the reminders
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/calendar/reminders/test");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/calendar/reminders/preview");
        foreach (var e in endpoints)
        {
            var path = Regex.Replace(e.RoutePattern.RawText!, @"\{(\w+)(:[^}]*)?\}", m =>
                m.Groups[2].Value.Contains("int") ? "1" : m.Groups[2].Value.Contains("guid") ? Guid.NewGuid().ToString() : "x");
            foreach (var method in e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? new[] { "GET" })
            {
                var m = new HttpMethod(method);
                var body = m == HttpMethod.Get ? null : new { };
                var refused = await desk.SendAsync(Limits.Request(m, path, body, Desk.Address));
                Assert.True(refused.StatusCode == HttpStatusCode.Forbidden, $"{method} {path}: {(int)refused.StatusCode}");
            }
        }
        // The admin is not refused by the same requests (a simple check on one of them).
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: Desk.Address))).StatusCode);
    }
}

/// <summary>The protection of SSO rights also holds for a desk user: IP restriction, idle time-out, privileged session length.</summary>
[Collection(WebCollection.Name)]
public class DeskSsoRightsTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public DeskSsoRightsTests(SsoApp app) => _app = app;

    private async Task<HttpClient> SsoDesk(string key)
    {
        var (sso, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims(key));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Desk.Day(sso)).StatusCode);   // an ordinary SSO user gets nothing
        var admin = await AdminSession.LoginAsync(_app, "rol" + key[..6].ToLowerInvariant());
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Desk)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Desk.Day(sso)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await UserAdmin.Search(sso)).StatusCode);
        return sso;
    }

    [Fact]
    public async Task Outside_the_allowed_addresses_an_sso_desk_user_sees_nothing()
    {
        var sso = await SsoDesk("ZZbalieip0AAECAwQFBg=");
        var portal = _app.Services.GetRequiredService<PortalSettings>();
        var o = await portal.GetAsync();
        o.AllowedRanges = new List<string> { "192.0.2.0/24" };
        Assert.True((await portal.SaveAsync(o, portal.TimeZoneId, "test", null, confirmSelfExclusion: true, otherAdminLoginAvailable: false)).Ok);
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await sso.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day", address: "198.51.100.7"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await sso.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day", address: "192.0.2.10"))).StatusCode);
        }
        finally { await portal.ResetIpRestrictionAsync("test"); }
    }

    [Fact]
    public async Task After_the_idle_time_an_sso_desk_user_loses_the_rights()
    {
        var sso = await SsoDesk("ZZbalierust0AAECAwQ=");
        _app.Clock.Now = _app.Clock.Now.AddMinutes(31);
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Desk.Day(sso)).StatusCode);
            Assert.NotNull(await UserAdmin.Me(sso));   // still an ordinary user
        }
        finally { _app.Clock.Now = DateTimeOffset.UtcNow; }
    }
}

[Collection(WebCollection.Name)]
public class DeskSsoRightsDurationTests : IClassFixture<SsoShortRightsApp>
{
    private readonly SsoShortRightsApp _app;
    public DeskSsoRightsDurationTests(SsoShortRightsApp app) => _app = app;

    [Fact]
    public async Task Rights_of_an_sso_desk_user_end_after_the_privileged_session_length()
    {
        var (sso, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZbalieduur0AAECAwQ="));
        var admin = await AdminSession.LoginAsync(_app, "balieduurbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Desk)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Desk.Day(sso)).StatusCode);
        // Active every 20 minutes, so only the length counts, not the idle time.
        try
        {
            for (var i = 0; i < 3; i++) { _app.Clock.Now = _app.Clock.Now.AddMinutes(20); await UserAdmin.Me(sso); }
            _app.Clock.Now = _app.Clock.Now.AddMinutes(2);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Desk.Day(sso)).StatusCode);
        }
        finally { _app.Clock.Now = DateTimeOffset.UtcNow; }
    }
}

/// <summary>The day overview and its PDF through the API (part B and part C).</summary>
[Collection(WebCollection.Name)]
public class DeskDayTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public DeskDayTests(DevelopmentApp app) => _app = app;

    private static DateOnly Future(int days) => DateOnly.FromDateTime(DateTime.Today).AddDays(days);

    [Fact]
    public async Task The_day_shows_appointments_sorted_with_marker_quick_choices_and_without_e_mail()
    {
        var svc = await Desk.ServiceAsync(_app, "Dagdienst A");
        var day = Future(10);
        await Desk.AddAsync(_app, svc, day, "11:00", "Collega Laat");
        await Desk.AddAsync(_app, svc, day, "09:00", "Collega Vroeg");
        var client = await Desk.LoginAsync(_app, "baliedagbeeld", Roles.Desk);
        var r = await Desk.Day(client, $"?date={Desk.D(day)}&services={svc}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var text = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("voorbeeld.nl", text);   // never an e-mail address (FO 8.2)
        var o = JsonNode.Parse(text)!;
        Assert.Equal(new[] { "Collega Vroeg", "Collega Laat" }, o["entries"]!.AsArray().Select(e => (string)e!["name"]!));
        Assert.Equal("Booked", (string)o["entries"]![0]!["status"]!);
        Assert.Equal("None", (string)o["entries"]![0]!["mark"]!);   // written directly: no outbox row
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"), (string)o["today"]!);
        Assert.NotNull(o["nextWorkday"]);
        Assert.Contains(o["services"]!.AsArray(), s => (int)s!["id"]! == svc);
        Assert.Equal(HttpStatusCode.BadRequest, (await Desk.Day(client, "?date=22-10-2026")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Desk.Day(client, "?services=999999")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Desk.Day(client, "?services=1;2")).StatusCode);
    }

    [Fact]
    public async Task The_pdf_is_fresh_every_time_never_cached_never_kept_and_audited_without_names()
    {
        var svc = await Desk.ServiceAsync(_app, "Dagdienst PDF");
        var day = Future(11);
        var first = await Desk.AddAsync(_app, svc, day, "09:00", "Collega Eerste");
        var client = await Desk.LoginAsync(_app, "baliepdf", Roles.Desk);

        var before = Files();
        var tempBefore = TempPdfs();
        var r = await Desk.Pdf(client, Desk.D(day), svc);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType!.MediaType);
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString());
        Assert.Equal($"afspraken-{Desk.D(day)}.pdf", r.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var pdf = await r.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        var text = PdfText.Compact(pdf);
        Assert.Contains("CollegaEerste", text);
        Assert.Contains(PdfText.Squeeze("Diensten: Dagdienst PDF"), text);

        // A new appointment and a cancelled one: making it again shows the current state at once.
        await Desk.AddAsync(_app, svc, day, "10:00", "Collega Nieuw");
        await Desk.CancelAsync(_app, first);
        var again = PdfText.Compact(await (await Desk.Pdf(client, Desk.D(day), svc)).Content.ReadAsByteArrayAsync());
        Assert.Contains("CollegaNieuw", again);
        Assert.DoesNotContain("CollegaEerste", again);

        // Nothing written to disk: no new file in the folder of the app, no PDF in the temporary folder.
        Assert.Equal(before, Files());
        Assert.Equal(tempBefore, TempPdfs());

        var audit = (await Limits.AuditAsync(_app, AuditTexts.ReportMadeText)).Where(a => a.Who == "baliepdf").ToList();
        Assert.Equal(2, audit.Count);
        Assert.Equal($"Afspraken per dag; datum {Desk.D(day)}; diensten: Dagdienst PDF; 1 afspraak", audit[0].Details);
        Assert.All(audit, a => Assert.DoesNotContain("Collega", a.Details));
    }

    [Fact]
    public async Task An_empty_and_a_closed_day_give_a_pdf_that_says_so()
    {
        var client = await Desk.LoginAsync(_app, "balieleeg", Roles.Admin);
        var day = Future(30);
        while (day.DayOfWeek != DayOfWeek.Saturday) day = day.AddDays(1);
        var empty = await Desk.Pdf(client, Desk.D(day.AddDays(3)));
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Contains(PdfText.Squeeze(ReportTexts.Empty), PdfText.Compact(await empty.Content.ReadAsByteArrayAsync()));
        var closed = await Desk.Pdf(client, Desk.D(day));
        Assert.Contains(PdfText.Squeeze(ReportTexts.ClosedNoReason), PdfText.Compact(await closed.Content.ReadAsByteArrayAsync()));
        var o = JsonNode.Parse(await (await Desk.Day(client, $"?date={Desk.D(day)}")).Content.ReadAsStringAsync())!;
        Assert.True((bool)o["closed"]!);
        Assert.True((bool)o["empty"]!);
    }

    [Fact]
    public async Task Too_many_appointments_for_one_report_give_a_clear_message()
    {
        var svc = await Desk.ServiceAsync(_app, "Dagdienst Veel");
        var day = Future(12);
        await Desk.AddAsync(_app, svc, day, "09:00", "Collega", DayReportRules.MaxAppointments + 1);
        var client = await Desk.LoginAsync(_app, "balieveel", Roles.Desk);
        var r = await Desk.Pdf(client, Desk.D(day), svc);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("TooManyAppointments", (string)body["error"]!);
        Assert.Contains(DayReportRules.MaxAppointments.ToString(), (string)body["message"]!);
        Assert.DoesNotContain(await Limits.AuditAsync(_app, AuditTexts.ReportMadeText), a => a.Who == "balieveel");
    }

    [Fact]
    public async Task Pdfs_are_limited_per_user()
    {
        var client = await Desk.LoginAsync(_app, "balielimiet", Roles.Desk);
        var day = Desk.D(Future(40));
        for (var i = 0; i < RateLimits.ReportPdfsPerUser; i++) Assert.Equal(HttpStatusCode.OK, (await Desk.Pdf(client, day)).StatusCode);
        await Limits.AssertTooMany(await Desk.Pdf(client, day));
        // Another desk user has its own counter.
        var other = await Desk.LoginAsync(_app, "balielimiet2", Roles.Desk);
        Assert.Equal(HttpStatusCode.OK, (await Desk.Pdf(other, day)).StatusCode);
    }

    [Fact]
    public async Task The_pdf_needs_the_csrf_header()
    {
        var client = await Desk.LoginAsync(_app, "baliecsrf", Roles.Desk);
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/desk/day/pdf") { Content = JsonContent.Create(new { date = "2026-10-22" }) };
        r.Headers.Add(AppFactory.ClientAddressHeader, Desk.Address);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(r)).StatusCode);
    }

    private HashSet<string> Files() =>
        Directory.EnumerateFiles(_app.Folder, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f))
            .Where(n => !n.EndsWith("-wal", StringComparison.Ordinal) && !n.EndsWith("-shm", StringComparison.Ordinal) && !n.EndsWith("-journal", StringComparison.Ordinal)).ToHashSet();

    private static HashSet<string> TempPdfs() => Directory.EnumerateFiles(Path.GetTempPath(), "*.pdf").ToHashSet();
}

/// <summary>The colours of the report come from tokens.css (rule 6): the light values, nothing fixed in the code.</summary>
public class ReportStyleTests
{
    [Fact]
    public void The_report_colours_are_the_light_tokens()
    {
        var c = ReportStyle.FromTokens(":root { --pri: #0b4a8f; --bd: #cfd9e6; --offbg: #eceff3; --mut: #556070; }\n@media (prefers-color-scheme: dark) { :root { --pri: #7db4f5; } }");
        Assert.Equal(new DeskSlot.Data.Reports.ReportColors("#0b4a8f", "#cfd9e6", "#eceff3", "#556070"), c);
        Assert.Equal(new DeskSlot.Data.Reports.ReportColors(), ReportStyle.FromTokens(""));

        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        var real = ReportStyle.FromTokens(File.ReadAllText(Path.Combine(root, "src/DeskSlot.Web/wwwroot/css/tokens.css")));
        Assert.All(new[] { real.Accent, real.Border, real.Shade, real.Muted }, v => Assert.Matches("^#[0-9a-fA-F]{6}$", v));
    }
}
