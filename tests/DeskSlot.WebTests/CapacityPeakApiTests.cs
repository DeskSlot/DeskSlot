using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// The busiest moment through the API: with a phone service of 20 minutes and a laptop service of 40, and four
/// phone appointments at 09:00 and four at 09:30 (5 places, margin 5, a step of 15), GET /api/slots offers the laptop at 09:00, and
/// holding and booking it succeed; a second laptop at 09:00 is not offered (6 at once). A rule that counts the appointments
/// the time touches would count eight and never offer it.
/// </summary>
[Collection(WebCollection.Name)]
public class CapacityPeakApiTests
{
    private const string Day = "2026-11-04";   // Wednesday; the fixed clock of LoadApp is Monday 2 November 2026

    private static async Task<int> ServiceAsync(LoadApp app, string name, int minutes)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var s = new Service { Name = name, Subtitle = "", Icon = "laptop", SlotMinutes = minutes, ChangeDeadlineHours = 24, Active = true };
        db.Services.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task<List<string>> SlotsAsync(LoadRun run, int serviceId, string sam)
    {
        var r = await run.Get($"/api/slots?serviceId={serviceId}&date={Day}", sam);
        Assert.True(r.Ok, r.Outcome);
        return r.Body!.AsArray().Select(s => (string)s!["startUtc"]!).ToList();
    }

    private static async Task<Reply> BookAsync(LoadRun run, int serviceId, string sam, string startUtc)
    {
        var h = await run.Post("/api/hold", sam, new { serviceId, startUtc });
        if (!h.Ok) return h;
        return await run.Post("/api/book", sam, new { holdId = (string)h.Body!["holdId"]! });
    }

    [Fact]
    public async Task A_laptop_is_offered_and_booked_next_to_four_and_four_phones()
    {
        using var app = new LoadApp();
        var settings = app.Services.GetRequiredService<SchedulingSettings>();
        var o = SchedulingOptions.Standard();
        o.MaxWeeksAhead = 1;
        await settings.SaveAsync(o, await settings.GetOverridesAsync(), "test");
        var phone = await ServiceAsync(app, "Telefoon", 20);
        var laptop = await ServiceAsync(app, "Laptop", 40);
        var run = new LoadRun(app.LoadClient());

        var phones = await SlotsAsync(run, phone, "OPZET");   // 09:00, 09:15, 09:30, ...
        for (var i = 0; i < 4; i++)
        {
            Assert.True((await BookAsync(run, phone, $"TEL{i}", phones[0])).Ok);
            Assert.True((await BookAsync(run, phone, $"TELB{i}", phones[2])).Ok);   // 09:30
        }

        var nine = phones[0];
        Assert.Contains(nine, await SlotsAsync(run, laptop, "LAPTOP1"));
        var booked = await BookAsync(run, laptop, "LAPTOP1", nine);
        Assert.True(booked.Ok, booked.Outcome);

        Assert.DoesNotContain(nine, await SlotsAsync(run, laptop, "LAPTOP2"));
        Assert.Equal("geweigerd:SlotNotAvailable", (await BookAsync(run, laptop, "LAPTOP2", nine)).Outcome);
    }
}
