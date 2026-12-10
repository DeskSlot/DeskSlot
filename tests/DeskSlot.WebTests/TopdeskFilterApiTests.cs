using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.WebTests;

/// <summary>
/// The TOPdesk filter on the tiles through the whole app: a made-up TOPdesk in memory with two
/// people: OUDLAPTOP has a laptop from 2021 and a phone from 2025, BEIDEOUD a laptop and a phone from 2021. Other names
/// are unknown in TOPdesk. The test users of Development are the users (their test name is the user name).
/// </summary>
[Collection(WebCollection.Name)]
public class TopdeskFilterApiTests : IClassFixture<TopdeskApp>
{
    private const string Address = AdminSession.Address;
    private const string LaptopId = "00000000-0000-4000-8000-000000000015";
    private const string PhoneId = "00000000-0000-4000-8000-000000000031";
    private const string PersonOld = "00000000-0000-4000-8000-000000000045";
    private const string PersonBoth = "00000000-0000-4000-8000-000000000046";
    private readonly TopdeskApp _app;

    public TopdeskFilterApiTests(TopdeskApp app)
    {
        _app = app;
        _app.Answer = Answer;
    }

    private static HttpResponseMessage V2(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/x.topdesk-am-assets-v2+json") };

    private static string Asset(string name, string template, string utc) =>
        $"{{\"name\":\"{name}\",\"type_id\":\"{template}\",\"@type\":{{\"name\":\"x\",\"icon\":\"x\"}},\"purchase-date\":\"{utc}\",\"unid\":\"00000000-0000-4000-8000-000000000099\"}}";

    /// <summary>As TOPdesk does: persons in v2 under "item", assets with type_id and a date in UTC without a Z.</summary>
    private static HttpResponseMessage Answer(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath;
        var query = Uri.UnescapeDataString(r.RequestUri.Query);
        if (path == "/tas/api/persons")
        {
            var id = query.Contains("networkLoginName==OUDLAPTOP;") ? PersonOld : query.Contains("networkLoginName==BEIDEOUD;") ? PersonBoth : null;
            return TopdeskApp.Json(id is null ? "{\"item\":[],\"size\":0}" : $"{{\"item\":[{{\"id\":\"{id}\",\"firstName\":\"x\",\"surName\":\"x\",\"dynamicName\":\"x\"}}],\"size\":1}}");
        }
        if (path == "/tas/api/assetmgmt/assets" && query.Contains("linkedTo=person/"))
        {
            var both = query.Contains(PersonBoth);
            var phone = both ? Asset("G21002", PhoneId, "2021-04-30T22:00:00.000") : Asset("G25002", PhoneId, "2025-04-30T22:00:00.000");
            return V2($"{{\"dataSet\":[{Asset("W21001", LaptopId, "2021-02-28T23:00:00.000")},{phone}],\"templates\":[]}}", HttpStatusCode.PartialContent);
        }
        if (path == "/tas/api/assetmgmt/templates")
            return TopdeskApp.Json($"{{\"dataSet\":[{{\"id\":\"{LaptopId}\",\"text\":\"Laptop\"}},{{\"id\":\"{PhoneId}\",\"text\":\"Smartphone\"}}]}}");
        return TopdeskApp.Standard(r);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopdeskApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => SetUpAsync(a));

    private static Task<HttpResponseMessage> Send(HttpClient c, HttpMethod m, string path, object? body = null) => c.SendAsync(Limits.Request(m, path, body, Address));

    private static async Task<JsonObject> Ok(Task<HttpResponseMessage> call)
    {
        var r = await call;
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static object NewService(string name, params (string Template, string Name, string Until)[] types) => new
    {
        name, subtitle = "filter", icon = "laptop", description = "", instructions = "", slotMinutes = 25, visibleFrom = (string?)null, visibleUntil = (string?)null,
        changeDeadlineHours = 24, reminderDays = 1, active = true,
        assetTypes = types.Select(t => new { templateId = t.Template, templateName = t.Name, purchasedFrom = (string?)null, purchasedUntil = t.Until }).ToList()
    };

    /// <summary>Once per app: the connection, a successful test, three services with Soorten (the seeded ones have none) and the filter on.</summary>
    private static async Task<HttpClient> SetUpAsync(TopdeskApp app)
    {
        var admin = await AdminSession.LoginAsync(app, "filterbeheer");
        await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk", new { address = "https://topdesk.voorbeeld.nl", loginName = "api-deskslot", password = "verzonnen-applicatiewachtwoord-2" }));
        // Before a test the filter cannot be switched on.
        var refused = await Send(admin, HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(TopdeskTexts.FilterNeedsTest, await refused.Content.ReadAsStringAsync());
        Assert.True((bool)(await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { })))["ok"]!);
        await Ok(Send(admin, HttpMethod.Post, "/api/admin/services", NewService("Filter laptop", (LaptopId, "Laptop", "2022-12-31"))));
        await Ok(Send(admin, HttpMethod.Post, "/api/admin/services", NewService("Filter telefoon", (PhoneId, "Smartphone", "2022-12-31"))));
        await Ok(Send(admin, HttpMethod.Post, "/api/admin/services", NewService("Filter beide", (LaptopId, "Laptop", "2022-12-31"), (PhoneId, "Smartphone", "2022-12-31"))));
        await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true }));
        return admin;
    }

    private async Task<JsonObject> Tiles(string sam, string query = "")
    {
        await Admin();
        var r = await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, "/api/services" + query, sam: sam));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static List<string> Names(JsonObject list) => list["tiles"]!.AsArray().Select(t => (string)t!["name"]!).ToList();

    [Fact]
    public async Task A_user_with_an_old_laptop_sees_the_laptop_tile_with_its_asset_and_not_the_others()
    {
        var list = await Tiles("OUDLAPTOP");
        var names = Names(list);
        Assert.Contains("Filter laptop", names);
        Assert.DoesNotContain("Filter telefoon", names);
        Assert.DoesNotContain("Filter beide", names);
        // The seeded services have no Soorten: always there.
        Assert.Contains("Monitor vervangen", names);
        Assert.True((bool)list["filtered"]!);
        Assert.False((bool)list["showAllLink"]!);
        Assert.False((bool)list["nothingFits"]!);
        var laptop = list["tiles"]!.AsArray().First(t => (string)t!["name"]! == "Filter laptop")!;
        var asset = Assert.Single(laptop["assets"]!.AsArray())!;
        Assert.Equal("W21001", (string)asset["id"]!);
        // The Soort, for the line above the calendar: the template name stored with the service.
        Assert.Equal("Laptop", (string)asset["type"]!);
        // 2021-02-28 23:00 UTC is 1 March 2021 in the Netherlands.
        Assert.Equal("2021-03-01", (string)asset["purchased"]!);
        // Only the own assets, and none on a tile without Soorten.
        Assert.Empty(list["tiles"]!.AsArray().First(t => (string)t!["name"]! == "Monitor vervangen")!["assets"]!.AsArray());
    }

    [Fact]
    public async Task With_both_devices_old_only_the_combined_tile_shows()
    {
        var names = Names(await Tiles("BEIDEOUD"));
        Assert.Contains("Filter beide", names);
        Assert.DoesNotContain("Filter laptop", names);
        Assert.DoesNotContain("Filter telefoon", names);
    }

    [Fact]
    public async Task A_user_unknown_in_TOPdesk_sees_all_tiles()
    {
        var list = await Tiles("ONBEKEND1");
        Assert.Contains("Filter laptop", Names(list));
        Assert.Contains("Filter beide", Names(list));
        Assert.False((bool)list["filtered"]!);
    }

    [Fact]
    public async Task All_tiles_with_the_link_only_when_the_link_is_on()
    {
        var admin = await Admin();
        // The link is off: ?all=1 changes nothing.
        Assert.DoesNotContain("Filter telefoon", Names(await Tiles("OUDLAPTOP", "?all=1")));
        await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = true, showAllLink = true, dateField = "purchase-date", yearFallback = true }));
        try
        {
            var filtered = await Tiles("OUDLAPTOP");
            Assert.True((bool)filtered["showAllLink"]!);
            var all = await Tiles("OUDLAPTOP", "?all=1");
            Assert.True((bool)all["all"]!);
            Assert.Contains("Filter telefoon", Names(all));
            Assert.Contains("Filter beide", Names(all));
        }
        finally
        {
            await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true }));
        }
    }

    [Fact]
    public async Task Booking_does_not_follow_the_filter()
    {
        // The filter is only for the tiles: a service that is filtered away can still be opened directly.
        var list = await Tiles("OUDLAPTOP");
        Assert.DoesNotContain("Filter telefoon", Names(list));
        var services = (await (await (await Admin()).SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/services", address: Address))).Content.ReadFromJsonAsync<JsonArray>())!;
        var phone = services.First(s => (string)s!["name"]! == "Filter telefoon")!;
        var r = await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, $"/api/availability?serviceId={(int)phone["id"]!}", sam: "OUDLAPTOP"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task A_fault_of_TOPdesk_shows_all_tiles_and_two_failed_checks_give_1008_then_1900()
    {
        var admin = await Admin();
        _app.Answer = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        try
        {
            var list = await Tiles("STORING1");
            Assert.Contains("Filter telefoon", Names(list));
            Assert.Contains("Filter laptop", Names(list));
            var client = _app.Services.GetRequiredService<TopdeskClient>();
            var health = _app.Services.GetRequiredService<TopdeskHealth>();
            // The light check goes past the waiting time; two failures in a row are a fault.
            Assert.False(await client.ProbeAsync(default));
            Assert.False(await client.ProbeAsync(default));
            Assert.Contains(_app.Events.Written, e => e.Id == 1008 && e.Message.Contains("http-500"));
            var state = await Ok(Send(admin, HttpMethod.Get, "/api/admin/topdesk"));
            Assert.True((bool)state["health"]!["down"]!);
            _app.Answer = Answer;
            Assert.True(await client.ProbeAsync(default));
            Assert.Contains(_app.Events.Written, e => e.Id == 1900 && e.Message.Contains("1008"));
            Assert.False(health.State().Down);
        }
        finally
        {
            _app.Answer = Answer;
            // A successful test ends the waiting time after the failure, for the other tests of this class.
            await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { }));
        }
    }

    [Fact]
    public async Task A_successful_connection_test_ends_the_fault_at_once_with_1900()
    {
        var admin = await Admin();
        var client = _app.Services.GetRequiredService<TopdeskClient>();
        _app.Answer = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        try
        {
            Assert.False(await client.ProbeAsync(default));
            Assert.False(await client.ProbeAsync(default));
            Assert.True((bool)(await Ok(Send(admin, HttpMethod.Get, "/api/admin/topdesk")))["health"]!["down"]!);
            var before = _app.Events.Written.Count(e => e.Id == 1900);
            _app.Answer = Answer;
            // A successful test ends the fault at once, not only the next light check.
            var test = await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { }));
            Assert.True((bool)test["ok"]!);
            Assert.Null((await Ok(Send(admin, HttpMethod.Get, "/api/admin/topdesk")))["health"]);
            Assert.Equal(before + 1, _app.Events.Written.Count(e => e.Id == 1900));
        }
        finally { _app.Answer = Answer; }
    }

    [Fact]
    public async Task Test_a_user_shows_the_assets_and_tiles_with_an_audit_line_without_them()
    {
        var admin = await Admin();
        var r = await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/usertest", new { username = "BEIDEOUD" }));
        Assert.Equal("Found", (string)r["outcome"]!);
        Assert.Equal(["W21001", "G21002"], r["assets"]!.AsArray().Select(a => (string)a!["id"]!));
        Assert.Equal("Laptop", (string)r["assets"]![0]!["template"]!);
        var tiles = r["tiles"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
        Assert.Contains("Filter beide (filter)", tiles);
        Assert.DoesNotContain("Filter laptop (filter)", tiles);
        Assert.False((bool)r["knownInApp"]!);
        var audit = await UserAdmin.Audit(_app, AuditKeys.TopdeskUserTested);
        var line = Assert.Single(audit, a => a.Details.Contains("BEIDEOUD"));
        Assert.DoesNotContain("W21001", line.Details);
        // Unknown in TOPdesk: all tiles; a name that may not go to TOPdesk: 400 and no call.
        Assert.Equal("PersonUnknown", (string)(await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/usertest", new { username = "NIEMAND" })))["outcome"]!);
        var bad = await Send(admin, HttpMethod.Post, "/api/admin/topdesk/usertest", new { username = "naam;archived==true" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task The_templates_and_the_Soorten_of_a_service_through_the_admin_API()
    {
        var admin = await Admin();
        var t = await Ok(Send(admin, HttpMethod.Get, "/api/admin/topdesk/templates"));
        Assert.True((bool)t["ok"]!);
        Assert.Equal(["Laptop", "Smartphone"], t["templates"]!.AsArray().Select(x => (string)x!["name"]!));
        var list = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/services", address: Address))).Content.ReadFromJsonAsync<JsonArray>())!;
        var both = list.First(s => (string)s!["name"]! == "Filter beide")!;
        Assert.Equal(2, both["assetTypes"]!.AsArray().Count);
        Assert.Equal("2022-12-31", (string)both["assetTypes"]![0]!["purchasedUntil"]!);
        // "Tot en met" is required, a template id must be a GUID.
        var noUntil = await Send(admin, HttpMethod.Post, "/api/admin/services", NewService("Filter fout", (LaptopId, "Laptop", "")));
        Assert.Equal(HttpStatusCode.BadRequest, noUntil.StatusCode);
        Assert.Contains(TopdeskTexts.TypeUntilMissing, await noUntil.Content.ReadAsStringAsync());
        var badId = await Send(admin, HttpMethod.Post, "/api/admin/services", NewService("Filter fout", ("geen-guid", "Laptop", "2022-12-31")));
        Assert.Equal(HttpStatusCode.BadRequest, badId.StatusCode);
        // The copy takes the Soorten along.
        var copy = await Ok(Send(admin, HttpMethod.Get, $"/api/admin/services/{(int)both["id"]!}/copy"));
        Assert.Equal(2, copy["assetTypes"]!.AsArray().Count);
    }

    [Fact]
    public async Task The_state_warns_when_the_claim_user_name_is_empty()
    {
        var state = await Ok(Send(await Admin(), HttpMethod.Get, "/api/admin/topdesk"));
        // In these tests SSO has no claim Gebruikersnaam.
        Assert.True((bool)state["usernameClaimMissing"]!);
        Assert.True((bool)state["filter"]!["enabled"]!);
        Assert.False((bool)state["madeUp"]!);
    }
}

/// <summary>The made-up TOPdesk of Development (no real TOPdesk set up): fixed templates and the assets of /api/dev/login.</summary>
[Collection(WebCollection.Name)]
public class MadeUpTopdeskTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public MadeUpTopdeskTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task The_filter_works_with_the_assets_of_the_test_login()
    {
        var admin = await AdminSession.LoginAsync(_app, "nabootsbeheer");
        Task<HttpResponseMessage> Send(HttpMethod m, string path, object? body = null) => admin.SendAsync(Limits.Request(m, path, body, AdminSession.Address));
        var t = (await (await Send(HttpMethod.Get, "/api/admin/topdesk/templates")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(["Laptop", "Monitor", "Smartphone", "Tablet"], t["templates"]!.AsArray().Select(x => (string)x!["name"]!));
        var laptop = (string)t["templates"]!.AsArray().First(x => (string)x!["name"]! == "Laptop")!["id"]!;
        var created = await Send(HttpMethod.Post, "/api/admin/services", new
        {
            name = "Nagebootst laptop", subtitle = "", icon = "laptop", description = "", instructions = "", slotMinutes = 25, changeDeadlineHours = 24, reminderDays = 1, active = true,
            assetTypes = new[] { new { templateId = laptop, templateName = "Laptop", purchasedFrom = (string?)null, purchasedUntil = "2022-12-31" } }
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        // No real TOPdesk: the filter can be switched on without a connection test.
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true })).StatusCode);
        Assert.True((bool)(await (await Send(HttpMethod.Get, "/api/admin/topdesk")).Content.ReadFromJsonAsync<JsonObject>())!["madeUp"]!);

        async Task<List<string>> Names(string cookie)
        {
            var r = new HttpRequestMessage(HttpMethod.Get, "/api/services");
            r.Headers.Add("Cookie", cookie);
            var list = (await (await _app.CreateClient().SendAsync(r)).Content.ReadFromJsonAsync<JsonObject>())!;
            return list["tiles"]!.AsArray().Select(x => (string)x!["name"]!).ToList();
        }
        Assert.Contains("Nagebootst laptop", await Names("dev_sam=NABOOTS1; dev_assets=Laptop:2021-03-01"));
        Assert.DoesNotContain("Nagebootst laptop", await Names("dev_sam=NABOOTS2; dev_assets=Laptop:2025-03-01"));
        // Without assets the person is unknown: all tiles.
        Assert.Contains("Nagebootst laptop", await Names("dev_sam=NABOOTS3"));
        // The login checks the value.
        var bad = await _app.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/api/dev/login?sam=X&assets=Fiets:2021-03-01");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var ok = await _app.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/api/dev/login?sam=X&assets=Laptop:2021-03-01,Smartphone:2022-05-01");
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Contains(ok.Headers.GetValues("Set-Cookie"), c => c.StartsWith("dev_assets=", StringComparison.Ordinal));
        await Send(HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = false, showAllLink = false, dateField = "purchase-date", yearFallback = true });
    }

    [Fact]
    public async Task A_booking_stores_the_fitting_assets_moving_keeps_them_and_the_desk_sees_them()
    {
        var admin = await AdminSession.LoginAsync(_app, "nabootsbalie");
        Task<HttpResponseMessage> Send(HttpMethod m, string path, object? body = null) => admin.SendAsync(Limits.Request(m, path, body, AdminSession.Address));
        var t = (await (await Send(HttpMethod.Get, "/api/admin/topdesk/templates")).Content.ReadFromJsonAsync<JsonObject>())!;
        var laptop = (string)t["templates"]!.AsArray().First(x => (string)x!["name"]! == "Laptop")!["id"]!;
        // changeDeadlineHours 0: the first free day can be tomorrow (on a weekend), and moving must not depend on the date.
        var created = await Send(HttpMethod.Post, "/api/admin/services", new
        {
            name = "Nagebootst boeken", subtitle = "", icon = "laptop", description = "", instructions = "", slotMinutes = 25, changeDeadlineHours = 0, reminderDays = 1, active = true,
            assetTypes = new[] { new { templateId = laptop, templateName = "Laptop", purchasedFrom = (string?)null, purchasedUntil = "2022-12-31" } }
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (int)(await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true })).StatusCode);
        try
        {
            async Task<JsonNode> As(HttpMethod m, string path, string cookie, object? body = null)
            {
                var r = Limits.Request(m, path, body);
                r.Headers.Add("Cookie", cookie);
                var res = await _app.CreateClient().SendAsync(r);
                Assert.True(res.IsSuccessStatusCode, $"{path}: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
                return (await res.Content.ReadFromJsonAsync<JsonNode>())!;
            }
            // index: the time on the first free day (moving takes another time of that day).
            async Task<(Guid Id, JsonArray Assets, string Date)> Book(string cookie, Guid? replace = null, int index = 0)
            {
                var a = await As(HttpMethod.Get, $"/api/availability?serviceId={id}", cookie);
                var month = (await As(HttpMethod.Get, $"/api/availability?serviceId={id}&year={(int)a["year"]!}&month={(int)a["month"]!}", cookie))["days"]!.AsArray();
                var day = (string)month[0]!;
                var slots = (await As(HttpMethod.Get, $"/api/slots?serviceId={id}&date={day}", cookie)).AsArray();
                var hold = await As(HttpMethod.Post, "/api/hold", cookie, new { serviceId = id, startUtc = (string)slots[Math.Min(index, slots.Count - 1)]!["startUtc"]!, replaceReservationId = replace });
                var book = await As(HttpMethod.Post, "/api/book", cookie, new { holdId = (string)hold["holdId"]! });
                return (Guid.Parse((string)book["id"]!), book["assets"]!.AsArray(), day);
            }

            var first = await Book("dev_sam=NABOOTS5; dev_assets=" + Uri.EscapeDataString("Laptop:2021-03-01,Smartphone:2020-01-01"));
            var asset = Assert.Single(first.Assets)!;
            Assert.Equal(("Laptop", "W21001"), ((string)asset["type"]!, (string)asset["id"]!));
            // Moving without assets in the cookie: the new appointment takes over those of the old one.
            var moved = await Book("dev_sam=NABOOTS5", first.Id, index: 1);
            Assert.Equal("W21001", (string)Assert.Single(moved.Assets)!["id"]!);
            // The desk page: the assets with the appointment.
            var day = (await (await Send(HttpMethod.Get, $"/api/desk/day?date={moved.Date}")).Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Contains(day["entries"]!.AsArray(), e => (string)e!["id"]! == moved.Id.ToString() && (string)e["assets"]! == "Laptop W21001");
            // A user whose tile was not filtered (the person is unknown): nothing stored.
            Assert.Empty((await Book("dev_sam=NABOOTS6")).Assets);
        }
        finally
        {
            await Send(HttpMethod.Put, "/api/admin/topdesk/filter", new { enabled = false, showAllLink = false, dateField = "purchase-date", yearFallback = true });
        }
    }
}
