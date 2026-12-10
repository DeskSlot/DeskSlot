using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.WebTests;

/// <summary>
/// The tab Meldingen through the API: admins only (the desk 403, no session 401, no CSRF header 403),
/// recipients within the allowed domains with an audit line without addresses, the test alert with its own limit, and a
/// fault of TOPdesk through the whole app (TopdeskHealth, ProblemTracker, the queue and the worker) to a mail and back.
/// With the recording mail service: never a call to Exchange.
/// </summary>
[Collection(WebCollection.Name)]
public class AlertApiTests : IClassFixture<ReminderApp>
{
    private readonly ReminderApp _app;
    private const string Address = AdminSession.Address;
    private const string Path = "/api/admin/calendar/alerts";

    public AlertApiTests(ReminderApp app) => _app = app;

    private static async Task<JsonObject> Json(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<List<AuditEntry>> Audit(string key)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.AuditLog.AsNoTracking().Where(a => a.Action == key).OrderBy(a => a.Id).ToListAsync();
    }

    private async Task Link()
    {
        var r = await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        }, "test", false);
        Assert.True(r.Ok, string.Join(" ", r.Errors));
    }

    [Fact]
    public async Task Only_admins_use_the_tab_with_the_csrf_header()
    {
        var desk = await Desk.LoginAsync(_app, "meldingbalie", "Desk");
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { }, Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address))).StatusCode);

        // Without the CSRF header a change is refused, also for an admin.
        var admin = await Desk.LoginAsync(_app, "meldingcsrf", "Admin");
        var put = new HttpRequestMessage(HttpMethod.Put, Path) { Content = JsonContent.Create(new { enabled = false }) };
        put.Headers.Add(AppFactory.ClientAddressHeader, Address);
        var r = await admin.SendAsync(put);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("CsrfCheckFailed", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_settings_with_recipients_in_the_allowed_domains_and_an_audit_line_without_addresses()
    {
        await Link();
        var admin = await Desk.LoginAsync(_app, "meldingbeheer", "Admin");
        // Another test of this class may have saved recipients: start empty.
        await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = false, recipients = Array.Empty<string>() }, Address)));
        var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address)));
        Assert.False((bool)r["enabled"]!);
        var kind = Assert.Single(r["kinds"]!.AsArray())!;
        Assert.Equal(1008, (int)kind["id"]!);
        Assert.Equal("Storing van TOPdesk", (string)kind["label"]!);
        Assert.True((bool)kind["on"]!);
        Assert.Equal(10, (int)r["maxRecipients"]!);

        var refused = await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = true, recipients = new[] { "iemand@elders.example.com" } }, Address));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("buiten de toegestane ontvangstdomeinen", await refused.Content.ReadAsStringAsync());

        var saved = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path,
            new { enabled = true, recipients = new[] { "beheer@voorbeeld.nl", "ict@voorbeeld.nl" }, on = new[] { 1008 } }, Address)));
        Assert.Contains("ontvangers: 0 → 2", (string)saved["changes"]!);
        var line = (await Audit(AuditKeys.AlertSettingsChanged)).Last().Shown();
        Assert.DoesNotContain("@", line.Details);
        Assert.Equal("meldingbeheer", line.Who);
        Assert.Equal("meldingen per e-mail gewijzigd", line.Action);

        // The status never names an address.
        var again = await admin.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address));
        var status = (await again.Content.ReadFromJsonAsync<JsonObject>())!["status"]!.ToJsonString();
        Assert.DoesNotContain("@", status);

        await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = false }, Address)));
    }

    [Fact]
    public async Task The_test_alert_goes_to_the_saved_recipients_with_its_own_limit_and_an_audit_line_without_addresses()
    {
        await Link();
        var admin = await Desk.LoginAsync(_app, "meldingtest", "Admin");
        await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = false, recipients = new[] { "beheer@voorbeeld.nl" } }, Address)));
        var before = _app.Mail.Sent.Count;

        var ok = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { }, Address)));
        Assert.Equal(AlertTexts.TestSent, (string)ok["message"]!);
        Assert.True((bool)ok["status"]!["last"]!["test"]!);
        var mail = _app.Mail.Sent.Skip(before).Single();
        Assert.Equal("beheer@voorbeeld.nl", mail.To);
        Assert.Equal("Storing: TOPdesk geeft geen antwoord (test)", mail.Subject);
        var line = (await Audit(AuditKeys.AlertTestSent)).Last().Shown();
        Assert.Equal("1 ontvanger", line.Details);

        // Send As missing: 422 with the sentence of a failed mail.
        _app.Mail.DenySendAs = true;
        try
        {
            var failed = await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { }, Address));
            Assert.Equal((HttpStatusCode)422, failed.StatusCode);
            Assert.Contains("Send As", (string)(await failed.Content.ReadFromJsonAsync<JsonObject>())!["message"]!);
            Assert.DoesNotContain("@", (await Audit(AuditKeys.AlertTestFailed)).Last().Details);
        }
        finally { _app.Mail.DenySendAs = false; }

        // The third test in this minute is the last one (limit alert-test-per-admin, 3).
        await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { }, Address)));
        await Limits.AssertTooMany(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { }, Address)));
    }

    [Fact]
    public async Task A_fault_of_topdesk_through_the_whole_app_gives_a_mail_and_its_end_another()
    {
        await Link();
        var admin = await Desk.LoginAsync(_app, "meldingstoring", "Admin");
        await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = true, recipients = new[] { "beheer@voorbeeld.nl" } }, Address)));
        var before = _app.Mail.Sent.Count;
        var health = _app.Services.GetRequiredService<TopdeskHealth>();
        try
        {
            health.Record(false, "timeout");
            health.Record(false, "timeout");
            var down = await WaitFor(before + 1);
            Assert.Equal("Storing: TOPdesk geeft geen antwoord", down[^1].Subject);
            Assert.DoesNotContain("timeout", down[^1].HtmlBody);

            var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address)));
            Assert.True((bool)r["status"]!["topdeskDown"]!);

            health.Record(true);
            var up = await WaitFor(before + 2);
            Assert.Equal("Opgelost: TOPdesk geeft weer antwoord", up[^1].Subject);
            Assert.All(await Audit(AuditKeys.AlertSent), a => Assert.DoesNotContain("@", a.Details));
        }
        finally
        {
            health.Record(true);
            await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = false }, Address)));
        }
    }

    private async Task<List<MailData>> WaitFor(int count)
    {
        for (var i = 0; i < 100; i++)
        {
            lock (_app.Mail.Sent) if (_app.Mail.Sent.Count >= count) return _app.Mail.Sent.ToList();
            await Task.Delay(100);
        }
        lock (_app.Mail.Sent) Assert.Fail($"{_app.Mail.Sent.Count} mails, verwacht {count}");
        return new();
    }
}
