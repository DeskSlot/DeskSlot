using Microsoft.Extensions.Options;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

public class CapacityBookingTests
{
    [Fact]
    public async Task Override_for_the_day_lowers_the_number_of_places()
    {
        using var e = new TestEnv();
        e.AddOverride(new CapacityOverride { Date = e.Day, Places = 2 });
        var slot = e.Slot(2);

        Assert.True((await e.BookFor("U00", slot)).Ok);
        Assert.True((await e.BookFor("U01", slot)).Ok);
        var third = await e.BookFor("U02", slot);
        Assert.False(third.Ok);
        Assert.Equal("SlotNotAvailable", third.Error);
    }

    [Fact]
    public async Task Daypart_override_only_affects_its_hours()
    {
        using var e = new TestEnv();
        // 12 October 2026 is a Monday: 1 place in the morning, then the default number
        e.AddOverride(new CapacityOverride { Weekday = 1, From = new TimeOnly(9, 0), To = new TimeOnly(12, 30), Places = 1 });
        e.Opt.StartStepMinutes = 30;   // The starts of this test (09:00, 09:30, ...) on a step of 30
        var morning = e.Slot(2);   // 10:00
        var afternoon = e.Slot(9);   // after the break

        Assert.True((await e.BookFor("U00", morning)).Ok);
        Assert.False((await e.BookFor("U01", morning)).Ok);
        for (var i = 0; i < 5; i++) Assert.True((await e.BookFor($"V{i:00}", afternoon)).Ok);
        Assert.False((await e.BookFor("V99", afternoon)).Ok);
    }

    [Fact]
    public async Task Zero_places_removes_the_day_from_the_calendar()
    {
        using var e = new TestEnv();
        e.AddOverride(new CapacityOverride { Date = e.Day, Places = 0 });
        var days = await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10);
        Assert.DoesNotContain(e.Day, days);
        Assert.Contains(e.Day.AddDays(1), days);
    }

    [Fact]
    public async Task Overbooking_counts_the_busiest_moment_when_services_with_different_durations_start_together()
    {
        using var e = new TestEnv();
        int longService;
        e.Opt.StartStepMinutes = 30;   // The starts of this test on a step of 30
        var start = e.Slot(2).StartUtc;   // 10:00
        using (var db = e.Factory.CreateDbContext())
        {
            var svc = new Service { Name = "Lang", Icon = "laptop", SlotMinutes = 55, ChangeDeadlineHours = 24 };
            db.Services.Add(svc);
            db.SaveChanges();
            longService = svc.Id;
            Reservation Row(string sam, int serviceId, DateTime from, int minutes) => new()
            {
                Id = Guid.NewGuid(), Sam = sam, Name = sam, ServiceId = serviceId, StartUtc = from, EndUtc = from.AddMinutes(minutes),
                Status = ReservationStatus.Booked, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = DateTime.UtcNow, ModifiedUtc = DateTime.UtcNow
            };
            // Short (25 min) and long (55 min) appointment at 10:00; the short one first, so it used to decide the window.
            db.Reservations.Add(Row("KORT", e.ServiceId, start, 25));
            db.Reservations.Add(Row("LANG", longService, start, 55));
            // 10:40: overlaps only the long appointment (plus margin), not the short one.
            db.Reservations.Add(Row("LATER", e.ServiceId, start.AddMinutes(40), 25));
            db.SaveChanges();
        }

        // At most 2 at once (10:00 short and long, 10:40 long and later). The old rule counted 3 at 10:00,
        // because the long window touched both other appointments, which never sit at the table together.
        var two = SchedulingOptions.Standard();
        two.Capacity = 2;
        Assert.Empty(await e.Booking.GetOverbookedAsync(two, Array.Empty<CapacityOverride>()));

        // With 1 place: the two moments where really 2 sit at once.
        var one = SchedulingOptions.Standard();
        one.Capacity = 1;
        var over = await e.Booking.GetOverbookedAsync(one, Array.Empty<CapacityOverride>());
        Assert.Equal(new[] { "10:00", "10:40" }, over.Select(m => m.Time));
        Assert.All(over, m => { Assert.Equal(2, m.Count); Assert.Equal(1, m.Places); });
    }

    [Fact]
    public async Task Lowering_capacity_reports_overbooked_moments_and_keeps_the_bookings()
    {
        using var e = new TestEnv();
        var slot = e.Slot(2);
        for (var i = 0; i < 5; i++) Assert.True((await e.BookFor($"U{i:00}", slot)).Ok);
        Assert.Empty(await e.Booking.GetOverbookedAsync());

        var lower = SchedulingOptions.Standard();
        lower.Capacity = 3;
        var over = await e.Booking.GetOverbookedAsync(lower, Array.Empty<CapacityOverride>());
        var moment = Assert.Single(over);
        Assert.Equal(5, moment.Count);
        Assert.Equal(3, moment.Places);
        Assert.Single(await e.Booking.GetMyReservationsAsync("U00"));   // existing bookings stay
    }
}

public class SchedulingSettingsTests
{
    [Fact]
    public async Task Saved_rules_and_overrides_are_persisted_and_reloaded()
    {
        using var e = new TestEnv();
        var defaults = Options.Create(new SchedulingOptions());
        var settings = new SchedulingSettings(e.Factory, defaults);
        Assert.Equal(5, settings.Current.Capacity);

        var changed = SchedulingOptions.Standard();
        changed.Capacity = 3;
        await settings.SaveAsync(changed, new[] { new CapacityOverride { Weekday = 4, Places = 2, From = new TimeOnly(9, 0), To = new TimeOnly(12, 0) } }, "tester");
        Assert.Equal(3, settings.Current.Capacity);

        var reloaded = new SchedulingSettings(e.Factory, defaults);
        Assert.Equal(3, reloaded.Current.Capacity);
        Assert.Single(await reloaded.GetOverridesAsync());
    }
}
