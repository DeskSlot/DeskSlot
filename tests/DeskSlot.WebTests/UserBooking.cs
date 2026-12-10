using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace DeskSlot.WebTests;

/// <summary>Booking through the user API as a test user (Development login via the test header).</summary>
internal static class UserBooking
{
    public static async Task<JsonNode> Get(HttpClient client, string path, string sam)
    {
        var response = await client.SendAsync(Limits.Request(HttpMethod.Get, path, sam: sam));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    /// <summary>The tiles of /api/services (an object with the tiles and what the TOPdesk filter did).</summary>
    public static async Task<JsonArray> Tiles(HttpClient client, string sam) => (await Get(client, "/api/services", sam))["tiles"]!.AsArray();

    /// <summary>Books the first or the last free day in the booking window for this user.</summary>
    public static async Task<Guid> Book(HttpClient client, int serviceId, string sam, bool lastDay)
    {
        var days = new List<string>();
        var month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        for (var m = 0; m < 4; m++, month = month.AddMonths(1))
            days.AddRange((await Get(client, $"/api/availability?serviceId={serviceId}&year={month.Year}&month={month.Month}", sam))["days"]!.AsArray().Select(d => (string)d!));
        var date = lastDay ? days[^1] : days[0];
        var slots = (await Get(client, $"/api/slots?serviceId={serviceId}&date={date}", sam)).AsArray();
        var hold = await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/hold",
            new { serviceId, startUtc = (string)slots[0]!["startUtc"]!, replaceReservationId = (Guid?)null }, sam: sam));
        Assert.Equal(HttpStatusCode.OK, hold.StatusCode);
        var holdId = (string)(await hold.Content.ReadFromJsonAsync<JsonObject>())!["holdId"]!;
        var book = await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/book", new { holdId }, sam: sam));
        Assert.Equal(HttpStatusCode.OK, book.StatusCode);
        return Guid.Parse((string)(await book.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);
    }
}
