using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>With the fake calendar: rescheduling and cancelling an appointment that is in the calendar.</summary>
public class CalendarRescheduleTests
{
    private static string Local(OutboxEnv o, DateTime utc, string format) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, o.E.Tz).ToString(format, CalendarTexts.Culture);

    [Fact]
    public async Task Rescheduling_puts_the_new_date_and_time_in_the_text_and_not_the_old()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        await o.Run();
        var oldTime = Local(o, o.E.Slot(2).StartUtc, CalendarTexts.TimeFormat);
        Assert.Contains(" om " + oldTime + ".", o.Fake.Items["item-1"].Body);

        await o.Book(slot: 4, replace: first);
        await o.Run();

        var body = o.Fake.Items["item-1"].Body;
        var newSlot = o.E.Slot(4).StartUtc;
        Assert.Contains(" op " + Local(o, newSlot, CalendarTexts.DateFormat) + " om " + Local(o, newSlot, CalendarTexts.TimeFormat) + ".", body);
        Assert.DoesNotContain(" om " + oldTime + ".", body);
        Assert.Equal(new[] { "create", "update item-1" }, o.Fake.Calls);
    }

    [Fact]
    public async Task Several_changes_in_a_row_send_only_the_last()
    {
        using var o = new OutboxEnv();
        var a = await o.Book(slot: 2);
        await o.Run();
        var b = await o.Book(slot: 4, replace: a);
        var c = await o.Book(slot: 6, replace: b);
        await o.Run();

        Assert.Equal(new[] { "create", "update item-1" }, o.Fake.Calls);
        Assert.Equal(o.E.Slot(6).StartUtc, Assert.Single(o.Fake.Items).Value.StartUtc);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(a).State);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(b).State);
        Assert.Equal(CalendarSyncState.Synced, o.Row(c).State);
        Assert.Equal("item-1", o.Row(c).ExternalId);
    }

    [Fact]
    public async Task Cancelling_sends_a_cancellation_to_the_colleague()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        await o.Run();
        await o.E.Booking.CancelAsync(id, "ABCD");
        await o.Run();

        Assert.Equal(new[] { "create", "cancel item-1" }, o.Fake.Calls);
        Assert.Equal(new[] { true }, o.Fake.Notified);
        Assert.Empty(o.Fake.Items);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
        Assert.Null(o.Row(id).Warning);
    }

    [Fact]
    public async Task Without_an_invitation_moving_and_cancelling_tell_nobody()
    {
        using var o = new OutboxEnv();
        o.Options.Current.AllowedDomains = new() { "elders.voorbeeld.nl" };
        var first = await o.Book(slot: 2);
        await o.Run();
        var second = await o.Book(slot: 4, replace: first);
        await o.Run();
        await o.E.Booking.CancelAsync(second, "ABCD");
        await o.Run();

        Assert.Equal(new[] { "create", "update item-1", "cancel item-1" }, o.Fake.Calls);
        Assert.Equal(new[] { false, false }, o.Fake.Notified);
        Assert.Equal(CalendarSyncState.Synced, o.Row(second).State);
    }

    [Fact]
    public async Task Cancelling_a_reservation_that_never_reached_the_calendar_needs_no_call()
    {
        using var o = new OutboxEnv();
        // Also after a lasting error: nothing was made, so nothing to cancel and no search.
        o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.Permanent, "SendAsDenied"));
        var id = await o.Book();
        await o.Run();
        Assert.Equal(CalendarSyncState.Failed, o.Row(id).State);
        await o.E.Booking.CancelAsync(id, "ABCD");
        await o.Run();

        Assert.Equal(new[] { "create" }, o.Fake.Calls);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(id).State);
        Assert.Null(o.Row(id).ExternalId);
    }

    [Fact]
    public async Task Cancelling_an_appointment_deleted_by_hand_counts_as_done_with_a_note()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        await o.Run();
        o.Fake.Items.Clear();
        await o.E.Booking.CancelAsync(id, "ABCD");
        await o.Run();

        Assert.Equal(new[] { "create", "cancel item-1" }, o.Fake.Calls);
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Null(row.ExternalId);
        Assert.Equal(CalendarTexts.NoteAlreadyGone, row.Warning);
        var note = Assert.Single((await o.Outbox.GetStatusAsync()).Warnings);
        Assert.Equal(CalendarTexts.NoteAlreadyGone, note.Reason);
    }

    [Fact]
    public async Task Cancelling_after_a_lost_answer_searches_first_and_cancels_what_it_finds()
    {
        using var o = new OutboxEnv();
        o.Fake.LoseNextCreateAnswer = true;
        var id = await o.Book();
        await o.Run();
        Assert.Null(o.Row(id).ExternalId);   // made, but the app does not know
        await o.E.Booking.CancelAsync(id, "ABCD");
        await o.Run();

        Assert.Equal(new[] { "create", "find", "cancel item-1" }, o.Fake.Calls);
        Assert.Empty(o.Fake.Items);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
    }

    [Fact]
    public async Task Cancelling_after_a_lost_answer_with_nothing_found_is_not_needed()
    {
        using var o = new OutboxEnv();
        o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.Transient, "Timeout"));   // nothing was made
        var id = await o.Book();
        await o.Run();
        await o.E.Booking.CancelAsync(id, "ABCD");
        await o.Run();

        Assert.Equal(new[] { "create", "find" }, o.Fake.Calls);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(id).State);
    }

    [Fact]
    public async Task Rescheduling_after_a_lost_answer_cancels_the_lost_appointment_and_makes_one_at_the_new_time()
    {
        using var o = new OutboxEnv();
        o.Fake.LoseNextCreateAnswer = true;
        var first = await o.Book(slot: 2);
        await o.Run();
        var second = await o.Book(slot: 4, replace: first);
        o.Advance(TimeSpan.FromMinutes(1));
        await o.Run();

        var item = Assert.Single(o.Fake.Items).Value;
        Assert.Equal(second, item.ReservationId);
        Assert.Equal(o.E.Slot(4).StartUtc, item.StartUtc);
        Assert.Contains("cancel item-1", o.Fake.Calls);
        Assert.Equal(CalendarSyncState.Synced, o.Row(first).State);
        Assert.Equal(CalendarSyncState.Synced, o.Row(second).State);
    }

    [Fact]
    public async Task A_moved_appointment_never_cancels_the_item_it_handed_over()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        await o.Run();
        // The row that made the item (its hidden property holds this reservation id) still counts failed attempts
        // when the colleague moves. After the hand-over it must not search and cancel the item it made, which now
        // belongs to the new reservation.
        o.Change(first, s => s.Attempts = 1);
        var second = await o.Book(slot: 4, replace: first);
        await o.Run();

        Assert.DoesNotContain(o.Fake.Calls, c => c.StartsWith("cancel", StringComparison.Ordinal) || c == "find");
        Assert.Equal(o.E.Slot(4).StartUtc, Assert.Single(o.Fake.Items).Value.StartUtc);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(first).State);
        Assert.Equal("item-1", o.Row(second).ExternalId);
    }

    [Fact]
    public async Task A_temporary_failure_when_moving_follows_the_retry_schedule()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        await o.Run();
        var second = await o.Book(slot: 4, replace: first);
        o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.Transient, "Busy"));
        o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.Transient, "Busy"));
        await o.Run();

        var row = o.Row(second);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(1, row.Attempts);
        Assert.Equal(o.Now.AddMinutes(1), row.NextAttemptUtc);
        Assert.Equal("item-1", row.ExternalId);

        o.Advance(TimeSpan.FromMinutes(1));
        await o.Run();
        Assert.Equal(o.Now.AddMinutes(5), o.Row(second).NextAttemptUtc);
        o.Advance(TimeSpan.FromMinutes(5));
        await o.Run();

        // The same item is moved every time: no search, no second appointment.
        Assert.Equal(new[] { "create", "update item-1", "update item-1", "update item-1" }, o.Fake.Calls);
        Assert.Equal(CalendarSyncState.Synced, o.Row(second).State);
        Assert.Equal(o.E.Slot(4).StartUtc, Assert.Single(o.Fake.Items).Value.StartUtc);
    }

    [Fact]
    public async Task A_lasting_error_when_cancelling_stops_at_once_with_the_reason()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        await o.Run();
        await o.E.Booking.CancelAsync(id, "ABCD");
        o.Fake.Failures.Enqueue(new CalendarResult(CalendarOutcome.Permanent, null, "ErrorSendAsDenied", ConnectionTestTexts.SendAsDenied));
        await o.Run();

        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Failed, row.State);
        Assert.Equal(ConnectionTestTexts.SendAsDenied, row.LastErrorText);
        Assert.Equal("item-1", row.ExternalId);   // still known, for "Opnieuw proberen"
        Assert.Equal(ConnectionTestTexts.SendAsDenied, Assert.Single((await o.Outbox.GetStatusAsync()).Failed).Reason);
    }

    [Fact]
    public async Task A_connection_problem_when_moving_pauses_the_link_and_blames_no_row()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        await o.Run();
        var second = await o.Book(slot: 4, replace: first);
        o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.ConnectionProblem, "Kerberos"));
        Assert.Equal(CalendarRunStatus.Paused, (await o.Run()).Status);

        var row = o.Row(second);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.LastErrorCode);
        Assert.Equal("Proeffout Kerberos", o.Outbox.PauseReason);

        o.Advance(TimeSpan.FromMinutes(1));
        await o.Run();
        Assert.Equal(CalendarSyncState.Synced, o.Row(second).State);
        Assert.Equal(o.E.Slot(4).StartUtc, Assert.Single(o.Fake.Items).Value.StartUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_old_not_built_error_from_10c_is_handled_after_retry(bool moved)
    {
        using var o = new OutboxEnv();
        var id = await o.Book(slot: 2);
        await o.Run();
        if (moved) id = await o.Book(slot: 4, replace: id);
        else await o.E.Booking.CancelAsync(id, "ABCD");
        // What an older version left behind: a lasting error "not built yet".
        o.Change(id, s =>
        {
            s.State = CalendarSyncState.Failed;
            s.LastErrorCode = "NotBuilt";
            s.LastErrorText = "Verzetten of annuleren in de agenda komt in een volgende stap (10d). Pas de afspraak zo nodig zelf aan in de balie-agenda.";
        });
        await o.Run();
        Assert.Equal(new[] { "create" }, o.Fake.Calls);   // Failed: left alone until "Opnieuw proberen"
        Assert.Equal(CalendarSyncState.Failed, o.Row(id).State);

        Assert.True(await o.Outbox.RetryAsync(id, "beheerder"));
        Assert.Equal(CalendarSyncState.Pending, o.Row(id).State);
        await o.Run();

        Assert.Equal(moved ? new[] { "create", "update item-1" } : new[] { "create", "cancel item-1" }, o.Fake.Calls);
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Null(row.LastErrorText);
        Assert.Empty((await o.Outbox.GetStatusAsync()).Failed);
    }
}
