using System.Globalization;

namespace DeskSlot.Core;

public class BreakRange
{
    public string From { get; set; } = "12:30";
    public string To { get; set; } = "13:00";
}

/// <summary>Rules for the slot calculation; stored in the database and edited in admin.</summary>
public class SchedulingOptions
{
    public string TimeZoneId { get; set; } = "Europe/Amsterdam";
    public string OpeningStart { get; set; } = "09:00";
    public string OpeningEnd { get; set; } = "16:30";
    public List<BreakRange> Breaks { get; set; } = new();
    public int MarginMinutes { get; set; } = 5;   // gap between two appointments at the same place
    public int Capacity { get; set; } = 5;   // places at the table
    public int MinDaysAhead { get; set; } = 1;
    /// <summary>No new booking within this many minutes before the start (0 to 240; 0 = only started times drop out).</summary>
    public int LeadTimeMinutes { get; set; } = 0;
    /// <summary>
    /// The step of the start times for all services, from the opening time (5, 10, 15, 20 or 30: divisors
    /// of 60, so every hour starts on the same minutes). A stored value without this field reads as 15.
    /// </summary>
    public int StartStepMinutes { get; set; } = DefaultStartStep;
    public const int DefaultStartStep = 15;
    /// <summary>The allowed steps; the screen offers exactly these.</summary>
    public static readonly IReadOnlyList<int> StartSteps = new[] { 5, 10, 15, 20, 30 };
    public int MaxWeeksAhead { get; set; } = 9;
    public int HoldMinutes { get; set; } = 10;
    public List<string> ClosedDates { get; set; } = new();   // "yyyy-MM-dd"

    /// <summary>Defaults with one break (12:30-13:00).</summary>
    public static SchedulingOptions Standard()
    {
        var o = new SchedulingOptions();
        o.Breaks.Add(new BreakRange());
        return o;
    }

    public TimeOnly GetOpeningStart() => P(OpeningStart);
    public TimeOnly GetOpeningEnd() => P(OpeningEnd);
    public List<(TimeOnly From, TimeOnly To)> GetBreaks() => Breaks.Select(b => (P(b.From), P(b.To))).ToList();
    public HashSet<DateOnly> GetClosedDates() =>
        ClosedDates.Select(d => DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToHashSet();

    private static TimeOnly P(string s) => TimeOnly.ParseExact(s, "HH:mm", CultureInfo.InvariantCulture);
}
