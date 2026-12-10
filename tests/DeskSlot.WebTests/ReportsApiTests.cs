using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Tests;

namespace DeskSlot.WebTests;

/// <summary>
/// The tab Rapporten and the logo through the API: the roles, the PDF answer without
/// caching, the audit line without names, a period without appointments, a wrong period, and the limit per user.
/// </summary>
[Collection(WebCollection.Name)]
public class ReportsApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public ReportsApiTests(DevelopmentApp app) => _app = app;

    private static Task<HttpResponseMessage> Post(HttpClient c, string kind, object body) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/reports/" + kind, body, Desk.Address));

    [Fact]
    public async Task Without_a_session_or_as_an_ordinary_user_nothing()
    {
        var client = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "week", new { date = "2026-11-09" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/reports/conflicts", new { }, sam: "USER1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/logo", address: Desk.Address))).StatusCode);
    }

    [Fact]
    public async Task Desk_staff_make_every_report_as_a_pdf_with_an_audit_line_without_names()
    {
        var desk = await Desk.LoginAsync(_app, "rapportbalie", "Desk");
        var svc = await Desk.ServiceAsync(_app, "Rapportdienst");
        var day = new DateOnly(2030, 3, 4);   // a Monday far ahead, so the appointment is still to come
        await Desk.AddAsync(_app, svc, day, "09:00", "Geheime Naam");

        var defaults = (await (await desk.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/reports", address: Desk.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(PeriodReportRules.MaxRows, (int)defaults["maxRows"]!);

        foreach (var (kind, body) in new (string, object)[]
                 {
                     ("week", new { date = Desk.D(day) }),
                     ("progress", new { from = Desk.D(day), to = Desk.D(day.AddDays(4)) }),
                     ("noshow", new { from = "2030-01-01", to = "2030-01-31" }),   // a period without no-shows: a PDF that says so
                     ("conflicts", new { })
                 })
        {
            var r = await Post(desk, kind, body);
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{kind}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
            Assert.Equal("application/pdf", r.Content.Headers.ContentType!.MediaType);
            Assert.Equal("no-store", r.Headers.CacheControl!.ToString());
            Assert.DoesNotContain("Geheime", r.Content.Headers.ContentDisposition!.FileName);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await r.Content.ReadAsByteArrayAsync())[..4]));
        }

        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var lines = (await db.AuditLog.OrderBy(a => a.Id).ToListAsync()).Where(a => a.ActionText() == AuditTexts.ReportMadeText && a.Who == "rapportbalie").Select(a => a.Text()).ToList();
        Assert.Equal(4, lines.Count);
        Assert.Contains(lines, l => l.StartsWith("Weekoverzicht; periode 2030-03-04 tot en met 2030-03-08"));
        Assert.Contains(lines, l => l.StartsWith("Niet verschenen; periode 2030-01-01 tot en met 2030-01-31; 0 regels"));
        Assert.All(lines, l => Assert.DoesNotContain("Geheime", l));
    }

    [Fact]
    public async Task A_wrong_period_gives_a_message()
    {
        var desk = await Desk.LoginAsync(_app, "rapportfout", "Desk");
        var r = await Post(desk, "progress", new { from = "2030-02-01", to = "2030-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        // A "tot en met" before the "van" has its own sentence; another wrong date the general one.
        Assert.Equal(PeriodReportTexts.PeriodReversed, (string?)(await r.Content.ReadFromJsonAsync<JsonObject>())!["message"]);
        var wrong = await Post(desk, "noshow", new { from = "gisteren", to = "2030-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(PeriodReportTexts.BadPeriod, (string?)(await wrong.Content.ReadFromJsonAsync<JsonObject>())!["message"]);
    }

    [Fact]
    public async Task The_reports_share_a_limit_per_user()
    {
        var desk = await Desk.LoginAsync(_app, "rapportlimiet", "Desk");
        for (var i = 0; i < Web.RateLimits.ReportsPerUser; i++)
            Assert.Equal(HttpStatusCode.OK, (await Post(desk, "conflicts", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(desk, "week", new { date = "2030-03-04" })).StatusCode);
        // Another desk user has an own counter.
        var other = await Desk.LoginAsync(_app, "rapportander", "Desk");
        Assert.Equal(HttpStatusCode.OK, (await Post(other, "conflicts", new { })).StatusCode);
    }

    [Fact]
    public async Task Only_admins_set_the_logo_and_it_is_checked_on_the_content()
    {
        var desk = await Desk.LoginAsync(_app, "logobalie", "Desk");
        var admin = await Desk.LoginAsync(_app, "logobeheer", "Admin");
        var png = Convert.ToBase64String(TestPng.Make(120, 30));
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/logo", new { data = png }, Desk.Address))).StatusCode);

        var wrong = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/logo", new { data = Convert.ToBase64String("<svg/>"u8.ToArray()) }, Desk.Address));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(LogoTexts.WrongType, (string?)(await wrong.Content.ReadFromJsonAsync<JsonObject>())!["message"]);

        var ok = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/logo", new { data = png }, Desk.Address));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var info = (await ok.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)info["present"]!);
        Assert.Equal("PNG", (string?)info["type"]);
        var image = await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/logo/image", address: Desk.Address));
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);

        // The day PDF and a report still work with the logo.
        Assert.Equal(HttpStatusCode.OK, (await Desk.Pdf(desk, "2030-03-04")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(desk, "conflicts", new { })).StatusCode);

        var removed = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/logo/remove", new { }, Desk.Address));
        Assert.False((bool)(await removed.Content.ReadFromJsonAsync<JsonObject>())!["present"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/logo/image", address: Desk.Address))).StatusCode);
    }
}
