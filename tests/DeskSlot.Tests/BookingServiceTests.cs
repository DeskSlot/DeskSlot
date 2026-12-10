using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

internal sealed class FixedTime : TimeProvider
{
    public DateTimeOffset Now { get; set; }
    public FixedTime(DateTimeOffset now) => Now = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class TestFactory : IDbContextFactory<AppDbContext>
{
    private readonly DbContextOptions<AppDbContext> _options;
    public TestFactory(string connectionString, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).AddInterceptors(interceptors).Options;
    public AppDbContext CreateDbContext() => new(_options);
}

/// <summary>A fresh SQLite database per test; "now" = Monday 5 October 2026, test day 12 October.</summary>
internal sealed class TestEnv : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"deskslot-test-{Guid.NewGuid():N}.db");
    public SchedulingOptions Opt = SchedulingOptions.Standard();
    public FixedTime Time = new(new DateTimeOffset(2026, 10, 5, 6, 0, 0, TimeSpan.Zero));
    public BookingService Booking;
    public TestFactory Factory;
    public TimeZoneInfo Tz;
    public int ServiceId;
    public Service Svc = new() { SlotMinutes = 25, ChangeDeadlineHours = 24 };
    public DateOnly Day = new(2026, 10, 12);

    public string DbPath => _path;

    public TestEnv(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        Tz = TimeZoneHelper.Find(Opt.TimeZoneId);
        Factory = new TestFactory($"Data Source={_path}", interceptors);
        using (var db = Factory.CreateDbContext())
        {
            DatabaseMigrator.Migrate(db, DateTime.Now);
            var s = new Service { Name = "Laptop vervangen", Subtitle = "Test", SlotMinutes = 25, ChangeDeadlineHours = 24, Active = true };
            db.Services.Add(s);
            db.SaveChanges();
            ServiceId = s.Id;
        }
        Booking = new BookingService(Factory, new StaticSchedulingOptions(Opt), Time);
    }

    public void AddOverride(CapacityOverride o)
    {
        using var db = Factory.CreateDbContext();
        db.CapacityOverrides.Add(o);
        db.SaveChanges();
    }

    public TimeSlot Slot(int index) => SlotGenerator.Generate(Day, Svc, Opt, Tz)[index];

    public async Task<BookResult> BookFor(string sam, TimeSlot slot, Guid? replace = null)
    {
        var h = await Booking.CreateHoldAsync(sam, ServiceId, slot.StartUtc, replace);
        if (!h.Ok) return new BookResult(false, h.Error);
        return await Booking.BookAsync(h.HoldId, sam, "Naam " + sam, sam.ToLowerInvariant() + "@voorbeeld.nl", "Organisatie");
    }

    public async Task<bool> IsAvailable(TimeSlot slot) =>
        (await Booking.GetAvailableSlotsAsync(ServiceId, Day, "ZZZZ")).Any(s => s.StartUtc == slot.StartUtc);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { /* temporary file, never mind */ }
    }
}

public class BookingServiceTests
{
    [Fact]
    public async Task Hold_and_book_succeeds_and_returns_a_token()
    {
        using var e = new TestEnv();
        var r = await e.BookFor("ABCD", e.Slot(2));
        Assert.True(r.Ok, r.Error);
        Assert.False(string.IsNullOrEmpty(r.Token));
        Assert.Equal(e.Slot(2).StartUtc, r.Reservation!.StartUtc);
        Assert.True(await e.IsAvailable(e.Slot(2)));   // 1 of 5 places taken
    }

    [Fact]
    public async Task Only_five_of_fifty_parallel_bookings_succeed()
    {
        using var e = new TestEnv();
        var slot = e.Slot(2);
        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(i => e.BookFor($"U{i:00}", slot)));
        Assert.Equal(5, results.Count(r => r.Ok));
        Assert.False(await e.IsAvailable(slot));
    }

    [Fact]
    public async Task Same_user_cannot_book_the_same_service_twice()
    {
        using var e = new TestEnv();
        Assert.True((await e.BookFor("ABCD", e.Slot(2))).Ok);
        var second = await e.BookFor("ABCD", e.Slot(5));
        Assert.False(second.Ok);
        Assert.Equal("AlreadyBooked", second.Error);
    }

    [Fact]
    public async Task Expired_hold_cannot_be_booked()
    {
        using var e = new TestEnv();
        var h = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(2).StartUtc);
        Assert.True(h.Ok);
        e.Time.Now = e.Time.Now.AddMinutes(11);
        var r = await e.Booking.BookAsync(h.HoldId, "ABCD", "Naam", "a@b.nl", "Org");
        Assert.False(r.Ok);
        Assert.Equal("HoldExpired", r.Error);
    }

    [Fact]
    public async Task A_hold_blocks_a_place_until_it_expires()
    {
        using var e = new TestEnv();
        var slot = e.Slot(2);
        for (var i = 0; i < 5; i++) Assert.True((await e.Booking.CreateHoldAsync($"H{i:00}", e.ServiceId, slot.StartUtc)).Ok);
        Assert.False(await e.IsAvailable(slot));
        e.Time.Now = e.Time.Now.AddMinutes(11);
        Assert.True(await e.IsAvailable(slot));
    }

    [Fact]
    public async Task Reschedule_frees_the_old_slot()
    {
        using var e = new TestEnv();
        var first = e.Slot(2);
        var original = await e.BookFor("U00", first);
        for (var i = 1; i < 5; i++) Assert.True((await e.BookFor($"U{i:00}", first)).Ok);
        Assert.False(await e.IsAvailable(first));

        var moved = await e.BookFor("U00", e.Slot(4), original.Reservation!.Id);
        Assert.True(moved.Ok, moved.Error);
        Assert.True(await e.IsAvailable(first));   // 4 of 5 places taken
        Assert.Single(await e.Booking.GetMyReservationsAsync("U00"));
    }

    [Fact]
    public async Task Cancel_is_only_possible_before_the_change_window()
    {
        using var e = new TestEnv();
        var slot = e.Slot(2);
        var r = await e.BookFor("ABCD", slot);

        e.Time.Now = new DateTimeOffset(DateTime.SpecifyKind(slot.StartUtc.AddHours(-23), DateTimeKind.Utc));
        Assert.Equal("TooLateToChange", (await e.Booking.CancelAsync(r.Reservation!.Id, "ABCD")).Error);

        e.Time.Now = new DateTimeOffset(DateTime.SpecifyKind(slot.StartUtc.AddHours(-25), DateTimeKind.Utc));
        Assert.True((await e.Booking.CancelAsync(r.Reservation.Id, "ABCD")).Ok);
        Assert.Empty(await e.Booking.GetMyReservationsAsync("ABCD"));
    }

    [Fact]
    public async Task Only_the_owner_can_cancel()
    {
        using var e = new TestEnv();
        var r = await e.BookFor("ABCD", e.Slot(2));
        var other = await e.Booking.CancelAsync(r.Reservation!.Id, "WXYZ");
        Assert.False(other.Ok);
        Assert.Equal("NotYourReservation", other.Error);
    }

    [Fact]
    public async Task Days_outside_the_window_and_weekends_are_unavailable()
    {
        using var e = new TestEnv();
        var days = await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10);
        Assert.DoesNotContain(new DateOnly(2026, 10, 5), days);   // today
        Assert.DoesNotContain(new DateOnly(2026, 10, 10), days);   // Saturday
        Assert.Contains(new DateOnly(2026, 10, 12), days);
    }
}
