using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Reports;
using DeskSlot.Data.Retention;

namespace DeskSlot.Tests;

/// <summary>Collects every log line of the clean-up task.</summary>
internal sealed class RetentionLog : ILogger<RetentionService>
{
    public List<(LogLevel Level, string Message, Exception? Error)> Lines { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Lines) Lines.Add((logLevel, formatter(state, exception), exception));
    }
}

/// <summary>Makes a statement fail, like a database problem halfway a run.</summary>
internal sealed class FailOn(string sqlStart) : DbCommandInterceptor
{
    public bool Active { get; set; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Active && command.CommandText.TrimStart().StartsWith(sqlStart, StringComparison.Ordinal))
            throw new InvalidOperationException("SQLite Error 5: 'database is locked' (proef)");
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>A fresh database (TestEnv: now = Monday 5 October 2026 06:00 UTC) with the clean-up task around it.</summary>
internal sealed class RetentionEnv : IDisposable
{
    public TestEnv E { get; }
    public MaintenanceGate Gate { get; } = new();
    public RetentionSignal Signal { get; } = new();
    public RetentionSettings Settings { get; }
    public RetentionService Service { get; }
    public RetentionLog Log { get; } = new();
    public DateTime Now => E.Time.Now.UtcDateTime;
    /// <summary>12 months back: everything that ended before this goes (strictly before).</summary>
    public DateTime Cutoff => Now.AddMonths(-12);

    public RetentionEnv(params IInterceptor[] interceptors)
    {
        E = new TestEnv(interceptors);
        Settings = new RetentionSettings(E.Factory, Signal, E.Time);
        Service = new RetentionService(E.Factory, Settings, Gate, E.Time, new StaticSchedulingOptions(E.Opt), Log);
    }

    public AppDbContext Db() => E.Factory.CreateDbContext();

    public async Task SetAsync(int months = 12, int auditMonths = 12, bool enabled = false, string time = "02:30")
    {
        var r = await Settings.SaveAsync(new RetentionOptions { Enabled = enabled, Time = time, Months = months, AuditMonths = auditMonths }, "beheerder1");
        Assert.True(r.Ok, string.Join(" ", r.Errors));
    }

    public Reservation AddReservation(string sam, DateTime endUtc, ReservationStatus status = ReservationStatus.Booked, int? serviceId = null)
    {
        using var db = Db();
        var r = new Reservation
        {
            Id = Guid.NewGuid(), Sam = sam, Name = "Naam " + sam, Email = sam.ToLowerInvariant() + "@voorbeeld.nl", Organization = "Organisatie A",
            ServiceId = serviceId ?? E.ServiceId, StartUtc = endUtc.AddMinutes(-25), EndUtc = endUtc, Status = status,
            TokenHash = Convert.ToHexString(Guid.NewGuid().ToByteArray()) + Convert.ToHexString(Guid.NewGuid().ToByteArray()),
            CreatedUtc = endUtc.AddDays(-10), ModifiedUtc = endUtc.AddDays(-10)
        };
        db.Reservations.Add(r);
        db.SaveChanges();
        return r;
    }

    public void AddSync(Guid reservationId, CalendarSyncState state)
    {
        using var db = Db();
        db.CalendarSync.Add(new CalendarSync { ReservationId = reservationId, State = state, NextAttemptUtc = Now, UpdatedUtc = Now, AttendeeEmail = "a@voorbeeld.nl" });
        db.SaveChanges();
    }

    public void AddHold(string sam, DateTime expiresUtc)
    {
        using var db = Db();
        db.Holds.Add(new Hold { Id = Guid.NewGuid(), Sam = sam, ServiceId = E.ServiceId, StartUtc = Now.AddDays(7), EndUtc = Now.AddDays(7).AddMinutes(25), ExpiresUtc = expiresUtc });
        db.SaveChanges();
    }

    public void AddPerson(string sam, DateTime? checkedUtc = null)
    {
        using var db = Db();
        db.People.Add(new Person { Sam = sam, Email = sam.ToLowerInvariant() + "@voorbeeld.nl", CheckedUtc = checkedUtc });
        db.SaveChanges();
    }

    public AppUser AddUser(DateTime lastLoginUtc, string role = Roles.User, bool blocked = false, DateTime? firstLoginUtc = null, string key = "")
    {
        using var db = Db();
        var u = new AppUser
        {
            Id = Guid.NewGuid().ToString("D"), DisplayName = "Collega", Email = "collega@voorbeeld.nl", Organization = "Organisatie A",
            Role = role, Blocked = blocked, FirstLoginUtc = firstLoginUtc ?? lastLoginUtc.AddDays(-30), LastLoginUtc = lastLoginUtc
        };
        db.Users.Add(u);
        db.UserIdentities.Add(new UserIdentity { UserId = u.Id, Provider = "https://idp.voorbeeld.nl/adfs", Value = key.Length > 0 ? key : "sleutel-" + u.Id, CreatedUtc = u.FirstLoginUtc });
        db.SaveChanges();
        return u;
    }

    public void AddPersonalAccess(string personKey, string? userId)
    {
        using var db = Db();
        db.PersonalAccess.Add(new PersonalAccess
        {
            ServiceId = E.ServiceId, UserId = userId, PersonKey = personKey, Kind = PersonalAccessKind.Allow, Remark = "proef",
            CreatedBy = "beheerder1", CreatedUtc = Now.AddYears(-3)
        });
        db.SaveChanges();
    }

    public void AddAudit(DateTime whenUtc, string action = "oude regel")
    {
        using var db = Db();
        db.AuditLog.Add(new AuditEntry { WhenUtc = whenUtc, Who = "beheerder1", Action = action, Details = "proef" });
        db.SaveChanges();
    }

    public async Task<List<AuditEntry>> AuditAsync(string action)
    {
        using var db = Db();
        return (await db.AuditLog.AsNoTracking().OrderBy(x => x.Id).ToListAsync()).Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }

    public void Dispose() => E.Dispose();
}

public class RetentionRulesTests
{
    [Fact]
    public void The_task_is_off_by_default_at_02_30_with_12_months_for_both()
    {
        var o = new RetentionOptions();
        Assert.False(o.Enabled);
        Assert.Equal("02:30", o.Time);
        Assert.Equal(12, o.Months);
        Assert.Equal(12, o.AuditMonths);
        Assert.Empty(RetentionRules.Validate(o));
    }

    [Theory]
    [InlineData(3, 60, 0)]
    [InlineData(60, 3, 0)]
    [InlineData(2, 12, 1)]
    [InlineData(12, 61, 1)]
    [InlineData(0, 100, 2)]
    public void The_periods_lie_between_3_and_60_months(int months, int auditMonths, int errors)
    {
        var e = RetentionRules.Validate(new RetentionOptions { Months = months, AuditMonths = auditMonths });
        Assert.Equal(errors, e.Count);
        Assert.All(e, m => Assert.Contains("tussen 3 en 60 maanden", m));
    }

    [Theory]
    [InlineData("24:00")]
    [InlineData("2:30")]
    [InlineData("")]
    public void An_invalid_time_is_refused_with_a_dutch_message(string time) =>
        Assert.Equal([RetentionTexts.InvalidTime], RetentionRules.Validate(new RetentionOptions { Time = time }));

    [Fact]
    public void A_catch_up_counts_only_planned_moments_after_the_last_run_or_switching_on()
    {
        var zone = TimeZoneHelper.Find("Europe/Amsterdam");
        var time = new TimeOnly(2, 30);
        var now = new DateTime(2026, 10, 30, 9, 0, 0, DateTimeKind.Utc);   // 10:00 in Amsterdam
        Assert.False(RetentionRules.CatchUpNeeded(null, null, now, time, zone));                              // never switched on
        Assert.False(RetentionRules.CatchUpNeeded(null, now.AddHours(-1), now, time, zone));                 // on since 09:00: next is tomorrow
        Assert.True(RetentionRules.CatchUpNeeded(null, now.AddDays(-1), now, time, zone));                   // on since yesterday: 02:30 missed
        Assert.False(RetentionRules.CatchUpNeeded(now.AddHours(-7), now.AddDays(-3), now, time, zone));      // ran at 02:00 UTC today
        Assert.True(RetentionRules.CatchUpNeeded(now.AddDays(-1).AddHours(-7), now.AddDays(-3), now, time, zone));   // last run yesterday
    }
}

public class RetentionServiceTests
{
    [Fact]
    public async Task Settings_are_off_by_default_validated_and_saved_with_an_audit_line()
    {
        using var e = new RetentionEnv();
        var o = await e.Settings.GetAsync();
        Assert.False(o.Enabled);
        Assert.Equal("02:30", o.Time);

        var bad = await e.Settings.SaveAsync(new RetentionOptions { Enabled = true, Time = "25:00", Months = 2, AuditMonths = 61 }, "beheerder1");
        Assert.False(bad.Ok);
        Assert.Equal(3, bad.Errors.Count);
        Assert.False((await e.Settings.GetAsync()).Enabled);
        Assert.Empty(await e.AuditAsync(AuditTexts.RetentionSettingsText));

        await e.SetAsync(months: 6, auditMonths: 24, enabled: true, time: "03:00");
        var line = Assert.Single(await e.AuditAsync(AuditTexts.RetentionSettingsText));
        Assert.Equal("automatisch opruimen: uit → aan; tijdstip: 02:30 → 03:00; bewaartermijn afspraken en gebruikers: 12 → 6 maanden; bewaartermijn auditlog: 12 → 24 maanden", line.Details);
        Assert.Equal(e.Now, (await e.Settings.GetStatusAsync()).AnchorUtc);   // switched on: a catch-up only counts from now
    }

    [Fact]
    public async Task A_reservation_that_ended_just_before_the_period_is_made_anonymous_and_one_just_within_stays()
    {
        using var e = new RetentionEnv();
        var outside = e.AddReservation("ABCD", e.Cutoff.AddSeconds(-1), ReservationStatus.Attended);
        var within = e.AddReservation("EFGH", e.Cutoff, ReservationStatus.Attended);

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal(RetentionRunStatus.Ok, r.Status);
        Assert.Equal(1, r.Counts.Reservations);
        using var db = e.Db();
        var a = await db.Reservations.AsNoTracking().SingleAsync(x => x.Id == outside.Id);
        Assert.Equal(("", "", "", ""), (a.Sam, a.Name, a.Email, a.Organization));
        Assert.NotEqual(outside.TokenHash, a.TokenHash);
        Assert.Matches("^[0-9A-F]{64}$", a.TokenHash);
        // What the counts need stays: service, date, time and status.
        Assert.Equal((outside.ServiceId, outside.StartUtc, outside.EndUtc, ReservationStatus.Attended), (a.ServiceId, a.StartUtc, a.EndUtc, a.Status));
        var w = await db.Reservations.AsNoTracking().SingleAsync(x => x.Id == within.Id);
        Assert.Equal(("EFGH", "Naam EFGH", within.TokenHash), (w.Sam, w.Name, w.TokenHash));
    }

    [Theory]
    [InlineData(ReservationStatus.Attended)]
    [InlineData(ReservationStatus.NoShow)]
    [InlineData(ReservationStatus.Cancelled)]
    [InlineData(ReservationStatus.Unregistered)]
    public async Task Every_status_is_made_anonymous_and_keeps_its_status(ReservationStatus status)
    {
        using var e = new RetentionEnv();
        var old = e.AddReservation("ABCD", e.Cutoff.AddDays(-3), status);
        var r = await e.Service.RunAsync("beheerder1");
        Assert.Equal(1, r.Counts.Reservations);
        Assert.Equal(0, r.Counts.MarkedUnregistered);
        using var db = e.Db();
        var a = await db.Reservations.AsNoTracking().SingleAsync(x => x.Id == old.Id);
        Assert.Equal(status, a.Status);
        Assert.Equal("", a.Sam);
    }

    [Fact]
    public async Task An_old_booked_appointment_first_becomes_unregistered_and_the_unique_indexes_stay_whole()
    {
        using var e = new RetentionEnv();
        // Old Booked appointments of two users for the same service: with an empty key they would collide in the
        // unique index (Sam, ServiceId) for Booked, if they stayed Booked.
        var a = e.AddReservation("ABCD", e.Cutoff.AddDays(-40));
        var b = e.AddReservation("EFGH", e.Cutoff.AddDays(-20));

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal(RetentionRunStatus.Ok, r.Status);
        Assert.Equal((2, 2), (r.Counts.Reservations, r.Counts.MarkedUnregistered));
        using (var db = e.Db())
        {
            var rows = await db.Reservations.AsNoTracking().Where(x => x.Id == a.Id || x.Id == b.Id).ToListAsync();
            Assert.All(rows, x => Assert.Equal((ReservationStatus.Unregistered, ""), (x.Status, x.Sam)));
            Assert.Equal(2, rows.Select(x => x.TokenHash).Distinct().Count());
            using var check = db.Database.GetDbConnection().CreateCommand();
            await db.Database.OpenConnectionAsync();
            check.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", await check.ExecuteScalarAsync());
        }
        // The indexes still work: the same user books again, and a second Booked row of one user is still refused.
        Assert.True((await e.E.BookFor("ABCD", e.E.Slot(2))).Ok);
        Assert.Equal("AlreadyBooked", (await e.E.BookFor("ABCD", e.E.Slot(4))).Error);
        using var db2 = e.Db();
        db2.Reservations.Add(new Reservation { Id = Guid.NewGuid(), Sam = "ABCD", ServiceId = e.E.ServiceId, StartUtc = e.Now.AddDays(20), EndUtc = e.Now.AddDays(20).AddMinutes(25), TokenHash = "X", Status = ReservationStatus.Booked });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
        Assert.True(AppDbContext.IsActivePerServiceViolation(ex));
    }

    [Fact]
    public async Task Expired_holds_go_and_running_ones_stay()
    {
        using var e = new RetentionEnv();
        e.AddHold("ABCD", e.Now.AddSeconds(-1));
        e.AddHold("EFGH", e.Now);                 // expired at this very moment (the rule of booking)
        e.AddHold("IJKL", e.Now.AddSeconds(1));   // still running
        var r = await e.Service.RunAsync("beheerder1");
        Assert.Equal(2, r.Counts.Holds);
        using var db = e.Db();
        Assert.Equal("IJKL", (await db.Holds.SingleAsync()).Sam);
    }

    [Fact]
    public async Task Done_outbox_rows_of_anonymous_reservations_go_and_waiting_ones_stay_and_are_counted()
    {
        using var e = new RetentionEnv();
        var synced = e.AddReservation("A1", e.Cutoff.AddDays(-1), ReservationStatus.Attended);
        var failed = e.AddReservation("A2", e.Cutoff.AddDays(-1), ReservationStatus.Attended);
        var notNeeded = e.AddReservation("A3", e.Cutoff.AddDays(-1), ReservationStatus.Cancelled);
        var pending = e.AddReservation("A4", e.Cutoff.AddDays(-1), ReservationStatus.Attended);
        var recent = e.AddReservation("A5", e.Cutoff.AddDays(1), ReservationStatus.Attended);
        e.AddSync(synced.Id, CalendarSyncState.Synced);
        e.AddSync(failed.Id, CalendarSyncState.Failed);
        e.AddSync(notNeeded.Id, CalendarSyncState.NotNeeded);
        e.AddSync(pending.Id, CalendarSyncState.Pending);
        e.AddSync(recent.Id, CalendarSyncState.Synced);

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal((3, 1), (r.Counts.CalendarRows, r.Counts.CalendarPending));
        using var db = e.Db();
        Assert.Equal(new[] { pending.Id, recent.Id }.Order(), (await db.CalendarSync.Select(s => s.ReservationId).ToListAsync()).Order());
    }

    [Fact]
    public async Task The_address_cache_goes_only_when_it_was_not_used_for_longer_than_the_period()
    {
        using var e = new RetentionEnv();
        e.AddPerson("OUD1");                                         // never looked up, no reservation, no user
        e.AddPerson("OUD2", e.Cutoff.AddSeconds(-1));                // looked up just before the period
        e.AddReservation("OUD3", e.Cutoff.AddDays(-5), ReservationStatus.Attended);
        e.AddPerson("OUD3");                                         // only an old reservation (made anonymous)
        e.AddPerson("LOOKED", e.Cutoff);                             // looked up just within the period
        e.AddReservation("BOOKED", e.Cutoff.AddDays(1), ReservationStatus.Attended);
        e.AddPerson("BOOKED");                                       // a reservation within the period
        var user = e.AddUser(e.Cutoff.AddDays(1), role: Roles.Admin);
        e.AddPerson(user.Id);                                        // a user who signed in within the period

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal(3, r.Counts.People);
        using var db = e.Db();
        Assert.Equal(new[] { "BOOKED", "LOOKED", user.Id }.Order(StringComparer.Ordinal), (await db.People.Select(p => p.Sam).ToListAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Only_an_old_user_without_role_block_exception_or_future_appointment_is_removed()
    {
        using var e = new RetentionEnv();
        var old = e.Cutoff.AddDays(-1);
        var gone = e.AddUser(old);
        var justWithin = e.AddUser(e.Cutoff);
        var firstLoginOnly = e.AddUser(default, firstLoginUtc: old);   // never a last sign-in: the first counts
        var desk = e.AddUser(old, role: Roles.Desk);
        var admin = e.AddUser(old, role: Roles.Admin);
        var blocked = e.AddUser(old, blocked: true);
        var byUserId = e.AddUser(old);
        e.AddPersonalAccess("user:" + byUserId.Id, byUserId.Id);
        var byKey = e.AddUser(old);
        e.AddPersonalAccess("user:" + byKey.Id, null);
        var withAppointment = e.AddUser(old);
        e.AddReservation(withAppointment.Id, e.Now.AddDays(10));
        var withOldAppointment = e.AddUser(old);
        e.AddReservation(withOldAppointment.Id, e.Cutoff.AddDays(-1));   // ended before the boundary: made anonymous, does not keep the user
        var withRecentAppointment = e.AddUser(old);
        e.AddReservation(withRecentAppointment.Id, e.Now.AddDays(-1), ReservationStatus.Attended);   // not yet anonymous: keeps the user
        var withRecentCancellation = e.AddUser(old);
        e.AddReservation(withRecentCancellation.Id, e.Cutoff.AddDays(1), ReservationStatus.Cancelled);   // still holds name and address
        using (var db = e.Db())
        {
            db.LocalUsers.Add(new LocalUser { Username = "nood", DisplayName = "Noodaccount", Role = Roles.User, PasswordHash = "x", LastLoginUtc = old.AddYears(-3) });
            await db.SaveChangesAsync();
        }

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal(3, r.Counts.Users);
        using var check = e.Db();
        var left = await check.Users.Select(u => u.Id).ToListAsync();
        Assert.DoesNotContain(gone.Id, left);
        Assert.DoesNotContain(firstLoginOnly.Id, left);
        Assert.DoesNotContain(withOldAppointment.Id, left);
        foreach (var kept in new[] { justWithin, desk, admin, blocked, byUserId, byKey, withAppointment, withRecentAppointment, withRecentCancellation })
            Assert.Contains(kept.Id, left);
        // The external identities went with them; local accounts are never touched.
        Assert.False(await check.UserIdentities.AnyAsync(i => i.UserId == gone.Id || i.UserId == firstLoginOnly.Id || i.UserId == withOldAppointment.Id));
        Assert.Equal(9, await check.UserIdentities.CountAsync());
        Assert.True(await check.LocalUsers.AnyAsync(u => u.Username == "nood"));
    }

    [Fact]
    public async Task A_user_stays_while_an_appointment_still_holds_personal_data_and_goes_once_it_is_anonymous()
    {
        // Someone who signed in long ago and booked far ahead. While the appointment is not yet made
        // anonymous, its row needs the user (the user name in the export, the same internal id at the next sign-in).
        using var e = new RetentionEnv();
        var user = e.AddUser(e.Cutoff.AddDays(-30));
        var appointment = e.AddReservation(user.Id, e.Now.AddDays(-20), ReservationStatus.Attended);

        var first = await e.Service.RunAsync("beheerder1");
        Assert.Equal((0, 0), (first.Counts.Users, first.Counts.Reservations));
        using (var db = e.Db()) Assert.True(await db.Users.AnyAsync(u => u.Id == user.Id));

        // A year later the appointment ended longer than the period ago: preview and run agree, and in one run the
        // appointment is made anonymous and the user removed.
        e.E.Time.Now += TimeSpan.FromDays(366);
        var preview = await e.Service.PreviewAsync();
        var second = await e.Service.RunAsync("beheerder1");
        Assert.Equal(preview, second.Counts);
        Assert.Equal((1, 1), (second.Counts.Users, second.Counts.Reservations));
        using var check = e.Db();
        Assert.False(await check.Users.AnyAsync(u => u.Id == user.Id));
        Assert.Equal("", (await check.Reservations.SingleAsync(r => r.Id == appointment.Id)).Sam);
    }

    [Fact]
    public async Task A_removed_user_is_made_again_at_the_next_sign_in_with_sso()
    {
        using var e = new RetentionEnv();
        var old = e.AddUser(e.Cutoff.AddDays(-1), key: "vaste-sleutel");
        Assert.Equal(1, (await e.Service.RunAsync("beheerder1")).Counts.Users);

        var again = await new SsoUsers(e.E.Factory, e.E.Time).SignInAsync("https://idp.voorbeeld.nl/adfs",
            new SsoProfile("vaste-sleutel", "Collega", "collega@voorbeeld.nl", "Organisatie A", "AB", null));

        Assert.True(again.Created);
        Assert.NotEqual(old.Id, again.User!.Id);   // a new internal id: old (anonymous) history is not linked again
        Assert.Equal(Roles.User, again.User.Role);
        using var db = e.Db();
        Assert.Equal(again.User.Id, (await db.UserIdentities.SingleAsync(i => i.Value == "vaste-sleutel")).UserId);
    }

    [Fact]
    public async Task Audit_lines_follow_their_own_period()
    {
        using var e = new RetentionEnv();
        await e.SetAsync(months: 12, auditMonths: 3);
        var cutoff = e.Now.AddMonths(-3);
        e.AddAudit(cutoff.AddSeconds(-1), "net buiten");
        e.AddAudit(cutoff, "net binnen");
        var oldReservation = e.AddReservation("ABCD", e.Now.AddMonths(-6), ReservationStatus.Attended);   // within 12 months

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal((1, 0), (r.Counts.AuditLines, r.Counts.Reservations));
        Assert.Empty(await e.AuditAsync("net buiten"));
        Assert.Single(await e.AuditAsync("net binnen"));
        using var db = e.Db();
        Assert.Equal("ABCD", (await db.Reservations.SingleAsync(x => x.Id == oldReservation.Id)).Sam);
    }

    /// <summary>Old data of every kind, plus data that must stay.</summary>
    private static void Seed(RetentionEnv e)
    {
        var old = e.Cutoff.AddDays(-2);
        foreach (var (sam, status) in new[] { ("R1", ReservationStatus.Booked), ("R2", ReservationStatus.Attended), ("R3", ReservationStatus.NoShow),
                     ("R4", ReservationStatus.Cancelled), ("R5", ReservationStatus.Unregistered), ("R6", ReservationStatus.Booked) })
        {
            var r = e.AddReservation(sam, old, status);
            e.AddSync(r.Id, sam == "R6" ? CalendarSyncState.Pending : CalendarSyncState.Synced);
            e.AddPerson(sam);
        }
        e.AddReservation("NEW1", e.Now.AddDays(-3), ReservationStatus.Attended);
        e.AddReservation("NEW2", e.Now.AddDays(10));
        e.AddHold("H1", e.Now.AddMinutes(-30));
        e.AddHold("H2", e.Now.AddMinutes(5));
        e.AddUser(old);
        e.AddUser(old, role: Roles.Admin);
        e.AddAudit(e.Now.AddMonths(-13));
        e.AddAudit(e.Now.AddMonths(-11));
    }

    [Fact]
    public async Task The_preview_counts_exactly_what_the_run_does_and_a_second_run_does_nothing()
    {
        using var e = new RetentionEnv();
        Seed(e);
        var before = await SnapshotAsync(e);

        var preview = await e.Service.PreviewAsync();
        Assert.Equal(before, await SnapshotAsync(e));   // the preview changes nothing
        var run = await e.Service.RunAsync("beheerder1");

        Assert.Equal(RetentionRunStatus.Ok, run.Status);
        Assert.Equal(preview, run.Counts);
        Assert.Equal(new RetentionCounts { Reservations = 6, MarkedUnregistered = 2, Holds = 1, CalendarRows = 5, CalendarPending = 1, People = 6, Users = 1, AuditLines = 1 }, run.Counts);

        var secondPreview = await e.Service.PreviewAsync();
        var second = await e.Service.RunAsync("beheerder1");
        Assert.True(secondPreview.Nothing);
        Assert.True(second.Counts.Nothing);
        Assert.Equal(1, second.Counts.CalendarPending);   // the waiting row stays, and is counted again
        Assert.Equal(2, (await e.AuditAsync(AuditTexts.RetentionDoneText)).Count);   // one line per run
    }

    private static async Task<string> SnapshotAsync(RetentionEnv e)
    {
        using var db = e.Db();
        var res = string.Join(",", (await db.Reservations.AsNoTracking().ToListAsync()).OrderBy(r => r.Id).Select(r => $"{r.Sam}/{r.Status}/{r.TokenHash}"));
        return $"{res}|{await db.Holds.CountAsync()}|{await db.CalendarSync.CountAsync()}|{await db.People.CountAsync()}|{await db.Users.CountAsync()}|{await db.AuditLog.CountAsync()}";
    }

    [Fact]
    public async Task Large_amounts_go_in_small_batches_and_booking_works_in_between()
    {
        using var e = new RetentionEnv();
        for (var i = 0; i < 7; i++) e.AddReservation($"B{i}", e.Cutoff.AddDays(-i - 1), i % 2 == 0 ? ReservationStatus.Booked : ReservationStatus.Attended);
        for (var i = 0; i < 5; i++) e.AddAudit(e.Cutoff.AddDays(-i - 1));
        for (var i = 0; i < 3; i++) e.AddUser(e.Cutoff.AddDays(-i - 1));
        e.Service.BatchSize = 2;
        var batches = 0;
        var booked = 0;
        e.Service.AfterBatch = async () =>
        {
            batches++;
            // A booking between two batches is not held up.
            if ((await e.E.BookFor($"N{batches}", e.E.Slot(batches % 10))).Ok) booked++;
        };

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal(RetentionRunStatus.Ok, r.Status);
        Assert.Equal((7, 4, 5, 3), (r.Counts.Reservations, r.Counts.MarkedUnregistered, r.Counts.AuditLines, r.Counts.Users));
        Assert.Equal(4 + 3 + 2, batches);   // 7 reservations, 5 audit lines and 3 users in batches of 2
        Assert.Equal(batches, booked);
        Assert.True((await e.Service.PreviewAsync()).Nothing);
    }

    [Fact]
    public async Task Anonymous_appointments_keep_the_counts_and_the_day_overview()
    {
        using var e = new RetentionEnv();
        await e.SetAsync(months: 3);
        // A day four months ago: within the year of the day overview, outside the period of 3 months.
        var day = DateOnly.FromDateTime(e.Now.AddMonths(-4));
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(1);
        var store = new DayOverviewStore(e.E.Factory, new StaticSchedulingOptions(e.E.Opt), e.E.Time);
        var slots = SlotGenerator.Generate(day, e.E.Svc, e.E.Opt, e.E.Tz);
        foreach (var (sam, slot, status) in new[] { ("ABCD", 0, ReservationStatus.Attended), ("EFGH", 0, ReservationStatus.NoShow), ("IJKL", 3, ReservationStatus.Booked), ("MNOP", 5, ReservationStatus.Cancelled) })
            e.AddReservation(sam, slots[slot].EndUtc, status);
        var (before, _) = await store.GetAsync(day, null);

        Assert.Equal(4, (await e.Service.RunAsync("beheerder1")).Counts.Reservations);
        var (after, _) = await store.GetAsync(day, null);

        Assert.False(after.OutsideRetention);
        Assert.Equal(before.Lines.Count, after.Lines.Count);   // 3: the cancelled one is never shown
        Assert.Equal(before.Grid.Totals, after.Grid.Totals);
        Assert.Equal(before.Grid.Rows.Select(g => g.Occupied), after.Grid.Rows.Select(g => g.Occupied));
        Assert.Equal(before.Lines.Select(l => l.Entry.Id), after.Lines.Select(l => l.Entry.Id));
        Assert.All(after.Lines, l => Assert.Equal((ReportTexts.Anonymous, ""), (l.Entry.Name, l.Entry.Organization)));
        // The status stays, except the unregistered one that was still Booked.
        Assert.Equal(new[] { ReservationStatus.Attended, ReservationStatus.NoShow, ReservationStatus.Unregistered }.Order(), after.Lines.Select(l => l.Entry.Status).Order());
        // The PDF of that day can still be made.
        Assert.NotEmpty(DayReportPdf.Render(after, DateTime.Now, new ReportColors("#0b4a8f", "#cfd9e6", "#eceff3", "#556070")));
    }

    [Fact]
    public async Task One_audit_line_per_run_with_only_numbers_no_names_or_ids()
    {
        using var e = new RetentionEnv();
        Seed(e);
        using var db0 = e.Db();
        var ids = await db0.Reservations.Select(r => r.Id.ToString()).ToListAsync();
        var userIds = await db0.Users.Select(u => u.Id).ToListAsync();

        await e.Service.RunAsync("beheerder1");

        var line = Assert.Single(await e.AuditAsync(AuditTexts.RetentionDoneText));
        Assert.Equal("beheerder1", line.Who);
        Assert.Equal("termijn 12 maanden, auditlog 12 maanden; reserveringen geanonimiseerd: 6 (waarvan eerst op ‘niet geregistreerd’ gezet: 2); verlopen holds verwijderd: 1; afgehandelde rijen van de agenda-koppeling verwijderd: 5 (wachtend, blijven staan: 1); e-mailadressen (People) verwijderd: 6; gebruikers verwijderd: 1; auditregels verwijderd: 1; deelnemers van campagnes (3 maanden na beëindigen) verwijderd: 0", line.Details);
        foreach (var x in ids.Concat(userIds).Concat(["Naam", "@voorbeeld.nl", "R1", "Organisatie"]))
            Assert.DoesNotContain(x, line.Details, StringComparison.OrdinalIgnoreCase);
        var status = await e.Settings.GetStatusAsync();
        Assert.True(status.LastOk);
        Assert.Equal("beheerder1", status.LastWho);
        Assert.Equal(6, status.LastCounts!.Reservations);
        Assert.Equal(e.Now, status.LastSuccessUtc);
    }

    [Fact]
    public async Task Never_at_the_same_time_as_a_backup_in_either_direction()
    {
        using var e = new RetentionEnv();
        var old = e.AddReservation("ABCD", e.Cutoff.AddDays(-1), ReservationStatus.Attended);

        Assert.True(e.Gate.TryEnter(MaintenanceTask.Backup));
        var r = await e.Service.RunAsync("beheerder1");
        e.Gate.Release();
        Assert.Equal(RetentionRunStatus.BackupRunning, r.Status);
        Assert.Equal(RetentionTexts.BackupRunning, r.Reason);
        Assert.Empty(await e.AuditAsync(AuditTexts.RetentionDoneText));
        using (var db = e.Db()) Assert.Equal("ABCD", (await db.Reservations.SingleAsync(x => x.Id == old.Id)).Sam);

        // The other way round: a backup with the same gate refuses while the clean-up runs.
        using var b = new BackupEnv();
        var backup = new BackupService(b.Settings, b.Copier, b.Disk, b.Time, new StaticSchedulingOptions(SchedulingOptions.Standard()), b.Log, null, e.Gate);
        Assert.True(e.Gate.TryEnter(MaintenanceTask.Retention));
        Assert.True(e.Service.IsRunning);
        Assert.False(backup.IsRunning);
        var refused = await backup.RunAsync("beheerder1");
        Assert.Equal(BackupRunStatus.AlreadyRunning, refused.Status);
        Assert.Equal(BackupTexts.RetentionRunning, refused.Reason);
        Assert.Equal(RetentionRunStatus.AlreadyRunning, (await e.Service.RunAsync("beheerder1")).Status);   // never two runs
        e.Gate.Release();
        Assert.Equal(BackupRunStatus.Ok, (await backup.RunAsync("beheerder1")).Status);
        Assert.Equal(RetentionRunStatus.Ok, (await e.Service.RunAsync("beheerder1")).Status);
    }

    [Fact]
    public async Task A_failure_halfway_keeps_what_is_done_and_reports_in_dutch_without_system_text()
    {
        var fail = new FailOn("DELETE FROM \"Holds\"");
        using var e = new RetentionEnv(fail);
        var old = e.AddReservation("ABCD", e.Cutoff.AddDays(-1), ReservationStatus.Attended);
        e.AddHold("ABCD", e.Now.AddHours(-1));
        fail.Active = true;

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal(RetentionRunStatus.Failed, r.Status);
        Assert.Equal(RetentionTexts.Failed, r.Reason);
        Assert.Equal(1, r.Counts.Reservations);   // done before the failure, and that stays done
        using (var db = e.Db())
        {
            Assert.Equal("", (await db.Reservations.SingleAsync(x => x.Id == old.Id)).Sam);
            Assert.Equal(1, await db.Holds.CountAsync());
        }
        var line = Assert.Single(await e.AuditAsync(AuditTexts.RetentionFailedText));
        Assert.DoesNotContain("SQLite", line.Details);
        var status = await e.Settings.GetStatusAsync();
        Assert.False(status.LastOk);
        Assert.Equal(RetentionTexts.Failed, status.LastReason);
        Assert.Null(status.LastSuccessUtc);
        // The cause is in the log.
        Assert.Contains(e.Log.Lines, l => l.Level == LogLevel.Error && l.Error!.Message.Contains("database is locked"));

        fail.Active = false;
        var again = await e.Service.RunAsync("beheerder1");
        Assert.Equal((RetentionRunStatus.Ok, 0, 1), (again.Status, again.Counts.Reservations, again.Counts.Holds));
    }

    [Fact]
    public async Task Switched_off_the_task_never_runs_by_itself()
    {
        using var e = new RetentionEnv();
        e.AddReservation("ABCD", e.Cutoff.AddDays(-1), ReservationStatus.Attended);
        Assert.Null(await e.Service.CatchUpIfNeededAsync());
        Assert.False(await e.Service.DueAsync(e.Now.AddDays(-3)));
        Assert.Null((await e.Settings.GetStatusAsync()).LastRunUtc);
    }

    [Fact]
    public async Task Switched_on_it_runs_at_the_planned_moment_and_catches_up_a_missed_one()
    {
        using var e = new RetentionEnv();
        await e.SetAsync(enabled: true);   // 02:30 in Amsterdam; now is 08:00 there
        Assert.Null(await e.Service.CatchUpIfNeededAsync());   // switched on just now: nothing missed
        Assert.False(await e.Service.DueAsync(e.Now));

        e.E.Time.Now = e.E.Time.Now.AddDays(1);   // the next morning: 02:30 has passed
        Assert.True(await e.Service.DueAsync(e.Now.AddDays(-1)));
        var caught = await e.Service.CatchUpIfNeededAsync();
        Assert.Equal(RetentionRunStatus.Ok, caught!.Status);
        Assert.Equal(AuditWho.System, (await e.Settings.GetStatusAsync()).LastWho);
        Assert.Null(await e.Service.CatchUpIfNeededAsync());   // done for today
    }

    [Fact]
    public async Task The_worker_runs_at_the_planned_time_and_waits_for_a_running_backup()
    {
        using var e = new RetentionEnv();
        var tz = e.E.Tz;
        var local = TimeZoneInfo.ConvertTimeFromUtc(e.Now, tz).AddMinutes(1);
        await e.SetAsync(enabled: true, time: local.ToString("HH:mm"));
        Assert.True(e.Gate.TryEnter(MaintenanceTask.Backup));   // a backup is going when the moment comes
        var worker = new RetentionWorker(e.Service, e.Signal, e.E.Time, NullLogger<RetentionWorker>.Instance, TimeSpan.Zero, TimeSpan.FromMilliseconds(20));
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(100);
            e.E.Time.Now = e.E.Time.Now.AddMinutes(2);
            await Task.Delay(300);
            Assert.Null((await e.Settings.GetStatusAsync()).LastRunUtc);   // not next to the backup
            e.Gate.Release();
            for (var i = 0; i < 400 && (await e.Settings.GetStatusAsync()).LastRunUtc is null; i++) await Task.Delay(50);
            var status = await e.Settings.GetStatusAsync();
            Assert.True(status.LastOk);
            Assert.Equal(AuditWho.System, status.LastWho);
        }
        finally { await worker.StopAsync(CancellationToken.None); }
    }
}
