using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// The day report by e-mail through the API: the block on the tab Agenda en e-mail (admins only, the
/// recipients within the allowed domains, an audit line without the addresses, the preview with the name of the
/// attachment) and Nu mailen on the tab Afspraken (desk staff and admins, one address, its own limit, audit without
/// address). With the recording mail service: never a call to Exchange.
/// </summary>
[Collection(WebCollection.Name)]
public class DayReportApiTests : IClassFixture<ReminderApp>
{
    private readonly ReminderApp _app;
    private const string Address = AdminSession.Address;
    private const string Path = "/api/admin/calendar/dayreport";

    public DayReportApiTests(ReminderApp app) => _app = app;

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

    private async Task Link()
    {
        var r = await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        }, "test", false);
        Assert.True(r.Ok, string.Join(" ", r.Errors));
        await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");
    }

    [Fact]
    public async Task Only_admins_set_the_block_with_recipients_in_the_allowed_domains_and_an_audit_line_without_addresses()
    {
        await Link();
        var admin = await Desk.LoginAsync(_app, "dagrapportbeheer", "Admin");
        var desk = await Desk.LoginAsync(_app, "dagrapportbalie", "Desk");
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address))).StatusCode);

        var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Get, Path, address: Address)));
        Assert.False((bool)r["enabled"]!);
        Assert.Equal("16:00", (string)r["sendTime"]!);
        Assert.Equal("NextWorkday", (string)r["for"]!);

        var refused = await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = true, recipients = new[] { "iemand@elders.example.com" } }, Address));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("buiten de toegestane ontvangstdomeinen", await refused.Content.ReadAsStringAsync());

        var saved = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path,
            new { enabled = true, recipients = new[] { "balie@voorbeeld.nl", "coordinator@voorbeeld.nl" }, sendTime = "15:30" }, Address)));
        Assert.Contains("ontvangers: 0 → 2", (string)saved["changes"]!);
        Assert.NotNull(saved["status"]!["next"]);
        var line = (await Audit(AuditTexts.DayReportSettingsText)).Last();
        Assert.DoesNotContain("@", line.Details);
        Assert.Equal("dagrapportbeheer", line.Who);

        var preview = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, Path + "/preview", new { text = "<p>Lijst {dag} {datum}: {aantal}</p>" }, Address)));
        Assert.StartsWith("/api/admin/calendar/preview/", (string)preview["url"]!);
        Assert.StartsWith("afspraken-", (string)preview["attachment"]!);
        Assert.StartsWith("[DeskSlot] Afspraken voor ", (string)preview["subject"]!);
        // The real number of appointments of the day of the report, the same count as the day overview.
        var date = ((string)preview["attachment"]!)["afspraken-".Length..^".pdf".Length];
        var day = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day?date=" + date, address: Address)));
        var count = day["entries"]!.AsArray().Count;
        Assert.Equal(count, (int)preview["count"]!);
        Assert.False(string.IsNullOrEmpty((string?)preview["day"]));
        var frame = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)preview["url"]!, address: Address))).Content.ReadAsStringAsync();
        Assert.Contains(count == 1 ? "1 afspraak" : count + " afspraken", frame);
        if (count == 0) Assert.Equal(DayReportMailTexts.PreviewEmpty, (string?)preview["dayNote"]);

        // Off again, so the block does not stay on for other tests.
        await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, Path, new { enabled = false }, Address)));
    }

    [Fact]
    public async Task Nu_mailen_sends_the_pdf_to_one_address_with_its_own_limit_and_an_audit_line_without_address()
    {
        await Link();
        var desk = await Desk.LoginAsync(_app, "numailen", "Desk");
        var post = (object body) => desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/day/mail", body, Address));
        var before = _app.Mail.Sent.Count;

        var outside = await post(new { date = "2030-03-04", address = "iemand@elders.example.com" });
        Assert.Equal((HttpStatusCode)422, outside.StatusCode);
        Assert.Equal(DayReportMailTexts.NowOutsideDomains, (string?)(await outside.Content.ReadFromJsonAsync<JsonObject>())!["message"]);

        var ok = await Json(await post(new { date = "2030-03-04", address = "balie@voorbeeld.nl" }));
        Assert.Equal(DayReportMailTexts.NowSent, (string)ok["message"]!);
        var mail = _app.Mail.Sent.Skip(before).Single();
        Assert.Equal("balie@voorbeeld.nl", mail.To);
        Assert.Equal("afspraken-2030-03-04.pdf", Assert.Single(mail.Attachments!).Name);
        var line = (await Audit(AuditTexts.DayReportNowText)).Last();
        Assert.Equal("datum 2030-03-04; 1 ontvanger", line.Details);

        // Three per minute (refused ones count too): the fourth is refused by the limit.
        Assert.Equal(HttpStatusCode.OK, (await post(new { date = "2030-03-04", address = "balie@voorbeeld.nl" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await post(new { date = "2030-03-04", address = "balie@voorbeeld.nl" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/day/mail", new { address = "balie@voorbeeld.nl" }, Address))).StatusCode);
    }

    [Fact]
    public async Task Without_send_as_nu_mailen_says_why()
    {
        await Link();
        var admin = await Desk.LoginAsync(_app, "numailensendas", "Admin");
        _app.Mail.DenySendAs = true;
        try
        {
            var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/day/mail", new { date = "2030-03-04", address = "balie@voorbeeld.nl" }, Address));
            Assert.Equal((HttpStatusCode)422, r.StatusCode);
            Assert.Contains("Send As", (string?)(await r.Content.ReadFromJsonAsync<JsonObject>())!["message"]);
        }
        finally { _app.Mail.DenySendAs = false; }
        Assert.Contains(await Audit(AuditTexts.DayReportNowFailedText), a => a.Who == "numailensendas" && a.Details.Contains("ErrorSendAsDenied"));
    }
}
