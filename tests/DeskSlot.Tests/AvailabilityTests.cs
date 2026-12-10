using DeskSlot.Core;

namespace DeskSlot.Tests;

public class AvailabilityTests
{
    private static readonly DateTime T0 = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSlot Slot = new(T0, T0.AddMinutes(25));

    private static List<Interval> Occupied(int n) =>
        Enumerable.Range(0, n).Select(_ => new Interval(Slot.StartUtc, Slot.EndUtc)).ToList();

    [Fact]
    public void Four_of_five_places_taken_still_available() =>
        Assert.True(Availability.HasCapacity(Slot, Occupied(4), 5, 5));

    [Fact]
    public void Five_of_five_places_taken_is_full() =>
        Assert.False(Availability.HasCapacity(Slot, Occupied(5), 5, 5));

    [Fact]
    public void Next_slot_is_not_blocked_by_a_full_slot()
    {
        var next = new TimeSlot(T0.AddMinutes(30), T0.AddMinutes(55));
        Assert.True(Availability.HasCapacity(next, Occupied(5), 5, 5));
    }

    [Fact]
    public void Overlap_within_the_margin_counts()
    {
        var tooClose = new TimeSlot(T0.AddMinutes(27), T0.AddMinutes(52));   // starts within the 5-minute margin
        Assert.False(Availability.HasCapacity(tooClose, Occupied(5), 5, 5));
    }
}
