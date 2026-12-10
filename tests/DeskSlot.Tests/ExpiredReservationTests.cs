using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// Only an appointment that has not ended blocks a new booking for the same user and
/// service. An ended appointment that is still Booked becomes Unregistered at the next booking; Attended, NoShow,
/// Cancelled and Unregistered never block. The unique index covers Booked only.
/// </summary>
public class ExpiredReservationTests
{
    // TestEnv: now is 2026-10-05 06:00 UTC; the bookable day is 2026-10-12.
    private static Reservation Row(TestEnv e, string sam, ReservationStatus status, DateTime startUtc, int minutes = 25) => new()
    {
        Id = Guid.NewGuid(), Sam = sam, Name = "Naam " + sam, Email = "", Organization = "", ServiceId = e.ServiceId,
        StartUtc = startUtc, EndUtc = startUtc.AddMinutes(minutes), Status = status,
        TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = startUtc.AddDays(-7), ModifiedUtc = startUtc.AddDays(-7)
    };

    private static Reservation Add(TestEnv e, Reservation r)
    {
        using var db = e.Factory.CreateDbContext();
        db.Reservations.Add(r);
        db.SaveChanges();
        return r;
    }

    private static Reservation Get(TestEnv e, Guid id)
    {
        using var db = e.Factory.CreateDbContext();
        return db.Reservations.AsNoTracking().Single(r => r.Id == id);
    }

    private static List<AuditEntry> Audit(TestEnv e)
    {
        using var db = e.Factory.CreateDbContext();
        return db.AuditLog.AsNoTracking().OrderBy(x => x.Id).ToList().Where(a => a.Action == AuditTexts.BookingUnregisteredText || a.ActionText() == AuditTexts.BookingUnregisteredText).Select(a => a.Shown()).ToList();
    }

    [Fact]
    public async Task A_booked_appointment_of_yesterday_no_longer_blocks_and_becomes_unregistered()
    {
        using var e = new TestEnv();
        var yesterday = Add(e, Row(e, "ABCD", ReservationStatus.Booked, new DateTime(2026, 10, 4, 8, 0, 0, DateTimeKind.Utc)));

        var r = await e.BookFor("ABCD", e.Slot(2));

        Assert.True(r.Ok, r.Error);
        var old = Get(e, yesterday.Id);
        Assert.Equal(ReservationStatus.Unregistered, old.Status);
        Assert.Equal(e.Time.GetUtcNow().UtcDateTime, old.ModifiedUtc);
        var line = Assert.Single(Audit(e));
        Assert.Equal(AuditWho.System, line.Who);
        Assert.Contains(yesterday.Id.ToString(), line.Details);
        Assert.StartsWith(AuditTexts.AppointmentsOne, line.Details);
        Assert.DoesNotContain("Naam", line.Details);                                       // no names in the audit log
        // "Je afspraken" shows only the new appointment, as before.
        Assert.Equal(r.Reservation!.Id, Assert.Single(await e.Booking.GetMyReservationsAsync("ABCD")).Id);
    }

    [Fact]
    public async Task An_appointment_of_today_that_has_not_ended_still_blocks()
    {
        using var e = new TestEnv();
        var now = e.Time.GetUtcNow().UtcDateTime;
        var running = Add(e, Row(e, "ABCD", ReservationStatus.Booked, now.AddMinutes(-10)));   // ends in 15 minutes

        var hold = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(2).StartUtc);
        Assert.False(hold.Ok);
        Assert.Equal("AlreadyBooked", hold.Error);
        Assert.Equal(ReservationStatus.Booked, Get(e, running.Id).Status);
        Assert.Empty(Audit(e));

        // Once it has ended, the user can book again.
        e.Time.Now = e.Time.Now.AddMinutes(20);
        Assert.True((await e.BookFor("ABCD", e.Slot(2))).Ok);
        Assert.Equal(ReservationStatus.Unregistered, Get(e, running.Id).Status);
    }

    [Theory]
    [InlineData(ReservationStatus.Attended)]
    [InlineData(ReservationStatus.NoShow)]
    [InlineData(ReservationStatus.Unregistered)]
    public async Task Attended_noshow_and_unregistered_do_not_block_and_stay_as_they_are(ReservationStatus status)
    {
        using var e = new TestEnv();
        var past = Add(e, Row(e, "ABCD", status, new DateTime(2026, 9, 28, 8, 0, 0, DateTimeKind.Utc)));

        var r = await e.BookFor("ABCD", e.Slot(2));

        Assert.True(r.Ok, r.Error);
        Assert.Equal(status, Get(e, past.Id).Status);
        Assert.Empty(Audit(e));
    }

    [Fact]
    public async Task Two_simultaneous_bookings_with_an_ended_appointment_still_give_one_success()
    {
        using var e = new TestEnv();
        var yesterday = Add(e, Row(e, "ABCD", ReservationStatus.Booked, new DateTime(2026, 10, 4, 8, 0, 0, DateTimeKind.Utc)));

        var results = await Task.WhenAll(e.BookFor("ABCD", e.Slot(2)), e.BookFor("ABCD", e.Slot(4)));

        Assert.Single(results, r => r.Ok);
        Assert.Single(results, r => !r.Ok && r.Error is "AlreadyBooked" or "HoldNotFound");
        using var db = e.Factory.CreateDbContext();
        Assert.Single(db.Reservations.Where(r => r.Sam == "ABCD" && r.Status == ReservationStatus.Booked));
        Assert.Equal(ReservationStatus.Unregistered, db.Reservations.Single(r => r.Id == yesterday.Id).Status);
        Assert.Single(Audit(e));
    }

    [Fact]
    public async Task A_second_booking_after_the_first_gives_AlreadyBooked_as_before()
    {
        using var e = new TestEnv();
        Add(e, Row(e, "ABCD", ReservationStatus.Booked, new DateTime(2026, 10, 4, 8, 0, 0, DateTimeKind.Utc)));
        Assert.True((await e.BookFor("ABCD", e.Slot(2))).Ok);

        var second = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(4).StartUtc);

        Assert.Equal("AlreadyBooked", second.Error);
    }

    [Fact]
    public async Task Changing_works_as_before_after_an_ended_appointment()
    {
        using var e = new TestEnv();
        var yesterday = Add(e, Row(e, "ABCD", ReservationStatus.Booked, new DateTime(2026, 10, 4, 8, 0, 0, DateTimeKind.Utc)));
        var booked = await e.BookFor("ABCD", e.Slot(2));
        Assert.True(booked.Ok, booked.Error);

        var moved = await e.BookFor("ABCD", e.Slot(4), booked.Reservation!.Id);

        Assert.True(moved.Ok, moved.Error);
        using var db = e.Factory.CreateDbContext();
        var rows = db.Reservations.Where(r => r.Sam == "ABCD").ToList();
        Assert.Equal(ReservationStatus.Unregistered, rows.Single(r => r.Id == yesterday.Id).Status);
        Assert.Equal(ReservationStatus.Cancelled, rows.Single(r => r.Id == booked.Reservation.Id).Status);
        Assert.Equal(moved.Reservation!.Id, rows.Single(r => r.Status == ReservationStatus.Booked).Id);
        Assert.Single(Audit(e));                                                            // only at the first booking
    }

    [Fact]
    public async Task A_booking_that_fails_after_the_step_leaves_the_ended_appointment_booked()
    {
        using var e = new TestEnv();
        var yesterday = Add(e, Row(e, "ABCD", ReservationStatus.Booked, new DateTime(2026, 10, 4, 8, 0, 0, DateTimeKind.Utc)));
        var slot = e.Slot(2);
        var hold = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, slot.StartUtc);
        Assert.True(hold.Ok, hold.Error);
        // In the meantime the slot fills up (other people, outside the app's own check): the booking fails.
        for (var i = 0; i < e.Opt.Capacity; i++) Add(e, Row(e, "U" + i, ReservationStatus.Booked, slot.StartUtc));

        var r = await e.Booking.BookAsync(hold.HoldId, "ABCD", "Naam ABCD", "abcd@voorbeeld.nl", "Organisatie");

        Assert.Equal("SlotNotAvailable", r.Error);
        Assert.Equal(ReservationStatus.Booked, Get(e, yesterday.Id).Status);               // the transaction rolled back
        Assert.Empty(Audit(e));
    }

    [Fact]
    public void The_database_allows_other_statuses_next_to_one_booked_but_not_a_second_booked()
    {
        using var e = new TestEnv();
        var day = new DateTime(2026, 9, 28, 8, 0, 0, DateTimeKind.Utc);
        foreach (var s in new[] { ReservationStatus.Attended, ReservationStatus.Attended, ReservationStatus.NoShow, ReservationStatus.Unregistered, ReservationStatus.Cancelled })
            Add(e, Row(e, "ABCD", s, day));
        Add(e, Row(e, "ABCD", ReservationStatus.Booked, day.AddDays(14)));
        using var db = e.Factory.CreateDbContext();
        db.Reservations.Add(Row(e, "ABCD", ReservationStatus.Booked, day.AddDays(15)));
        var ex = Assert.Throws<DbUpdateException>(() => db.SaveChanges());
        Assert.True(AppDbContext.IsActivePerServiceViolation(ex));
    }

    [Fact]
    public void Every_status_has_its_own_dutch_text()
    {
        foreach (var s in Enum.GetValues<ReservationStatus>())
            Assert.NotEqual(s.ToString(), ReportTexts.Status(s));
        Assert.Equal("Niet geregistreerd", ReportTexts.Status(ReservationStatus.Unregistered));
        Assert.Equal("Geannuleerd", ReportTexts.Status(ReservationStatus.Cancelled));
    }
}

/// <summary>The migration ActiveReservationBookedOnly on an existing database: the data stays, and the index covers Booked only.</summary>
public class ActiveReservationBookedOnlyMigrationTests
{
    [Fact]
    public void An_existing_database_keeps_its_data_and_gets_the_index_on_booked_only()
    {
        using var t = new TempDatabase();
        using (var db = t.Context())
        {
            var all = db.Database.GetMigrations().ToList();
            var previous = all[all.IndexOf(all.Single(m => m.EndsWith("_ActiveReservationBookedOnly"))) - 1];
            db.GetService<IMigrator>().Migrate(previous);
            db.Database.ExecuteSqlRaw("INSERT INTO Services (Name, Subtitle, Icon, Description, Instructions, SlotMinutes, ChangeDeadlineHours, ReminderDays, Active, SortOrder, ShowWithoutAccess) " +
                "VALUES ('Laptop vervangen', '', 'laptop', '', '', 25, 24, 1, 1, 1, 0)");
            void Insert(string id, string sam, int status, string start) => db.Database.ExecuteSql(
                $"INSERT INTO Reservations (Id, Sam, Name, Email, Organization, ServiceId, StartUtc, EndUtc, Status, TokenHash, CreatedUtc, ModifiedUtc) VALUES ({id}, {sam}, 'Naam', '', '', 1, {start}, {start}, {status}, {"X" + id}, '2026-09-01 08:00:00', '2026-09-01 08:00:00')");
            Insert("11111111-1111-1111-1111-111111111111", "ABCD", 1, "2026-09-20 08:00:00");   // attended
            Insert("22222222-2222-2222-2222-222222222222", "ABCD", 3, "2026-09-21 08:00:00");   // cancelled
            Insert("33333333-3333-3333-3333-333333333333", "EFGH", 0, "2026-11-02 08:00:00");   // booked, future
            Insert("44444444-4444-4444-4444-444444444444", "IJKL", 0, "2026-09-22 08:00:00");   // booked, ended
        }
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, new DateTime(2026, 10, 29, 12, 0, 0));
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.NotNull(outcome.BackupPath);                                                // the usual copy before migrating
            Assert.Contains(outcome.Applied!, m => m.EndsWith("_ActiveReservationBookedOnly"));
            Assert.Equal(4, db.Reservations.Count());
            // The migration changes no statuses; an ended Booked appointment only changes at the next booking.
            Assert.Equal(ReservationStatus.Booked, db.Reservations.Single(r => r.Sam == "IJKL").Status);
            var sql = db.Database.SqlQueryRaw<string>("SELECT sql AS Value FROM sqlite_master WHERE name = 'UX_Reservations_ActivePerService'").Single();
            Assert.Contains("\"Status\" = 0", sql);
            // Who attended can now book the same service again.
            db.Database.ExecuteSqlRaw("INSERT INTO Reservations (Id, Sam, Name, Email, Organization, ServiceId, StartUtc, EndUtc, Status, TokenHash, CreatedUtc, ModifiedUtc) " +
                "VALUES ('55555555-5555-5555-5555-555555555555', 'ABCD', 'Naam', '', '', 1, '2026-11-03 08:00:00', '2026-11-03 08:25:00', 0, 'X5', '2026-10-29 08:00:00', '2026-10-29 08:00:00')");
            Assert.Equal(2, db.Reservations.Count(r => r.Sam == "ABCD" && r.Status != ReservationStatus.Cancelled));
        }
        SqliteConnection.ClearAllPools();
    }
}
