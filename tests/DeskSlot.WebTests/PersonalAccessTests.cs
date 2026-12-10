using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// Personal exceptions and the impact message through the API. A test user is given a row in
/// Users with the test name as id, so an exception can be made for it (the screen only offers known users).
/// </summary>
[Collection(WebCollection.Name)]
public class PersonalAccessApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public PersonalAccessApiTests(DevelopmentApp app) => _app = app;

    private const string Address = AdminSession.Address;

    private static object Access(string organization) => new
    {
        allow = new[] { new { conditions = new[] { new { attribute = "organization", @operator = "is", values = new[] { organization } } } } },
        exclude = Array.Empty<object>()
    };
    private static object NoRules => new { allow = Array.Empty<object>(), exclude = Array.Empty<object>() };

    private static object Service(string name, object access, bool confirmImpact = false) => new
    {
        name, subtitle = "", icon = "laptop", description = "", instructions = "", slotMinutes = 25, visibleFrom = (string?)null, visibleUntil = (string?)null,
        changeDeadlineHours = 24, reminderDays = 1, active = true, 
        showWithoutAccess = false, access, confirmImpact
    };

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DevelopmentApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "uitzonderingbeheer"));

    private async Task<HttpResponseMessage> AsAdmin(HttpMethod m, string path, object? body = null) =>
        await (await Admin()).SendAsync(Limits.Request(m, path, body, Address));

    private async Task<int> CreateAsync(string name, object access)
    {
        var r = await AsAdmin(HttpMethod.Post, "/api/admin/services", Service(name, access));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (int)(await r.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    }

    private async Task UserRow(string id, string organization)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        db.Users.Add(new AppUser { Id = id, DisplayName = "Collega " + id, Email = id.ToLowerInvariant() + "@voorbeeld.nl", Organization = organization, Department = "AB/CD" });
        await db.SaveChangesAsync();
    }

    private async Task<HttpResponseMessage> As(HttpMethod m, string path, string sam, string org, object? body = null)
    {
        var r = Limits.Request(m, path, body);
        r.Headers.Add("Cookie", $"dev_sam={sam}; dev_org={Uri.EscapeDataString(org)}; dev_dept=AB%2FCD");
        return await _app.CreateClient().SendAsync(r);
    }

    private async Task<Guid> BookAsync(int id, string sam, string org)
    {
        var days = new List<string>();
        var month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        for (var m = 0; m < 4; m++, month = month.AddMonths(1))
            days.AddRange((await (await As(HttpMethod.Get, $"/api/availability?serviceId={id}&year={month.Year}&month={month.Month}", sam, org)).Content.ReadFromJsonAsync<JsonObject>())!["days"]!.AsArray().Select(d => (string)d!));
        var slots = (await (await As(HttpMethod.Get, $"/api/slots?serviceId={id}&date={days[^1]}", sam, org)).Content.ReadFromJsonAsync<JsonArray>())!;
        var hold = await As(HttpMethod.Post, "/api/hold", sam, org, new { serviceId = id, startUtc = (string)slots[0]!["startUtc"]!, replaceReservationId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, hold.StatusCode);
        var book = await As(HttpMethod.Post, "/api/book", sam, org, new { holdId = (string)(await hold.Content.ReadFromJsonAsync<JsonObject>())!["holdId"]! });
        Assert.Equal(HttpStatusCode.OK, book.StatusCode);
        return Guid.Parse((string)(await book.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);
    }

    private static object Personal(string? userId, string? email, string kind, string remark = "Reden", bool confirmImpact = false) =>
        new { userId, email, kind, remark, endDate = (string?)null, confirmImpact };

    [Fact]
    public async Task An_exception_decides_before_the_rules_on_every_step_and_in_test_this_user()
    {
        var id = await CreateAsync("Uitzondering A", Access("Organisatie A"));
        await UserRow("USER31", "Organisatie B");
        await UserRow("USER32", "Organisatie A");

        var add = await AsAdmin(HttpMethod.Post, $"/api/admin/services/{id}/personal", Personal("USER31", null, "allow", "Pilotgroep"));
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var item = (await add.Content.ReadFromJsonAsync<JsonObject>())!["items"]!.AsArray().Single()!;
        Assert.Equal(("allow", "Pilotgroep", true, "Collega USER31"), ((string)item["kind"]!, (string)item["remark"]!, (bool)item["linked"]!, (string)item["name"]!));
        Assert.Equal("uitzonderingbeheer", (string)item["createdBy"]!);

        // Always allow for someone outside the rules: tile and booking work.
        var tiles = (await (await As(HttpMethod.Get, "/api/services", "USER31", "Organisatie B")).Content.ReadFromJsonAsync<JsonObject>())!["tiles"]!.AsArray();
        Assert.Contains(tiles, t => (int)t!["id"]! == id && t["noAccess"] is null);
        await BookAsync(id, "USER31", "Organisatie B");

        // Always deny for someone inside the rules: every step refused.
        Assert.Equal(HttpStatusCode.OK, (await AsAdmin(HttpMethod.Post, $"/api/admin/services/{id}/personal", Personal("USER32", null, "deny"))).StatusCode);
        var refused = await As(HttpMethod.Get, $"/api/availability?serviceId={id}&year=2026&month=11", "USER32", "Organisatie A");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("NoAccess", (string)(await refused.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(HttpMethod.Post, "/api/hold", "USER32", "Organisatie A", new { serviceId = id, startUtc = DateTime.UtcNow.AddDays(14), replaceReservationId = (Guid?)null })).StatusCode);

        // "Test deze gebruiker" names the exception; without the service id only the rules count.
        var check = await AsAdmin(HttpMethod.Post, "/api/admin/access/check", new { access = Access("Organisatie A"), userId = "USER32", serviceId = id });
        var test = (await check.Content.ReadFromJsonAsync<JsonObject>())!["test"]!;
        Assert.Equal((false, "deny"), ((bool)test["allowed"]!, (string)test["personal"]!));
        Assert.StartsWith("Toegang: nee. Bepaald door een persoonlijke uitzondering: altijd weigeren (Reden).", (string)test["text"]!);
        var rulesOnly = await AsAdmin(HttpMethod.Post, "/api/admin/access/check", new { access = Access("Organisatie A"), userId = "USER32" });
        Assert.True((bool)(await rulesOnly.Content.ReadFromJsonAsync<JsonObject>())!["test"]!["allowed"]!);
    }

    [Fact]
    public async Task Saving_rules_or_exceptions_that_take_away_access_asks_first_and_saves_nothing_before()
    {
        var id = await CreateAsync("Uitzondering impact", NoRules);
        await UserRow("USER33", "Organisatie A");
        await BookAsync(id, "USER33", "Organisatie A");
        await BookAsync(id, "USER34", "Organisatie A");   // test user without a row in Users: not evaluated

        var ask = await AsAdmin(HttpMethod.Put, $"/api/admin/services/{id}", Service("Uitzondering impact", Access("Organisatie B")));
        Assert.Equal(HttpStatusCode.Conflict, ask.StatusCode);
        var body = (await ask.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("ConfirmAccessImpact", (string)body["error"]!);
        var impact = body["impact"]!;
        Assert.Equal((1, 1, 0), ((int)impact["count"]!, (int)impact["notAssessed"]!, (int)impact["more"]!));
        Assert.NotEmpty((string)impact["items"]![0]!["name"]!);
        var services = (await (await AsAdmin(HttpMethod.Get, "/api/admin/services")).Content.ReadFromJsonAsync<JsonArray>())!;
        Assert.Equal("Geen regels: iedereen heeft toegang.", (string)services.Single(s => (int)s!["id"]! == id)!["accessSummary"]!);   // nothing saved

        Assert.Equal(HttpStatusCode.OK, (await AsAdmin(HttpMethod.Put, $"/api/admin/services/{id}", Service("Uitzondering impact", Access("Organisatie B"), confirmImpact: true))).StatusCode);

        // An "always allow" gives access back: no question. Removing it again does ask.
        var add = await AsAdmin(HttpMethod.Post, $"/api/admin/services/{id}/personal", Personal("USER33", null, "allow"));
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var pid = (int)(await add.Content.ReadFromJsonAsync<JsonObject>())!["items"]![0]!["id"]!;
        Assert.Equal(HttpStatusCode.Conflict, (await AsAdmin(HttpMethod.Post, $"/api/admin/services/{id}/personal/{pid}/delete", new { confirmImpact = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsAdmin(HttpMethod.Post, $"/api/admin/services/{id}/personal/{pid}/delete", new { confirmImpact = true })).StatusCode);

        // The appointments stay.
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal(2, await db.Reservations.CountAsync(r => r.ServiceId == id && r.Status == ReservationStatus.Booked));
    }

    [Fact]
    public async Task Errors_and_the_search_for_known_users()
    {
        var id = await CreateAsync("Uitzondering fouten", NoRules);
        await UserRow("USER35", "Organisatie A");
        var bad = await AsAdmin(HttpMethod.Post, $"/api/admin/services/{id}/personal", Personal(null, "nieuw@voorbeeld.nl", "allow", remark: " "));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(PersonalAccessTexts.RemarkRequired, (string)(await bad.Content.ReadFromJsonAsync<JsonObject>())!["errors"]![0]!);
        Assert.Equal(HttpStatusCode.OK, (await AsAdmin(HttpMethod.Post, $"/api/admin/services/{id}/personal", Personal(null, "nieuw@voorbeeld.nl", "deny"))).StatusCode);
        var list = (await (await AsAdmin(HttpMethod.Get, $"/api/admin/services/{id}/personal")).Content.ReadFromJsonAsync<JsonObject>())!;
        var open = list["items"]!.AsArray().Single()!;
        Assert.Equal((false, "nieuw@voorbeeld.nl"), ((bool)open["linked"]!, (string)open["email"]!));
        Assert.Equal(200, (int)list["limits"]!["max"]!);

        Assert.Empty((await (await AsAdmin(HttpMethod.Post, "/api/admin/access/people/search", new { q = "U" })).Content.ReadFromJsonAsync<JsonObject>())!["people"]!.AsArray());
        var people = (await (await AsAdmin(HttpMethod.Post, "/api/admin/access/people/search", new { q = "user35" })).Content.ReadFromJsonAsync<JsonObject>())!["people"]!.AsArray();
        Assert.Equal(("USER35", "user35@voorbeeld.nl", "Organisatie A"), ((string)people[0]!["id"]!, (string)people[0]!["email"]!, (string)people[0]!["organization"]!));

        // Without admin rights: no access to the exceptions.
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, $"/api/admin/services/{id}/personal", null))).StatusCode);
    }
}
