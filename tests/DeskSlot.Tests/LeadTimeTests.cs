using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// A time that has started, or starts within the minimum lead time, is not offered (also
/// not as an available day) and is refused when holding; booking a held time refuses only a time that has started in
/// the meantime. Existing appointments (cancelling, the old time when rescheduling) are not affected.
/// </summary>
public class LeadTimeTests
{
    private static readonly TimeSlot Slot10 = new(new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 12, 8, 25, 0, DateTimeKind.Utc));

    [Theory]
    [InlineData(-1, 0, true)]     // a minute before the start
    [InlineData(0, 0, false)]     // exactly at the start: it has started
    [InlineData(1, 0, false)]     // after the start
    [InlineData(-31, 30, true)]   // 31 minutes before, lead time 30
    [InlineData(-30, 30, false)]  // exactly the lead time before: too soon
    [InlineData(-29, 30, false)]
    public void The_boundary_around_the_start(int minutesFromStart, int lead, bool expected) =>
        Assert.Equal(expected, SlotGenerator.StartsInTime(Slot10, Slot10.StartUtc.AddMinutes(minutesFromStart), lead));

    [Theory]
    // Monday after the switch to summer time (UTC+2): 10:00 local = 08:00 UTC.
    [InlineData(2026, 3, 30, 8)]
    // Monday after the switch to winter time (UTC+1): 10:00 local = 09:00 UTC.
    [InlineData(2026, 10, 26, 9)]
    public void Summer_and_winter_time_use_the_real_start(int y, int m, int d, int utcHour)
    {
        var opt = SchedulingOptions.Standard();
        var tz = TimeZoneHelper.Find(opt.TimeZoneId);
        var slot = SlotGenerator.Generate(new DateOnly(y, m, d), new Service { SlotMinutes = 25 }, opt, tz)
            .Single(s => TimeZoneInfo.ConvertTimeFromUtc(s.StartUtc, tz).TimeOfDay == new TimeSpan(10, 0, 0));
        var start = new DateTime(y, m, d, utcHour, 0, 0, DateTimeKind.Utc);
        Assert.Equal(start, slot.StartUtc);
        Assert.True(SlotGenerator.StartsInTime(slot, start.AddMinutes(-1), 0));
        Assert.False(SlotGenerator.StartsInTime(slot, start, 0));
        Assert.True(SlotGenerator.StartsInTime(slot, start.AddMinutes(-31), 30));
        Assert.False(SlotGenerator.StartsInTime(slot, start.AddMinutes(-30), 30));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(240, true)]
    [InlineData(-1, false)]
    [InlineData(241, false)]
    public void The_lead_time_is_validated(int minutes, bool ok)
    {
        var o = SchedulingOptions.Standard();
        o.LeadTimeMinutes = minutes;
        var errors = RulesValidator.Validate(o);
        Assert.Equal(ok, !errors.Contains("De minimale voorbereidingstijd moet tussen 0 en 240 minuten liggen."));
        if (ok) Assert.Empty(errors);
    }

    [Fact]
    public void The_audit_line_names_only_the_changed_lead_time()
    {
        var a = SchedulingOptions.Standard(); var b = SchedulingOptions.Standard();
        b.LeadTimeMinutes = 30;
        Assert.Equal("minimale voorbereidingstijd (min.): 0 → 30", AuditEvents.RulesChanged(SchedulingAudit.Describe(a, b, [], [])).Text);
    }

    [Fact]
    public void The_default_is_zero_and_an_old_stored_value_without_the_field_reads_as_zero()
    {
        Assert.Equal(0, SchedulingOptions.Standard().LeadTimeMinutes);
        var old = System.Text.Json.JsonSerializer.Deserialize<SchedulingOptions>("""{"MinDaysAhead":1,"MaxWeeksAhead":9}""")!;
        Assert.Equal(0, old.LeadTimeMinutes);
    }

    // ---------- the booking service, on the day itself ----------
    // TestEnv: the test day is Monday 12 October 2026 (summer time, UTC+2); slots 09:00, 09:30, 10:00, ... local.
    private static TestEnv Today(int localHour, int localMinute, int lead = 0)
    {
        var e = new TestEnv();
        e.Opt.MinDaysAhead = 0;
        e.Opt.LeadTimeMinutes = lead;
        e.Opt.HoldMinutes = 60;
        e.Time.Now = new DateTimeOffset(2026, 10, 12, localHour - 2, localMinute, 0, TimeSpan.Zero);
        return e;
    }

    private static DateTime Local(TestEnv e, int h, int m) => TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 10, 12, h, m, 0), e.Tz);

    [Fact]
    public async Task Started_times_are_not_offered_and_a_time_that_starts_now_has_started()
    {
        using var e = Today(10, 0);
        var slots = await e.Booking.GetAvailableSlotsAsync(e.ServiceId, e.Day, "ZZZZ");
        Assert.DoesNotContain(slots, s => s.StartUtc <= Local(e, 10, 0));
        Assert.Equal(Local(e, 10, 15), slots[0].StartUtc);   // the next start on the step of 15
    }

    [Fact]
    public async Task With_a_lead_time_also_the_times_within_it_are_not_offered()
    {
        using var e = Today(10, 0, lead: 30);
        var slots = await e.Booking.GetAvailableSlotsAsync(e.ServiceId, e.Day, "ZZZZ");
        Assert.Equal(Local(e, 10, 45), slots[0].StartUtc);   // 10:30 starts exactly 30 minutes from now: too soon
    }

    [Fact]
    public async Task A_started_time_is_refused_when_holding_with_its_own_code()
    {
        using var e = Today(10, 1);
        var h = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, Local(e, 10, 0));
        Assert.False(h.Ok);
        Assert.Equal(BookingService.SlotTooSoon, h.Error);
    }

    [Fact]
    public async Task A_time_within_the_lead_time_is_refused_when_holding()
    {
        using var e = Today(10, 0, lead: 30);
        Assert.Equal(BookingService.SlotTooSoon, (await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, Local(e, 10, 30))).Error);
        Assert.True((await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, Local(e, 11, 0))).Ok);
    }

    [Fact]
    public async Task A_held_time_that_has_started_meanwhile_is_refused_when_booking()
    {
        using var e = Today(10, 25);
        var h = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, Local(e, 10, 30));
        Assert.True(h.Ok, h.Error);
        e.Time.Now = e.Time.Now.AddMinutes(5);   // 10:30: the time starts now
        var r = await e.Booking.BookAsync(h.HoldId, "ABCD", "Naam", "abcd@voorbeeld.nl", "Org");
        Assert.False(r.Ok);
        Assert.Equal(BookingService.SlotTooSoon, r.Error);
    }

    [Fact]
    public async Task A_hold_stays_valid_within_the_lead_time_until_the_start()
    {
        using var e = Today(10, 0, lead: 30);
        var h = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, Local(e, 11, 0));
        Assert.True(h.Ok, h.Error);
        e.Time.Now = e.Time.Now.AddMinutes(20);   // 10:20: 11:00 is now within the lead time, but the hold was given
        var r = await e.Booking.BookAsync(h.HoldId, "ABCD", "Naam", "abcd@voorbeeld.nl", "Org");
        Assert.True(r.Ok, r.Error);
    }

    [Fact]
    public async Task A_day_without_a_time_that_can_still_be_booked_is_not_available()
    {
        using var e = Today(16, 10);   // the last slot of the day (16:00) has started
        var days = await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10, "ZZZZ");
        Assert.DoesNotContain(e.Day, days);
        Assert.Contains(e.Day.AddDays(1), days);
        Assert.Equal(e.Day.AddDays(1), await e.Booking.GetFirstAvailableDayAsync(e.ServiceId, "ZZZZ"));

        e.Time.Now = e.Time.Now.AddMinutes(-15);   // 15:55: 16:00 is still to come
        Assert.Contains(e.Day, await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10, "ZZZZ"));
    }

    [Fact]
    public async Task Rescheduling_to_a_started_time_is_refused_and_cancelling_is_not_affected()
    {
        using var e = new TestEnv();   // Monday 5 October 06:00 UTC; an appointment on 12 October
        var booked = await e.BookFor("ABCD", e.Slot(2));
        Assert.True(booked.Ok, booked.Error);

        e.Opt.LeadTimeMinutes = 240;
        e.Opt.MinDaysAhead = 0;
        e.Opt.HoldMinutes = 60;
        // Rescheduling to a time of today that has started: refused with the same code.
        e.Time.Now = new DateTimeOffset(2026, 10, 5, 8, 0, 0, TimeSpan.Zero);                      // 10:00 local
        var nineThirty = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 10, 5, 9, 30, 0), e.Tz);
        Assert.Equal(BookingService.SlotTooSoon, (await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, nineThirty, booked.Reservation!.Id)).Error);

        // The existing appointment (a week ahead) can still be cancelled; the lead time does not apply to cancelling.
        Assert.True((await e.Booking.CancelAsync(booked.Reservation.Id, "ABCD")).Ok);
    }

    [Fact]
    public async Task An_appointment_in_progress_still_blocks_and_attendance_still_works()
    {
        using var e = Today(9, 40);
        // Booked earlier for 09:30 today (directly in the database, like an appointment from before the change).
        Reservation r;
        using (var db = e.Factory.CreateDbContext())
        {
            r = new Reservation
            {
                Id = Guid.NewGuid(), Sam = "ABCD", Name = "Naam", Email = "", Organization = "", ServiceId = e.ServiceId,
                StartUtc = Local(e, 9, 30), EndUtc = Local(e, 9, 55), Status = ReservationStatus.Booked,
                TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = Local(e, 9, 30).AddDays(-3), ModifiedUtc = Local(e, 9, 30).AddDays(-3)
            };
            db.Reservations.Add(r);
            db.SaveChanges();
        }
        // Unchanged: an appointment that has not ended blocks a new one.
        Assert.Equal("AlreadyBooked", (await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, Local(e, 11, 0))).Error);
        // Unchanged: attendance from the start.
        var a = await e.Booking.SetAttendanceAsync(r.Id, ReservationStatus.Attended, "balie");
        Assert.True(a.Ok, a.Error);
        using var check = e.Factory.CreateDbContext();
        Assert.Equal(ReservationStatus.Attended, check.Reservations.AsNoTracking().Single(x => x.Id == r.Id).Status);
    }
}
