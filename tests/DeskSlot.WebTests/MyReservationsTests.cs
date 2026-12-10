using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// /api/my-reservations gives what the booking screen needs to choose its text: canChange and the change deadline of
/// the service (changeDeadlineHours). The text itself ("… kan tot 1 dag voor de afspraak …") is chosen in app.js.
/// </summary>
[Collection(WebCollection.Name)]
public class MyReservationsTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    private readonly HttpClient _client;

    public MyReservationsTests(DevelopmentApp app)
    {
        _app = app;
        _client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
    }

    private Task<JsonNode> Get(string path, string sam) => UserBooking.Get(_client, path, sam);

    private Task Book(int serviceId, string sam, bool lastDay) => UserBooking.Book(_client, serviceId, sam, lastDay);

    private async Task<JsonNode> Mine(string sam) => Assert.Single((await Get("/api/my-reservations", sam)).AsArray())!;

    [Fact]
    public async Task My_reservations_give_the_change_deadline_of_the_service_and_whether_changing_is_possible()
    {
        var serviceId = (int)(await Get("/api/services", "TERM"))["tiles"]![0]!["id"]!;
        await Book(serviceId, "LAAT", lastDay: true);    // weeks ahead
        await Book(serviceId, "VROEG", lastDay: false);  // within a few days

        var late = await Mine("LAAT");
        Assert.Equal(24, (int)late["changeDeadlineHours"]!);
        Assert.True((bool)late["canChange"]!);

        // The longest deadline (14 days): the early appointment can no longer be changed, the late one still can.
        var catalog = _app.Services.GetRequiredService<ServiceCatalog>();
        var service = (await catalog.ListAllAsync()).Single(r => r.Service.Id == serviceId).Service;
        service.ChangeDeadlineHours = 336;
        Assert.Null((await catalog.SaveAsync(service, "test")).Error);

        var early = await Mine("VROEG");
        Assert.Equal(336, (int)early["changeDeadlineHours"]!);
        Assert.False((bool)early["canChange"]!);
        late = await Mine("LAAT");
        Assert.Equal(336, (int)late["changeDeadlineHours"]!);
        Assert.True((bool)late["canChange"]!);
    }
}
