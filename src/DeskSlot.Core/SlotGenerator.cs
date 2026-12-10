namespace DeskSlot.Core;

public static class SlotGenerator
{
    /// <summary>Weekday, inside the booking window and not closed.</summary>
    public static bool IsBookableDay(DateOnly date, DateOnly today, SchedulingOptions opt)
    {
        var (from, to) = BookingWindow.For(today, opt);
        if (date < from || date > to) return false;
        return IsOpenDay(date, opt.GetClosedDates());
    }

    /// <summary>An open day: a weekday that is not a closed day. The one rule, also for the day of a reminder.</summary>
    public static bool IsOpenDay(DateOnly date, IReadOnlySet<DateOnly> closedDates) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !closedDates.Contains(date);

    /// <summary>
    /// A time can still be offered and held when it starts later than now plus the lead time, so a time
    /// that has started (or starts within the lead time) is never offered. With 0 only started times drop out; a time
    /// that starts exactly now has started. The one place of this rule.
    /// </summary>
    public static bool StartsInTime(TimeSlot slot, DateTime nowUtc, int leadTimeMinutes) =>
        slot.StartUtc > nowUtc.AddMinutes(Math.Max(0, leadTimeMinutes));

    /// <summary>The step of the start times: a stored value outside the choices counts as the default.</summary>
    public static int StartStep(SchedulingOptions opt) =>
        SchedulingOptions.StartSteps.Contains(opt.StartStepMinutes) ? opt.StartStepMinutes : SchedulingOptions.DefaultStartStep;

    /// <summary>
    /// All slots of a day regardless of occupancy, in UTC: the one place of the start times. The starts are
    /// opening time + n × the shared step (the same for all services, also after a break); a start counts when the
    /// appointment itself, [start, start + duration), lies within the opening hours and touches no break. The margin
    /// is not part of the step: it only counts in the occupancy (Availability.Peak).
    /// </summary>
    public static List<TimeSlot> Generate(DateOnly date, Service svc, SchedulingOptions opt, TimeZoneInfo tz)
    {
        var result = new List<TimeSlot>();
        var duration = TimeSpan.FromMinutes(Math.Max(1, svc.SlotMinutes));
        var step = TimeSpan.FromMinutes(StartStep(opt));
        var end = opt.GetOpeningEnd().ToTimeSpan();
        var breaks = opt.GetBreaks();

        for (var t = opt.GetOpeningStart().ToTimeSpan(); t + duration <= end; t += step)
        {
            var s = t;
            var e = t + duration;
            if (TouchesBreak(s, e, breaks)) continue;

            var localStart = date.ToDateTime(TimeOnly.FromTimeSpan(s));
            var localEnd = date.ToDateTime(TimeOnly.FromTimeSpan(e));
            if (tz.IsInvalidTime(localStart) || tz.IsInvalidTime(localEnd)) continue;

            result.Add(new TimeSlot(
                TimeZoneInfo.ConvertTimeToUtc(localStart, tz),
                TimeZoneInfo.ConvertTimeToUtc(localEnd, tz)));
        }
        return result;
    }

    /// <summary>[start, end) overlaps a break (local times of one day). Also used by the report Conflicten.</summary>
    public static bool TouchesBreak(TimeSpan start, TimeSpan end, IEnumerable<(TimeOnly From, TimeOnly To)> breaks) =>
        breaks.Any(b => start < b.To.ToTimeSpan() && end > b.From.ToTimeSpan());

    /// <summary>[start, end) lies within the opening hours of one day (local times). Also used by the report Conflicten.</summary>
    public static bool WithinOpening(TimeSpan start, TimeSpan end, SchedulingOptions opt) =>
        start >= opt.GetOpeningStart().ToTimeSpan() && end <= opt.GetOpeningEnd().ToTimeSpan();
}
