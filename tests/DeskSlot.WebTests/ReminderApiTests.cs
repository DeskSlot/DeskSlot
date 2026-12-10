using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reminders;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>Mail in memory for the web tests: never a call to Exchange. Can fail like Exchange without Send As.</summary>
public sealed class RecordingMail : IMailService
{
    public List<MailData> Sent { get; } = new();
    public bool DenySendAs { get; set; }
    public Task<MailSendResult> SendAsync(MailData mail, string? draftId, CancellationToken ct)
    {
        if (DenySendAs) return Task.FromResult(new MailSendResult(CalendarOutcome.Permanent, "concept", "ErrorSendAsDenied", ReminderTexts.SendAsDenied));
        lock (Sent) Sent.Add(mail);
        return Task.FromResult(MailSendResult.Sent);
    }
    public Task DeleteDraftAsync(string draftId, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>The app in Development with a recording mail service instead of EWS.</summary>
public sealed class ReminderApp : AppFactory
{
    public RecordingMail Mail { get; } = new();
    public ReminderApp() : base("Development") { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s => s.AddSingleton<IMailService>(Mail));
    }
}

/// <summary>
/// The block Herinneringen through the API: settings with audit lines, the preview with its own limit
/// and the note without a web address, the test mail (limit, allowed domains, Send As, audit without
/// address), and the rights: admins only, desk 403, no session 401, CSRF.
/// </summary>
[Collection(WebCollection.Name)]
public class ReminderApiTests : IClassFixture<ReminderApp>
{
    private readonly ReminderApp _app;
    private const string Address = AdminSession.Address;
    private const string Path = "/api/admin/calendar/reminders";

    public ReminderApiTests(ReminderApp app) => _app = app;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ReminderApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "herinneringbeheer"));

    private static async Task<JsonObject> Json(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<List<AuditEntry>> Audit(string action)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }

    private async Task<int> ServiceId()
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Services.Where(s => s.Active).Select(s => s.Id).FirstAsync();
    }

    private async Task Link(string appUrl)
    {
        var r = await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        }, "test", false);
        Assert.True(r.Ok, string.Join(" ", r.Errors));
        await AppUrlSetting.SetAsync(_app, appUrl);
    }

    [Fact]
    public async Task The_settings_start_off_and_are_saved_cleaned_with_an_audit_line_without_the_text()
    {
        var admin = await Admin();
        var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address)));
        Assert.False((bool)r["enabled"]!);
        Assert.Equal("09:00", (string)r["time"]!);
        Assert.Equal(30, (int)r["perMinute"]!);
        Assert.Equal("", (string)r["subjectPrefix"]!);
        Assert.Equal(ReminderTexts.DefaultTemplate, (string)r["defaultTemplate"]!);
        Assert.Equal(0, (int)r["status"]!["waiting"]!);

        const string secret = "Een geheime zin in de herinnering";
        var saved = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path,
            new { enabled = true, time = "08:30", perMinute = 20, subjectPrefix = "[Balie] ", text = $"<p>{secret} {{naam}}</p><script>x</script>" }, Address)));
        Assert.Contains("tijdstip: 09:00 → 08:30", (string)saved["changes"]!);
        r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address)));
        Assert.Equal($"<p>{secret} {{naam}}</p>", (string)r["text"]!);
        Assert.Equal("[Balie] ", (string)r["subjectPrefix"]!);
        var line = (await Audit(AuditTexts.ReminderSettingsText)).Last();
        Assert.Contains("herinneringen: uit → aan", line.Details);
        // The number per minuut holds for all mails: its own kind, not in the line of the reminders.
        Assert.DoesNotContain("per minuut", line.Details);
        Assert.Equal("mails per minuut: 30 → 20", (await Audit(AuditTexts.MailPerMinuteText)).Last().Details);
        Assert.Contains(AuditTexts.ReminderTextChanged, line.Details);
        Assert.DoesNotContain(secret, line.Details);

        var bad = await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = true, time = "25:00", perMinute = 0, subjectPrefix = "", text = "" }, Address));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var body = await bad.Content.ReadAsStringAsync();
        Assert.Contains("tijdstip", body);
        Assert.Contains("per minuut", body);

        await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = false, time = "09:00", perMinute = 30, subjectPrefix = "[DeskSlot] ", text = "" }, Address));
    }

    // The preview of "Opnieuw uitnodigen" with the standard text shows the link "Nieuwe afspraak maken".
    [Fact]
    public async Task The_invitation_preview_with_the_standard_text_has_the_link_Nieuwe_afspraak_maken()
    {
        var admin = await Admin();
        await Link("https://deskslot.example.nl/");
        var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/invitation/preview", new { text = "" }, Address)));
        var html = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)r["url"]!, address: Address))).Content.ReadAsStringAsync();
        Assert.Contains("Je kunt een nieuwe afspraak maken.", html);
        Assert.Contains(">Beste " + AppointmentTexts.PreviewGivenName + ",</p>", html);   // {aanhef}
        Assert.Contains(">" + InvitationTexts.LinkText + "</a>", html);
        Assert.DoesNotContain(AppointmentTexts.LinkText, html);
        await Link("");
    }

    [Fact]
    public async Task The_preview_shows_the_reminder_with_its_subject_and_without_a_web_address_a_note()
    {
        var admin = await Admin();
        await Link("");
        var service = await ServiceId();
        var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/preview", new { text = "<p>Hoi {naam}.</p><p>Link: {link}</p>", subjectPrefix = "", serviceId = service }, Address)));
        Assert.Equal(AppointmentTexts.NoAppUrl, (string?)r["note"]);
        Assert.StartsWith("Herinnering: ", (string)r["subject"]!);
        var page = await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)r["url"]!, address: Address));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(ContentSecurity.PreviewPolicy, page.Headers.GetValues("Content-Security-Policy").Single());
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Hoi " + AppointmentTexts.PreviewName + ".", html);
        Assert.DoesNotContain("Link:", html);
        Assert.Contains(ReminderTexts.Footer, html);

        // With a web address: no note, and the link is there.
        await Link("https://deskslot.example.nl/");
        r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/preview", new { }, Address)));
        Assert.Null((string?)r["note"]);
        html = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)r["url"]!, address: Address))).Content.ReadAsStringAsync();
        // The link is there, but without an address in the preview.
        Assert.Contains(">" + AppointmentTexts.LinkText + "</a>", html);
        Assert.DoesNotContain("href=", html);
        Assert.Contains("Beste " + AppointmentTexts.PreviewGivenName + ", dit is een herinnering aan je afspraak", html);   // {aanhef}

        // The appointment preview gives the same note.
        await Link("");
        var appt = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address)));
        Assert.Equal(AppointmentTexts.NoAppUrl, (string?)appt["note"]);
    }

    [Fact]
    public async Task The_preview_has_its_own_limit_per_admin()
    {
        var admin = await AdminSession.LoginAsync(_app, "herinneringlimiet");
        for (var i = 0; i < RateLimits.ReminderPreviewsPerAdmin; i++)
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/preview", new { }, Address))).StatusCode);
        await Limits.AssertTooMany(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/preview", new { }, Address)));
    }

    [Fact]
    public async Task The_test_mail_goes_only_within_the_allowed_domains_has_a_limit_and_no_address_in_the_audit_log()
    {
        var admin = await AdminSession.LoginAsync(_app, "testmailbeheer");
        await Link("https://deskslot.example.nl/");
        var service = await ServiceId();
        var outside = await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { serviceId = service, address = "iemand@example.com" }, Address));
        Assert.Equal((HttpStatusCode)422, outside.StatusCode);
        Assert.Contains(ReminderTexts.TestMailDomain, await outside.Content.ReadAsStringAsync());

        var ok = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { serviceId = service, address = "proef@voorbeeld.nl" }, Address)));
        Assert.Equal(ReminderTexts.TestMailSent, (string)ok["message"]!);
        var mail = _app.Mail.Sent.Last();
        Assert.Equal("proef@voorbeeld.nl", mail.To);
        Assert.Contains("Beste " + AppointmentTexts.PreviewGivenName + ",", mail.HtmlBody);   // test data with a first name
        Assert.Equal(AppointmentTexts.PreviewName, mail.ToName);
        Assert.DoesNotContain(await Audit(AuditTexts.ReminderTestSentText), a => a.Details.Contains('@'));
        Assert.Equal("testmailbeheer", (await Audit(AuditTexts.ReminderTestSentText)).Last().Who);

        // Without Send As: the Dutch reason on the screen and event 1005.
        _app.Mail.DenySendAs = true;
        try
        {
            var denied = await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { serviceId = service, address = "proef@voorbeeld.nl" }, Address));
            Assert.Equal((HttpStatusCode)422, denied.StatusCode);
            Assert.Contains(ReminderTexts.SendAsDenied, await denied.Content.ReadAsStringAsync());
            Assert.Contains(_app.Events.Written, e => e.Id == 1005);
        }
        finally { _app.Mail.DenySendAs = false; }

        // The fourth within a minute: the limit (3 per admin).
        await Limits.AssertTooMany(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/test", new { serviceId = service, address = "proef@voorbeeld.nl" }, Address)));
        Assert.Equal(3, RateLimits.ReminderTestsPerAdmin);
    }

    [Fact]
    public async Task Only_admins_with_the_csrf_header_reach_the_reminders()
    {
        var admin = await Admin();
        var noHeader = new HttpRequestMessage(HttpMethod.Put, Path) { Content = JsonContent.Create(new { enabled = false, time = "09:00", perMinute = 30 }) };
        noHeader.Headers.Add(AppFactory.ClientAddressHeader, Address);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.SendAsync(noHeader)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/retry/" + Guid.NewGuid(), new { }, Address))).StatusCode);

        var desk = await Desk.LoginAsync(_app, "herinneringbalie", Roles.Desk);
        var anonymous = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        foreach (var (method, path) in new[] { (HttpMethod.Get, Path), (HttpMethod.Put, Path), (HttpMethod.Post, Path + "/preview"), (HttpMethod.Post, Path + "/test"), (HttpMethod.Post, Path + "/retry/" + Guid.NewGuid()) })
        {
            var body = method == HttpMethod.Get ? null : new { };
            Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(method, path, body, Address))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Limits.Request(method, path, body, Address))).StatusCode);
            // A user of the booking screens has no admin session (choice 8): 401.
            Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Limits.Request(method, path, body, Address, sam: "GEBRUIKER"))).StatusCode);
        }
    }
}
