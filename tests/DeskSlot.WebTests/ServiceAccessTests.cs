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
/// Access rules per service through the API: the admin saves them with the service, a test user
/// gets organisation and department through /api/dev/login, and every user step is refused without access.
/// </summary>
[Collection(WebCollection.Name)]
public class ServiceAccessApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public ServiceAccessApiTests(DevelopmentApp app) => _app = app;

    private const string Address = AdminSession.Address;

    private static object Cond(string attribute, string op, params string[] values) => new { attribute, @operator = op, values };
    private static object Rule(params object[] conditions) => new { conditions };

    private static object Service(string name, object? access, bool show = false) => new
    {
        name, subtitle = "", icon = "laptop", description = "", instructions = "", slotMinutes = 25, visibleFrom = (string?)null, visibleUntil = (string?)null,
        changeDeadlineHours = 24, reminderDays = 1, active = true, 
        showWithoutAccess = show, access
    };

    private static object OnlyA => new { allow = new[] { Rule(Cond("organization", "is", "Organisatie A")) }, exclude = Array.Empty<object>() };

    // One admin session per app: logging in has a limit per address (10 per minute).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DevelopmentApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "toegangbeheer"));

    private async Task<(HttpClient Admin, int Id)> CreateAsync(string name, object? access, bool show = false)
    {
        var admin = await Admin();
        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/services", Service(name, access, show), Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (admin, (int)(await r.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);
    }

    /// <summary>A request as a test user with organisation and department in the test cookies (as /api/dev/login sets them).</summary>
    private static HttpRequestMessage As(HttpMethod method, string path, string sam, string? org, string? dep, object? body = null)
    {
        var r = Limits.Request(method, path, body);
        var cookie = "dev_sam=" + sam;
        if (org != null) cookie += "; dev_org=" + Uri.EscapeDataString(org);
        if (dep != null) cookie += "; dev_dept=" + Uri.EscapeDataString(dep);
        r.Headers.Add("Cookie", cookie);
        return r;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod m, string path, string sam, string? org, string? dep, object? body = null) =>
        await _app.CreateClient().SendAsync(As(m, path, sam, org, dep, body));

    [Fact]
    public async Task A_combination_icon_is_saved_as_is_and_shown_on_the_tile_and_a_wrong_one_is_refused()
    {
        var admin = await Admin();
        var body = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Service("Combinatie-icoon", null)))!.AsObject();
        body["icon"] = "laptop&phone";
        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/services", body, Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var id = (int)(await r.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;

        var list = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/services", address: Address))).Content.ReadFromJsonAsync<JsonArray>())!;
        Assert.Equal("laptop&phone", (string?)list.Single(s => (int)s!["id"]! == id)!["icon"]);
        var tiles = (await (await Send(HttpMethod.Get, "/api/services", "ICON1", null, null)).Content.ReadFromJsonAsync<JsonObject>())!["tiles"]!.AsArray();
        Assert.Equal("laptop&phone", (string?)tiles.Single(s => (int)s!["id"]! == id)!["icon"]);

        foreach (var wrong in new[] { "laptop&laptop", "laptop&phone&monitor", "laptop&", "bestaat-niet&phone" })
        {
            body["name"] = "Fout icoon " + wrong;
            body["icon"] = wrong;
            var bad = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/services", body, Address));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Contains("Kies een icoon uit de bibliotheek.", await bad.Content.ReadAsStringAsync());
        }
    }

    private async Task<JsonArray> Tiles(string sam, string? org, string? dep) =>
        (await (await Send(HttpMethod.Get, "/api/services", sam, org, dep)).Content.ReadFromJsonAsync<JsonObject>())!["tiles"]!.AsArray();

    /// <summary>The first free time on the last free day of the booking window (far beyond the change deadline).</summary>
    private async Task<string> FirstSlot(int id, string sam, string? org, string? dep)
    {
        var days = new List<string>();
        var month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        for (var m = 0; m < 4; m++, month = month.AddMonths(1))
            days.AddRange((await (await Send(HttpMethod.Get, $"/api/availability?serviceId={id}&year={month.Year}&month={month.Month}", sam, org, dep)).Content.ReadFromJsonAsync<JsonObject>())!["days"]!.AsArray().Select(d => (string)d!));
        var slots = (await (await Send(HttpMethod.Get, $"/api/slots?serviceId={id}&date={days[^1]}", sam, org, dep)).Content.ReadFromJsonAsync<JsonArray>())!;
        return (string)slots[0]!["startUtc"]!;
    }

    private async Task<Guid> BookAsync(int id, string sam, string? org, string? dep)
    {
        var start = await FirstSlot(id, sam, org, dep);
        var hold = await Send(HttpMethod.Post, "/api/hold", sam, org, dep, new { serviceId = id, startUtc = start, replaceReservationId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, hold.StatusCode);
        var holdId = (string)(await hold.Content.ReadFromJsonAsync<JsonObject>())!["holdId"]!;
        var book = await Send(HttpMethod.Post, "/api/book", sam, org, dep, new { holdId });
        Assert.Equal(HttpStatusCode.OK, book.StatusCode);
        return Guid.Parse((string)(await book.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);
    }

    private static async Task AssertRefused(HttpResponseMessage r, string code)
    {
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(code, (string)(await r.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);
    }

    [Fact]
    public async Task Dev_login_gives_the_test_user_an_organisation_and_department()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var login = await client.GetAsync("/api/dev/login?sam=user7&organization=Organisatie%20A&department=AB%2FCD");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var cookies = string.Join("; ", login.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        Assert.Contains("dev_org=Organisatie%20A", cookies);

        var me = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        me.Headers.Add("Cookie", cookies);
        var user = (await (await client.SendAsync(me)).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(("USER7", "Organisatie A", "AB/CD"), ((string)user["sam"]!, (string)user["organization"]!, (string)user["department"]!));

        // Without parameters: the old default and no department; the cookies are removed.
        var plain = await client.GetAsync("/api/dev/login?sam=user7");
        Assert.Contains(plain.Headers.GetValues("Set-Cookie"), c => c.StartsWith("dev_org=;") && c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        var defaults = (await (await _app.CreateClient().SendAsync(As(HttpMethod.Get, "/api/me", "USER7", null, null))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(("Voorbeeldorganisatie", ""), ((string)defaults["organization"]!, (string)defaults["department"]!));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/dev/login?sam=user7&organization=" + new string('a', 201))).StatusCode);
    }

    [Fact]
    public async Task Without_access_every_user_step_is_refused_and_the_tile_is_hidden()
    {
        var (_, id) = await CreateAsync("Toegang alleen A", OnlyA);

        Assert.Contains(await Tiles("TOEA", "Organisatie A", ""), t => (int)t!["id"]! == id);
        Assert.DoesNotContain(await Tiles("TOEB", "Organisatie B", ""), t => (int)t!["id"]! == id);

        // Directly through the API, also with a hidden tile: always refused.
        await AssertRefused(await Send(HttpMethod.Get, $"/api/availability?serviceId={id}&year=2026&month=11", "TOEB", "Organisatie B", ""), "NoAccess");
        await AssertRefused(await Send(HttpMethod.Get, $"/api/slots?serviceId={id}&date=2026-11-02", "TOEB", "Organisatie B", ""), "NoAccess");
        var start = await FirstSlot(id, "TOEA", "Organisatie A", "");
        await AssertRefused(await Send(HttpMethod.Post, "/api/hold", "TOEB", "Organisatie B", "", new { serviceId = id, startUtc = start }), "NoAccess");

        // A hold made by someone with access cannot be booked by the same user after a change of organisation.
        var hold = await Send(HttpMethod.Post, "/api/hold", "TOEC", "Organisatie A", "", new { serviceId = id, startUtc = start });
        var holdId = (string)(await hold.Content.ReadFromJsonAsync<JsonObject>())!["holdId"]!;
        await AssertRefused(await Send(HttpMethod.Post, "/api/book", "TOEC", "Organisatie B", "", new { holdId }), "NoAccess");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, "/api/book", "TOEC", "Organisatie A", "", new { holdId })).StatusCode);
    }

    [Fact]
    public async Task Show_with_explanation_and_missing_data_give_a_disabled_tile_with_the_reason()
    {
        var (_, shown) = await CreateAsync("Toegang getoond", OnlyA, show: true);
        var (_, byDepartment) = await CreateAsync("Toegang per afdeling", new { allow = new[] { Rule(Cond("department", "startsWith", "AB")) }, exclude = Array.Empty<object>() });

        var tiles = await Tiles("TOED", "Organisatie B", "");
        Assert.Equal("NoAccess", (string)tiles.Single(t => (int)t!["id"]! == shown)!["noAccess"]!);
        Assert.Equal("AccessIncomplete", (string)tiles.Single(t => (int)t!["id"]! == byDepartment)!["noAccess"]!);   // also with "hide"
        await AssertRefused(await Send(HttpMethod.Get, $"/api/slots?serviceId={byDepartment}&date=2026-11-02", "TOED", "Organisatie B", ""), "AccessIncomplete");

        var withDepartment = await Tiles("TOEE", "Organisatie B", "AB/CD");
        Assert.Null(withDepartment.Single(t => (int)t!["id"]! == byDepartment)!["noAccess"]);
        Assert.DoesNotContain(await Tiles("TOEF", "Organisatie B", "XY/CD"), t => (int)t!["id"]! == byDepartment);
    }

    [Fact]
    public async Task An_existing_appointment_stays_and_can_be_cancelled_but_not_moved_after_a_rule_change()
    {
        var (admin, id) = await CreateAsync("Toegang verzetten", null);
        var reservation = await BookAsync(id, "TOEG", "Organisatie B", "");

        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Put, $"/api/admin/services/{id}", Service("Toegang verzetten", OnlyA), Address))).StatusCode);

        var mine = (await (await Send(HttpMethod.Get, "/api/my-reservations", "TOEG", "Organisatie B", "")).Content.ReadFromJsonAsync<JsonArray>())!;
        var row = mine.Single(r => (string)r!["id"]! == reservation.ToString())!;
        Assert.True((bool)row["canChange"]!);
        Assert.False((bool)row["canReschedule"]!);
        var start = await FirstSlot(id, "TOEH", "Organisatie A", "");
        await AssertRefused(await Send(HttpMethod.Post, "/api/hold", "TOEG", "Organisatie B", "", new { serviceId = id, startUtc = start, replaceReservationId = reservation }), "NoAccess");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/reservations/{reservation}/cancel", "TOEG", "Organisatie B", "", new { })).StatusCode);
    }

    [Fact]
    public async Task The_admin_api_returns_validates_and_copies_the_rules()
    {
        var access = new
        {
            allow = new[] { Rule(Cond("organization", "is", " Organisatie A "), Cond("department", "isOneOf", "AB/CD", "AB/EF")) },
            exclude = new[] { Rule(Cond("department", "startsWith", "XY")) }
        };
        var (admin, id) = await CreateAsync("Toegang beheer", access, show: true);
        var list = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/services", address: Address))).Content.ReadFromJsonAsync<JsonArray>())!;
        var row = list.Single(s => (int)s!["id"]! == id)!;
        Assert.True((bool)row["showWithoutAccess"]!);
        Assert.Equal("Organisatie A", (string)row["access"]!["allow"]![0]!["conditions"]![0]!["values"]![0]!);
        Assert.Equal("Toegestaan als: organisatie is Organisatie A en afdeling is een van AB/CD, AB/EF. Behalve als: afdeling begint met XY.", (string)row["accessSummary"]!);

        var copy = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, $"/api/admin/services/{id}/copy", address: Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal((string)row["accessSummary"]!, (string)copy["accessSummary"]!);
        Assert.True((bool)copy["showWithoutAccess"]!);

        var tooMany = new { allow = Enumerable.Range(0, 21).Select(_ => Rule(Cond("organization", "is", "A"))).ToArray(), exclude = Array.Empty<object>() };
        var bad = await admin.SendAsync(Limits.Request(HttpMethod.Put, $"/api/admin/services/{id}", Service("Toegang beheer", tooMany), Address));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("hooguit 20 regels", await bad.Content.ReadAsStringAsync());
        var unknown = await admin.SendAsync(Limits.Request(HttpMethod.Put, $"/api/admin/services/{id}", Service("Toegang beheer", new { allow = new[] { Rule(Cond("organization", "contains", "A")) } }), Address));
        Assert.Contains(ServiceAccessTexts.UnknownOperator, await unknown.Content.ReadAsStringAsync());

        var lines = await UserAdmin.Audit(_app, AuditTexts.ServiceAccessChangedText);
        Assert.Contains(lines, l => l.Details.StartsWith("Toegang beheer: Geen regels") && l.Details.EndsWith("(zonder toegang: tonen met uitleg)"));
    }

    [Fact]
    public async Task Test_this_user_shows_the_outcome_the_deciding_rule_and_the_missing_attribute()
    {
        var admin = await Admin();
        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.Users.Add(new AppUser { Id = "00000000-0000-0000-0000-00000000c0de", DisplayName = "Collega Test", Email = "collega@voorbeeld.nl", Organization = "Organisatie A", Department = "" });
            await db.SaveChangesAsync();
        }
        var access = new { allow = new[] { Rule(Cond("organization", "is", "Organisatie A")) }, exclude = new[] { Rule(Cond("department", "startsWith", "XY")) } };

        async Task<JsonObject> Check(object body)
        {
            var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/access/check", body, Address));
            return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        }

        var known = await Check(new { access, userId = "00000000-0000-0000-0000-00000000c0de" });
        Assert.False((bool)known["test"]!["allowed"]!);
        Assert.Equal("Uitsluitregel 1", (string)known["test"]!["rule"]!);
        Assert.Equal("afdeling", (string)known["test"]!["missing"]![0]!);
        Assert.Equal("Toegestaan als: organisatie is Organisatie A. Behalve als: afdeling begint met XY.", (string)known["summary"]!);

        var typed = await Check(new { access, typed = true, organization = "Organisatie A", department = "AB/CD" });
        Assert.Equal("Toegang: ja. Bepaald door toelatingsregel 1; geen uitsluitregel klopt.", (string)typed["test"]!["text"]!);
        var excluded = await Check(new { access, typed = true, organization = "Organisatie A", department = "xy/cd" });
        Assert.Equal("Uitsluitregel 1", (string)excluded["test"]!["rule"]!);

        var onlySummary = await Check(new { access });
        Assert.Null(onlySummary["test"]);
        var invalid = await Check(new { access = new { allow = new[] { Rule() } } });
        Assert.NotEmpty(invalid["errors"]!.AsArray());
        var missing = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/access/check", new { access, userId = "bestaat-niet" }, Address));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task The_separator_and_the_choice_lists_are_for_admins_only()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/access/values", address: Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/access/check", new { }, Address))).StatusCode);

        var admin = await Admin();
        var bad = await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/access/separator", new { separator = "ab" }, Address));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var ok = await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/access/separator", new { separator = "/" }, Address));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var values = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/access/values", address: Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("/", (string)values["separator"]!);
        Assert.Equal(6, values["operators"]!.AsArray().Count);
        Assert.Equal(20, (int)values["limits"]!["rules"]!);
        var accessTab = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/access", address: Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("/", (string)accessTab["departmentSeparator"]!);
    }
}
