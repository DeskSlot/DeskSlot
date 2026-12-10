using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// Simulates another process (another app instance or a command) that books the same service for the same user
/// between our check and our transaction: just before the transaction starts it inserts an active row via its own
/// connection. (Once the transaction has started, SQLite holds the write lock and another process has to wait.)
/// </summary>
internal sealed class ConcurrentBookingInterceptor : DbTransactionInterceptor
{
    public bool Armed;
    public string Sam = "";
    public int ServiceId;
    public string DbPath = "";

    public override async ValueTask<InterceptionResult<System.Data.Common.DbTransaction>> TransactionStartingAsync(System.Data.Common.DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<System.Data.Common.DbTransaction> result, CancellationToken cancellationToken = default)
    {
        if (Armed)
        {
            Armed = false;
            await using var c = new SqliteConnection($"Data Source={DbPath};Pooling=False");
            await c.OpenAsync(cancellationToken);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Reservations (Id, Sam, Name, Email, Organization, ServiceId, StartUtc, EndUtc, Status, TokenHash, CreatedUtc, ModifiedUtc)
                VALUES ($id, $sam, 'Ander proces', '', '', $svc, '2026-10-13 07:00:00', '2026-10-13 07:25:00', 0, $token, '2026-10-05 06:00:00', '2026-10-05 06:00:00')
                """;
            cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("$sam", Sam);
            cmd.Parameters.AddWithValue("$svc", ServiceId);
            cmd.Parameters.AddWithValue("$token", Guid.NewGuid().ToString("N"));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        return result;
    }
}

public class ActiveReservationIndexTests
{
    private static Reservation Row(int serviceId, ReservationStatus status) => new()
    {
        Id = Guid.NewGuid(), Sam = "ABCD", Name = "Test", Email = "", Organization = "", ServiceId = serviceId,
        StartUtc = new DateTime(2026, 10, 12, 7, 0, 0, DateTimeKind.Utc), EndUtc = new DateTime(2026, 10, 12, 7, 25, 0, DateTimeKind.Utc),
        Status = status, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = DateTime.UtcNow, ModifiedUtc = DateTime.UtcNow
    };

    [Fact]
    public async Task Two_simultaneous_bookings_for_the_same_user_and_service_give_one_success_and_one_clear_error()
    {
        using var e = new TestEnv();
        var results = await Task.WhenAll(e.BookFor("ABCD", e.Slot(2)), e.BookFor("ABCD", e.Slot(4)));
        Assert.Single(results, r => r.Ok);
        // Which clear error depends on the order of the threads: when the first booking is done before the second
        // hold, the second gets AlreadyBooked; when both holds come first, the second hold replaces the first (one
        // hold per user), so that booking gets HoldNotFound. Both orders are also pinned without threads: the first in
        // BookingServiceTests.Same_user_cannot_book_the_same_service_twice, the second below.
        Assert.Single(results, r => !r.Ok && r.Error is "AlreadyBooked" or "HoldNotFound");
        using var db = e.Factory.CreateDbContext();
        Assert.Single(db.Reservations.Where(r => r.Sam == "ABCD" && r.Status == ReservationStatus.Booked));
    }

    [Fact]
    public async Task A_second_hold_before_the_first_booking_replaces_it_so_only_the_second_can_book()
    {
        using var e = new TestEnv();
        var first = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(2).StartUtc);
        var second = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(4).StartUtc);
        Assert.True(first.Ok && second.Ok);

        var bookFirst = await e.Booking.BookAsync(first.HoldId, "ABCD", "Naam ABCD", "abcd@voorbeeld.nl", "Organisatie");
        var bookSecond = await e.Booking.BookAsync(second.HoldId, "ABCD", "Naam ABCD", "abcd@voorbeeld.nl", "Organisatie");

        Assert.False(bookFirst.Ok);
        Assert.Equal("HoldNotFound", bookFirst.Error);
        Assert.True(bookSecond.Ok, bookSecond.Error);
        using var db = e.Factory.CreateDbContext();
        Assert.Single(db.Reservations.Where(r => r.Sam == "ABCD"));
    }

    [Fact]
    public async Task A_booking_by_another_process_between_check_and_save_gives_AlreadyBooked_not_an_error_page()
    {
        var spy = new ConcurrentBookingInterceptor { Sam = "ABCD" };
        using var e = new TestEnv(spy);
        spy.ServiceId = e.ServiceId;
        spy.DbPath = e.DbPath;
        spy.Armed = true;

        var result = await e.BookFor("ABCD", e.Slot(2));

        Assert.False(result.Ok);
        Assert.Equal("AlreadyBooked", result.Error);
        using var db = e.Factory.CreateDbContext();
        Assert.Single(db.Reservations.Where(r => r.Sam == "ABCD"));   // only the other process's row; ours was rolled back
    }

    [Fact]
    public async Task Changing_a_booking_works_with_the_index_and_leaves_one_active_row()
    {
        using var e = new TestEnv();
        var original = await e.BookFor("ABCD", e.Slot(2));
        var moved = await e.BookFor("ABCD", e.Slot(4), original.Reservation!.Id);
        Assert.True(moved.Ok, moved.Error);

        using var db = e.Factory.CreateDbContext();
        var rows = db.Reservations.Where(r => r.Sam == "ABCD").ToList();
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, r => r.Status == ReservationStatus.Booked);
        Assert.Single(rows, r => r.Status == ReservationStatus.Cancelled);
    }

    [Fact]
    public void Cancelled_NoShow_and_Attended_rows_may_exist_next_to_a_booked_one_but_not_a_second_booked()
    {
        using var e = new TestEnv();
        using (var db = e.Factory.CreateDbContext())
        {
            db.Reservations.AddRange(Row(e.ServiceId, ReservationStatus.Cancelled), Row(e.ServiceId, ReservationStatus.Cancelled),
                Row(e.ServiceId, ReservationStatus.NoShow), Row(e.ServiceId, ReservationStatus.Booked));
            db.SaveChanges();
        }
        using (var db = e.Factory.CreateDbContext())
        {
            // Attended no longer counts as active (was: Booked and Attended); a second Booked row still fails.
            db.Reservations.Add(Row(e.ServiceId, ReservationStatus.Attended));
            db.SaveChanges();
            db.Reservations.Add(Row(e.ServiceId, ReservationStatus.Booked));
            var ex = Assert.Throws<DbUpdateException>(() => db.SaveChanges());
            Assert.True(AppDbContext.IsActivePerServiceViolation(ex));
        }
    }
}
