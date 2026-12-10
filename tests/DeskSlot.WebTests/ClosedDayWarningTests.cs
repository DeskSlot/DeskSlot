using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// POST /api/admin/rules/check also names the newly closed days with appointments on them, with
/// the texts from the server; a moment on such a day is not reported a second time as overbooked (an override with
/// 0 places on the same day). The check saves nothing; only admins may use it.
/// </summary>
[Collection(WebCollection.Name)]
public class ClosedDayWarningTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public ClosedDayWarningTests(DevelopmentApp app) => _app = app;

    private async Task<string> BookedDate(string sam)
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var serviceId = (int)(await UserBooking.Tiles(client, sam))[0]!["id"]!;
        var id = await UserBooking.Book(client, serviceId, sam, lastDay: true);
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var start = (await db.Reservations.SingleAsync(r => r.Id == id)).StartUtc;
        return DateOnly.FromDateTime(_app.Services.GetRequiredService<BookingService>().Local(start)).ToString("yyyy-MM-dd");
    }

    private static async Task<JsonObject> Rules(HttpClient admin) =>
        (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;

    private static JsonObject Body(JsonObject rules, string closed, bool zeroPlaces)
    {
        var options = rules["options"]!.DeepClone().AsObject();
        options["closedDates"] = new JsonArray(closed);
        var overrides = zeroPlaces
            ? new JsonArray(new JsonObject { ["date"] = closed, ["places"] = 0, ["reason"] = "proef" })
            : rules["overrides"]!.DeepClone().AsArray();
        return new JsonObject { ["options"] = options, ["overrides"] = overrides };
    }

    [Fact]
    public async Task The_check_names_a_newly_closed_day_with_its_appointments_once_and_saves_nothing()
    {
        var date = await BookedDate("SLUITDAG");
        var admin = await AdminSession.LoginAsync(_app, "sluitbeheer");
        var rules = await Rules(admin);

        foreach (var zeroPlaces in new[] { false, true })
        {
            var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/rules/check", Body(rules, date, zeroPlaces), AdminSession.Address));
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var d = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
            var day = Assert.Single(d["closedDays"]!.AsArray())!;
            Assert.Equal(date, (string)day["date"]!);
            Assert.Equal(1, (int)day["count"]!);
            Assert.EndsWith(": 1 afspraak", (string)day["line"]!);
            Assert.Equal(ClosedDayTexts.Intro(1), (string)d["closedDaysIntro"]!);
            Assert.Equal(ClosedDayTexts.Footer, (string)d["closedDaysFooter"]!);
            // Not a second time as an overbooked moment, also not with 0 places on the same day.
            Assert.Empty(d["overbooked"]!.AsArray());
        }
        // The check saved nothing.
        Assert.Empty((await Rules(admin))["options"]!["closedDates"]!.AsArray());

        // An override with 0 places alone (the day stays open) is still the overbooking warning, without closed days.
        var only = Body(rules, date, zeroPlaces: true);
        only["options"]!["closedDates"] = new JsonArray();
        var o = (await (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/rules/check", only, AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Empty(o["closedDays"]!.AsArray());
        Assert.Single(o["overbooked"]!.AsArray());
    }

    [Fact]
    public async Task Desk_staff_may_not_use_the_check()
    {
        var desk = await Desk.LoginAsync(_app, "baliesluit", Roles.Desk);
        var admin = await AdminSession.LoginAsync(_app, "sluitbeheer2");
        var body = Body(await Rules(admin), "2026-12-01", zeroPlaces: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/rules/check", body, Desk.Address))).StatusCode);
    }
}
