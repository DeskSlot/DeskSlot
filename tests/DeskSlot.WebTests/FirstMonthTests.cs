using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// GET /api/availability without year and month: the server picks the first month with a free day in
/// the booking window, or the current month with noFreeDays. With a fixed clock; the same rights and errors as before.
/// </summary>
[Collection(WebCollection.Name)]
public class FirstMonthTests : IClassFixture<ClockApp>
{
    private static readonly DateTimeOffset Saturday = new(2026, 10, 31, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LastWorkday = new(2026, 10, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Monday = new(2026, 10, 5, 9, 0, 0, TimeSpan.Zero);

    private readonly ClockApp _app;
    public FirstMonthTests(ClockApp app) => _app = app;

    private static object Service(string name, object? access = null) => new
    {
        name, subtitle = "", icon = "laptop", description = "", instructions = "", slotMinutes = 25, visibleFrom = (string?)null, visibleUntil = (string?)null,
        changeDeadlineHours = 24, reminderDays = 1, active = true, 
        showWithoutAccess = false, access
    };

    // One admin session per app: logging in has a limit per address.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ClockApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "eerstemaand"));

    private async Task<int> CreateAsync(string name, object? access = null)
    {
        _app.Clock.Now = Monday;
        var r = await (await Admin()).SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/services", Service(name, access), AdminSession.Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (int)(await r.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    }

    private static HttpRequestMessage As(HttpMethod method, string path, string sam, string? org = null, object? body = null)
    {
        var r = Limits.Request(method, path, body);
        r.Headers.Add("Cookie", "dev_sam=" + sam + (org != null ? "; dev_org=" + Uri.EscapeDataString(org) : ""));
        return r;
    }

    private Task<HttpResponseMessage> Send(HttpMethod m, string path, string sam, string? org = null, object? body = null) =>
        _app.CreateClient().SendAsync(As(m, path, sam, org, body));

    private async Task<JsonObject> First(int id, string sam, Guid? replace = null)
    {
        var r = await Send(HttpMethod.Get, $"/api/availability?serviceId={id}" + (replace is { } g ? $"&replace={g}" : ""), sam);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<string[]> Month(int id, string sam, int year, int month) =>
        (await (await Send(HttpMethod.Get, $"/api/availability?serviceId={id}&year={year}&month={month}", sam)).Content.ReadFromJsonAsync<JsonObject>())!
            ["days"]!.AsArray().Select(d => (string)d!).ToArray();

    private static void AssertMonth(JsonObject d, int year, int month, bool noFreeDays)
    {
        Assert.Equal(year, (int)d["year"]!);
        Assert.Equal(month, (int)d["month"]!);
        Assert.Equal(noFreeDays, (bool)d["noFreeDays"]!);
    }

    [Fact]
    public async Task On_a_saturday_and_on_the_last_workday_the_calendar_opens_on_the_next_month()
    {
        var id = await CreateAsync("Eerste maand weekend");
        foreach (var now in new[] { Saturday, LastWorkday })
        {
            _app.Clock.Now = now;
            var d = await First(id, "MAAND1");
            AssertMonth(d, 2026, 11, false);
            Assert.Equal("2026-11-02", (string)d["days"]![0]!);
            Assert.Equal(await Month(id, "MAAND1", 2026, 11), d["days"]!.AsArray().Select(x => (string)x!).ToArray());
            Assert.Empty(await Month(id, "MAAND1", 2026, 10));
        }
    }

    [Fact]
    public async Task On_an_ordinary_workday_the_calendar_opens_on_the_current_month()
    {
        var id = await CreateAsync("Eerste maand werkdag");
        _app.Clock.Now = Monday;
        var d = await First(id, "MAAND2");
        AssertMonth(d, 2026, 10, false);
        Assert.Equal("2026-10-06", (string)d["days"]![0]!);
    }

    [Fact]
    public async Task Without_a_free_day_in_the_window_the_current_month_comes_with_noFreeDays()
    {
        var id = await CreateAsync("Geen vrije dagen");
        // A time longer than the opening hours: no free time on any day (the admin screen does not allow it).
        using (var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            (await db.Services.FindAsync(id))!.SlotMinutes = 600;
            await db.SaveChangesAsync();
        }
        _app.Clock.Now = Saturday;
        var d = await First(id, "MAAND3");
        AssertMonth(d, 2026, 10, true);
        Assert.Empty(d["days"]!.AsArray());
    }

    [Fact]
    public async Task Rescheduling_uses_the_same_rules()
    {
        var id = await CreateAsync("Eerste maand verzetten");
        _app.Clock.Now = Saturday;
        var day = (string)(await First(id, "MAAND4"))["days"]![0]!;
        var slots = (await (await Send(HttpMethod.Get, $"/api/slots?serviceId={id}&date={day}", "MAAND4")).Content.ReadFromJsonAsync<JsonArray>())!;
        var hold = await Send(HttpMethod.Post, "/api/hold", "MAAND4", body: new { serviceId = id, startUtc = (string)slots[0]!["startUtc"]! });
        var holdJson = (await hold.Content.ReadFromJsonAsync<JsonObject>())!;
        var holdId = (string)holdJson["holdId"]!;
        // The answer carries the clock of the server (UTC, with the Z), so the screen can count down.
        Assert.Equal(Saturday, DateTime.Parse((string)holdJson["nowUtc"]!, null, System.Globalization.DateTimeStyles.AdjustToUniversal));
        Assert.EndsWith("Z", (string)holdJson["nowUtc"]!);
        Assert.True(DateTime.Parse((string)holdJson["expiresUtc"]!, null, System.Globalization.DateTimeStyles.AdjustToUniversal) > Saturday);
        var book = await Send(HttpMethod.Post, "/api/book", "MAAND4", body: new { holdId });
        Assert.Equal(HttpStatusCode.OK, book.StatusCode);
        var reservation = Guid.Parse((string)(await book.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);

        var d = await First(id, "MAAND4", reservation);
        AssertMonth(d, 2026, 11, false);
        Assert.Equal("2026-11-02", (string)d["days"]![0]!);
    }

    [Fact]
    public async Task Without_access_the_answer_is_still_403_and_a_half_month_is_refused()
    {
        var onlyA = new { allow = new[] { new { conditions = new[] { new { attribute = "organization", @operator = "is", values = new[] { "Organisatie A" } } } } }, exclude = Array.Empty<object>() };
        var id = await CreateAsync("Eerste maand alleen A", onlyA);
        _app.Clock.Now = Saturday;

        var refused = await Send(HttpMethod.Get, $"/api/availability?serviceId={id}", "MAANDB", "Organisatie B");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("NoAccess", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"/api/availability?serviceId={id}", "MAANDA", "Organisatie A")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, $"/api/availability?serviceId={id}&year=2026", "MAANDA", "Organisatie A")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, $"/api/availability?serviceId={id}&month=11", "MAANDA", "Organisatie A")).StatusCode);
    }
}
