using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using DeskSlot.Core;
using DeskSlot.Data;
using static DeskSlot.Tests.ServiceAccessEvaluatorTests;

namespace DeskSlot.Tests;

/// <summary>Step 0 of the evaluation: a personal exception comes before all rules.</summary>
public class PersonalAccessEvaluatorTests
{
    private const string Org = AccessAttributes.Organization;
    private const string Dep = AccessAttributes.Department;
    private static readonly PersonalAccess AlwaysAllow = new() { Kind = PersonalAccessKind.Allow, Remark = "Pilot" };
    private static readonly PersonalAccess AlwaysDeny = new() { Kind = PersonalAccessKind.Deny, Remark = "Al vervangen" };

    private static Dictionary<string, AttributeValue> Who(string? org, string? dep) => new()
    {
        [Org] = AttributeValue.Of(org),
        [Dep] = AttributeValue.Of(dep)
    };

    [Fact]
    public void Always_allow_wins_over_an_exclude_rule_and_over_failing_allow_rules()
    {
        var rules = new[] { Allow(C(Org, AccessOperator.Is, "Organisatie A")), Exclude(C(Dep, AccessOperator.StartsWith, "XY")) };
        Assert.False(AccessEvaluator.Evaluate(rules, null, Who("Organisatie B", "XY/GH"), "/").Allowed);
        var d = AccessEvaluator.Evaluate(rules, AlwaysAllow, Who("Organisatie B", "XY/GH"), "/");
        Assert.Equal((true, AccessReason.PersonalAllow), (d.Allowed, d.Reason));
        Assert.Same(AlwaysAllow, d.Personal);
    }

    [Fact]
    public void Always_deny_wins_over_a_matching_allow_rule_and_over_no_rules()
    {
        var rules = new[] { Allow(C(Org, AccessOperator.Is, "Organisatie A")) };
        var d = AccessEvaluator.Evaluate(rules, AlwaysDeny, Who("Organisatie A", "AB/CD"), "/");
        Assert.Equal((false, AccessReason.PersonalDeny), (d.Allowed, d.Reason));
        Assert.Equal("NoAccess", BookingService.AccessError(d));
        Assert.False(AccessEvaluator.Evaluate(Array.Empty<ServiceAccessRule>(), AlwaysDeny, Who("Organisatie A", "AB/CD"), "/").Allowed);
    }

    [Fact]
    public void An_exception_also_applies_when_attributes_are_missing()
    {
        var rules = new[] { Allow(C(Dep, AccessOperator.StartsWith, "AB")) };
        Assert.Equal(AccessReason.Undecided, AccessEvaluator.Evaluate(rules, null, Who(null, null), "/").Reason);
        Assert.True(AccessEvaluator.Evaluate(rules, AlwaysAllow, Who(null, null), "/").Allowed);
        Assert.Equal(AccessReason.PersonalDeny, AccessEvaluator.Evaluate(rules, AlwaysDeny, Who(null, null), "/").Reason);
    }

    [Fact]
    public void The_test_result_names_the_exception_and_its_remark()
    {
        Assert.Equal("Toegang: ja. Bepaald door een persoonlijke uitzondering: altijd toelaten (Pilot). De regels tellen dan niet mee.",
            ServiceAccessTexts.TestResult(AccessEvaluator.Evaluate(Array.Empty<ServiceAccessRule>(), AlwaysAllow, Who(null, null), "/")));
        Assert.StartsWith("Toegang: nee. Bepaald door een persoonlijke uitzondering: altijd weigeren (Al vervangen).",
            ServiceAccessTexts.TestResult(AccessEvaluator.Evaluate(Array.Empty<ServiceAccessRule>(), AlwaysDeny, Who(null, null), "/")));
    }

    [Fact]
    public void The_end_date_counts_up_to_and_including_that_day()
    {
        var p = new PersonalAccess { ServiceId = 1, UserId = "u1", EndDate = new DateOnly(2026, 10, 5) };
        Assert.True(PersonalAccessRules.IsActive(p, new DateOnly(2026, 10, 5)));
        Assert.False(PersonalAccessRules.IsActive(p, new DateOnly(2026, 10, 6)));
        Assert.True(PersonalAccessRules.IsActive(new PersonalAccess(), new DateOnly(2099, 1, 1)));
        Assert.Same(p, PersonalAccessRules.ActiveFor(new[] { p }, 1, "u1", new DateOnly(2026, 10, 5)));
        Assert.Null(PersonalAccessRules.ActiveFor(new[] { p }, 1, "u1", new DateOnly(2026, 10, 6)));
        Assert.Null(PersonalAccessRules.ActiveFor(new[] { p }, 2, "u1", new DateOnly(2026, 10, 5)));   // another service
        Assert.Null(PersonalAccessRules.ActiveFor(new[] { p }, 1, "", new DateOnly(2026, 10, 5)));
    }

    [Fact]
    public void The_remark_is_required_and_limited()
    {
        Assert.Equal(PersonalAccessTexts.RemarkRequired, PersonalAccessRules.RemarkError("  "));
        Assert.Null(PersonalAccessRules.RemarkError(new string('a', 200)));
        Assert.NotNull(PersonalAccessRules.RemarkError(new string('a', 201)));
        Assert.NotNull(PersonalAccessRules.RemarkError("regel\neen"));
    }
}

/// <summary>Personal exceptions in the database: saving, linking, limits, enforcement, impact and audit.</summary>
public class PersonalAccessStoreTests
{
    private const string Org = AccessAttributes.Organization;

    private sealed class Env : IDisposable
    {
        public readonly TestEnv E = new();
        public readonly PersonalAccessStore Store;
        public Env() => Store = new PersonalAccessStore(E.Factory, E.Booking, E.Time);
        public void Dispose() => E.Dispose();

        public AppUser User(string id, string org, string dep = "AB/CD", string email = "", string? username = null)
        {
            using var db = E.Factory.CreateDbContext();
            var u = new AppUser { Id = id, DisplayName = "Naam " + id, Email = email, Organization = org, Department = dep, Username = username };
            db.Users.Add(u);
            db.SaveChanges();
            return u;
        }

        public async Task OnlyOrganisationA()
        {
            var catalog = new ServiceCatalog(E.Factory, E.Time);
            var current = (await catalog.ListAllAsync()).Single(r => r.Service.Id == E.ServiceId).Service;
            var (rules, errors) = AccessRuleValidator.Clean(new[] { Allow(C(Org, AccessOperator.Is, "Organisatie A")) });
            Assert.Empty(errors);
            await catalog.SaveAsync(current, "beheerder", null, rules);
        }

        public async Task<PersonalResult> Add(string? userId, string? email, string kind = "allow", string remark = "Reden", string? end = null, bool confirm = false) =>
            await Store.AddAsync(E.ServiceId, new PersonalInput(userId, email, kind, remark, end), "beheerder", confirm);

        public List<PersonalAccess> Rows()
        {
            using var db = E.Factory.CreateDbContext();
            return db.PersonalAccess.AsNoTracking().OrderBy(p => p.Id).ToList();
        }

        public List<AuditEntry> Audit(string action)
        {
            using var db = E.Factory.CreateDbContext();
            return db.AuditLog.OrderBy(a => a.Id).ToList().Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
        }

        public async Task<BookResult> Book(AccessSubject who, TimeSlot slot, Guid? replace = null)
        {
            var h = await E.Booking.CreateHoldAsync(who.UserKey, E.ServiceId, slot.StartUtc, replace, who);
            if (!h.Ok) return new BookResult(false, h.Error);
            return await E.Booking.BookAsync(h.HoldId, who.UserKey, "Naam", "naam@voorbeeld.nl", who.Organization ?? "", who);
        }

        /// <summary>A future booked appointment straight in the database (for the impact, without capacity limits).</summary>
        public void Reservation(string sam, string name, DateTime startUtc)
        {
            using var db = E.Factory.CreateDbContext();
            db.Reservations.Add(new Reservation
            {
                Id = Guid.NewGuid(), Sam = sam, Name = name, Email = "", Organization = "", ServiceId = E.ServiceId, StartUtc = startUtc, EndUtc = startUtc.AddMinutes(25),
                Status = ReservationStatus.Booked, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = E.Time.Now.UtcDateTime, ModifiedUtc = E.Time.Now.UtcDateTime
            });
            db.SaveChanges();
        }
    }

    private static AccessSubject Subject(AppUser u) => new(u.Id, u.Organization, u.Department);

    [Fact]
    public async Task Always_allow_and_always_deny_are_enforced_on_every_step_and_cancelling_always_works()
    {
        using var env = new Env();
        var e = env.E;
        var outsider = Subject(env.User("u-b", "Organisatie B"));
        var insider = Subject(env.User("u-a", "Organisatie A"));
        var booked = await env.Book(insider, e.Slot(1));
        Assert.True(booked.Ok);
        await env.OnlyOrganisationA();
        Assert.True((await env.Add("u-b", null, "allow")).Saved);
        Assert.True((await env.Add("u-a", null, "deny", confirm: true)).Saved);

        // Always allow: an outsider by the rules can do every step.
        Assert.Contains(await e.Booking.GetTilesAsync(outsider), t => t.Service.Id == e.ServiceId && t.Access.Reason == AccessReason.PersonalAllow);
        Assert.NotEmpty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10, outsider.UserKey, null, outsider));
        Assert.NotEmpty(await e.Booking.GetAvailableSlotsAsync(e.ServiceId, e.Day, outsider.UserKey, null, outsider));
        var b = await env.Book(outsider, e.Slot(2));
        Assert.True(b.Ok);
        Assert.True((await env.Book(outsider, e.Slot(4), b.Reservation!.Id)).Ok);   // rescheduling

        // Always deny: an insider by the rules can do nothing, but keeps the appointment and can cancel.
        Assert.DoesNotContain(await e.Booking.GetTilesAsync(insider), t => t.Service.Id == e.ServiceId);
        Assert.Empty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10, insider.UserKey, null, insider));
        Assert.Empty(await e.Booking.GetAvailableSlotsAsync(e.ServiceId, e.Day, insider.UserKey, null, insider));
        Assert.Equal("NoAccess", (await e.Booking.CreateHoldAsync(insider.UserKey, e.ServiceId, e.Slot(6).StartUtc, booked.Reservation!.Id, insider)).Error);
        Assert.DoesNotContain(e.ServiceId, await e.Booking.GetBookableServiceIdsAsync(insider));   // "Je afspraken": only cancel
        Assert.Single(await e.Booking.GetMyReservationsAsync(insider.UserKey));
        Assert.True((await e.Booking.CancelAsync(booked.Reservation!.Id, insider.UserKey)).Ok);
    }

    [Fact]
    public async Task Booking_a_hold_is_refused_when_an_always_deny_came_after_the_hold()
    {
        using var env = new Env();
        var who = Subject(env.User("u-a", "Organisatie A"));
        var hold = await env.E.Booking.CreateHoldAsync(who.UserKey, env.E.ServiceId, env.E.Slot(2).StartUtc, null, who);
        Assert.True(hold.Ok);
        Assert.True((await env.Add("u-a", null, "deny")).Saved);
        Assert.Equal("NoAccess", (await env.E.Booking.BookAsync(hold.HoldId, who.UserKey, "Naam", "", "Organisatie A", who)).Error);
    }

    [Fact]
    public async Task Always_allow_also_works_without_organisation_or_department_and_writes_no_undecided_line()
    {
        using var env = new Env();
        await env.OnlyOrganisationA();
        var empty = Subject(env.User("u-x", "", ""));
        Assert.Equal("AccessIncomplete", (await env.E.Booking.IsBookableAsync(env.E.ServiceId, empty)).Error);
        Assert.Single(env.Audit(AuditTexts.AccessUndecidedText));
        Assert.True((await env.Add("u-x", null, "allow")).Saved);
        env.E.Time.Now = env.E.Time.Now.AddHours(2);
        Assert.True((await env.E.Booking.IsBookableAsync(env.E.ServiceId, empty)).Ok);
        Assert.Single(env.Audit(AuditTexts.AccessUndecidedText));   // the source is not asked: no new line
    }

    [Fact]
    public async Task The_end_date_is_valid_on_the_day_itself_and_not_the_day_after_with_one_expiry_line()
    {
        using var env = new Env();
        await env.OnlyOrganisationA();
        var who = Subject(env.User("u-b", "Organisatie B", username: "gebr-b"));
        Assert.True((await env.Add("u-b", null, "allow", end: "2026-10-05")).Saved);   // today in the test (Monday 5 October)
        Assert.True((await env.E.Booking.IsBookableAsync(env.E.ServiceId, who)).Ok);
        Assert.Equal(0, await env.Store.LogExpiredAsync());

        env.E.Time.Now = env.E.Time.Now.AddDays(1);
        Assert.Equal("NoAccess", (await env.E.Booking.IsBookableAsync(env.E.ServiceId, who)).Error);
        var row = Assert.Single(await env.Store.ListAsync(env.E.ServiceId));   // the list also writes the expiry line
        Assert.True(row.Expired);
        Assert.Equal(0, await env.Store.LogExpiredAsync());   // only once
        Assert.Equal("Laptop vervangen (Test): altijd toelaten voor gebr-b (tot en met 2026-10-05)", Assert.Single(env.Audit(AuditTexts.ExceptionExpiredText)).Details);
    }

    [Fact]
    public async Task A_known_user_and_an_address_of_exactly_one_known_user_are_linked_at_once()
    {
        using var env = new Env();
        env.User("u-a", "Organisatie A", email: "Een@Voorbeeld.nl");
        env.User("u-b", "Organisatie B", email: "twee@voorbeeld.nl");
        env.User("u-c", "Organisatie B", email: "twee@voorbeeld.nl");
        Assert.True((await env.Add(null, "een@voorbeeld.nl")).Saved);
        Assert.True((await env.Add(null, "twee@voorbeeld.nl")).Saved);   // two users with this address: stays open
        Assert.True((await env.Add(null, "nieuw@voorbeeld.nl")).Saved);
        var rows = env.Rows();
        Assert.Equal(("u-a", "user:u-a"), (rows[0].UserId, rows[0].PersonKey));
        Assert.Equal(((string?)null, "email:twee@voorbeeld.nl"), (rows[1].UserId, rows[1].PersonKey));
        Assert.Equal(((string?)null, "email:nieuw@voorbeeld.nl"), (rows[2].UserId, rows[2].PersonKey));
        Assert.Equal(PersonalAccessTexts.Duplicate, (await env.Add("u-a", null)).Error);   // one per person per service
        Assert.Equal(PersonalAccessTexts.BadEmail, (await env.Add(null, "geen adres")).Error);
        Assert.Equal(PersonalAccessTexts.UserNotFound, (await env.Add("u-onbekend", null)).Error);
        Assert.Equal(PersonalAccessTexts.NoPerson, (await env.Add(null, " ")).Error);
    }

    [Fact]
    public async Task An_open_exception_is_linked_only_by_the_address_from_the_provider_ignoring_case()
    {
        using var env = new Env();
        await env.OnlyOrganisationA();
        Assert.True((await env.Add(null, "nieuw@voorbeeld.nl", "allow")).Saved);
        var users = new SsoUsers(env.E.Factory, env.E.Time);

        // Another address: nothing is linked, the exception stays open.
        var other = await users.SignInAsync("https://idp.voorbeeld.nl", new SsoProfile("k1", "Naam Een", "ander@voorbeeld.nl", "Organisatie B", "", null));
        Assert.Null(env.Rows().Single().UserId);
        Assert.Equal("NoAccess", (await env.E.Booking.IsBookableAsync(env.E.ServiceId, Subject(other.User!))).Error);

        // The address from the provider, in other capitals: linked, with an audit line, and it applies at once.
        var r = await users.SignInAsync("https://idp.voorbeeld.nl", new SsoProfile("k2", "Naam Twee", "Nieuw@Voorbeeld.NL", "Organisatie B", "", null));
        var row = env.Rows().Single();
        Assert.Equal((r.User!.Id, "user:" + r.User.Id), (row.UserId, row.PersonKey));
        Assert.True((await env.E.Booking.IsBookableAsync(env.E.ServiceId, Subject(r.User))).Ok);
        Assert.Equal("Laptop vervangen (Test): altijd toelaten voor nieuw@voorbeeld.nl (geen einddatum)", Assert.Single(env.Audit(AuditTexts.ExceptionLinkedText)).Details);

        // An address the user changes in the app does not exist: only the sign-in sets Users.Email. A second sign-in
        // of the first user with the same address now finds nothing open.
        await users.SignInAsync("https://idp.voorbeeld.nl", new SsoProfile("k1", "Naam Een", "nieuw@voorbeeld.nl", "Organisatie B", "", null));
        Assert.Equal(r.User.Id, env.Rows().Single().UserId);
    }

    [Fact]
    public async Task An_open_exception_stays_open_when_the_user_already_has_one_for_that_service()
    {
        using var env = new Env();
        var users = new SsoUsers(env.E.Factory, env.E.Time);
        var r = await users.SignInAsync("https://idp.voorbeeld.nl", new SsoProfile("k1", "Naam", "oud@voorbeeld.nl", "Organisatie A", "", null));
        Assert.True((await env.Add(r.User!.Id, null, "deny")).Saved);
        Assert.True((await env.Add(null, "nieuw@voorbeeld.nl", "allow")).Saved);
        await users.SignInAsync("https://idp.voorbeeld.nl", new SsoProfile("k1", "Naam", "nieuw@voorbeeld.nl", "Organisatie A", "", null));
        Assert.Null(env.Rows()[1].UserId);
        Assert.Equal(PersonalAccessKind.Deny, env.Rows()[0].Kind);
    }

    [Fact]
    public async Task Limits_remark_and_end_date_are_checked()
    {
        using var env = new Env();
        using (var db = env.E.Factory.CreateDbContext())
        {
            for (var i = 0; i < PersonalAccessLimits.MaxPerService; i++)
                db.PersonalAccess.Add(new PersonalAccess { ServiceId = env.E.ServiceId, Email = $"p{i}@voorbeeld.nl", PersonKey = $"email:p{i}@voorbeeld.nl", Remark = "x", CreatedBy = "t" });
            db.SaveChanges();
        }
        Assert.Equal(PersonalAccessTexts.TooMany(200), (await env.Add(null, "extra@voorbeeld.nl")).Error);
        Assert.Equal(PersonalAccessTexts.RemarkRequired, (await env.Add(null, "extra@voorbeeld.nl", remark: "")).Error);
        Assert.Equal(PersonalAccessTexts.EndDateInPast, (await env.Add(null, "extra@voorbeeld.nl", end: "2026-10-04")).Error);
        Assert.Equal(PersonalAccessTexts.BadEndDate, (await env.Add(null, "extra@voorbeeld.nl", end: "5-10-2026")).Error);
        Assert.Equal(PersonalAccessTexts.UnknownKind, (await env.Add(null, "extra@voorbeeld.nl", kind: "maybe")).Error);
    }

    [Fact]
    public async Task Copying_a_service_does_not_take_the_exceptions_along()
    {
        using var env = new Env();
        env.User("u-a", "Organisatie A");
        Assert.True((await env.Add("u-a", null, "deny")).Saved);
        var catalog = new ServiceCatalog(env.E.Factory, env.E.Time);
        var copy = (await catalog.PrepareCopyAsync(env.E.ServiceId))!.Value;
        var (saved, _) = await catalog.SaveAsync(copy.Service, "beheerder", env.E.ServiceId, copy.Rules);
        Assert.Empty(await env.Store.ListAsync(saved!.Id));
        Assert.Single(await env.Store.ListAsync(env.E.ServiceId));
    }

    [Fact]
    public async Task Audit_lines_name_service_kind_and_person_but_never_the_remark()
    {
        using var env = new Env();
        env.User("u-a", "Organisatie A", email: "een@voorbeeld.nl", username: "gebr-a");
        env.User("u-b", "Organisatie A", email: "twee@voorbeeld.nl");
        Assert.True((await env.Add("u-a", null, "allow", remark: "Geheime reden")).Saved);
        Assert.True((await env.Add("u-b", null, "deny", remark: "Andere reden", end: "2026-12-31")).Saved);
        var id = env.Rows()[0].Id;
        Assert.True((await env.Store.UpdateAsync(env.E.ServiceId, id, new PersonalInput(null, null, "deny", "Nieuwe reden", "2026-11-30"), "beheerder2", true)).Saved);
        Assert.True((await env.Store.UpdateAsync(env.E.ServiceId, id, new PersonalInput(null, null, "deny", "Weer een reden", "2026-11-30"), "beheerder2", true)).Saved);
        Assert.True((await env.Store.DeleteAsync(env.E.ServiceId, id, "beheerder3", true)).Saved);

        var added = env.Audit(AuditTexts.ExceptionAddedText);
        Assert.Equal("Laptop vervangen (Test): altijd toelaten voor gebr-a (geen einddatum)", added[0].Details);   // user name first
        Assert.Equal("Laptop vervangen (Test): altijd weigeren voor twee@voorbeeld.nl (tot en met 2026-12-31)", added[1].Details);   // no user name: address
        var changed = env.Audit(AuditTexts.ExceptionChangedText);
        Assert.Equal("Laptop vervangen (Test): gebr-a: altijd toelaten, geen einddatum → altijd weigeren, tot en met 2026-11-30", changed[0].Details);
        Assert.Equal("Laptop vervangen (Test): gebr-a: altijd weigeren, tot en met 2026-11-30; alleen de opmerking gewijzigd", changed[1].Details);
        Assert.Equal(("beheerder3", "Laptop vervangen (Test): altijd weigeren voor gebr-a (tot en met 2026-11-30)"),
            (env.Audit(AuditTexts.ExceptionDeletedText).Single().Who, env.Audit(AuditTexts.ExceptionDeletedText).Single().Details));
        using var db = env.E.Factory.CreateDbContext();
        Assert.DoesNotContain(db.AuditLog.ToList().Select(a => a.Shown()), a => a.Details.Contains("reden", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(("beheerder", "Andere reden"), (env.Rows().Single().CreatedBy, env.Rows().Single().Remark));
    }

    // ---------- impact ----------

    [Fact]
    public async Task The_impact_counts_only_appointments_of_users_who_lose_access_and_lists_at_most_20()
    {
        using var env = new Env();
        var start = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 23; i++)
        {
            env.User($"u{i:00}", "Organisatie A");
            env.Reservation($"u{i:00}", $"Collega {i:00}", start.AddMinutes(30 * i));
        }
        env.User("u-b", "Organisatie B");
        env.Reservation("u-b", "Collega B", start.AddDays(1));          // has no access already: not counted again
        env.Reservation("USER1", "Testgebruiker", start.AddDays(2));    // no row in Users: not evaluated
        env.Reservation("USER2", "Testgebruiker", start.AddDays(2));
        env.User("u-oud", "Organisatie A");
        env.Reservation("u-oud", "Verleden", new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc));   // in the past: not counted
        await env.OnlyOrganisationA();   // u-b loses access now (no impact check in the catalog itself)

        var (rules, _) = AccessRuleValidator.Clean(new[] { Allow(C(Org, AccessOperator.Is, "Organisatie C")) });
        var impact = await env.E.Booking.GetAccessImpactAsync(env.E.ServiceId, rules, null);
        Assert.Equal((23, 20, 2), (impact.Count, impact.Listed.Count, impact.NotAssessed));
        Assert.Equal(new ImpactItem(new DateOnly(2026, 10, 12), "10:00 – 10:25", "Collega 00"), impact.Listed[0]);
        Assert.Equal("Collega 19", impact.Listed[^1].Name);

        // Unchanged rules: nobody loses access.
        var same = await env.E.Booking.GetAccessImpactAsync(env.E.ServiceId, null, null);
        Assert.Equal((0, 2), (same.Count, same.NotAssessed));
    }

    [Fact]
    public async Task Adding_always_deny_or_removing_always_allow_asks_for_confirmation_and_saves_nothing_before()
    {
        using var env = new Env();
        await env.OnlyOrganisationA();
        env.User("u-a", "Organisatie A");
        env.User("u-b", "Organisatie B");
        env.Reservation("u-a", "Collega A", new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc));
        env.Reservation("u-b", "Collega B", new DateTime(2026, 10, 12, 9, 0, 0, DateTimeKind.Utc));
        env.Reservation("USER9", "Testgebruiker", new DateTime(2026, 10, 12, 10, 0, 0, DateTimeKind.Utc));

        var ask = await env.Add("u-a", null, "deny");
        Assert.Equal((1, 1, "Collega A"), (ask.Impact!.Count, ask.Impact.NotAssessed, ask.Impact.Listed.Single().Name));
        Assert.Empty(env.Rows());
        Assert.Empty(env.Audit(AuditTexts.ExceptionAddedText));
        Assert.True((await env.Add("u-a", null, "deny", confirm: true)).Saved);

        // An "always allow" for someone without access: nobody loses access, so no question.
        Assert.True((await env.Add("u-b", null, "allow")).Saved);
        var allowId = env.Rows().Single(p => p.UserId == "u-b").Id;
        var remove = await env.Store.DeleteAsync(env.E.ServiceId, allowId, "beheerder", false);
        Assert.Equal(1, remove.Impact!.Count);
        Assert.Equal(2, env.Rows().Count);
        Assert.True((await env.Store.DeleteAsync(env.E.ServiceId, allowId, "beheerder", true)).Saved);

        // Changing "always deny" into "always allow" gives access back: no question. The appointments stay.
        var denyId = env.Rows().Single().Id;
        Assert.True((await env.Store.UpdateAsync(env.E.ServiceId, denyId, new PersonalInput(null, null, "allow", "Toch wel", null), "beheerder", false)).Saved);
        using var db = env.E.Factory.CreateDbContext();
        Assert.Equal(3, db.Reservations.Count(r => r.Status == ReservationStatus.Booked));
    }
}

/// <summary>The migration of the personal exceptions on an existing database: an empty table, and the data and the rules stay.</summary>
public class PersonalAccessMigrationTests
{
    [Fact]
    public void An_existing_database_gets_the_new_table_without_exceptions_and_keeps_its_data()
    {
        using var t = new TempDatabase();
        using (var db = t.Context())
        {
            var all = db.Database.GetMigrations().ToList();
            var previous = all[all.IndexOf(all.Single(m => m.EndsWith("_PersonalAccess"))) - 1];
            db.GetService<IMigrator>().Migrate(previous);
            db.Database.ExecuteSqlRaw("INSERT INTO Services (Name, Subtitle, Icon, Description, Instructions, SlotMinutes, ChangeDeadlineHours, ReminderDays, Active, SortOrder, ShowWithoutAccess) " +
                "VALUES ('Laptop vervangen', '', 'laptop', '', '', 25, 24, 1, 1, 1, 0)");
            db.Database.ExecuteSqlRaw("INSERT INTO ServiceAccessRules (ServiceId, Kind, SortOrder) VALUES (1, 'Allow', 1)");
            db.Database.ExecuteSqlRaw("INSERT INTO ServiceAccessConditions (RuleId, SortOrder, Attribute, Operator, \"Values\") VALUES (1, 1, 'organization', 'Is', '[\"Organisatie A\"]')");
            db.Database.ExecuteSqlRaw("INSERT INTO Reservations (Id, Sam, Name, Email, Organization, ServiceId, StartUtc, EndUtc, Status, TokenHash, CreatedUtc, ModifiedUtc) " +
                "VALUES ('11111111-1111-1111-1111-111111111111', 'ABCD', 'Naam', 'abcd@voorbeeld.nl', 'Organisatie A', 1, '2026-10-12 08:00:00', '2026-10-12 08:25:00', 0, 'X', '2026-10-05 08:00:00', '2026-10-05 08:00:00')");
        }
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, new DateTime(2026, 10, 20, 12, 0, 0));
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.NotNull(outcome.BackupPath);   // the usual copy before migrating
            Assert.Contains(outcome.Applied!, m => m.EndsWith("_PersonalAccess"));
            Assert.Empty(db.PersonalAccess);
            Assert.Equal("Organisatie A", db.ServiceAccessConditions.Single().Values.Single());
            Assert.Equal("ABCD", db.Reservations.Single().Sam);
        }
        SqliteConnection.ClearAllPools();
    }
}
