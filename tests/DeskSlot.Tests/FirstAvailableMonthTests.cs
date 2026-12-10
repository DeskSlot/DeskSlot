using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// The calendar opens on the first month with a free day: GetFirstAvailableDayAsync searches the whole
/// booking window with the same calculation as GetAvailableDaysAsync. Saturday 31 October and Friday 30 October 2026
/// have no bookable day left in October (MinDaysAhead 1).
/// </summary>
public class FirstAvailableMonthTests
{
    private static readonly DateTimeOffset Saturday = new(2026, 10, 31, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LastWorkday = new(2026, 10, 30, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Monday = new(2026, 10, 5, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task On_a_saturday_at_the_end_of_the_month_the_first_free_day_is_in_the_next_month()
    {
        using var e = new TestEnv();
        e.Time.Now = Saturday;
        Assert.Empty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10));
        Assert.Equal(new DateOnly(2026, 11, 2), await e.Booking.GetFirstAvailableDayAsync(e.ServiceId));
    }

    [Fact]
    public async Task On_the_last_workday_of_the_month_the_first_free_day_is_in_the_next_month()
    {
        using var e = new TestEnv();
        e.Time.Now = LastWorkday;
        Assert.Empty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10));
        Assert.Equal(new DateOnly(2026, 11, 2), await e.Booking.GetFirstAvailableDayAsync(e.ServiceId));
    }

    [Fact]
    public async Task On_an_ordinary_workday_the_first_free_day_is_in_the_current_month()
    {
        using var e = new TestEnv();
        e.Time.Now = Monday;
        var first = await e.Booking.GetFirstAvailableDayAsync(e.ServiceId);
        Assert.Equal(new DateOnly(2026, 10, 6), first);
        Assert.Equal(first, (await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10))[0]);
    }

    [Fact]
    public async Task Closed_days_and_overrides_are_skipped_with_the_same_rules_as_the_month()
    {
        using var e = new TestEnv();
        e.Time.Now = Monday;
        // All of October closed: the rest of the month by closed days, the first week by a whole-day override of 0 places.
        for (var d = new DateOnly(2026, 10, 12); d <= new DateOnly(2026, 10, 31); d = d.AddDays(1)) e.Opt.ClosedDates.Add(d.ToString("yyyy-MM-dd"));
        for (var d = new DateOnly(2026, 10, 6); d <= new DateOnly(2026, 10, 9); d = d.AddDays(1)) e.AddOverride(new CapacityOverride { Date = d, Places = 0, Reason = "dicht" });
        Assert.Empty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10));
        Assert.Equal(new DateOnly(2026, 11, 2), await e.Booking.GetFirstAvailableDayAsync(e.ServiceId));
    }

    [Fact]
    public async Task Without_any_free_day_in_the_window_there_is_none()
    {
        using var e = new TestEnv();
        e.Time.Now = Saturday;
        e.Opt.MaxWeeksAhead = 1;   // window 1 to 7 November
        for (var d = new DateOnly(2026, 11, 2); d <= new DateOnly(2026, 11, 6); d = d.AddDays(1)) e.Opt.ClosedDates.Add(d.ToString("yyyy-MM-dd"));
        Assert.Null(await e.Booking.GetFirstAvailableDayAsync(e.ServiceId));
        // The day after the window is free, but it is outside the window.
        Assert.Empty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 11));
    }

    [Fact]
    public async Task A_service_that_is_not_open_or_without_access_has_no_first_day()
    {
        using var e = new TestEnv();
        e.Time.Now = Monday;
        using (var db = e.Factory.CreateDbContext())
        {
            db.Services.Find(e.ServiceId)!.Active = false;
            db.SaveChanges();
        }
        Assert.Null(await e.Booking.GetFirstAvailableDayAsync(e.ServiceId));
    }

    [Fact]
    public async Task Rescheduling_counts_the_own_appointment_as_free_like_the_month()
    {
        using var e = new TestEnv();
        e.Time.Now = Saturday;
        e.Opt.Capacity = 1;
        e.Opt.MaxWeeksAhead = 1;   // window 1 to 7 November; only Wednesday 4 November open
        e.Opt.StartStepMinutes = 30;   // 25 + 5 on a step of 30, so every start can be booked one after the other
        foreach (var d in new[] { 2, 3, 5, 6 }) e.Opt.ClosedDates.Add($"2026-11-0{d}");
        var day = new DateOnly(2026, 11, 4);
        var slots = SlotGenerator.Generate(day, e.Svc, e.Opt, e.Tz);
        var own = await e.BookFor("MOVE", slots[0]);
        Assert.True(own.Ok, own.Error);
        for (var i = 1; i < slots.Count; i++) Assert.True((await e.BookFor("VOL" + i, slots[i])).Ok);

        // Full for everybody, also for the owner when booking anew; free for the owner when moving that appointment.
        Assert.Null(await e.Booking.GetFirstAvailableDayAsync(e.ServiceId, "ANDER"));
        Assert.Null(await e.Booking.GetFirstAvailableDayAsync(e.ServiceId, "MOVE"));
        Assert.Equal(day, await e.Booking.GetFirstAvailableDayAsync(e.ServiceId, "MOVE", own.Reservation!.Id));
        Assert.Equal(new[] { day }, await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 11, "MOVE", own.Reservation!.Id));
    }
}
