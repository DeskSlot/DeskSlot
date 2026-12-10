using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// The web address of the app on the page Instellingen (GET and PUT
/// /api/admin/settings), normalized, checked and audited in the area Instellingen; an older screen without the field
/// keeps it; a warning when the admin uses another host name (saving still works); the one-off move from the calendar
/// settings, after which the previews and the calendar tab use it; admins only.
/// </summary>
[Collection(WebCollection.Name)]
public class AppUrlSettingsApiTests : IClassFixture<DevelopmentApp>
{
    private const string Url = "https://deskslot.example.nl/";
    private readonly DevelopmentApp _app;
    private const string Address = AdminSession.Address;

    public AppUrlSettingsApiTests(DevelopmentApp app) => _app = app;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DevelopmentApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "webadresbeheer"));

    private async Task<JsonObject> Get(HttpClient admin, string path = "/api/admin/settings") =>
        (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, path, address: Address))).Content.ReadFromJsonAsync<JsonObject>())!;

    /// <summary>A PUT with the current values, the given web address (or without the field when null).</summary>
    private async Task<HttpResponseMessage> Put(HttpClient admin, string? appUrl)
    {
        var s = await Get(admin);
        var body = new JsonObject
        {
            ["localLogin"] = (bool)s["localLogin"]!, ["ipRanges"] = s["ipRanges"]!.DeepClone(), ["organizationName"] = (string)s["organizationName"]!,
            ["timeZone"] = (string)s["timeZone"]!, ["confirmSelfExclusion"] = false
        };
        if (appUrl is not null) body["appUrl"] = appUrl;
        return await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/settings", body, Address));
    }

    private async Task<string?> LastSettingsLine()
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.AsNoTracking().Where(a => a.Action == AuditKeys.SettingsChanged).OrderByDescending(a => a.Id).FirstOrDefaultAsync())?.Text();
    }

    [Fact]
    public async Task The_address_is_saved_on_the_page_Instellingen_normalized_checked_and_audited()
    {
        var admin = await Admin();
        try
        {
            await AppUrlSetting.SetAsync(_app, "");
            var empty = await Get(admin);
            Assert.Equal("", (string)empty["appUrl"]!);
            Assert.Equal(AppointmentTexts.NoAppUrl, (string?)empty["appUrlEmpty"]);
            Assert.Equal(AppointmentTexts.AppUrlExample, (string)empty["appUrlExample"]!);

            var r = await Put(admin, " https://DeskSlot.Example.nl ");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var saved = (await r.Content.ReadFromJsonAsync<JsonObject>())!["settings"]!;
            Assert.Equal(Url, (string)saved["appUrl"]!);
            Assert.Null((string?)saved["appUrlEmpty"]);
            Assert.Equal("webadres van de app: (leeg) → " + Url, await LastSettingsLine());
            Assert.Equal(Url, await _app.Services.GetRequiredService<IAppUrlProvider>().GetAppUrlAsync());

            // A wrong address: 400 with the Dutch message, nothing changes.
            var bad = await Put(admin, "https://deskslot.example.nl/admin/");
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Contains(AppointmentTexts.UrlPath, await bad.Content.ReadAsStringAsync());
            Assert.Equal(Url, (string)(await Get(admin))["appUrl"]!);

            // An older screen or script without the field keeps the stored address.
            Assert.Equal(HttpStatusCode.OK, (await Put(admin, null)).StatusCode);
            Assert.Equal(Url, (string)(await Get(admin))["appUrl"]!);

            // The tab Verbinding only shows it; a web address sent to the calendar API is ignored.
            Assert.Equal(Url, (string)(await Get(admin, "/api/admin/calendar"))["appUrl"]!);
        }
        finally { await AppUrlSetting.SetAsync(_app, ""); }
    }

    [Fact]
    public async Task Another_host_name_gives_a_warning_and_saving_still_works()
    {
        var admin = await Admin();
        try
        {
            // The test client uses the host name localhost: another name than the web address.
            var r = await Put(admin, Url);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var warning = (string?)(await r.Content.ReadFromJsonAsync<JsonObject>())!["settings"]!["appUrlWarning"];
            Assert.Equal(string.Format(AppointmentTexts.AppUrlOtherHost, Url, "localhost"), warning);
            Assert.Equal(Url, (string)(await Get(admin))["appUrl"]!);

            // Opened on the same host name (only the name counts, not the case): no warning.
            var same = Limits.Request(HttpMethod.Get, "/api/admin/settings", address: Address);
            same.Headers.Host = "DESKSLOT.example.nl";
            var answer = await admin.SendAsync(same);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            var body = (await answer.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Null((string?)body["appUrlWarning"]);
        }
        finally { await AppUrlSetting.SetAsync(_app, ""); }
    }

    [Fact]
    public async Task An_address_of_the_old_calendar_settings_moves_and_the_previews_use_it()
    {
        var admin = await Admin();
        try
        {
            await AppUrlSetting.SetAsync(_app, "");
            await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
            {
                // The JSON of the calendar link as an older installation has it.
                var row = await db.Settings.FindAsync("calendar");
                var json = row is null ? new JsonObject() : JsonNode.Parse(row.Value)!.AsObject();
                json["AppUrl"] = Url;
                if (row is null) db.Settings.Add(new Setting { Key = "calendar", Value = json.ToJsonString() });
                else row.Value = json.ToJsonString();
                await db.SaveChangesAsync();
            }
            // What the start of the app does once after the update.
            Assert.Equal(Url, await _app.Services.GetRequiredService<PortalSettings>().MoveAppUrlFromCalendarAsync());

            Assert.Equal(Url, (string)(await Get(admin))["appUrl"]!);
            var preview = (await (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address))).Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Null((string?)preview["note"]);   // the link is there: no note about an empty address
            Assert.Null(await _app.Services.GetRequiredService<PortalSettings>().MoveAppUrlFromCalendarAsync());
        }
        finally { await AppUrlSetting.SetAsync(_app, ""); }
    }

    [Fact]
    public async Task Desk_staff_cannot_change_it()
    {
        var desk = await Desk.LoginAsync(_app, "webadresbalie", Roles.Desk);
        var r = await desk.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/settings", new
        {
            localLogin = true, ipRanges = new[] { "0.0.0.0" }, organizationName = "Reserveringssysteem", timeZone = "Europe/Amsterdam",
            confirmSelfExclusion = false, appUrl = Url
        }, Address));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("", await _app.Services.GetRequiredService<IAppUrlProvider>().GetAppUrlAsync());
    }
}
