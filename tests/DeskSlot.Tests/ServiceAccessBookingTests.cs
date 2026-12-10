using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using DeskSlot.Core;
using DeskSlot.Data;
using static DeskSlot.Tests.ServiceAccessEvaluatorTests;

namespace DeskSlot.Tests;

/// <summary>
/// The access rules are enforced on every booking step through BookingService.IsBookableAsync: tiles,
/// availability, slots, hold, book and rescheduling; cancelling always works and existing appointments stay.
/// </summary>
public class ServiceAccessBookingTests
{
    private const string Org = AccessAttributes.Organization;
    private const string Dep = AccessAttributes.Department;
    private static readonly AccessSubject A = new("USERA", "Organisatie A", "AB/CD");
    private static readonly AccessSubject B = new("USERB", "Organisatie B", "AB/CD");
    private static readonly AccessSubject NoDepartment = new("USERC", "Organisatie A", "");

    private static async Task SetRules(TestEnv e, bool show = false, params ServiceAccessRule[] rules)
    {
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var current = (await catalog.ListAllAsync()).Single(r => r.Service.Id == e.ServiceId).Service;
        var (cleaned, errors) = AccessRuleValidator.Clean(rules);
        Assert.Empty(errors);
        var (saved, error) = await catalog.SaveAsync(current, "beheerder", null, cleaned, show);
        Assert.Null(error);
        Assert.NotNull(saved);
    }

    private static Task OnlyOrganisationA(TestEnv e, bool show = false) => SetRules(e, show, Allow(C(Org, AccessOperator.Is, "Organisatie A")));

    private static async Task<BookResult> Book(TestEnv e, AccessSubject who, TimeSlot slot, Guid? replace = null)
    {
        var h = await e.Booking.CreateHoldAsync(who.UserKey, e.ServiceId, slot.StartUtc, replace, who);
        if (!h.Ok) return new BookResult(false, h.Error);
        return await e.Booking.BookAsync(h.HoldId, who.UserKey, "Naam", "naam@voorbeeld.nl", who.Organization ?? "", who);
    }

    private static List<AuditEntry> Audit(TestEnv e, string action)
    {
        using var db = e.Factory.CreateDbContext();
        return db.AuditLog.OrderBy(a => a.Id).ToList().Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }

    [Fact]
    public async Task Without_rules_nothing_changes_for_anyone()
    {
        using var e = new TestEnv();
        Assert.Contains(await e.Booking.GetServicesAsync(B), s => s.Id == e.ServiceId);
        Assert.Contains(await e.Booking.GetServicesAsync(null), s => s.Id == e.ServiceId);
        Assert.True((await Book(e, B, e.Slot(2))).Ok);
    }

    [Fact]
    public async Task Without_access_every_booking_step_is_refused()
    {
        using var e = new TestEnv();
        await OnlyOrganisationA(e);

        Assert.DoesNotContain(await e.Booking.GetTilesAsync(B), t => t.Service.Id == e.ServiceId);   // hidden (default)
        Assert.Empty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10, B.UserKey, null, B));
        Assert.Empty(await e.Booking.GetAvailableSlotsAsync(e.ServiceId, e.Day, B.UserKey, null, B));
        var hold = await e.Booking.CreateHoldAsync(B.UserKey, e.ServiceId, e.Slot(2).StartUtc, null, B);
        Assert.Equal((false, "NoAccess"), (hold.Ok, hold.Error));
        Assert.Equal("NoAccess", (await e.Booking.IsBookableAsync(e.ServiceId, B)).Error);

        // The same service for someone with access.
        Assert.Contains(await e.Booking.GetServicesAsync(A), s => s.Id == e.ServiceId);
        Assert.NotEmpty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10, A.UserKey, null, A));
        Assert.NotEmpty(await e.Booking.GetAvailableSlotsAsync(e.ServiceId, e.Day, A.UserKey, null, A));
        Assert.True((await Book(e, A, e.Slot(2))).Ok);
    }

    [Fact]
    public async Task Booking_a_hold_is_refused_when_the_rules_changed_after_the_hold()
    {
        using var e = new TestEnv();
        var hold = await e.Booking.CreateHoldAsync(B.UserKey, e.ServiceId, e.Slot(2).StartUtc, null, B);
        Assert.True(hold.Ok);
        await OnlyOrganisationA(e);
        var r = await e.Booking.BookAsync(hold.HoldId, B.UserKey, "Naam", "naam@voorbeeld.nl", "Organisatie B", B);
        Assert.Equal((false, "NoAccess"), (r.Ok, r.Error));
    }

    [Fact]
    public async Task Without_a_user_a_service_with_rules_is_refused()
    {
        using var e = new TestEnv();
        await OnlyOrganisationA(e);
        Assert.Empty(await e.Booking.GetServicesAsync(null));
        Assert.Equal("AccessIncomplete", (await e.Booking.IsBookableAsync(e.ServiceId, null)).Error);
    }

    [Fact]
    public async Task Rescheduling_needs_access_but_cancelling_always_works_and_the_appointment_stays()
    {
        using var e = new TestEnv();
        var booked = await Book(e, B, e.Slot(2));
        Assert.True(booked.Ok);
        await OnlyOrganisationA(e);

        // The appointment stays, unchanged, and is still shown under "Je afspraken".
        var mine = Assert.Single(await e.Booking.GetMyReservationsAsync(B.UserKey));
        Assert.Equal((booked.Reservation!.Id, ReservationStatus.Booked), (mine.Id, mine.Status));
        Assert.DoesNotContain(e.ServiceId, await e.Booking.GetBookableServiceIdsAsync(B));   // so no "another time"
        using (var db = e.Factory.CreateDbContext())
            Assert.Equal(CalendarSyncState.Pending, db.CalendarSync.Single(x => x.ReservationId == mine.Id).State);

        var move = await e.Booking.CreateHoldAsync(B.UserKey, e.ServiceId, e.Slot(4).StartUtc, mine.Id, B);
        Assert.Equal((false, "NoAccess"), (move.Ok, move.Error));
        Assert.True((await e.Booking.CancelAsync(mine.Id, B.UserKey)).Ok);
    }

    [Fact]
    public async Task A_rule_change_never_touches_existing_appointments()
    {
        using var e = new TestEnv();
        var a = await Book(e, A, e.Slot(1));
        var b = await Book(e, B, e.Slot(2));
        await SetRules(e, false, Exclude(C(Org, AccessOperator.IsOneOf, "Organisatie A", "Organisatie B")));
        await SetRules(e, true, Allow(C(Dep, AccessOperator.StartsWith, "XY")));
        using var db = e.Factory.CreateDbContext();
        var rows = db.Reservations.OrderBy(r => r.StartUtc).ToList();
        Assert.Equal(new[] { a.Reservation!.Id, b.Reservation!.Id }, rows.Select(r => r.Id));
        Assert.All(rows, r => Assert.Equal(ReservationStatus.Booked, r.Status));
        Assert.Equal(2, db.CalendarSync.Count());
    }

    [Fact]
    public async Task Show_with_explanation_keeps_the_tile_but_refuses_booking()
    {
        using var e = new TestEnv();
        await OnlyOrganisationA(e, show: true);
        var tile = Assert.Single(await e.Booking.GetTilesAsync(B), t => t.Service.Id == e.ServiceId);
        Assert.False(tile.Access.Allowed);
        Assert.Equal("NoAccess", BookingService.AccessError(tile.Access));
        Assert.DoesNotContain(await e.Booking.GetServicesAsync(B), s => s.Id == e.ServiceId);
        Assert.False((await e.Booking.CreateHoldAsync(B.UserKey, e.ServiceId, e.Slot(2).StartUtc, null, B)).Ok);
    }

    [Fact]
    public async Task Missing_data_always_shows_the_tile_refuses_and_writes_one_audit_line_without_the_user()
    {
        using var e = new TestEnv();
        await SetRules(e, false, Allow(C(Dep, AccessOperator.StartsWith, "AB")));

        var tile = Assert.Single(await e.Booking.GetTilesAsync(NoDepartment), t => t.Service.Id == e.ServiceId);   // also with "hide"
        Assert.Equal("AccessIncomplete", BookingService.AccessError(tile.Access));
        var hold = await e.Booking.CreateHoldAsync(NoDepartment.UserKey, e.ServiceId, e.Slot(2).StartUtc, null, NoDepartment);
        Assert.Equal("AccessIncomplete", hold.Error);
        await e.Booking.GetTilesAsync(NoDepartment);

        var line = Assert.Single(Audit(e, AuditTexts.AccessUndecidedText));   // once per hour per user and service
        Assert.Equal("Laptop vervangen (Test): ontbrekend kenmerk: afdeling", line.Details);
        Assert.DoesNotContain(NoDepartment.UserKey, line.Details + line.Who);
        Assert.Equal(AuditWho.System, line.Who);

        e.Time.Now = e.Time.Now.AddHours(1);
        await e.Booking.GetTilesAsync(NoDepartment);
        Assert.Equal(2, Audit(e, AuditTexts.AccessUndecidedText).Count);
    }

    private sealed class BrokenSource : IUserAttributeSource
    {
        public Task<IReadOnlyDictionary<string, AttributeValue>> GetAsync(AccessSubject subject, IReadOnlyCollection<string> attributes, CancellationToken ct = default) =>
            throw new HttpRequestException("not reachable");
    }

    [Fact]
    public async Task An_unreachable_source_means_no_access_with_its_own_reason()
    {
        using var e = new TestEnv();
        e.Booking = new BookingService(e.Factory, new StaticSchedulingOptions(e.Opt), e.Time, null, new BrokenSource());
        await OnlyOrganisationA(e);
        Assert.Equal("AccessUnavailable", (await e.Booking.IsBookableAsync(e.ServiceId, A)).Error);
        Assert.Contains("bron niet bereikbaar voor kenmerk: organisatie", Assert.Single(Audit(e, AuditTexts.AccessUndecidedText)).Details);
        // A service without rules does not ask the source.
        await SetRules(e);
        Assert.True((await e.Booking.IsBookableAsync(e.ServiceId, A)).Ok);
    }

    [Fact]
    public async Task The_separator_setting_is_used_for_begins_with()
    {
        using var e = new TestEnv();
        await SetRules(e, false, Allow(C(Dep, AccessOperator.StartsWith, "OD")));
        var who = new AccessSubject("USERD", "Organisatie A", "OD - TH");
        Assert.False((await e.Booking.IsBookableAsync(e.ServiceId, who)).Ok);
        var access = new AccessSettings(e.Factory);
        Assert.Null(await access.SaveSeparatorAsync(" - ", "beheerder"));
        Assert.True((await e.Booking.IsBookableAsync(e.ServiceId, who)).Ok);
        Assert.Equal("\"/\" → \" - \"", Assert.Single(Audit(e, AuditKeys.AccessSeparatorChanged)).Text());
        Assert.Null(await access.SaveSeparatorAsync(" - ", "beheerder"));   // unchanged: no second line
        Assert.Single(Audit(e, AuditKeys.AccessSeparatorChanged));
        Assert.NotNull(await access.SaveSeparatorAsync("x", "beheerder"));
    }

    [Fact]
    public async Task Saving_the_allowed_organisations_keeps_the_separator()
    {
        using var e = new TestEnv();
        var access = new AccessSettings(e.Factory);
        await access.SaveSeparatorAsync(".", "beheerder");
        await access.SaveAsync(new[] { "Organisatie A" }, "beheerder");
        Assert.Equal(".", await access.GetSeparatorAsync());
        Assert.Equal(new[] { "Organisatie A" }, await access.GetAllowedAsync());
    }

    // ---------- saving, audit and copying ----------

    [Fact]
    public async Task A_rule_change_gets_one_audit_line_with_service_and_summary()
    {
        using var e = new TestEnv();
        await OnlyOrganisationA(e);
        var line = Assert.Single(Audit(e, AuditTexts.ServiceAccessChangedText));
        Assert.Equal("beheerder", line.Who);
        Assert.Equal("Laptop vervangen (Test): Geen regels: iedereen heeft toegang. (zonder toegang: verbergen) → Toegestaan als: organisatie is Organisatie A. (zonder toegang: verbergen)", line.Details);

        await OnlyOrganisationA(e);   // the same again: no line
        Assert.Single(Audit(e, AuditTexts.ServiceAccessChangedText));
        await OnlyOrganisationA(e, show: true);   // only "show" changes
        Assert.EndsWith("(zonder toegang: tonen met uitleg)", Audit(e, AuditTexts.ServiceAccessChangedText)[1].Details);

        // Saving the service without rules in the request (null) keeps them.
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var svc = (await catalog.ListAllAsync()).Single(r => r.Service.Id == e.ServiceId).Service;
        await catalog.SaveAsync(svc, "beheerder");
        Assert.Single(await catalog.GetRulesAsync(e.ServiceId));
        Assert.Equal(2, Audit(e, AuditTexts.ServiceAccessChangedText).Count);
    }

    [Fact]
    public async Task Copying_takes_over_the_rules_and_show_setting()
    {
        using var e = new TestEnv();
        await SetRules(e, true, Allow(C(Org, AccessOperator.Is, "Organisatie A"), C(Dep, AccessOperator.IsOneOf, "AB/CD", "AB/EF")), Exclude(C(Dep, AccessOperator.StartsWith, "XY")));
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var copy = (await catalog.PrepareCopyAsync(e.ServiceId))!.Value;
        Assert.True(copy.Service.ShowWithoutAccess);
        Assert.Equal(AccessSummary.Describe(await catalog.GetRulesAsync(e.ServiceId)), AccessSummary.Describe(copy.Rules));

        var (saved, _) = await catalog.SaveAsync(copy.Service, "beheerder", e.ServiceId, copy.Rules);
        var rules = await catalog.GetRulesAsync(saved!.Id);
        Assert.Equal(2, rules.Count);
        Assert.Equal("Toegestaan als: organisatie is Organisatie A en afdeling is een van AB/CD, AB/EF. Behalve als: afdeling begint met XY.", AccessSummary.Describe(rules));
        Assert.True(saved.ShowWithoutAccess);
        Assert.Equal(2, (await catalog.GetRulesAsync(e.ServiceId)).Count);   // the original keeps its own rules
        Assert.Contains("Laptop vervangen (kopie) (Test)", Audit(e, AuditTexts.ServiceAccessChangedText)[^1].Details);
    }

    [Fact]
    public async Task Rules_are_saved_in_order_and_replaced_completely()
    {
        using var e = new TestEnv();
        await SetRules(e, false, Allow(C(Org, AccessOperator.Is, "Organisatie A")), Allow(C(Org, AccessOperator.Is, "Organisatie B")));
        await SetRules(e, false, Exclude(C(Dep, AccessOperator.NotStartsWith, "AB")));
        using var db = e.Factory.CreateDbContext();
        var rule = Assert.Single(db.ServiceAccessRules.Include(r => r.Conditions).ToList());
        Assert.Equal(AccessRuleKind.Exclude, rule.Kind);
        Assert.Equal(new[] { "AB" }, Assert.Single(rule.Conditions).Values);
        Assert.Single(db.ServiceAccessConditions.ToList());   // the old conditions are gone too
    }
}

/// <summary>The migration of the access rules on an existing database: no rules, "hide", and the data stays.</summary>
public class ServiceAccessMigrationTests
{
    [Fact]
    public void An_existing_database_gets_the_new_tables_without_rules_and_keeps_its_data()
    {
        using var t = new TempDatabase();
        using (var db = t.Context())
        {
            var all = db.Database.GetMigrations().ToList();
            var previous = all[all.IndexOf(all.Single(m => m.EndsWith("_ServiceAccessRules"))) - 1];
            db.GetService<IMigrator>().Migrate(previous);
            db.Database.ExecuteSqlRaw("INSERT INTO Services (Name, Subtitle, Icon, Description, Instructions, SlotMinutes, ChangeDeadlineHours, ReminderDays, Active, SortOrder) " +
                "VALUES ('Laptop vervangen', '', 'laptop', '', '', 25, 24, 1, 1, 1)");
            db.Database.ExecuteSqlRaw("INSERT INTO Reservations (Id, Sam, Name, Email, Organization, ServiceId, StartUtc, EndUtc, Status, TokenHash, CreatedUtc, ModifiedUtc) " +
                "VALUES ('11111111-1111-1111-1111-111111111111', 'ABCD', 'Naam', 'abcd@voorbeeld.nl', 'Organisatie A', 1, '2026-10-12 08:00:00', '2026-10-12 08:25:00', 0, 'X', '2026-10-05 08:00:00', '2026-10-05 08:00:00')");
        }
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, new DateTime(2026, 10, 19, 12, 0, 0));
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.NotNull(outcome.BackupPath);   // the usual copy before migrating
            Assert.Contains(outcome.Applied!, m => m.EndsWith("_ServiceAccessRules"));
            var svc = db.Services.Single();
            Assert.False(svc.ShowWithoutAccess);
            Assert.Empty(db.ServiceAccessRules);
            Assert.Equal("ABCD", db.Reservations.Single().Sam);
        }
        SqliteConnection.ClearAllPools();
    }
}
