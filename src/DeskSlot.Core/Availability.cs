namespace DeskSlot.Core;

/// <summary>The busiest moment of a time: when, how many occupied intervals at once (the time itself included), and the places then.</summary>
public readonly record struct PeakMoment(DateTime Utc, int Count, int Places)
{
    public bool Fits => Count <= Places;
}

/// <summary>
/// Capacity: a time fits when at every moment of [start, end + margin) the occupied intervals that contain
/// that moment, plus the time itself, are not more than the places at that moment. An occupied interval is
/// [start, end + margin) of a booking or hold (half open: an interval that ends where another starts does not count).
/// The places of a moment of the appointment itself, [start, end), follow the deviations of that moment; the margin after
/// it counts as occupied for the others, but is measured against the places of the last moment of the appointment (the
/// user has already left). All services share the places.
/// </summary>
public static class Availability
{
    /// <summary>Does the time fit, with the places at each moment (<paramref name="placesAt"/>) and the moments where they change.</summary>
    public static bool HasCapacity(TimeSlot slot, IEnumerable<Interval> occupied, int marginMinutes, Func<DateTime, int> placesAt, IEnumerable<DateTime> placeChanges) =>
        Peak(slot, occupied, marginMinutes, placesAt, placeChanges).Fits;

    /// <summary>The same with one number of places for every moment.</summary>
    public static bool HasCapacity(TimeSlot slot, IEnumerable<Interval> occupied, int marginMinutes, int capacity) =>
        HasCapacity(slot, occupied, marginMinutes, _ => capacity, []);

    /// <summary>
    /// The worst moment of the time: the highest count minus the places (the first of those), found with a sweep over
    /// the start and end points within the window, not per minute.
    /// </summary>
    public static PeakMoment Peak(TimeSlot slot, IEnumerable<Interval> occupied, int marginMinutes, Func<DateTime, int> placesAt, IEnumerable<DateTime> placeChanges)
    {
        var margin = TimeSpan.FromMinutes(marginMinutes);
        var from = slot.StartUtc;
        var to = slot.EndUtc + margin;
        var lastPlaces = placesAt(slot.EndUtc.AddTicks(-1));
        int PlacesAt(DateTime t) => t < slot.EndUtc ? placesAt(t) : lastPlaces;

        // Events: +1 at the start of an interval (not before the window), -1 at its end; a change of places is a moment to check.
        var events = new List<(DateTime At, int Delta)> { (from, 0) };
        foreach (var o in occupied)
        {
            var s = o.StartUtc;
            var e = o.EndUtc + margin;
            if (!(s < to && from < e)) continue;
            events.Add((s < from ? from : s, +1));
            if (e < to) events.Add((e, -1));
        }
        foreach (var c in placeChanges)
            if (from < c && c < slot.EndUtc) events.Add((c, 0));

        // Half open: at the same moment the ends go first, so an interval that ends where another starts does not count.
        events.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Delta.CompareTo(b.Delta));
        var count = 1;   // the time itself
        PeakMoment? worst = null;
        for (var i = 0; i < events.Count;)
        {
            var at = events[i].At;
            while (i < events.Count && events[i].At == at) count += events[i++].Delta;
            var m = new PeakMoment(at, count, PlacesAt(at));
            if (worst is null || m.Count - m.Places > worst.Value.Count - worst.Value.Places) worst = m;
        }
        return worst!.Value;
    }
}
