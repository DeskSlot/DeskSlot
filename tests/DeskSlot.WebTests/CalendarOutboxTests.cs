using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// The calendar outbox in the running app: booking and cancelling through the API fill the calendar outbox, but the link
/// is off, so nothing is sent (the real EWS link is registered).
/// </summary>
[Collection(WebCollection.Name)]
public class CalendarOutboxWebTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    private readonly HttpClient _client;

    public CalendarOutboxWebTests(DevelopmentApp app)
    {
        _app = app;
        _client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
    }

    private async Task<CalendarSync> Row(Guid id)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.CalendarSync.AsNoTracking().SingleAsync(s => s.ReservationId == id);
    }

    [Fact]
    public async Task Booking_and_cancelling_fill_the_outbox_but_nothing_is_sent()
    {
        Assert.IsType<DeskSlot.Data.Ews.EwsCalendarService>(_app.Services.GetRequiredService<ICalendarService>());
        Assert.False((await _app.Services.GetRequiredService<ICalendarOptionsProvider>().GetAsync()).Enabled);

        var serviceId = (int)(await UserBooking.Tiles(_client, "AGENDA"))[0]!["id"]!;
        var id = await UserBooking.Book(_client, serviceId, "AGENDA", lastDay: true);
        var row = await Row(id);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(1, row.DesiredVersion);

        var cancel = await _client.SendAsync(Limits.Request(HttpMethod.Post, $"/api/reservations/{id}/cancel", new { }, sam: "AGENDA"));
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        row = await Row(id);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(2, row.DesiredVersion);
        Assert.Null(row.ExternalId);

        // The worker runs in the app, but with the link off a round does nothing.
        Assert.Equal(CalendarRunStatus.Disabled, (await _app.Services.GetRequiredService<CalendarOutbox>().RunOnceAsync()).Status);
        Assert.Equal(0, (await Row(id)).SyncedVersion);
    }
}
