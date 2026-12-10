using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The calendar link through the API: status, "Opnieuw proberen", the test domain and the invitation flag.</summary>
[Collection(WebCollection.Name)]
public class CalendarStatusTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    private const string Address = AdminSession.Address;

    public CalendarStatusTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Status_and_retry_are_for_admins_only_with_csrf_and_a_limit()
    {
        var anonymous = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar/status", address: Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/calendar/retry/{Guid.NewGuid()}", new { }, Address))).StatusCode);

        var admin = await AdminSession.LoginAsync(_app, "agendastatus");
        var status = await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar/status", address: Address));
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        var body = (await status.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(0, (int)body["pending"]!);
        Assert.Empty(body["failed"]!.AsArray());

        var noHeader = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/calendar/retry/{Guid.NewGuid()}") { Content = JsonContent.Create(new { }) };
        noHeader.Headers.Add(AppFactory.ClientAddressHeader, Address);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.SendAsync(noHeader)).StatusCode);

        for (var i = 0; i < RateLimits.CalendarRetriesPerAdmin; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/calendar/retry/{Guid.NewGuid()}", new { }, Address))).StatusCode);
        await Limits.AssertTooMany(await admin.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/calendar/retry/{Guid.NewGuid()}", new { }, Address)));
    }

    [Fact]
    public async Task Outside_development_the_test_domain_is_neither_shown_nor_saved()
    {
        var admin = await AdminSession.LoginAsync(_app, "agendadomein");
        var put = await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar", new
        {
            enabled = false, kind = "ExchangeOnPremises", serviceUrl = "", mailbox = "", kerberosOnly = true, allowedDomains = Array.Empty<string>(),
            location = "", category = "", confirmEnable = false, devEmailDomain = "lab.voorbeeld.nl"
        }, Address));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal("", (await _app.Services.GetRequiredService<CalendarSettings>().GetAsync()).DevEmailDomain);
        var get = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar", address: Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.False((bool)get["development"]!);
        Assert.Null(get["devEmailDomain"]);
    }
}

[Collection(WebCollection.Name)]
public class CalendarDevelopmentTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;

    public CalendarDevelopmentTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task With_a_test_domain_a_test_user_books_with_that_domain_and_the_screen_hears_whether_an_invitation_follows()
    {
        var admin = await AdminSession.LoginAsync(_app, "agendalab");
        var put = await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar", new
        {
            enabled = false, kind = "ExchangeOnPremises", serviceUrl = "", mailbox = "", kerberosOnly = true, allowedDomains = new[] { "lab.voorbeeld.nl" },
            location = "", category = "", confirmEnable = false, devEmailDomain = "Lab.Voorbeeld.NL"
        }, AdminSession.Address));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var get = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar", address: AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("lab.voorbeeld.nl", (string)get["devEmailDomain"]!);

        var user = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var serviceId = (int)(await UserBooking.Tiles(user, "USER1"))[0]!["id"]!;
        var id = await UserBooking.Book(user, serviceId, "user1", lastDay: true);
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal("user1@lab.voorbeeld.nl", (await db.Reservations.SingleAsync(r => r.Id == id)).Email);
        Assert.Equal(CalendarSyncState.Pending, (await db.CalendarSync.SingleAsync(s => s.ReservationId == id)).State);
    }

    [Fact]
    public async Task The_booking_answer_says_whether_an_invitation_follows()
    {
        var user = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var serviceId = (int)(await UserBooking.Tiles(user, "UITNODIG"))[0]!["id"]!;
        var days = (await UserBooking.Get(user, $"/api/availability?serviceId={serviceId}&year={DateTime.Today.AddMonths(1).Year}&month={DateTime.Today.AddMonths(1).Month}", "UITNODIG"))["days"]!.AsArray();
        var slots = (await UserBooking.Get(user, $"/api/slots?serviceId={serviceId}&date={(string)days[0]!}", "UITNODIG")).AsArray();
        var hold = await user.SendAsync(Limits.Request(HttpMethod.Post, "/api/hold", new { serviceId, startUtc = (string)slots[0]!["startUtc"]!, replaceReservationId = (Guid?)null }, sam: "UITNODIG"));
        var holdId = (string)(await hold.Content.ReadFromJsonAsync<JsonObject>())!["holdId"]!;
        var book = await user.SendAsync(Limits.Request(HttpMethod.Post, "/api/book", new { holdId }, sam: "UITNODIG"));
        Assert.Equal(HttpStatusCode.OK, book.StatusCode);
        Assert.False((bool)(await book.Content.ReadFromJsonAsync<JsonObject>())!["invitation"]!);   // link off
    }
}
