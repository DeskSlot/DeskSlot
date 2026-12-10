using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// Before saving rules that close a day, the admin sees how many appointments (Booked, not yet
/// over) are on each newly closed day. A day that was already closed gives no warning again; cancelled and past
/// appointments do not count. Nothing is cancelled or moved.
/// </summary>
public class ClosedDayWarningTests
{
    // TestEnv: now is Monday 2026-10-05 06:00 UTC; Day is Monday 2026-10-12.
    private static Reservation Row(TestEnv e, string sam, ReservationStatus status, DateTime startUtc) => new()
    {
        Id = Guid.NewGuid(), Sam = sam, Name = "Naam " + sam, Email = "", Organization = "", ServiceId = e.ServiceId,
        StartUtc = startUtc, EndUtc = startUtc.AddMinutes(25), Status = status,
        TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = startUtc.AddDays(-7), ModifiedUtc = startUtc.AddDays(-7)
    };

    private static void Add(TestEnv e, params Reservation[] rows)
    {
        using var db = e.Factory.CreateDbContext();
        db.Reservations.AddRange(rows);
        db.SaveChanges();
    }

    private static SchedulingOptions Closing(params string[] dates)
    {
        var o = SchedulingOptions.Standard();
        o.ClosedDates = dates.ToList();
        return o;
    }

    [Fact]
    public async Task A_closed_day_without_appointments_gives_no_warning()
    {
        using var e = new TestEnv();
        Assert.Empty(await e.Booking.GetBookingsOnNewlyClosedDaysAsync(Closing("2026-10-12")));
    }

    [Fact]
    public async Task One_and_more_appointments_are_counted_per_day()
    {
        using var e = new TestEnv();
        Add(e, Row(e, "AAAA", ReservationStatus.Booked, e.Slot(0).StartUtc),
               Row(e, "BBBB", ReservationStatus.Booked, e.Slot(3).StartUtc),
               Row(e, "CCCC", ReservationStatus.Booked, e.Slot(0).StartUtc.AddDays(1)));

        var result = await e.Booking.GetBookingsOnNewlyClosedDaysAsync(Closing("2026-10-13", "2026-10-12", "2026-10-14"));

        Assert.Equal(new[] { new ClosedDayBookings(new(2026, 10, 12), 2), new ClosedDayBookings(new(2026, 10, 13), 1) }, result);
        Assert.Equal("maandag 12 oktober 2026: 2 afspraken", ClosedDayTexts.Line(result[0]));
        Assert.Equal("dinsdag 13 oktober 2026: 1 afspraak", ClosedDayTexts.Line(result[1]));
        Assert.Equal("Let op: je sluit 2 dagen waarop nog afspraken staan.", ClosedDayTexts.Intro(2));
        Assert.Equal("Let op: je sluit 1 dag waarop nog afspraken staan.", ClosedDayTexts.Intro(1));
        Assert.Contains("er wordt niets geannuleerd of verzet", ClosedDayTexts.Footer);
    }

    [Fact]
    public async Task Cancelled_and_past_appointments_do_not_count()
    {
        using var e = new TestEnv();
        var now = e.Time.GetUtcNow().UtcDateTime;                     // Monday 2026-10-05 06:00 UTC = 08:00 local
        Add(e, Row(e, "AAAA", ReservationStatus.Cancelled, e.Slot(0).StartUtc),
               Row(e, "BBBB", ReservationStatus.Booked, now.AddHours(-1)),      // today, already over
               Row(e, "CCCC", ReservationStatus.Attended, e.Slot(1).StartUtc));

        Assert.Empty(await e.Booking.GetBookingsOnNewlyClosedDaysAsync(Closing("2026-10-05", "2026-10-12")));
    }

    [Fact]
    public async Task A_day_that_was_already_closed_gives_no_warning()
    {
        using var e = new TestEnv();
        Add(e, Row(e, "AAAA", ReservationStatus.Booked, e.Slot(0).StartUtc));
        e.Opt.ClosedDates = new() { "2026-10-12" };                   // the saved rules already close this day

        Assert.Empty(await e.Booking.GetBookingsOnNewlyClosedDaysAsync(Closing("2026-10-12")));
        Assert.Equal(new[] { new DateOnly(2026, 10, 13) }, ClosedDays.NewlyClosed(e.Opt, Closing("2026-10-12", "2026-10-13")));
    }
}
