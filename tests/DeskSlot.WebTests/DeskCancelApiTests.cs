using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reminders;

namespace DeskSlot.WebTests;

/// <summary>
/// Cancelling by the desk on the tab Afspraken, through the real app: roles, the CSRF
/// header, the reason, what the server refuses, the list of cancelled appointments and the tab of the mail text.
/// </summary>
[Collection(WebCollection.Name)]
public class DeskCancelApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public DeskCancelApiTests(DevelopmentApp app) => _app = app;

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneHelper.Find(_app.Services.GetRequiredService<SchedulingSettings>().Current.TimeZoneId)).DateTime);

    private static Task<HttpResponseMessage> Cancel(HttpClient c, Guid id, string? reason) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/cancel", new { id, reason }, Desk.Address));

    private async Task<ReservationStatus> Status(Guid id)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == id)).Status;
    }

    private static async Task<string> Error(HttpResponseMessage r) => (string)(await r.Content.ReadFromJsonAsync<JsonObject>())!["error"]!;

    [Fact]
    public async Task A_desk_user_cancels_with_a_reason_and_the_day_lists_it_apart()
    {
        var service = await Desk.ServiceAsync(_app, "Annuleren web");
        var day = Today.AddDays(5);
        var id = await Desk.AddAsync(_app, service, day, "09:00", "Collega Annuleren");
        var other = await Desk.AddAsync(_app, service, day, "10:00", "Collega Blijft");
        var desk = await Desk.LoginAsync(_app, "annuleer-balie", Roles.Desk);

        var before = (await (await Desk.Day(desk, "?date=" + Desk.D(day))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)before["entries"]!.AsArray().Single(e => (string)e!["id"]! == id.ToString())!["canCancel"]!);
        Assert.Equal(200, (int)before["maxReason"]!);

        var empty = await Cancel(desk, id, "  ");
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("NoReason", await Error(empty));
        Assert.Equal(HttpStatusCode.BadRequest, (await Cancel(desk, id, new string('x', 201))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Cancel(desk, Guid.NewGuid(), "Ziek.")).StatusCode);

        var ok = await Cancel(desk, id, "De balie is gesloten.");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(CancellationTexts.CancelledOne, (string)(await ok.Content.ReadFromJsonAsync<JsonObject>())!["message"]!);
        Assert.Equal(ReservationStatus.Cancelled, await Status(id));
        var again = await Cancel(desk, id, "De balie is gesloten.");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("Cancelled", await Error(again));

        var after = (await (await Desk.Day(desk, "?date=" + Desk.D(day))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.DoesNotContain(after["entries"]!.AsArray(), e => (string)e!["id"]! == id.ToString());
        var c = Assert.Single(after["cancelled"]!.AsArray())!;
        Assert.Equal(id.ToString(), (string)c["id"]!);
        Assert.Equal("De balie is gesloten.", (string)c["reason"]!);
        Assert.Equal("Collega Annuleren", (string)c["name"]!);
        Assert.Equal("09:00 – 09:25", (string)c["time"]!);
        Assert.NotNull(c["mail"]!["state"]);

        var lines = await Limits.AuditAsync(_app, AuditTexts.DeskCancelledText);
        Assert.Contains(lines, l => l.Who == "annuleer-balie" && l.Details.Contains(id.ToString()));
        Assert.All(lines, l => Assert.DoesNotContain("gesloten", l.Details));
        Assert.All(lines, l => Assert.DoesNotContain("Collega", l.Details));
        Assert.Equal(ReservationStatus.Booked, await Status(other));
    }

    [Fact]
    public async Task All_of_the_day_takes_only_appointments_that_have_not_started()
    {
        var service = await Desk.ServiceAsync(_app, "Annuleren dag");
        var a = await Desk.AddAsync(_app, service, Today.AddDays(6), "09:00", "Collega Een");
        var b = await Desk.AddAsync(_app, service, Today.AddDays(6), "09:30", "Collega Twee");
        var past = await Desk.AddAsync(_app, service, Today.AddDays(-1), "09:00", "Collega Gisteren");
        var admin = await Desk.LoginAsync(_app, "annuleer-beheer", Roles.Admin);

        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/cancel/all", new { ids = new[] { a, b, past }, reason = "Storing." }, Desk.Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(2, (int)body["cancelled"]!);
        Assert.Equal("2 afspraken zijn geannuleerd.", (string)body["message"]!);
        Assert.Equal(ReservationStatus.Booked, await Status(past));

        var none = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/cancel/all", new { ids = new[] { a, past }, reason = "Storing." }, Desk.Address));
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Equal("NoneToCancel", await Error(none));
        var started = await Cancel(admin, past, "Storing.");
        Assert.Equal(HttpStatusCode.Conflict, started.StatusCode);
        Assert.Equal("Started", await Error(started));
    }

    [Fact]
    public async Task Without_a_desk_session_or_the_csrf_header_nothing_changes_and_the_text_is_for_admins()
    {
        var service = await Desk.ServiceAsync(_app, "Annuleren rechten");
        var id = await Desk.AddAsync(_app, service, Today.AddDays(5), "11:00", "Collega Rechten");
        var user = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/cancel", new { id, reason = "x" }, "192.0.2.71", "user1"))).StatusCode);

        var desk = await Desk.LoginAsync(_app, "annuleer-csrf", Roles.Desk);
        var noHeader = new HttpRequestMessage(HttpMethod.Post, "/api/desk/cancel") { Content = JsonContent.Create(new { id, reason = "x" }) };
        noHeader.Headers.Add(AppFactory.ClientAddressHeader, Desk.Address);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(noHeader)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar/cancellation", new { enabled = false, text = "" }, Desk.Address))).StatusCode);
        Assert.Equal(ReservationStatus.Booked, await Status(id));
    }

    [Fact]
    public async Task The_admin_sets_the_switch_and_the_text_with_a_preview()
    {
        var admin = await Desk.LoginAsync(_app, "annuleer-tekst", Roles.Admin);
        async Task<JsonObject> Get() => (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar/cancellation", address: Desk.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        var get = await Get();
        Assert.True((bool)get["enabled"]!);
        Assert.Equal(CancellationTexts.DefaultTemplate, (string)get["defaultTemplate"]!);

        var put = await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar/cancellation", new { enabled = false, text = "<p>Beste {naam}, reden: {reden}</p>" }, Desk.Address));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.False((bool)(await Get())["enabled"]!);

        var preview = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/cancellation/preview", new { text = (string?)null }, Desk.Address));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var p = (await preview.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.StartsWith("Afspraak geannuleerd: ", (string)p["subject"]!);
        var html = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)p["url"]!, address: Desk.Address))).Content.ReadAsStringAsync();
        Assert.Contains("reden: " + CancellationTexts.PreviewReason, html);
        // The own, saved text keeps {naam} (the whole name); the standard text has {aanhef} with the first name.
        Assert.Contains("Beste " + AppointmentTexts.PreviewName + ", reden: ", html);
        var standard = (await (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/cancellation/preview", new { text = "" }, Desk.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        var standardHtml = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)standard["url"]!, address: Desk.Address))).Content.ReadAsStringAsync();
        Assert.Contains(">Beste " + AppointmentTexts.PreviewGivenName + ",</p>", standardHtml);

        // The day overview says no mail goes now.
        var day = (await (await Desk.Day(admin)).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.False((bool)day["cancelMail"]!);
        Assert.Equal("Off", (string)day["cancelNoMail"]!);
        Assert.Equal(CancellationTexts.NoteOff, (string)day["cancelNote"]!);

        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar/cancellation", new { enabled = true, text = "" }, Desk.Address))).StatusCode);
        var lines = await Limits.AuditAsync(_app, AuditTexts.DeskCancelSettingsText);
        Assert.Contains(lines, l => l.Details == "e-mail bij annuleren: aan → uit; tekst: gewijzigd");
        Assert.All(lines, l => Assert.DoesNotContain("Beste", l.Details));
    }
}
