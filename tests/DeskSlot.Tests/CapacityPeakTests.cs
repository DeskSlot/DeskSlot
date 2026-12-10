using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// Capacity is the busiest moment at once, not the number of occupied intervals a time
/// touches. With services of different duration a long appointment no longer counts short ones that follow each other.
/// </summary>
public class CapacityPeakTests
{
    private static readonly DateTime Day = new(2027, 1, 18, 0, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int h, int m) => Day.AddHours(h).AddMinutes(m);
    private static Interval I(int h, int m, int minutes) => new(At(h, m), At(h, m).AddMinutes(minutes));
    private static TimeSlot S(int h, int m, int minutes) => new(At(h, m), At(h, m).AddMinutes(minutes));

    /// <summary>The old rule, only here to compare: the intervals the time touches, against the places at its start.</summary>
    private static bool OldRule(TimeSlot slot, IEnumerable<Interval> occupied, int margin, int places)
    {
        var m = TimeSpan.FromMinutes(margin);
        return occupied.Count(o => o.StartUtc < slot.EndUtc + m && slot.StartUtc < o.EndUtc + m) < places;
    }

    private static bool Fits(TimeSlot slot, IEnumerable<Interval> occupied, IReadOnlyList<CapacityOverride> overrides, int places = 5, int margin = 5) =>
        Availability.HasCapacity(slot, occupied, margin, t => CapacityRules.PlacesAt(t, TimeZoneInfo.Utc, places, overrides),
            CapacityRules.ChangesOn(DateOnly.FromDateTime(slot.StartUtc), TimeZoneInfo.Utc, overrides));

    [Fact]
    public void A_laptop_fits_next_to_four_and_four_phones_a_second_laptop_does_not()
    {
        // 5 places, margin 5: four phones 09:00-09:20 (occupied to 09:25) and four 09:25-09:45.
        var occupied = Enumerable.Repeat(I(9, 0, 20), 4).Concat(Enumerable.Repeat(I(9, 25, 20), 4)).ToList();
        var laptop = S(9, 0, 40);   // occupied to 09:45: it touches all eight, but at most 4 sit at once

        Assert.False(OldRule(laptop, occupied, 5, 5));
        var peak = Availability.Peak(laptop, occupied, 5, _ => 5, []);
        Assert.Equal(5, peak.Count);
        Assert.True(peak.Fits);

        occupied.Add(I(9, 0, 40));
        Assert.False(Availability.HasCapacity(laptop, occupied, 5, 5));
        Assert.Equal(6, Availability.Peak(laptop, occupied, 5, _ => 5, []).Count);
    }

    [Fact]
    public void Five_short_appointments_after_each_other_leave_room_for_a_long_one()
    {
        // 2 places: five of 10 minutes back to back (with margin 15 each), and one long one that touches all five.
        var occupied = Enumerable.Range(0, 5).Select(i => I(9, 15 * i, 10)).ToList();
        var longer = S(9, 0, 70);
        Assert.False(OldRule(longer, occupied, 5, 2));
        Assert.True(Availability.HasCapacity(longer, occupied, 5, 2));
        Assert.False(Availability.HasCapacity(longer, occupied, 5, 1));
    }

    [Fact]
    public void Intervals_that_touch_do_not_count_half_open()
    {
        // 09:00-09:25 is occupied to 09:30; a time that starts at 09:30 does not meet it.
        Assert.True(Availability.HasCapacity(S(9, 30, 25), [I(9, 0, 25)], 5, 1));
        Assert.False(Availability.HasCapacity(S(9, 29, 25), [I(9, 0, 25)], 5, 1));
        // A time that ends (with its margin) where another starts.
        Assert.True(Availability.HasCapacity(S(8, 30, 25), [I(9, 0, 25)], 5, 1));
    }

    [Fact]
    public void A_part_of_the_day_with_fewer_places_halfway_refuses_the_time()
    {
        // 2 places, but from 09:20 one place (and from 09:20 none in the second case); one appointment 09:00-09:40.
        var one = new List<CapacityOverride> { new() { Date = DateOnly.FromDateTime(Day), From = new TimeOnly(9, 20), Places = 1 } };
        var occupied = new[] { I(9, 0, 40) };
        var slot = S(9, 0, 40);
        Assert.True(OldRule(slot, occupied, 5, 2));   // the old rule only looked at the start
        Assert.False(Fits(slot, occupied, one, places: 2));

        var zero = new List<CapacityOverride> { new() { Date = DateOnly.FromDateTime(Day), From = new TimeOnly(9, 20), Places = 0 } };
        Assert.False(Fits(slot, [], zero, places: 2));
        Assert.True(Fits(S(8, 30, 25), [], zero, places: 2));
    }

    [Fact]
    public void A_time_that_ends_where_zero_places_start_can_be_booked_its_margin_falls_in_it()
    {
        // 0 places from 09:25: 09:00-09:25 ends exactly there (the margin to 09:30 counts for the others only).
        var zero = new List<CapacityOverride> { new() { Date = DateOnly.FromDateTime(Day), From = new TimeOnly(9, 25), Places = 0 } };
        Assert.True(Fits(S(9, 0, 25), [], zero));
        Assert.False(Fits(S(9, 0, 26), [], zero));
        // With others in the margin: they count, against the places of the last moment of the appointment (5).
        Assert.True(Fits(S(9, 0, 25), Enumerable.Repeat(I(9, 26, 10), 4), zero));
        Assert.False(Fits(S(9, 0, 25), Enumerable.Repeat(I(9, 26, 10), 5), zero));
    }

    [Fact]
    public void The_places_change_within_the_time_also_by_a_weekday_override_in_a_time_zone()
    {
        // 18 January 2027 is a Monday; Amsterdam is UTC+1 in winter. From 10:00 local (09:00 UTC) one place.
        var tz = TimeZoneHelper.Find("Europe/Amsterdam");
        var overrides = new List<CapacityOverride> { new() { Weekday = 1, From = new TimeOnly(10, 0), Places = 1 } };
        var date = new DateOnly(2027, 1, 18);
        Assert.Equal(new[] { At(9, 0) }, CapacityRules.ChangesOn(date, tz, overrides));
        bool F(TimeSlot s, IEnumerable<Interval> o) => Availability.HasCapacity(s, o, 5, t => CapacityRules.PlacesAt(t, tz, 2, overrides), CapacityRules.ChangesOn(date, tz, overrides));
        Assert.True(F(S(8, 30, 25), [I(8, 30, 25)]));    // 09:30-09:55 local: 2 places
        Assert.False(F(S(8, 40, 25), [I(8, 40, 25)]));   // runs into 10:00 local
    }

    [Fact]
    public void With_equal_duration_on_one_grid_the_outcome_is_the_same_as_the_old_rule()
    {
        // Every occupied interval and every time on the same grid (25 minutes plus margin 5): many random days.
        var rnd = new Random(92);
        for (var run = 0; run < 2000; run++)
        {
            var places = rnd.Next(1, 6);
            var occupied = Enumerable.Range(0, rnd.Next(0, 25)).Select(_ => I(9, 30 * rnd.Next(0, 8), 25)).ToList();
            var slot = S(9, 30 * rnd.Next(0, 8), 25);
            Assert.Equal(OldRule(slot, occupied, 5, places), Availability.HasCapacity(slot, occupied, 5, places));
        }
    }

    [Fact]
    public void The_worst_moment_is_the_busiest_one_above_the_places()
    {
        // 2 places: at 09:10 three at once (the time itself, 09:00-09:30 and 09:10-09:20).
        var peak = Availability.Peak(S(9, 0, 25), [I(9, 0, 25), I(9, 10, 10)], 5, _ => 2, []);
        Assert.Equal(At(9, 10), peak.Utc);
        Assert.Equal(3, peak.Count);
        Assert.False(peak.Fits);
    }
}

/// <summary>The busiest moment in the booking service: the times, holding and booking, and the overbooking warning.</summary>
public class CapacityPeakBookingTests
{
    private static int AddService(TestEnv e, string name, int minutes)
    {
        using var db = e.Factory.CreateDbContext();
        var s = new Service { Name = name, Subtitle = "Test", Icon = "laptop", SlotMinutes = minutes, ChangeDeadlineHours = 24, Active = true };
        db.Services.Add(s);
        db.SaveChanges();
        return s.Id;
    }

    private static TimeSlot First(TestEnv e, int minutes) =>
        SlotGenerator.Generate(e.Day, new Service { SlotMinutes = minutes }, e.Opt, e.Tz)[0];

    private static async Task<BookResult> Book(TestEnv e, string sam, int serviceId, DateTime start)
    {
        var h = await e.Booking.CreateHoldAsync(sam, serviceId, start, null);
        if (!h.Ok) return new BookResult(false, h.Error);
        return await e.Booking.BookAsync(h.HoldId, sam, "Naam " + sam, sam.ToLowerInvariant() + "@voorbeeld.nl", "Organisatie");
    }

    [Fact]
    public async Task A_laptop_time_is_offered_and_booked_next_to_a_booked_and_a_held_phone()
    {
        using var e = new TestEnv();
        e.Opt.Capacity = 2;
        var phone = AddService(e, "Telefoon", 20);
        var laptop = AddService(e, "Laptop", 40);
        var phones = SlotGenerator.Generate(e.Day, new Service { SlotMinutes = 20 }, e.Opt, e.Tz);
        Assert.True((await Book(e, "AAAA", phone, phones[0].StartUtc)).Ok);                    // 09:00-09:20, booked
        Assert.True((await e.Booking.CreateHoldAsync("BBBB", phone, phones[2].StartUtc, null)).Ok);   // 09:30-09:50, held

        var slot = First(e, 40);   // 09:00-09:40: at most 2 at once
        Assert.Contains(await e.Booking.GetAvailableSlotsAsync(laptop, e.Day, "CCCC"), s => s.StartUtc == slot.StartUtc);
        Assert.True((await Book(e, "CCCC", laptop, slot.StartUtc)).Ok);

        // A second laptop at 09:00 would make 3 at once.
        Assert.DoesNotContain(await e.Booking.GetAvailableSlotsAsync(laptop, e.Day, "DDDD"), s => s.StartUtc == slot.StartUtc);
        Assert.Equal("SlotNotAvailable", (await Book(e, "DDDD", laptop, slot.StartUtc)).Error);
    }

    [Fact]
    public async Task Overbooking_reports_the_busiest_moment_and_marks_the_appointments_in_it()
    {
        using var e = new TestEnv();
        e.Opt.StartStepMinutes = 30;   // The starts of this test on a step of 30
        var start = e.Slot(2).StartUtc;   // 10:00
        using (var db = e.Factory.CreateDbContext())
        {
            Reservation Row(string sam, DateTime from, int minutes) => new()
            {
                Id = Guid.NewGuid(), Sam = sam, Name = sam, ServiceId = e.ServiceId, StartUtc = from, EndUtc = from.AddMinutes(minutes),
                Status = ReservationStatus.Booked, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = DateTime.UtcNow, ModifiedUtc = DateTime.UtcNow
            };
            // 10:00-10:55, and two at 10:30: three at once from 10:30.
            db.Reservations.Add(Row("LANG", start, 55));
            db.Reservations.Add(Row("KORT1", start.AddMinutes(30), 25));
            db.Reservations.Add(Row("KORT2", start.AddMinutes(30), 25));
            db.SaveChanges();
        }
        var two = SchedulingOptions.Standard();
        two.Capacity = 2;
        var moment = Assert.Single(await e.Booking.GetOverbookedAsync(two, Array.Empty<CapacityOverride>()));
        Assert.Equal("10:30", moment.Time);
        Assert.Equal(3, moment.Count);
        Assert.Equal(2, moment.Places);

        // The rapport Conflicten marks every appointment in that moment at its own start (with the current 5 places: none).
        Assert.Empty(await e.Booking.GetOverbookedStartsAsync());
        e.Opt.Capacity = 2;
        Assert.Equal(new[] { "10:00", "10:30" }, (await e.Booking.GetOverbookedStartsAsync()).Select(x => x.Time).Order());
    }
}
