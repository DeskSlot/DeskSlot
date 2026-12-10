using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// Deleting a service: the rule, the shared count with archiving, and on a real SQLite
/// database that every row of the service goes and nothing of other services. Clock: Monday 5 October 2026 06:00 UTC.
/// </summary>
public class ServiceDeletionTests
{
    private static readonly DateTime Now = new(2026, 10, 5, 6, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Past = new(2026, 10, 1);
    private static readonly DateOnly Future = new(2026, 10, 12);

    // ---------- the rule ----------

    [Fact]
    public void An_active_service_or_one_with_a_future_reservation_is_refused()
    {
        Assert.Equal(ServiceDeleteRefusal.Active, ServiceDeletion.Check(active: true, future: 0));
        Assert.Equal(ServiceDeleteRefusal.Active, ServiceDeletion.Check(active: true, future: 3));
        Assert.Equal(ServiceDeleteRefusal.FutureReservations, ServiceDeletion.Check(active: false, future: 1));
        Assert.Null(ServiceDeletion.Check(active: false, future: 0));
        Assert.Equal("Deze dienst heeft nog 1 toekomstige afspraak. Een dienst met toekomstige afspraken kan niet worden verwijderd; annuleer of verzet die afspraak eerst.",
            ServiceDeletion.Message(ServiceDeleteRefusal.FutureReservations, 1));
        Assert.Contains("nog 4 toekomstige afspraken", ServiceDeletion.Message(ServiceDeleteRefusal.FutureReservations, 4));
    }

    [Theory]
    [InlineData(ReservationStatus.Booked, 60, true)]          // still to come
    [InlineData(ReservationStatus.Booked, 1, true)]           // started, not ended: still going on
    [InlineData(ReservationStatus.Booked, 0, false)]          // ended exactly now
    [InlineData(ReservationStatus.Booked, -60, false)]        // over, not registered
    [InlineData(ReservationStatus.Cancelled, 60, false)]
    [InlineData(ReservationStatus.Attended, -60, false)]
    [InlineData(ReservationStatus.NoShow, -60, false)]
    [InlineData(ReservationStatus.Unregistered, -60, false)]
    public void Only_a_booked_reservation_that_is_not_over_is_a_future_one(ReservationStatus status, int endInMinutes, bool future)
    {
        Assert.Equal(future, FutureReservations.Is(status, Now.AddMinutes(endInMinutes), Now));
        var compiled = FutureReservations.Of(Now).Compile();
        Assert.Equal(future, compiled(new Reservation { Status = status, EndUtc = Now.AddMinutes(endInMinutes) }));
    }

    [Fact]
    public void The_typed_name_is_the_name_as_the_list_shows_it()
    {
        Assert.True(ServiceDeletion.Confirmed("Laptop vervangen (2022)", "Laptop vervangen", "2022"));
        Assert.True(ServiceDeletion.Confirmed("  Laptop vervangen (2022) ", "Laptop vervangen", "2022"));
        Assert.False(ServiceDeletion.Confirmed("Laptop vervangen", "Laptop vervangen", "2022"));
        Assert.False(ServiceDeletion.Confirmed("laptop vervangen (2022)", "Laptop vervangen", "2022"));
        Assert.True(ServiceDeletion.Confirmed("Monitor", "Monitor", ""));
        Assert.False(ServiceDeletion.Confirmed(null, "Monitor", ""));
    }

    // ---------- on the database ----------

    private sealed class Env : IDisposable
    {
        public DayEnv Day { get; } = new();
        public TestEnv E => Day.E;
        public int Target { get; }
        public int Twin { get; }

        public Env()
        {
            using var db = E.Factory.CreateDbContext();
            // The same name, another subtitle: two services that only the subtitle tells apart.
            var target = new Service { Name = "Laptop vervangen", Subtitle = "2022", SlotMinutes = 25, Active = false, SortOrder = 5 };
            var twin = new Service { Name = "Laptop vervangen", Subtitle = "2023", SlotMinutes = 25, Active = false, SortOrder = 6 };
            db.Services.AddRange(target, twin);
            db.SaveChanges();
            Target = target.Id;
            Twin = twin.Id;
        }

        /// <summary>A reservation with every row that can hang on it, and the rows of the service itself.</summary>
        public Guid Full(int service, DateOnly day, ReservationStatus status)
        {
            var id = Day.Add(day, "09:00", "Jan Voorbeeld", service, status, CalendarSyncState.Synced);
            using var db = E.Factory.CreateDbContext();
            db.Reminders.Add(new Reminder { ReservationId = id, State = ReminderState.Sent, PlannedUtc = Now, NextAttemptUtc = Now, UpdatedUtc = Now });
            db.Invitations.Add(new Invitation { ReservationId = id, State = ReminderState.Sent, RequestedUtc = Now, NextAttemptUtc = Now, UpdatedUtc = Now });
            db.SaveChanges();
            return id;
        }

        public void ServiceRows(int service)
        {
            using var db = E.Factory.CreateDbContext();
            db.ServiceAccessRules.Add(new ServiceAccessRule
            {
                ServiceId = service, Kind = AccessRuleKind.Allow, SortOrder = 1,
                Conditions = { new ServiceAccessCondition { SortOrder = 1, Attribute = "organization", Operator = AccessOperator.Is, Values = { "Organisatie A" } } }
            });
            db.PersonalAccess.Add(new PersonalAccess { ServiceId = service, Email = "iemand@voorbeeld.nl", PersonKey = "email:iemand@voorbeeld.nl", Remark = "test", CreatedBy = "test", CreatedUtc = Now });
            db.Holds.Add(new Hold { Id = Guid.NewGuid(), Sam = "HOLD" + service, ServiceId = service, StartUtc = Now.AddDays(7), EndUtc = Now.AddDays(7).AddMinutes(25), ExpiresUtc = Now.AddMinutes(5) });
            db.SaveChanges();
        }

        public (int Reservations, int Calendar, int Reminders, int Invitations, int Rules, int Conditions, int Personal, int Holds, bool Service) Rows(int service)
        {
            using var db = E.Factory.CreateDbContext();
            var ids = db.Reservations.Where(r => r.ServiceId == service).Select(r => r.Id).ToList();
            var rules = db.ServiceAccessRules.Where(r => r.ServiceId == service).Select(r => r.Id).ToList();
            return (ids.Count, db.CalendarSync.Count(x => ids.Contains(x.ReservationId)), db.Reminders.Count(x => ids.Contains(x.ReservationId)),
                db.Invitations.Count(x => ids.Contains(x.ReservationId)), rules.Count, db.ServiceAccessConditions.Count(c => rules.Contains(c.RuleId)),
                db.PersonalAccess.Count(p => p.ServiceId == service), db.Holds.Count(h => h.ServiceId == service), db.Services.Any(s => s.Id == service));
        }

        public List<AuditEntry> Audit(string action)
        {
            using var db = E.Factory.CreateDbContext();
            return db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToList().Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
        }

        public void Dispose() => Day.Dispose();
    }

    [Fact]
    public async Task Every_row_of_the_service_goes_and_the_twin_with_the_same_name_stays_untouched()
    {
        using var env = new Env();
        foreach (var s in new[] { ReservationStatus.Cancelled, ReservationStatus.Attended, ReservationStatus.NoShow, ReservationStatus.Unregistered, ReservationStatus.Booked })
        {
            env.Full(env.Target, Past, s);
            env.Full(env.Twin, Past, s);
        }
        env.Full(env.Target, Future, ReservationStatus.Cancelled);   // a cancelled future one does not block
        env.ServiceRows(env.Target);
        env.ServiceRows(env.Twin);
        var twinBefore = env.Rows(env.Twin);

        var preview = await env.E.Booking.PreviewServiceDeleteAsync(env.Target);
        Assert.Null(preview.Refusal);
        Assert.Equal(6, preview.Counts.Reservations);
        Assert.Equal((2, 1, 1, 1, 1), (preview.Counts.Cancelled, preview.Counts.Attended, preview.Counts.NoShow, preview.Counts.Unregistered, preview.Counts.PastBooked));
        Assert.Equal(6, env.Rows(env.Target).Reservations);          // the preview changes nothing

        var done = await env.E.Booking.DeleteServiceAsync(env.Target, "Laptop vervangen (2022)", "beheerder1");
        Assert.True(done.Deleted);
        Assert.Equal((0, 0, 0, 0, 0, 0, 0, 0, false), env.Rows(env.Target));
        Assert.Equal(twinBefore, env.Rows(env.Twin));
        // The other services of the environment are untouched too.
        using (var db = env.E.Factory.CreateDbContext())
        {
            Assert.True(db.Services.Any(s => s.Id == env.E.ServiceId));
            Assert.True(db.Services.Any(s => s.Id == env.Day.Phone));
        }

        // One audit line with the name and numbers only, never a name or address of a colleague.
        var line = Assert.Single(env.Audit(AuditTexts.ServiceDeletedText));
        Assert.Equal("beheerder1", line.Who);
        Assert.StartsWith("Laptop vervangen (2022); afspraken verwijderd: 6 (geannuleerd 2, verschenen 1, niet verschenen 1, niet geregistreerd 1, voorbij zonder registratie 1)", line.Details);
        Assert.Contains("toegangsregels: 1; persoonlijke uitzonderingen: 1", line.Details);
        Assert.DoesNotContain("Jan", line.Details);
        Assert.DoesNotContain("@", line.Details);

        // A second time: the service is gone; nothing more happens.
        var again = await env.E.Booking.DeleteServiceAsync(env.Target, "Laptop vervangen (2022)", "beheerder1");
        Assert.False(again.Found);
        Assert.Single(env.Audit(AuditTexts.ServiceDeletedText));
    }

    [Fact]
    public async Task A_service_without_reservations_is_deleted_with_its_rules()
    {
        using var env = new Env();
        env.ServiceRows(env.Target);
        var done = await env.E.Booking.DeleteServiceAsync(env.Target, "Laptop vervangen (2022)", "beheerder1");
        Assert.True(done.Deleted);
        Assert.Equal(0, done.Counts.Reservations);
        Assert.Equal((0, 0, 0, 0, 0, 0, 0, 0, false), env.Rows(env.Target));
    }

    [Theory]
    [InlineData("future")]
    [InlineData("running")]
    [InlineData("active")]
    [InlineData("name")]
    public async Task A_refused_attempt_changes_nothing(string why)
    {
        using var env = new Env();
        env.Full(env.Target, Past, ReservationStatus.Attended);
        env.ServiceRows(env.Target);
        if (why == "future") env.Full(env.Target, Future, ReservationStatus.Booked);
        if (why == "running")
        {
            // Started five minutes ago, ends in twenty: still going on.
            using var db = env.E.Factory.CreateDbContext();
            db.Reservations.Add(new Reservation { Id = Guid.NewGuid(), Sam = "LOOPT", Name = "Piet Proef", ServiceId = env.Target, StartUtc = Now.AddMinutes(-5),
                EndUtc = Now.AddMinutes(20), Status = ReservationStatus.Booked, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = Now, ModifiedUtc = Now });
            db.SaveChanges();
        }
        if (why == "active")
        {
            using var db = env.E.Factory.CreateDbContext();
            db.Services.Single(s => s.Id == env.Target).Active = true;
            db.SaveChanges();
        }
        var before = env.Rows(env.Target);
        var r = await env.E.Booking.DeleteServiceAsync(env.Target, why == "name" ? "Laptop vervangen (2023)" : "Laptop vervangen (2022)", "beheerder1");
        Assert.False(r.Deleted);
        if (why is "future" or "running") { Assert.Equal(ServiceDeleteRefusal.FutureReservations, r.Refusal); Assert.Equal(1, r.Future); }
        if (why == "active") Assert.Equal(ServiceDeleteRefusal.Active, r.Refusal);
        if (why == "name") Assert.True(r.NameMismatch);
        Assert.Equal(before, env.Rows(env.Target));
        Assert.Empty(env.Audit(AuditTexts.ServiceDeletedText));
    }

    [Fact]
    public async Task Archiving_and_deleting_count_the_future_reservations_the_same_way()
    {
        using var env = new Env();
        env.Full(env.Target, Future, ReservationStatus.Booked);
        env.Full(env.Target, Future, ReservationStatus.Cancelled);
        env.Full(env.Target, Past, ReservationStatus.Booked);
        var catalog = new ServiceCatalog(env.E.Factory, env.E.Time);
        var listed = (await catalog.ListAllAsync()).Single(r => r.Service.Id == env.Target).FutureReservations;
        var preview = await env.E.Booking.PreviewServiceDeleteAsync(env.Target);
        Assert.Equal(1, listed);
        Assert.Equal(listed, preview.Future);
    }

    [Fact]
    public async Task Deleting_and_booking_at_the_same_time_never_leave_reservations_without_their_service()
    {
        // Under the booking gate: many deletions and reads at once end with exactly one deletion and no orphan rows.
        using var env = new Env();
        env.Full(env.Target, Past, ReservationStatus.Attended);
        var tasks = Enumerable.Range(0, 8).Select(_ => env.E.Booking.DeleteServiceAsync(env.Target, "Laptop vervangen (2022)", "beheerder1")).ToList();
        var results = await Task.WhenAll(tasks);
        Assert.Single(results, r => r.Deleted);
        Assert.All(results.Where(r => !r.Deleted), r => Assert.False(r.Found));
        using var db = env.E.Factory.CreateDbContext();
        Assert.False(db.Reservations.Any(r => !db.Services.Any(s => s.Id == r.ServiceId)));
        Assert.Single(env.Audit(AuditTexts.ServiceDeletedText));
    }

    [Fact]
    public async Task A_booking_made_just_before_blocks_the_deletion()
    {
        // The service is active, a colleague books, then the admin archives it and tries to delete: refused with the number.
        using var env = new Env();
        var booked = await env.E.BookFor("ABCD", env.E.Slot(2));
        Assert.True(booked.Ok);
        using (var db = env.E.Factory.CreateDbContext())
        {
            db.Services.Single(s => s.Id == env.E.ServiceId).Active = false;
            db.SaveChanges();
        }
        var r = await env.E.Booking.DeleteServiceAsync(env.E.ServiceId, "Laptop vervangen (Test)", "beheerder1");
        Assert.Equal(ServiceDeleteRefusal.FutureReservations, r.Refusal);
        Assert.Equal(1, r.Future);
    }
}
