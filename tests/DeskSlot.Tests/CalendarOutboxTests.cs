using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>A booking environment with the calendar outbox and the fake calendar; the link is on unless a test turns it off.</summary>
internal sealed class OutboxEnv : IDisposable
{
    public TestEnv E { get; } = new();
    public FakeCalendarService Fake { get; } = new();
    public StaticCalendarOptions Options { get; } = new(new CalendarOptions { Enabled = true, Location = "Servicebalie, begane grond", Category = "Proefcategorie", AllowedDomains = new() { "voorbeeld.nl" } });
    /// <summary>The web address of the app (the page Instellingen); empty unless a test sets it.</summary>
    public StaticAppUrl AppUrl { get; } = new("");
    public CalendarOutbox Outbox { get; }

    public OutboxEnv(bool development = false, IAddressDirectory? directory = null) =>
        Outbox = new CalendarOutbox(E.Factory, Fake, Options, AppUrl, new StaticSchedulingOptions(E.Opt), E.Time, development: development, directory: directory);

    public DateTime Now => E.Time.Now.UtcDateTime;
    public void Advance(TimeSpan t) => E.Time.Now += t;
    public Task<CalendarRunResult> Run() => Outbox.RunOnceAsync();

    public CalendarSync Row(Guid id)
    {
        using var db = E.Factory.CreateDbContext();
        return db.CalendarSync.AsNoTracking().Single(s => s.ReservationId == id);
    }

    public void Change(Guid id, Action<CalendarSync> change)
    {
        using var db = E.Factory.CreateDbContext();
        change(db.CalendarSync.Single(s => s.ReservationId == id));
        db.SaveChanges();
    }

    public async Task<Guid> Book(string sam = "ABCD", int slot = 2, Guid? replace = null)
    {
        var r = await E.BookFor(sam, E.Slot(slot), replace);
        Assert.True(r.Ok, r.Error);
        return r.Reservation!.Id;
    }

    public void Dispose() => E.Dispose();
}

public class CalendarOutboxTests
{
    [Fact]
    public async Task A_booking_adds_a_pending_row_in_the_same_transaction()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(1, row.DesiredVersion);
        Assert.Equal(0, row.SyncedVersion);
        Assert.Null(row.ExternalId);

        // A refused booking leaves no row behind.
        Assert.Equal("AlreadyBooked", (await o.E.BookFor("ABCD", o.E.Slot(4))).Error);
        using var db = o.E.Factory.CreateDbContext();
        Assert.Single(db.CalendarSync);
    }

    [Fact]
    public async Task With_the_link_off_nothing_is_sent_and_the_row_waits()
    {
        using var o = new OutboxEnv();
        o.Options.Current.Enabled = false;
        var id = await o.Book();
        Assert.Equal(CalendarRunStatus.Disabled, (await o.Run()).Status);
        Assert.Empty(o.Fake.Calls);
        Assert.Equal(CalendarSyncState.Pending, o.Row(id).State);
    }

    [Fact]
    public async Task With_the_link_on_the_appointment_is_made_with_the_colleague_as_attendee()
    {
        using var o = new OutboxEnv();
        using (var db = o.E.Factory.CreateDbContext())
        {
            db.Services.Single(s => s.Id == o.E.ServiceId).Instructions = "Neem je laptop en de lader mee.";
            db.SaveChanges();
        }
        var id = await o.Book();

        var run = await o.Run();
        Assert.Equal(CalendarRunStatus.Done, run.Status);
        Assert.Equal(1, run.Handled);
        Assert.Equal(new[] { "create" }, o.Fake.Calls);

        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Equal(1, row.SyncedVersion);
        Assert.Equal("item-1", row.ExternalId);
        Assert.Equal("v1", row.ExternalVersion);
        Assert.Null(row.LockedUntilUtc);

        var item = o.Fake.Items["item-1"];
        Assert.Equal(id, item.ReservationId);
        Assert.Equal("Laptop vervangen (Test) – Naam ABCD", item.Subject);
        Assert.Equal(o.E.Slot(2).StartUtc, item.StartUtc);
        Assert.Equal(o.E.Slot(2).EndUtc, item.EndUtc);
        Assert.Equal(DateTimeKind.Utc, item.StartUtc.Kind);
        Assert.Equal(o.E.Opt.TimeZoneId, item.TimeZoneId);
        Assert.Equal("Servicebalie, begane grond", item.Location);
        Assert.Equal("Proefcategorie", item.Category);
        Assert.Equal(new CalendarAttendee("Naam ABCD", "abcd@voorbeeld.nl"), item.Attendee);
        // HTML from the default text in the code; without a web address the sentence with the link is left out.
        Assert.StartsWith("<!DOCTYPE html>", item.Body);
        Assert.StartsWith("Beste Naam ABCD, je hebt een afspraak voor Laptop vervangen (Test) op maandag 12 oktober 2026 om ", MailText.Of(item.Body));
        Assert.EndsWith("\n\nNeem je laptop en de lader mee.", MailText.Of(item.Body));

        // Nothing left to do.
        Assert.Equal(0, (await o.Run()).Handled);
        Assert.Single(o.Fake.Calls);
    }

    [Fact]
    public async Task Rescheduling_moves_the_same_appointment()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        await o.Run();
        var second = await o.Book(slot: 4, replace: first);
        await o.Run();

        Assert.Equal(new[] { "create", "update item-1" }, o.Fake.Calls);
        var item = Assert.Single(o.Fake.Items);
        Assert.Equal(o.E.Slot(4).StartUtc, item.Value.StartUtc);
        Assert.Equal(o.E.Slot(4).EndUtc, item.Value.EndUtc);
        Assert.Equal(first, item.Value.ReservationId);   // the hidden property keeps the first reservation id
        Assert.Equal(new[] { true }, o.Fake.Notified);     // the colleague gets the update

        var oldRow = o.Row(first);
        Assert.Equal(CalendarSyncState.NotNeeded, oldRow.State);
        Assert.Null(oldRow.ExternalId);
        var newRow = o.Row(second);
        Assert.Equal(CalendarSyncState.Synced, newRow.State);
        Assert.Equal("item-1", newRow.ExternalId);
        Assert.Equal("v2", newRow.ExternalVersion);
    }

    [Fact]
    public async Task Rescheduling_before_anything_was_sent_makes_one_appointment()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        var second = await o.Book(slot: 4, replace: first);
        await o.Run();

        Assert.Equal(new[] { "create" }, o.Fake.Calls);
        Assert.Equal(second, Assert.Single(o.Fake.Items).Value.ReservationId);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(first).State);
    }

    [Fact]
    public async Task Cancelling_removes_the_appointment()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        await o.Run();
        Assert.True((await o.E.Booking.CancelAsync(id, "ABCD")).Ok);
        Assert.Equal(CalendarSyncState.Pending, o.Row(id).State);
        await o.Run();

        Assert.Equal(new[] { "create", "cancel item-1" }, o.Fake.Calls);
        Assert.Empty(o.Fake.Items);
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Equal(2, row.SyncedVersion);
        Assert.Null(row.ExternalId);
    }

    [Fact]
    public async Task Cancelling_before_anything_was_sent_needs_no_call()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        await o.E.Booking.CancelAsync(id, "ABCD");
        await o.Run();
        Assert.Empty(o.Fake.Calls);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(id).State);
    }

    [Fact]
    public async Task Temporary_failures_follow_the_retry_schedule_and_give_up_after_24_hours()
    {
        using var o = new OutboxEnv();
        for (var i = 0; i < 100; i++) o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.Transient, "Busy"));
        var id = await o.Book();
        var start = o.Now;

        await o.Run();
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(1, row.Attempts);
        Assert.Equal("Busy", row.LastErrorCode);
        Assert.Equal("Proeffout Busy", row.LastErrorText);
        Assert.Equal(start, row.FirstFailureUtc);
        Assert.Equal(start.AddMinutes(1), row.NextAttemptUtc);
        Assert.Equal(0, (await o.Run()).Handled);   // not due yet

        foreach (var (wait, next) in new[] { (1, 5), (5, 15), (15, 60), (60, 60) })
        {
            o.Advance(TimeSpan.FromMinutes(wait));
            Assert.Equal(1, (await o.Run()).Handled);
            Assert.Equal(o.Now.AddMinutes(next), o.Row(id).NextAttemptUtc);
        }

        while (o.Row(id).State == CalendarSyncState.Pending)
        {
            Assert.True(o.Now - start < TimeSpan.FromHours(25), "na 24 uur moet de rij Failed zijn");
            o.Advance(TimeSpan.FromHours(1));
            await o.Run();
        }
        Assert.Equal(CalendarSyncState.Failed, o.Row(id).State);
        Assert.True(o.Now - start >= CalendarRetry.GiveUpAfter);

        // Failed: no more automatic attempts.
        var calls = o.Fake.Calls.Count;
        o.Advance(TimeSpan.FromHours(2));
        await o.Run();
        Assert.Equal(calls, o.Fake.Calls.Count);
    }

    [Fact]
    public async Task A_permanent_failure_stops_at_once_with_the_reason()
    {
        using var o = new OutboxEnv();
        o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.Permanent, "SendAsDenied"));
        var id = await o.Book();
        await o.Run();

        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Failed, row.State);
        Assert.Equal("SendAsDenied", row.LastErrorCode);
        Assert.Equal("Proeffout SendAsDenied", row.LastErrorText);
        o.Advance(TimeSpan.FromHours(2));
        await o.Run();
        Assert.Single(o.Fake.Calls);
    }

    [Fact]
    public async Task A_lost_answer_is_found_again_and_never_gives_a_second_appointment()
    {
        using var o = new OutboxEnv();
        o.Fake.LoseNextCreateAnswer = true;
        var id = await o.Book();
        await o.Run();
        Assert.Equal(CalendarSyncState.Pending, o.Row(id).State);
        Assert.Single(o.Fake.Items);   // made, but the app does not know

        o.Advance(TimeSpan.FromMinutes(1));
        await o.Run();
        Assert.Equal(new[] { "create", "find" }, o.Fake.Calls);
        Assert.Single(o.Fake.Items);
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Equal("item-1", row.ExternalId);
    }

    [Fact]
    public async Task After_an_interrupted_attempt_the_worker_searches_first()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        // An earlier process made the item and stopped before saving (recycle): its lock has expired.
        await o.Fake.CreateAsync(new AppointmentData(id, "", o.Now, o.Now, "", "", "", "", null), default);
        o.Fake.Calls.Clear();
        o.Change(id, s => s.LockedUntilUtc = o.Now.AddMinutes(-1));

        await o.Run();
        Assert.Equal(new[] { "find" }, o.Fake.Calls);
        Assert.Equal("item-1", o.Row(id).ExternalId);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
    }

    [Fact]
    public async Task A_row_claimed_by_another_worker_is_left_alone_until_its_lock_expires()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        o.Change(id, s => s.LockedUntilUtc = o.Now.AddMinutes(2));

        Assert.Equal(0, (await o.Run()).Handled);
        Assert.Empty(o.Fake.Calls);

        o.Advance(TimeSpan.FromMinutes(3));
        await o.Run();
        Assert.Equal(new[] { "find", "create" }, o.Fake.Calls);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
    }

    [Fact]
    public async Task A_connection_problem_pauses_the_link_without_blaming_the_rows()
    {
        using var o = new OutboxEnv();
        var a = await o.Book("ABCD", 2);
        var b = await o.Book("EFGH", 4);
        o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.ConnectionProblem, "Kerberos"));

        var run = await o.Run();
        Assert.Equal(CalendarRunStatus.Paused, run.Status);
        Assert.Single(o.Fake.Calls);   // the round stops at the first connection problem
        foreach (var id in new[] { a, b })
        {
            var row = o.Row(id);
            Assert.Equal(CalendarSyncState.Pending, row.State);
            Assert.Equal(0, row.Attempts);
            Assert.Null(row.LastErrorCode);
            Assert.Null(row.LockedUntilUtc);
        }
        Assert.Equal(o.Now.AddMinutes(1), o.Outbox.PausedUntilUtc);
        Assert.Equal("Proeffout Kerberos", o.Outbox.PauseReason);

        Assert.Equal(CalendarRunStatus.Paused, (await o.Run()).Status);
        Assert.Single(o.Fake.Calls);

        o.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, (await o.Run()).Handled);
        Assert.Null(o.Outbox.PausedUntilUtc);
        Assert.Equal(CalendarSyncState.Synced, o.Row(a).State);
        Assert.Equal(CalendarSyncState.Synced, o.Row(b).State);
    }

    [Fact]
    public async Task Repeated_connection_problems_pause_longer()
    {
        using var o = new OutboxEnv();
        await o.Book();
        foreach (var minutes in new[] { 1, 5, 15, 60, 60 })
        {
            o.Fake.Failures.Enqueue(FakeCalendarService.Fail(CalendarOutcome.ConnectionProblem));
            await o.Run();
            Assert.Equal(o.Now.AddMinutes(minutes), o.Outbox.PausedUntilUtc);
            o.Advance(TimeSpan.FromMinutes(minutes));
        }
    }

    [Fact]
    public async Task An_appointment_deleted_by_hand_is_made_again_when_rescheduling()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        await o.Run();
        o.Fake.Items.Clear();
        var second = await o.Book(slot: 4, replace: first);
        await o.Run();

        // Not found when moving: first search (an earlier attempt may have made it), then make it again, with a note.
        Assert.Equal(new[] { "create", "update item-1", "find", "create" }, o.Fake.Calls);
        var row = o.Row(second);
        Assert.Equal("item-2", row.ExternalId);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Equal(CalendarTexts.WarningMadeAgain, row.Warning);
        var item = Assert.Single(o.Fake.Items).Value;
        Assert.Equal(second, item.ReservationId);
        Assert.Equal(o.E.Slot(4).StartUtc, item.StartUtc);
    }

    [Fact]
    public async Task A_reservation_that_is_over_gets_no_invitation_afterwards()
    {
        using var o = new OutboxEnv();
        o.Options.Current.Enabled = false;
        var id = await o.Book();
        o.Options.Current.Enabled = true;
        o.E.Time.Now = new DateTimeOffset(o.E.Slot(2).EndUtc.AddMinutes(1), TimeSpan.Zero);
        await o.Run();
        Assert.Empty(o.Fake.Calls);
        Assert.Equal(CalendarSyncState.NotNeeded, o.Row(id).State);
    }

    [Fact]
    public async Task A_cancellation_during_the_create_call_is_not_overwritten()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        o.Fake.DuringCall = async () => Assert.True((await o.E.Booking.CancelAsync(id, "ABCD")).Ok);

        await o.Run();
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Pending, row.State);   // the cancellation still has to follow
        Assert.Equal("item-1", row.ExternalId);                 // but the item that was made is not forgotten

        await o.Run();
        Assert.Equal(new[] { "create", "cancel item-1" }, o.Fake.Calls);
        Assert.Empty(o.Fake.Items);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
    }

    [Fact]
    public async Task Rescheduling_during_the_create_call_ends_with_one_appointment_at_the_new_time()
    {
        using var o = new OutboxEnv();
        var first = await o.Book(slot: 2);
        Guid second = default;
        o.Fake.DuringCall = async () => second = await o.Book(slot: 4, replace: first);

        await o.Run();
        await o.Run();

        var item = Assert.Single(o.Fake.Items);
        Assert.Equal(second, item.Value.ReservationId);
        Assert.Equal(o.E.Slot(4).StartUtc, item.Value.StartUtc);
        Assert.Contains("cancel item-1", o.Fake.Calls);
        Assert.Equal(CalendarSyncState.Synced, o.Row(first).State);
        Assert.Null(o.Row(first).ExternalId);
        Assert.Equal(CalendarSyncState.Synced, o.Row(second).State);
    }

    [Fact]
    public async Task Booking_and_cancelling_wake_the_worker()
    {
        using var e = new TestEnv();
        var signal = new CalendarSignal();
        var booking = new BookingService(e.Factory, new StaticSchedulingOptions(e.Opt), e.Time, signal);
        var hold = await booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(2).StartUtc);
        var r = await booking.BookAsync(hold.HoldId, "ABCD", "Naam", "abcd@voorbeeld.nl", "Organisatie");
        Assert.True(await signal.WaitAsync(TimeSpan.Zero, default));
        Assert.False(await signal.WaitAsync(TimeSpan.Zero, default));
        Assert.True((await booking.CancelAsync(r.Reservation!.Id, "ABCD")).Ok);
        Assert.True(await signal.WaitAsync(TimeSpan.Zero, default));
    }

    [Fact]
    public async Task The_worker_sends_right_after_a_booking()
    {
        using var o = new OutboxEnv();
        var signal = new CalendarSignal();
        var booking = new BookingService(o.E.Factory, new StaticSchedulingOptions(o.E.Opt), o.E.Time, signal);
        using var worker = new CalendarSyncWorker(o.Outbox, signal, NullLogger<CalendarSyncWorker>.Instance);
        await worker.StartAsync(default);
        try
        {
            var hold = await booking.CreateHoldAsync("ABCD", o.E.ServiceId, o.E.Slot(2).StartUtc);
            Assert.True((await booking.BookAsync(hold.HoldId, "ABCD", "Naam", "abcd@voorbeeld.nl", "Organisatie")).Ok);
            for (var i = 0; i < 100 && o.Fake.Items.Count == 0; i++) await Task.Delay(50);
            Assert.Single(o.Fake.Items);   // well within the one-minute round: the signal woke the worker
        }
        finally { await worker.StopAsync(default); }
    }
}

public class CalendarAppointmentTests
{
    private static readonly Service Svc = new() { Name = "Telefoon vervangen", Instructions = "" };

    private static Reservation At(DateTime startUtc, string email = "abcd@voorbeeld.nl") => new()
    {
        Id = Guid.NewGuid(), Sam = "ABCD", Name = "Naam ABCD", Email = email,
        StartUtc = startUtc, EndUtc = startUtc.AddMinutes(25)
    };

    [Theory]
    // Summer time ends on Sunday 25 October 2026 (03:00 back to 02:00): 09:00 local is 07:00 UTC before, 08:00 UTC after.
    [InlineData("2026-10-23 07:00", "vrijdag 23 oktober 2026 om 09:00")]
    [InlineData("2026-10-26 08:00", "maandag 26 oktober 2026 om 09:00")]
    [InlineData("2026-10-26 07:00", "maandag 26 oktober 2026 om 08:00")]
    public void Times_stay_in_utc_and_the_text_uses_the_set_time_zone(string startUtc, string expected)
    {
        var start = DateTime.SpecifyKind(DateTime.Parse(startUtc, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Unspecified);
        var data = CalendarAppointment.Build(At(start), Svc, "Europe/Amsterdam", new CalendarOptions(), "");
        Assert.Equal(DateTimeKind.Utc, data.StartUtc.Kind);
        Assert.Equal(start, DateTime.SpecifyKind(data.StartUtc, DateTimeKind.Unspecified));
        Assert.Equal(start.AddMinutes(25), DateTime.SpecifyKind(data.EndUtc, DateTimeKind.Unspecified));
        Assert.Equal("Europe/Amsterdam", data.TimeZoneId);
        Assert.Equal($"Beste Naam ABCD, je hebt een afspraak voor Telefoon vervangen op {expected}.", MailText.Of(data.Body));
        Assert.Equal(CalendarTexts.DefaultCategory, data.Category);
    }

    [Fact]
    public void Without_an_email_address_there_is_no_attendee()
    {
        Assert.Null(CalendarAppointment.Build(At(new DateTime(2026, 10, 12, 7, 0, 0), "  "), Svc, "Europe/Amsterdam", new CalendarOptions(), "").Attendee);
    }
}

public class CalendarSettingsTests
{
    [Fact]
    public async Task The_link_is_off_without_settings_and_with_unreadable_settings()
    {
        using var e = new TestEnv();
        var settings = new CalendarSettings(e.Factory, e.Time);
        Assert.False((await settings.GetAsync()).Enabled);

        using (var db = e.Factory.CreateDbContext())
        {
            db.Settings.Add(new Setting { Key = "calendar", Value = "{ geen json" });
            db.SaveChanges();
        }
        Assert.False((await settings.GetAsync()).Enabled);

        using (var db = e.Factory.CreateDbContext())
        {
            db.Settings.Single(s => s.Key == "calendar").Value = """{"Enabled":true,"Location":"Balie"}""";
            db.SaveChanges();
        }
        var on = await settings.GetAsync();
        Assert.True(on.Enabled);
        Assert.Equal("Balie", on.Location);
        Assert.Equal(CalendarTexts.DefaultCategory, on.Category);
    }
}

public class CalendarMigrationTests
{
    [Fact]
    public void Existing_reservations_get_NotNeeded_and_the_old_column_is_gone()
    {
        using var t = new TempDatabase();
        var id = Guid.NewGuid().ToString().ToUpperInvariant();
        using (var db = t.Context())
        {
            db.GetService<IMigrator>().Migrate("20261010105615_ActiveReservationPerService");
            db.Database.ExecuteSqlRaw("INSERT INTO Services (Name, Subtitle, Icon, Description, Instructions, SlotMinutes, ChangeDeadlineHours, ReminderDays, Active, SortOrder) VALUES ('Dienst', '', 'laptop', '', '', 25, 24, 1, 1, 0)");
            db.Database.ExecuteSql($"""
                INSERT INTO Reservations (Id, Sam, Name, Email, Organization, ServiceId, StartUtc, EndUtc, Status, TokenHash, ExchangeStatus, CreatedUtc, ModifiedUtc)
                VALUES ({id}, 'ABCD', 'Naam', '', '', 1, '2026-11-02 08:00:00', '2026-11-02 08:25:00', 0, 'hash', 'Pending', '2026-10-05 06:00:00', '2026-10-05 06:00:00')
                """);
        }
        using (var db = t.Context()) Assert.Equal(MigrationStatus.Ready, DatabaseMigrator.Migrate(db, new DateTime(2026, 10, 11, 12, 0, 0)).Status);

        using (var db = t.Context())
        {
            var row = db.CalendarSync.AsNoTracking().Single();
            Assert.Equal(Guid.Parse(id), row.ReservationId);
            Assert.Equal(CalendarSyncState.NotNeeded, row.State);
            Assert.Equal(row.DesiredVersion, row.SyncedVersion);
            Assert.Single(db.Reservations);
        }
        SqliteConnection.ClearAllPools();
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = t.DbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE name = 'Reservations'";
        Assert.DoesNotContain("ExchangeStatus", (string)cmd.ExecuteScalar()!);
        cmd.CommandText = $"SELECT count(*) FROM sqlite_master WHERE type = 'index' AND name = '{AppDbContext.ActivePerServiceIndex}'";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);   // the table rebuild kept the unique index on active reservations
    }
}
