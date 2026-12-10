using System.Text.Json;
using DeskSlot.Core;

namespace DeskSlot.Tests;

public class SlotGeneratorTests
{
    private static readonly SchedulingOptions Opt = SchedulingOptions.Standard();
    private static readonly TimeZoneInfo Tz = TimeZoneHelper.Find(Opt.TimeZoneId);
    private static readonly DateOnly Monday = new(2026, 10, 12);
    private static Service Svc(int minutes = 25) => new() { Id = 1, Name = "Laptop", SlotMinutes = minutes };
    private static TimeSpan LocalTime(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Tz).TimeOfDay;

    /// <summary>The test rules: open 09:00 to 16:30, a break from 12:00 to 13:00, margin 5.</summary>
    private static SchedulingOptions Rules(int step = 15, string open = "09:00", string breakTo = "13:00")
    {
        var o = SchedulingOptions.Standard();
        o.OpeningStart = open;
        o.OpeningEnd = "16:30";
        o.Breaks = new() { new BreakRange { From = "12:00", To = breakTo } };
        o.StartStepMinutes = step;
        return o;
    }

    private static List<string> Starts(SchedulingOptions o, int minutes, DateOnly? day = null) =>
        SlotGenerator.Generate(day ?? Monday, Svc(minutes), o, Tz).Select(s => LocalTime(s.StartUtc).ToString(@"hh\:mm")).ToList();

    [Fact]
    public void The_default_step_is_15_also_for_stored_rules_without_the_field()
    {
        Assert.Equal(15, new SchedulingOptions().StartStepMinutes);
        Assert.Equal(15, SchedulingOptions.Standard().StartStepMinutes);
        // Rules saved by older versions have no StartStepMinutes in their JSON.
        var old = JsonSerializer.Deserialize<SchedulingOptions>("""{"OpeningStart":"09:00","OpeningEnd":"16:30","MarginMinutes":5,"Capacity":5}""")!;
        Assert.Equal(15, old.StartStepMinutes);
        Assert.Equal(15, SlotGenerator.StartStep(old));
    }

    [Fact]
    public void A_laptop_of_40_minutes_starts_on_every_quarter_and_at_13_00_after_the_break()
    {
        var s = Starts(Rules(), 40);
        Assert.Contains("11:15", s);        // ends 11:55
        Assert.DoesNotContain("11:30", s);  // ends 12:10: touches the break
        Assert.DoesNotContain("12:45", s);
        Assert.Contains("13:00", s);        // the step from the opening time, not a new grid after the break
        Assert.Equal("09:00", s[0]);
        Assert.Equal("15:45", s[^1]);       // ends 16:25
        Assert.Equal(10 + 12, s.Count);     // 09:00 to 11:15 and 13:00 to 15:45
    }

    [Fact]
    public void A_phone_of_20_minutes_starts_on_the_same_quarters()
    {
        var s = Starts(Rules(), 20);
        Assert.Contains("11:30", s);        // ends 11:50
        Assert.DoesNotContain("11:45", s);  // ends 12:05
        Assert.Contains("13:00", s);
        Assert.Equal("16:00", s[^1]);       // ends 16:20; 16:15 would end 16:35
        // Both services share the same starts where both fit.
        Assert.Empty(Starts(Rules(), 40).Except(s));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(30)]
    public void Every_step_starts_at_the_opening_time_on_multiples_of_the_step(int step)
    {
        var slots = SlotGenerator.Generate(Monday, Svc(25), Rules(step), Tz);
        Assert.Equal(new TimeSpan(9, 0, 0), LocalTime(slots[0].StartUtc));
        foreach (var slot in slots)
        {
            var start = LocalTime(slot.StartUtc);
            Assert.Equal(0, (int)(start - new TimeSpan(9, 0, 0)).TotalMinutes % step);
            Assert.Equal(25, (slot.EndUtc - slot.StartUtc).TotalMinutes);   // exactly the duration, nothing rounded
            Assert.True(start + TimeSpan.FromMinutes(25) <= new TimeSpan(16, 30, 0));
            Assert.False(start < new TimeSpan(13, 0, 0) && start + TimeSpan.FromMinutes(25) > new TimeSpan(12, 0, 0));
        }
        // Every hour on the same minutes (divisors of 60).
        Assert.Equal(60 / step, slots.Count(x => LocalTime(x.StartUtc).Hours == 9));
    }

    [Fact]
    public void An_opening_time_off_the_hour_starts_the_steps_there()
    {
        var s = Starts(Rules(open: "08:50"), 25);
        Assert.Equal(new[] { "08:50", "09:05", "09:20" }, s.Take(3));
    }

    [Fact]
    public void A_break_that_does_not_end_on_the_step_gives_the_next_step_after_it()
    {
        var s = Starts(Rules(breakTo: "13:10"), 25);
        Assert.DoesNotContain("13:00", s);
        Assert.Contains("13:15", s);
    }

    [Fact]
    public void A_start_off_the_step_or_a_value_outside_the_choices_never_appears()
    {
        Assert.DoesNotContain("09:25", Starts(Rules(), 25));
        // A stored value outside the choices (never through the screen or the API) counts as the default.
        var o = Rules(step: 25);
        Assert.Equal(15, SlotGenerator.StartStep(o));
        Assert.Equal(Starts(Rules(), 25), Starts(o, 25));
    }

    [Fact]
    public void Summer_and_winter_time_are_handled()
    {
        // 12 October 2026 is summer time (UTC+2), 2 November 2026 winter time (UTC+1)
        var summer = SlotGenerator.Generate(new DateOnly(2026, 10, 12), Svc(), Opt, Tz)[0];
        var winter = SlotGenerator.Generate(new DateOnly(2026, 11, 2), Svc(), Opt, Tz)[0];
        Assert.Equal(7, summer.StartUtc.Hour);
        Assert.Equal(8, winter.StartUtc.Hour);
        // The day of the change (Sunday 25 October 2026) keeps the same local starts.
        Assert.Equal(Starts(Opt, 25, new DateOnly(2026, 10, 26)), Starts(Opt, 25, new DateOnly(2026, 10, 23)));
    }

    [Fact]
    public void A_local_time_that_does_not_exist_is_skipped()
    {
        // 29 March 2026, 02:00 to 03:00 does not exist in Amsterdam (an opening at night only to test the rule).
        var o = Rules();
        o.OpeningStart = "01:00"; o.OpeningEnd = "04:00"; o.Breaks.Clear();
        var s = Starts(o, 25, new DateOnly(2026, 3, 29));
        Assert.Contains("01:30", s);
        Assert.DoesNotContain(s, x => string.CompareOrdinal(x, "01:40") > 0 && string.CompareOrdinal(x, "03:00") < 0);
        Assert.Contains("03:00", s);
    }

    [Fact]
    public void Booking_window_rules()
    {
        var today = new DateOnly(2026, 10, 5);   // Monday
        Assert.False(SlotGenerator.IsBookableDay(today, today, Opt));   // not today
        Assert.True(SlotGenerator.IsBookableDay(today.AddDays(1), today, Opt));   // tomorrow
        Assert.False(SlotGenerator.IsBookableDay(new DateOnly(2026, 10, 10), today, Opt));   // Saturday
        Assert.True(SlotGenerator.IsBookableDay(new DateOnly(2026, 12, 7), today, Opt));   // exactly 9 weeks
        Assert.False(SlotGenerator.IsBookableDay(new DateOnly(2026, 12, 8), today, Opt));   // not after that
    }

    [Fact]
    public void Closed_dates_are_not_bookable()
    {
        var opt = SchedulingOptions.Standard();
        opt.ClosedDates.Add("2026-10-12");
        Assert.False(SlotGenerator.IsBookableDay(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 5), opt));
    }

    /// <summary>A long appointment (a morning or afternoon session) with the test rules: 180 minutes
    /// gives 09:00 in the morning and 13:00, 13:15, 13:30 after the break; 240 minutes never fits in those rules.</summary>
    [Fact]
    public void A_long_appointment_gets_the_starts_that_fit_in_the_morning_and_the_afternoon()
    {
        Assert.Equal(new[] { "09:00", "13:00", "13:15", "13:30" }, Starts(Rules(), 180));
        Assert.Equal(new[] { "09:00" }, Starts(Rules(), 180).Where(s => string.CompareOrdinal(s, "12:00") < 0));
        Assert.Empty(Starts(Rules(), 240));
    }
}
