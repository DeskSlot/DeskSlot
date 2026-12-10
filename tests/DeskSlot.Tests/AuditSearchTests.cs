using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>Searching the audit log: the kinds per area, the filter and the reading.</summary>
public class AuditSearchRulesTests
{
    [Fact]
    public void Every_key_has_an_area_and_a_name_and_is_in_exactly_one_option()
    {
        foreach (var key in AuditKeys.All)
        {
            Assert.NotNull(AuditSearchRules.AreaOf(key));
            Assert.False(string.IsNullOrWhiteSpace(AuditSearchRules.NameOf(key)), key);
        }
        var inOptions = AuditSearchRules.Groups.SelectMany(g => g.Kinds).SelectMany(k => k.Keys).ToList();
        Assert.Equal(AuditKeys.All.Order(), inOptions.Order());
        Assert.Equal(AuditSearchRules.OldCode, AuditSearchRules.Groups[^1].Code);
        // Kinds with the same Dutch name are one choice.
        var rateLimited = AuditSearchRules.Groups.Single(g => g.Code == "login").Kinds.Single(k => k.Keys.Contains(AuditKeys.LoginRateLimited));
        Assert.Equal(AuditSearchRules.NameOf(AuditKeys.LoginRateLimited), rateLimited.Label);
        Assert.Equal("auditlog geëxporteerd", AuditSearchRules.NameOf(AuditKeys.AuditLogExported));
        // The number per minute of all mails has its own kind in the area of agenda en e-mail.
        Assert.Equal("mail", AuditSearchRules.AreaOf(AuditKeys.MailPerMinuteChanged));
        Assert.Equal("maximumaantal mails gewijzigd", AuditSearchRules.NameOf(AuditKeys.MailPerMinuteChanged));
        Assert.Contains(AuditSearchRules.Groups.Single(g => g.Code == "mail").Kinds, k => k.Keys.Contains(AuditKeys.MailPerMinuteChanged));
    }

    [Fact]
    public void The_filter_checks_period_kinds_who_and_lengths()
    {
        var (f, error) = AuditSearchRules.Parse(false, "2026-11-01", "2026-11-12", [AuditKeys.LoginSucceeded, AuditSearchRules.OldCode], "system", "  jan ", "");
        Assert.Null(error);
        Assert.Equal(new DateOnly(2026, 11, 1), f!.From);
        Assert.Contains(AuditKeys.LoginSucceeded, f.Keys);
        Assert.True(f.Old);
        Assert.Equal(AuditWho.System, f.WhoFixed);
        Assert.Equal("jan", f.WhoText);
        Assert.Null(f.Search);
        Assert.True(f.InDotNet);

        Assert.Equal(AuditListTexts.BadPeriod, AuditSearchRules.Parse(false, "", "2026-11-12", null, null, null, null).Error);
        Assert.Equal(BookingListTexts.FromAfterTo, AuditSearchRules.Parse(false, "2026-11-13", "2026-11-12", null, null, null, null).Error);
        Assert.Equal(AuditListTexts.BadKinds, AuditSearchRules.Parse(true, null, null, ["geen.sleutel"], null, null, null).Error);
        Assert.Equal(AuditListTexts.BadWho, AuditSearchRules.Parse(true, null, null, null, "baas", null, null).Error);
        Assert.NotNull(AuditSearchRules.Parse(true, null, null, null, null, null, new string('x', 101)).Error);
        Assert.True(AuditSearchRules.Parse(true, null, null, null, null, null, null).Filter!.All);
    }

    [Fact]
    public void A_fixed_who_also_finds_the_old_dutch_word()
    {
        Assert.Contains("~system", AuditSearchRules.StoredWho(AuditWho.System));
        Assert.Contains("systeem", AuditSearchRules.StoredWho(AuditWho.System));
        Assert.Contains("opdrachtregel", AuditSearchRules.StoredWho(AuditWho.CommandLine));
    }

    [Fact]
    public void The_appointments_of_a_line_one_or_a_list_never_a_count_or_an_old_line()
    {
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        Assert.Equal([id], AuditSearchRules.ReservationsOf(Audit.Entry(AuditWho.System, AuditEvents.InvitationSent(id))));
        Assert.Equal([id], AuditSearchRules.ReservationsOf(Audit.Entry("balie", AuditEvents.DeskCancelled([id], AuditCancelMail.Pending))));
        Assert.Equal([id, other], AuditSearchRules.ReservationsOf(Audit.Entry("balie", AuditEvents.AttendanceAll([id, other]))));
        Assert.Empty(AuditSearchRules.ReservationsOf(new AuditEntry { Who = "systeem", Action = "afspraak geboekt", Details = "reservation " + id }));
        // "reservations" as a number (the opschoontaak, a deleted service) is a count, not a list.
        Assert.Empty(AuditSearchRules.ReservationsOf(new AuditEntry { Who = AuditWho.System, Action = AuditKeys.ServiceDeleted, Details = "{\"service\":\"x\",\"reservations\":3}" }));
    }

    [Fact]
    public void The_user_of_a_line_only_for_the_keys_with_an_internal_id()
    {
        const string id = "1592b1e5-0000-4000-8000-000000000001";
        Assert.Equal(id, AuditSearchRules.UserOf(Audit.Entry("beheerder", AuditEvents.UserRoleChanged(id, Roles.User, Roles.Desk))));
        Assert.Equal(id, AuditSearchRules.UserOf(Audit.Entry("beheerder", AuditEvents.UserBlocked(id, false))));
        Assert.Equal(id, AuditSearchRules.UserOf(Audit.Entry(AuditWho.Sso, AuditEvents.SsoRefusedBlocked(id))));
        // A local account holds a name, not an id.
        Assert.Null(AuditSearchRules.UserOf(Audit.Entry(AuditWho.CommandLine, AuditEvents.AccountCreatedOrReset("beheerder"))));
        Assert.Equal("jan.jansen (id 1592b1e5)", AuditSearchRules.UserText("jan.jansen", "Jan Jansen", id));
        Assert.Equal("Jan Jansen (id 1592b1e5)", AuditSearchRules.UserText(null, "Jan Jansen", id));
    }

    // Every event with an appointment id or a user id: the column finds it, so no kind is forgotten.
    public static TheoryData<string> EventsWithIds()
    {
        var d = new TheoryData<string>();
        foreach (var m in typeof(AuditEvents).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.ReturnType == typeof(AuditEvent)))
            if (m.GetParameters().Any(p => p.ParameterType == typeof(Guid) || p.ParameterType == typeof(IEnumerable<Guid>) || p.Name == "userId"))
                d.Add(m.Name);
        return d;
    }

    [Theory]
    [MemberData(nameof(EventsWithIds))]
    public void Every_event_with_an_id_gets_the_column(string name)
    {
        var id = Guid.NewGuid();
        foreach (var m in typeof(AuditEvents).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name && m.ReturnType == typeof(AuditEvent)))
        {
            var args = m.GetParameters().Select(p =>
                p.ParameterType == typeof(Guid) ? id
                : p.ParameterType == typeof(IEnumerable<Guid>) ? new[] { id }
                : p.Name == "userId" ? id.ToString("D")
                : p.ParameterType == typeof(string) ? "x"
                : p.ParameterType == typeof(bool) ? true
                : p.ParameterType.IsEnum ? Enum.GetValues(p.ParameterType).GetValue(0)
                : (object?)null).ToArray();
            var entry = Audit.Entry("beheerder", (AuditEvent)m.Invoke(null, args)!);
            if (m.GetParameters().Any(p => p.Name == "userId")) Assert.Equal(id.ToString("D"), AuditSearchRules.UserOf(entry));
            else Assert.Equal([id], AuditSearchRules.ReservationsOf(entry));
        }
    }

    [Fact]
    public void The_file_name_holds_only_dates()
    {
        var f = AuditSearchRules.Parse(false, "2026-10-14", "2026-11-12", null, null, "jan", "geheim").Filter!;
        Assert.Equal("deskslot-auditlog-2026-10-14-2026-11-12.xlsx", AuditSearchRules.FileName(f, "xlsx"));
        Assert.Equal("deskslot-auditlog-alle.csv", AuditSearchRules.FileName(AuditSearchRules.Parse(true, null, null, null, null, null, null).Filter!));
    }

    [Fact]
    public void The_export_line_never_holds_the_search_text_or_the_name()
    {
        var shown = Audit.Entry("beheerder", AuditEvents.AuditLogExported(new DateOnly(2026, 10, 14), new DateOnly(2026, 11, 12), ["lokale login"], true, true, 3, "xlsx")).Shown();
        Assert.Equal("auditlog geëxporteerd", shown.Action);
        Assert.Equal("periode: 2026-10-14 tot en met 2026-11-12; soorten: lokale login; met filter op wie; met zoekterm; 3 regels; Excel (.xlsx)", shown.Details);
    }
}

public class AuditLogStoreTests
{
    private static AuditLogStore Store(TestEnv e) => new(e.Factory, new StaticSchedulingOptions(e.Opt));

    private static AuditFilter Filter(bool all = true, string? from = null, string? to = null, string[]? kinds = null, string? who = null, string? whoText = null, string? search = null) =>
        AuditSearchRules.Parse(all, from, to, kinds, who, whoText, search).Filter!;

    private static void Add(TestEnv e, params AuditEntry[] lines)
    {
        using var db = e.Factory.CreateDbContext();
        db.AuditLog.AddRange(lines);
        db.SaveChanges();
    }

    private static AuditEntry Line(string who, AuditEvent ev, DateTime when) => Audit.Entry(who, ev, when);

    [Fact]
    public async Task Filters_on_period_kind_old_lines_and_who_newest_first()
    {
        using var e = new TestEnv();
        var t = new DateTime(2026, 11, 10, 9, 0, 0, DateTimeKind.Utc);
        Add(e,
            Line("beheerder", AuditEvents.LoginSucceeded(), t),
            Line("jan.jansen", AuditEvents.PasswordChanged(), t.AddMinutes(1)),
            Line(AuditWho.System, AuditEvents.ReminderRun(1, 0, 0), t.AddMinutes(2)),
            new AuditEntry { WhenUtc = t.AddMinutes(3), Who = "systeem", Action = "back-up gemaakt", Details = "oude regel" },
            Line("beheerder", AuditEvents.LoginSucceeded(), t.AddDays(-40)));
        var store = Store(e);

        var all = await store.PageAsync(Filter(), 1);
        Assert.Equal(5, all.Total);
        Assert.Equal("back-up gemaakt", all.Rows[0].Action);   // newest first, the old line as it is
        Assert.Equal("2026-11-10 10:03:00", all.Rows[0].Time);  // local time (Amsterdam), with seconds

        Assert.Equal(4, (await store.PageAsync(Filter(false, "2026-11-01", "2026-11-10"), 1)).Total);
        Assert.Equal(2, (await store.PageAsync(Filter(kinds: [AuditKeys.LoginSucceeded]), 1)).Total);
        var old = await store.PageAsync(Filter(kinds: [AuditSearchRules.OldCode]), 1);
        Assert.Equal("oude regel", Assert.Single(old.Rows).Details);
        // "systeem" finds the key of the system and the old Dutch word.
        Assert.Equal(2, (await store.PageAsync(Filter(who: "system"), 1)).Total);
        Assert.Equal(1, (await store.PageAsync(Filter(whoText: "JAN"), 1)).Total);
        Assert.Equal(1, (await store.PageAsync(Filter(search: "WACHTWOORD"), 1)).Total);
        Assert.Equal(1, await store.CountAsync(Filter(search: "oude regel")));
    }

    [Fact]
    public async Task Pages_of_fifty_with_and_without_a_text_filter_and_the_export_streams_everything()
    {
        using var e = new TestEnv();
        var t = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
        Add(e, Enumerable.Range(0, 120).Select(i => Line(i % 2 == 0 ? "beheerder" : "balie", AuditEvents.LoginSucceeded(), t.AddMinutes(i))).ToArray());
        var store = Store(e);
        var p3 = await store.PageAsync(Filter(), 3);
        Assert.Equal(120, p3.Total);
        Assert.Equal(20, p3.Rows.Count);
        var text = await store.PageAsync(Filter(whoText: "balie"), 2);
        Assert.Equal(60, text.Total);
        Assert.Equal(10, text.Rows.Count);
        Assert.All(text.Rows, r => Assert.Equal("balie", r.Who));
        var streamed = new List<AuditRow>();
        await foreach (var r in store.StreamAsync(Filter())) streamed.Add(r);
        Assert.Equal(120, streamed.Count);
    }

    [Fact]
    public async Task The_column_Afspraak_names_service_date_and_time_without_a_name_and_says_when_it_is_gone()
    {
        using var e = new TestEnv();
        var r = await e.BookFor("ABCD", e.Slot(2));
        Assert.True(r.Ok, r.Error);
        var r2 = await e.BookFor("EFGH", e.Slot(4));
        Assert.True(r2.Ok, r2.Error);
        var gone = Guid.NewGuid();
        var t = new DateTime(2026, 10, 6, 9, 0, 0, DateTimeKind.Utc);
        Add(e, Line(AuditWho.System, AuditEvents.InvitationSent(r.Reservation!.Id), t),
            Line(AuditWho.System, AuditEvents.InvitationSent(gone), t.AddMinutes(1)),
            Line("balie", AuditEvents.DeskCancelled([r.Reservation.Id], AuditCancelMail.Pending), t.AddMinutes(2)),
            Line("balie", AuditEvents.AttendanceAll([r.Reservation.Id, r2.Reservation!.Id]), t.AddMinutes(3)),
            Line("balie", AuditEvents.AttendanceAll([r.Reservation.Id, gone]), t.AddMinutes(4)));
        var rows = (await Store(e).PageAsync(Filter(), 1)).Rows;
        Assert.Equal("", rows[0].Appointment);   // several, one of them gone: nothing
        Assert.Equal("maandag 12 oktober 2026, 2 afspraken", rows[1].Appointment);   // several on one day
        var one = "Laptop vervangen (Test), maandag 12 oktober 2026 " + rows[4].Appointment[^5..];
        Assert.Equal(one, rows[2].Appointment);   // a list with exactly one (cancelled by the desk)
        Assert.Equal(AuditListTexts.AppointmentGone, rows[3].Appointment);
        Assert.Equal(one, rows[4].Appointment);
        Assert.All(rows, x => Assert.DoesNotContain("ABCD", x.Appointment));
        Assert.All(rows, x => Assert.Equal("", x.User));
        // The search also looks in the column Afspraak.
        Assert.Equal(3, await Store(e).CountAsync(Filter(search: "12 oktober")));
    }

    [Fact]
    public async Task The_column_Gebruiker_names_the_user_with_the_short_id_and_says_when_it_is_gone()
    {
        using var e = new TestEnv();
        const string known = "1592b1e5-0000-4000-8000-000000000001", nameOnly = "2a3b4c5d-0000-4000-8000-000000000002", gone = "3f000000-0000-4000-8000-000000000003";
        using (var db = e.Factory.CreateDbContext())
        {
            db.Users.Add(new AppUser { Id = known, DisplayName = "Jan Jansen", Username = "jan.jansen", Email = "jan@voorbeeld.nl" });
            db.Users.Add(new AppUser { Id = nameOnly, DisplayName = "Anna de Vries", Email = "anna@voorbeeld.nl" });
            db.SaveChanges();
        }
        var t = new DateTime(2026, 11, 10, 9, 0, 0, DateTimeKind.Utc);
        Add(e, Line("beheerder", AuditEvents.UserRoleChanged(known, Roles.User, Roles.Desk), t),
            Line("beheerder", AuditEvents.UserBlocked(nameOnly, true), t.AddMinutes(1)),
            Line("beheerder", AuditEvents.UserBlocked(gone, false), t.AddMinutes(2)),
            Line(AuditWho.CommandLine, AuditEvents.AccountCreatedOrReset("beheerder"), t.AddMinutes(3)));
        var rows = (await Store(e).PageAsync(Filter(), 1)).Rows;
        Assert.Equal("", rows[0].User);   // a local account: the name is in the details already
        Assert.Equal(AuditListTexts.UserGone, rows[1].User);
        Assert.Equal("Anna de Vries (id 2a3b4c5d)", rows[2].User);
        Assert.Equal("jan.jansen (id 1592b1e5)", rows[3].User);
        Assert.DoesNotContain("jan@", rows[3].User);
        // The search finds the user name and the short id; "Naam bevat" is only about wie.
        Assert.Equal(1, await Store(e).CountAsync(Filter(search: "JAN.JANSEN")));
        Assert.Equal(1, await Store(e).CountAsync(Filter(search: "2a3b4c5d")));
        Assert.Equal(0, await Store(e).CountAsync(Filter(whoText: "jan.jansen")));
        // The export has the column too.
        Assert.Equal(["Tijdstip", "Wie", "Soort", "Details", "Gebruiker", "Afspraak"], AuditTable.Columns);
        Assert.Equal("jan.jansen (id 1592b1e5)", AuditTable.Values(rows[3])[4]);
        // Nothing changed in the database.
        using var check = e.Factory.CreateDbContext();
        Assert.All(check.AuditLog.AsNoTracking().ToList(), l => Assert.DoesNotContain("jan.jansen", l.Details));
    }
}
