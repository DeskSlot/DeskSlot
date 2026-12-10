using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DeskSlot.WebTests;

/// <summary>
/// One user books the same service and time in two tabs. Choosing the time in the second tab
/// replaces the hold of the first (one hold per user), so "Ja, boeken" in the first tab answers HoldNotFound, in both
/// orders; the second tab books normally. The screen text for HoldNotFound is in app.js (ERR).
/// </summary>
[Collection(WebCollection.Name)]
public class TwoTabsTests : IClassFixture<DevelopmentApp>
{
    private readonly HttpClient _client;
    public TwoTabsTests(DevelopmentApp app) => _client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private async Task<(int ServiceId, string StartUtc)> FirstSlot(string sam)
    {
        var serviceId = (int)(await UserBooking.Tiles(_client, sam))[0]!["id"]!;
        var first = (string)(await UserBooking.Get(_client, $"/api/availability?serviceId={serviceId}", sam))["days"]!.AsArray()[0]!;
        var slots = (await UserBooking.Get(_client, $"/api/slots?serviceId={serviceId}&date={first}", sam)).AsArray();
        return (serviceId, (string)slots[0]!["startUtc"]!);
    }

    private async Task<string> Hold(string sam, int serviceId, string startUtc)
    {
        var r = await _client.SendAsync(Limits.Request(HttpMethod.Post, "/api/hold", new { serviceId, startUtc, replaceReservationId = (Guid?)null }, sam: sam));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (string)(await r.Content.ReadFromJsonAsync<JsonObject>())!["holdId"]!;
    }

    private async Task<(HttpStatusCode Status, string? Error)> Book(string sam, string holdId)
    {
        var r = await _client.SendAsync(Limits.Request(HttpMethod.Post, "/api/book", new { holdId }, sam: sam));
        var body = await r.Content.ReadFromJsonAsync<JsonObject>();
        return (r.StatusCode, (string?)body?["error"]);
    }

    [Theory]
    [InlineData("TABEEN", true)]    // the first tab clicks "Ja, boeken" before the second
    [InlineData("TABTWEE", false)]  // the second tab books first
    public async Task The_first_tab_gets_HoldNotFound_and_the_second_books(string sam, bool firstTabFirst)
    {
        var (serviceId, start) = await FirstSlot(sam);
        var tab1 = await Hold(sam, serviceId, start);
        var tab2 = await Hold(sam, serviceId, start);

        if (firstTabFirst)
        {
            Assert.Equal("HoldNotFound", (await Book(sam, tab1)).Error);
            Assert.Equal(HttpStatusCode.OK, (await Book(sam, tab2)).Status);
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, (await Book(sam, tab2)).Status);
            Assert.Equal("HoldNotFound", (await Book(sam, tab1)).Error);
        }
        Assert.Single((await UserBooking.Get(_client, "/api/my-reservations", sam)).AsArray());
    }
}
