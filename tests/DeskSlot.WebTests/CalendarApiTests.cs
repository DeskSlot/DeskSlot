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

/// <summary>Tab "Agenda en e-mail" through the API: access, CSRF, saving, confirmation, test, limit.</summary>
[Collection(WebCollection.Name)]
public class CalendarApiTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    private const string Address = AdminSession.Address;

    public CalendarApiTests(ProductionApp app) => _app = app;

    private static object Body(bool enabled, string url = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", bool confirm = false, bool kerberosOnly = true) => new
    {
        enabled, kind = "ExchangeOnPremises", serviceUrl = url, mailbox = "balie@voorbeeld.nl", kerberosOnly,
        allowedDomains = new[] { "voorbeeld.nl" }, location = "Servicebalie", category = "Reservering Servicedesk", confirmEnable = confirm
    };

    private static async Task<HttpResponseMessage> Put(HttpClient c, object body) =>
        await c.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar", body, Address));

    private static async Task<JsonObject> Get(HttpClient c)
    {
        var r = await c.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar", address: Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<List<AuditEntry>> Audit()
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).Select(a => a.Shown()).ToList();
    }

    [Fact]
    public async Task Only_admins_reach_the_calendar_endpoints()
    {
        var anonymous = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar", address: Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/test", new { }, Address))).StatusCode);

        const string password = "Proef-wachtwoord-2026!";
        Assert.Null((await _app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync("balieproef", "Balie Proef", "", Roles.Desk, password)).Error);
        var desk = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.OK, (await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = "balieproef", password }, Address))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", new { old = password, @new = "Nieuw-proef-wachtwoord-2026!" }, Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar", address: Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(desk, Body(false))).StatusCode);
    }

    [Fact]
    public async Task Changing_without_the_csrf_header_is_refused()
    {
        var admin = await AdminSession.LoginAsync(_app, "agendacsrf");
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/admin/calendar") { Content = JsonContent.Create(Body(false)) };
        request.Headers.Add(AppFactory.ClientAddressHeader, Address);
        var response = await admin.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(CsrfProtection.ErrorCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Saving_switching_on_with_confirmation_and_switching_off_by_a_new_url()
    {
        var admin = await AdminSession.LoginAsync(_app, "agendabeheer");
        var start = await Get(admin);
        Assert.False((bool)start["enabled"]!);
        Assert.True((bool)start["kerberosOnly"]!);
        Assert.Equal(CalendarSettingsTexts.UrlExample, (string)start["urlExample"]!);
        Assert.Null(start["traceFolder"]);   // outside Development there is no SOAP trace
        Assert.DoesNotContain(start, p => p.Key.Contains("password", StringComparison.OrdinalIgnoreCase) || p.Key.Contains("secret", StringComparison.OrdinalIgnoreCase));

        // URL entered for the first time together with "on": the new URL keeps it off.
        var first = await Put(admin, Body(true));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True((bool)(await first.Content.ReadFromJsonAsync<JsonObject>())!["switchedOff"]!);
        Assert.False((bool)(await Get(admin))["enabled"]!);

        var ask = await Put(admin, Body(true));
        Assert.Equal(HttpStatusCode.Conflict, ask.StatusCode);
        var askBody = (await ask.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("ConfirmEnable", (string)askBody["error"]!);
        Assert.Equal(0, (int)askBody["pendingFuture"]!);
        Assert.False((bool)(await Get(admin))["enabled"]!);

        Assert.Equal(HttpStatusCode.OK, (await Put(admin, Body(true, confirm: true))).StatusCode);
        Assert.True((bool)(await Get(admin))["enabled"]!);

        var moved = await Put(admin, Body(true, url: "https://exchange.voorbeeld.nl/EWS/Exchange.asmx"));
        Assert.True((bool)(await moved.Content.ReadFromJsonAsync<JsonObject>())!["switchedOff"]!);
        Assert.False((bool)(await Get(admin))["enabled"]!);
        var line = (await Audit()).Last(a => a.Action == AuditTexts.CalendarChangedText);
        Assert.Equal("agendabeheer", line.Who);
        Assert.Contains(AuditTexts.CalendarSwitchedOff, line.Details);
    }

    [Fact]
    public async Task Invalid_values_give_dutch_errors()
    {
        var admin = await AdminSession.LoginAsync(_app, "agendafout");
        var r = await Put(admin, Body(false, url: "https://192.0.2.10/EWS/Exchange.asmx"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(CalendarSettingsTexts.UrlIpAddress, await r.Content.ReadAsStringAsync());
        var kind = await Put(admin, new { enabled = false, kind = "Graph", serviceUrl = "", mailbox = "", kerberosOnly = true, allowedDomains = Array.Empty<string>(), location = "", category = "", confirmEnable = false });
        Assert.Equal(HttpStatusCode.BadRequest, kind.StatusCode);
    }

    [Fact]
    public async Task A_test_without_a_valid_url_stops_at_step_a_and_is_audited_and_limited()
    {
        var admin = await AdminSession.LoginAsync(_app, "agendatest");
        // An earlier test may have saved settings; save a state without URL so no network is touched.
        await Put(admin, new { enabled = false, kind = "ExchangeOnPremises", serviceUrl = "", mailbox = "", kerberosOnly = true, allowedDomains = Array.Empty<string>(), location = "", category = "", confirmEnable = false });

        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/test", new { }, Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.False((bool)body["ok"]!);
        var steps = body["steps"]!.AsArray();
        Assert.Equal(8, steps.Count);   // a to h
        Assert.Equal("Failed", (string)steps[0]!["status"]!);
        Assert.All(steps.Skip(1), s => Assert.Equal("NotRun", (string)s!["status"]!));
        Assert.Equal(ConnectionTestTexts.SendAsNote, (string)body["sendAsNote"]!);
        var line = (await Audit()).Last();
        Assert.Equal(AuditTexts.CalendarTestedText, line.Action);
        Assert.Equal("agendatest", line.Who);
        Assert.StartsWith("mislukt bij a. EWS-URL", line.Details);

        // 10 tests per minute per admin; this was the first.
        for (var i = 1; i < RateLimits.CalendarTestsPerAdmin; i++)
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/test", new { }, Address))).StatusCode);
        await Limits.AssertTooMany(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/test", new { }, Address)));
    }
}

/// <summary>
/// Two connection tests at once: a second click while the first test runs.
/// The screen ignores that click and shows the button disabled until the test is done.
/// </summary>
public class CalendarTestButtonTests
{
    [Fact]
    public void The_test_button_is_disabled_and_a_second_click_ignored_while_a_test_runs()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        var admin = File.ReadAllText(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", "admin", "admin.js"));
        Assert.Contains("testBusy: \"Bezig met testen…\"", admin);
        Assert.Contains("if (a === \"caltest\" && st.calTesting) return;", admin);
        Assert.Contains("data-a=\"caltest\" aria-describedby=\"c-test-help\"${st.calTesting ? \" disabled aria-busy=\\\"true\\\"\" : \"\"}", admin);
        // The flag is cleared also when the test fails, otherwise the button would stay disabled.
        Assert.Matches(@"st\.calTesting = true; render\(\);\s*try \{[^\n]*/api/admin/calendar/test[^\n]*\}\s*finally \{ st\.calTesting = false; \}", admin);
        // The guard comes before anything else in act(), so the ignored click does not clear messages either.
        var act = admin.IndexOf("async function act(a, v, el) {", StringComparison.Ordinal);
        Assert.True(act >= 0);
        Assert.True(admin.IndexOf("st.calTesting) return;", act, StringComparison.Ordinal) < admin.IndexOf("st.msg = \"\";", act, StringComparison.Ordinal));
    }
}

[Collection(WebCollection.Name)]
public class CalendarApiDevelopmentTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;

    public CalendarApiDevelopmentTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task In_development_the_trace_folder_is_shown_and_lies_outside_the_repository()
    {
        var admin = await AdminSession.LoginAsync(_app, "agendaontwikkel");
        var r = await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar", address: AdminSession.Address));
        var folder = (string)(await r.Content.ReadFromJsonAsync<JsonObject>())!["traceFolder"]!;
        Assert.Equal(DeskSlot.Data.Ews.SoapTrace.DefaultFolder(), folder);
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        Assert.False(folder.StartsWith(root, StringComparison.OrdinalIgnoreCase));
    }
}
