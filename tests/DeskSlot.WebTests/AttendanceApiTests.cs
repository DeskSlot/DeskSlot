using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// Attendance and "Opnieuw uitnodigen" on the tab Afspraken, through the real app: roles, the CSRF header,
/// the limit per desk user, transitions the server refuses, and the day overview with buttons from the server.
/// </summary>
[Collection(WebCollection.Name)]
public class AttendanceApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public AttendanceApiTests(DevelopmentApp app) => _app = app;

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneHelper.Find(_app.Services.GetRequiredService<SchedulingSettings>().Current.TimeZoneId)).DateTime);

    private static Task<HttpResponseMessage> Set(HttpClient c, Guid id, string status) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/attendance", new { id, status }, Desk.Address));

    private async Task<ReservationStatus> Status(Guid id)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == id)).Status;
    }

    [Fact]
    public async Task A_desk_user_records_attendance_and_the_server_refuses_what_is_not_allowed()
    {
        var service = await Desk.ServiceAsync(_app, "Aanwezigheid web");
        var yesterday = Today.AddDays(-1);
        var id = await Desk.AddAsync(_app, service, yesterday, "09:00", "Collega Gisteren");
        var future = await Desk.AddAsync(_app, service, Today.AddDays(5), "09:00", "Collega Later");
        var desk = await Desk.LoginAsync(_app, "aanwezig-balie", Roles.Desk);

        // The day overview gives the buttons of each row, and the earlier days without a registration.
        var day = (await (await Desk.Day(desk, "?date=" + Desk.D(yesterday))).Content.ReadFromJsonAsync<JsonObject>())!;
        var row = day["entries"]!.AsArray().Single(e => (string)e!["id"]! == id.ToString())!;
        Assert.Equal(["Attended", "NoShow"], row["actions"]!.AsArray().Select(a => (string)a!));
        Assert.True((int)day["unrecorded"]!["total"]! >= 1);
        Assert.Contains(day["unrecorded"]!["days"]!.AsArray(), d => (string)d!["date"]! == Desk.D(yesterday));

        Assert.Equal(HttpStatusCode.OK, (await Set(desk, id, "NoShow")).StatusCode);
        Assert.Equal(ReservationStatus.NoShow, await Status(id));
        Assert.Equal(HttpStatusCode.OK, (await Set(desk, id, "Attended")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Set(desk, id, "Booked")).StatusCode);   // Terugzetten
        Assert.Equal(ReservationStatus.Booked, await Status(id));

        // Refused by the server: a future appointment, a status that cannot be chosen, an unknown appointment.
        var notStarted = await Set(desk, future, "Attended");
        Assert.Equal(HttpStatusCode.Conflict, notStarted.StatusCode);
        Assert.Equal("NotStarted", (string)(await notStarted.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await Set(desk, id, "Cancelled")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Set(desk, id, "1")).StatusCode);   // never a number as status
        Assert.Equal(HttpStatusCode.NotFound, (await Set(desk, Guid.NewGuid(), "Attended")).StatusCode);
        Assert.Equal(ReservationStatus.Booked, await Status(future));

        // Alles verschenen: only the started Booked ones of the list.
        var all = await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/attendance/all", new { ids = new[] { id, future } }, Desk.Address));
        Assert.Equal(1, (int)(await all.Content.ReadFromJsonAsync<JsonObject>())!["changed"]!);
        Assert.Equal(ReservationStatus.Attended, await Status(id));
        Assert.Equal(ReservationStatus.Booked, await Status(future));

        var lines = await Limits.AuditAsync(_app, AuditTexts.AttendanceSetText);
        Assert.Contains(lines, l => l.Who == "aanwezig-balie" && l.Details == $"afspraak {id}: Geboekt → Niet verschenen");
        Assert.All(lines, l => Assert.DoesNotContain("Collega", l.Details));
    }

    [Fact]
    public async Task Without_a_desk_session_or_the_csrf_header_nothing_changes()
    {
        var service = await Desk.ServiceAsync(_app, "Aanwezigheid rechten");
        var id = await Desk.AddAsync(_app, service, Today.AddDays(-1), "10:00", "Collega Rechten");

        // A user of the booking pages (test user) has no desk session.
        var user = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/attendance", new { id, status = "Attended" }, "192.0.2.70", "user1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/invite", new { id }, "192.0.2.70", "user1"))).StatusCode);

        // A desk user without the header.
        var desk = await Desk.LoginAsync(_app, "aanwezig-csrf", Roles.Desk);
        var noHeader = new HttpRequestMessage(HttpMethod.Post, "/api/desk/attendance") { Content = JsonContent.Create(new { id, status = "Attended" }) };
        noHeader.Headers.Add(AppFactory.ClientAddressHeader, Desk.Address);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(noHeader)).StatusCode);

        // The text of the invitation is for admins only.
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar/invitation", new { text = "<p>x</p>" }, Desk.Address))).StatusCode);
        Assert.Equal(ReservationStatus.Booked, await Status(id));
    }

    [Fact]
    public async Task Invite_only_after_noshow_and_only_when_mail_can_go()
    {
        var service = await Desk.ServiceAsync(_app, "Aanwezigheid uitnodigen");
        var id = await Desk.AddAsync(_app, service, Today.AddDays(-1), "11:00", "Collega Uitnodigen");
        var admin = await Desk.LoginAsync(_app, "aanwezig-beheer", Roles.Admin);
        Task<HttpResponseMessage> Invite() => admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/invite", new { id }, Desk.Address));

        var notNoShow = await Invite();
        Assert.Equal(HttpStatusCode.Conflict, notNoShow.StatusCode);
        Assert.Equal("NotNoShow", (string)(await notNoShow.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);

        Assert.Equal(HttpStatusCode.OK, (await Set(admin, id, "NoShow")).StatusCode);
        // The development app has no EWS address and desk mailbox: the server says so, and nothing is asked.
        var off = await Invite();
        Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
        Assert.Equal("MailNotConfigured", (string)(await off.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.False(await db.Invitations.AnyAsync(x => x.ReservationId == id));

        // The day overview says why the question is not asked.
        var day = (await (await Desk.Day(admin, "?date=" + Desk.D(Today.AddDays(-1)))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.False((bool)day["invitePossible"]!);
        Assert.Equal(InvitationTexts.MailNotConfigured, (string)day["inviteNote"]!);
    }

    [Fact]
    public async Task The_limit_per_desk_user_gives_429_and_another_desk_user_goes_on()
    {
        var a = await Desk.LoginAsync(_app, "aanwezig-limiet-a", Roles.Desk);
        var b = await Desk.LoginAsync(_app, "aanwezig-limiet-b", Roles.Desk);
        for (var i = 0; i < RateLimits.AttendancePerUser; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await Set(a, Guid.NewGuid(), "Attended")).StatusCode);
        await Limits.AssertTooMany(await Set(a, Guid.NewGuid(), "Attended"));
        Assert.Equal(HttpStatusCode.NotFound, (await Set(b, Guid.NewGuid(), "Attended")).StatusCode);
    }
}

/// <summary>The Excel export of the tab Overzicht en export: the same selection as the CSV, another writer.</summary>
[Collection(WebCollection.Name)]
public class XlsxExportApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public XlsxExportApiTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task The_export_as_xlsx_is_a_workbook_with_an_audit_line_and_a_bad_format_is_refused()
    {
        var service = await Desk.ServiceAsync(_app, "Export Excel");
        var day = new DateOnly(2026, 6, 1);
        await Desk.AddAsync(_app, service, day, "09:00", "=1+1 Proef");
        var admin = await Desk.LoginAsync(_app, "export-excel", Roles.Admin);
        object Body(string format) => new { all = false, from = Desk.D(day), to = Desk.D(day), services = new[] { service }, format };

        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/export", Body("xlsx"), Desk.Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal("deskslot-afspraken-2026-06-01-2026-06-01.xlsx", r.Content.Headers.ContentDisposition!.FileNameStar ?? r.Content.Headers.ContentDisposition.FileName!.Trim('"'));
        Assert.Equal("no-store", r.Headers.CacheControl!.ToString());
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', bytes[0]);   // a zip, as every workbook
        Assert.Equal((byte)'K', bytes[1]);
        Assert.Contains(await Limits.AuditAsync(_app, AuditTexts.BookingsExportedText), l => l.Who == "export-excel" && l.Details.EndsWith("1 rij; " + AuditTexts.ExportXlsx));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/export", Body("pdf"), Desk.Address))).StatusCode);
        var csv = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/export", Body("csv"), Desk.Address));
        Assert.Contains(";Keer niet verschenen\r\n", await csv.Content.ReadAsStringAsync());
    }
}
