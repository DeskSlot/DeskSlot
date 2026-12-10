using DeskSlot.Core;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Tests;

/// <summary>The duration in 1900: from the start of the fault, as on the screen and in the event.</summary>
public class RecoveredDurationTests
{
    [Fact]
    public void Topdesk_counts_1900_from_the_first_failure_not_from_1008()
    {
        var time = new FixedTime(new DateTimeOffset(2026, 11, 27, 22, 53, 0, TimeSpan.Zero));
        var log = new FakeEvents();
        var health = new TopdeskHealth(time, new ProblemTracker(log, time));
        health.Record(false, "timeout");                       // 23:53 local: "Storing sinds"
        time.Now = time.Now.AddMinutes(5);
        health.Record(false, "timeout");                       // 23:58: 1008
        Assert.Equal([1008], log.Ids);
        Assert.Equal(time.Now.UtcDateTime.AddMinutes(-5), health.State().SinceUtc);
        time.Now = time.Now.AddMinutes(5);
        health.Record(true);                                   // 00:03: 1900 after 10 minutes
        Assert.Equal([1008, 1900], log.Ids);
        Assert.Contains("(na 10 minuten)", log.Written[1].Message);
    }

    [Fact]
    public void A_problem_without_a_start_counts_from_the_first_event_and_a_start_in_the_future_is_now()
    {
        var time = new FixedTime(new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero));
        var log = new FakeEvents();
        var t = new ProblemTracker(log, time);
        t.Problem(OperationalEvents.BackupFailed, "CopyFailed");
        time.Now = time.Now.AddMinutes(1);
        t.Recovered(OperationalEvents.BackupFailed);
        Assert.Contains("(na 1 minuut)", log.Written[1].Message);
        t.ProblemSince(OperationalEvents.CalendarDown, time.Now.UtcDateTime.AddHours(1), 4, 1, 0);
        time.Now = time.Now.AddMinutes(2);
        t.Recovered(OperationalEvents.CalendarDown);
        Assert.Contains("(na 2 minuten)", log.Written[3].Message);
        // A repeat while it lasts keeps the first start.
        t.ProblemSince(OperationalEvents.CalendarDown, time.Now.UtcDateTime.AddHours(-4), 4, 1, 0);
        time.Now = time.Now.AddHours(5);
        t.ProblemSince(OperationalEvents.CalendarDown, time.Now.UtcDateTime, 9, 1, 0);
        t.Recovered(OperationalEvents.CalendarDown);
        Assert.Contains("(na 540 minuten)", log.Written[^1].Message);
    }
}
