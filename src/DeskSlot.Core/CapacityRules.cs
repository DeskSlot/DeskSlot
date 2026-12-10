namespace DeskSlot.Core;

public static class CapacityRules
{
    /// <summary>Places at a local date and time. A date override beats a weekday override; otherwise the lowest number wins.</summary>
    public static int PlacesFor(DateOnly date, TimeOnly localStart, int defaultPlaces, IEnumerable<CapacityOverride> overrides) =>
        Winner(date, localStart, overrides)?.Places ?? defaultPlaces;

    /// <summary>The override that decides at this local date and time (same order as PlacesFor), or null: the default applies.</summary>
    public static CapacityOverride? Winner(DateOnly date, TimeOnly localStart, IEnumerable<CapacityOverride> overrides)
    {
        CapacityOverride? best = null;
        var bestIsDate = false;
        foreach (var o in overrides)
        {
            if (!Applies(o, date, localStart)) continue;
            var isDate = o.Date.HasValue;
            if (best is null || (isDate && !bestIsDate) || (isDate == bestIsDate && o.Places < best.Places))
            {
                best = o;
                bestIsDate = isDate;
            }
        }
        return best;
    }

    /// <summary>The places at a moment in UTC, in the time zone of the app (per moment, not only at the start).</summary>
    public static int PlacesAt(DateTime utc, TimeZoneInfo zone, int defaultPlaces, IEnumerable<CapacityOverride> overrides)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        return PlacesFor(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), defaultPlaces, overrides);
    }

    /// <summary>
    /// The moments in UTC where the places can change on a local date: the begin and end of the parts of the day of the
    /// overrides for that date. Together with <see cref="PlacesAt"/> the places of every moment of that day.
    /// </summary>
    public static List<DateTime> ChangesOn(DateOnly date, TimeZoneInfo zone, IEnumerable<CapacityOverride> overrides)
    {
        var result = new List<DateTime>();
        foreach (var o in overrides.Where(o => AppliesOn(o, date)))
            foreach (var t in new[] { o.From, o.To })
                if (t.HasValue && !zone.IsInvalidTime(date.ToDateTime(t.Value)))
                    result.Add(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(t.Value), zone));
        return result;
    }

    private static bool Applies(CapacityOverride o, DateOnly date, TimeOnly t)
    {
        if (!AppliesOn(o, date)) return false;
        if (o.From.HasValue && t < o.From.Value) return false;
        if (o.To.HasValue && t >= o.To.Value) return false;
        return true;
    }

    private static bool AppliesOn(CapacityOverride o, DateOnly date)
    {
        if (o.Date.HasValue)
        {
            if (o.Date.Value != date) return false;
        }
        else
        {
            if (o.Weekday is null || (int)date.DayOfWeek != o.Weekday.Value) return false;
            if (o.ValidFrom.HasValue && date < o.ValidFrom.Value) return false;
            if (o.ValidUntil.HasValue && date > o.ValidUntil.Value) return false;
        }
        return true;
    }
}
