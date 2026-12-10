using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>The small corrections before release 0.1.0: local time, singular and plural, the audit line of the rules.</summary>
public class DeliveryFixesTests
{
    // ---------- local time instead of UTC ----------

    [Fact]
    public void A_moment_is_shown_in_the_time_zone_of_the_organisation_in_summer_and_winter_time()
    {
        var amsterdam = TimeZoneHelper.Find("Europe/Amsterdam");
        Assert.Equal("2026-07-01 14:30:05", LocalTime.Format(new DateTime(2026, 7, 1, 12, 30, 5, DateTimeKind.Utc), amsterdam, LocalTime.Seconds));   // UTC+2
        Assert.Equal("2026-10-31 23:40:57", LocalTime.Format(new DateTime(2026, 10, 31, 22, 40, 57, DateTimeKind.Utc), amsterdam, LocalTime.Seconds)); // UTC+1
        Assert.Equal("2026-10-31 23:40", LocalTime.Format(new DateTime(2026, 10, 31, 22, 40, 57, DateTimeKind.Unspecified), amsterdam));            // stored as UTC
        var london = TimeZoneHelper.Find("Europe/London");
        Assert.Equal("2026-07-01 13:30", LocalTime.Format(new DateTime(2026, 7, 1, 12, 30, 0, DateTimeKind.Utc), london));
        Assert.DoesNotContain("UTC", LocalTime.Format(DateTime.UtcNow, amsterdam));
    }

    // ---------- singular and plural in the fixed events ----------

    [Theory]
    [InlineData(0, "na 0 minuten")]
    [InlineData(1, "na 1 minuut")]
    [InlineData(2, "na 2 minuten")]
    [InlineData(1440, "na 1440 minuten")]
    public void Event_1900_says_minuut_or_minuten(int minutes, string expected) =>
        Assert.Equal($"Hersteld: het probleem van melding 1003 is voorbij ({expected}).", OperationalEvents.Message(OperationalEvents.Recovered, 1003, minutes));

    [Theory]
    [InlineData(0, 0, "0 afspraken wachten op Exchange en 0 afspraken zijn mislukt")]
    [InlineData(1, 1, "1 afspraak wacht op Exchange en 1 afspraak is mislukt")]
    [InlineData(2, 1, "2 afspraken wachten op Exchange en 1 afspraak is mislukt")]
    [InlineData(1, 0, "1 afspraak wacht op Exchange en 0 afspraken zijn mislukt")]
    [InlineData(12345, 2, "12345 afspraken wachten op Exchange en 2 afspraken zijn mislukt")]
    public void Event_1004_has_whole_phrases_for_every_count(int pending, int failed, string expected) =>
        Assert.Equal($"De agendakoppeling werkt al 4 uur niet: {expected}. Zie de pagina Agenda en e-mail.",
            OperationalEvents.Message(OperationalEvents.CalendarDown, 4, pending, failed));

    [Fact]
    public void A_counted_argument_that_is_not_a_number_stays_safe()
    {
        var m = OperationalEvents.Message(OperationalEvents.Recovered, 1003, "jan@example.nl");
        Assert.DoesNotContain("example", m);
        Assert.Contains(OperationalEvents.Dropped, m);
    }

    // ---------- the audit line of the rules ----------

    private static SchedulingOptions Rules() => SchedulingOptions.Standard();
    /// <summary>The changes as the tab Auditlog shows them.</summary>
    private static string Shown(AuditChanges c) => AuditEvents.RulesChanged(c).Text;
    private static readonly List<CapacityOverride> NoOverrides = [];

    [Fact]
    public void One_changed_field_gives_old_and_new()
    {
        var a = Rules(); var b = Rules();
        b.MinDaysAhead = 2;
        Assert.Equal("minimaal dagen vooruit: 1 → 2", Shown(SchedulingAudit.Describe(a, b, NoOverrides, NoOverrides)));
    }

    [Fact]
    public void Several_changed_fields_in_the_order_of_the_tab()
    {
        var a = Rules(); var b = Rules();
        b.Capacity = 6; b.MarginMinutes = 10; b.OpeningStart = "08:30"; b.OpeningEnd = "17:00"; b.MaxWeeksAhead = 12; b.HoldMinutes = 15;
        b.Breaks = [new BreakRange { From = "12:00", To = "12:45" }];
        Assert.Equal(
            "aantal plekken: 5 → 6; marge (min.): 5 → 10; opening: 09:00 → 08:30; sluiting: 16:30 → 17:00; maximaal weken vooruit: 9 → 12; vasthoudtijd (min.): 10 → 15; pauzes: 12:30-13:00 → 12:00-12:45",
            Shown(SchedulingAudit.Describe(a, b, NoOverrides, NoOverrides)));
    }

    [Fact]
    public void Nothing_changed_gives_nothing()
    {
        var o = new CapacityOverride { Id = 1, Weekday = 4, Places = 3, Reason = "Proef" };
        var same = new CapacityOverride { Id = 9, Weekday = 4, Places = 3, Reason = "Proef" };   // a new id after saving is no change
        Assert.Equal(0, SchedulingAudit.Describe(Rules(), Rules(), [o], [same]).Count);
    }

    [Fact]
    public void Empty_lists_that_fill_up_and_overrides_only_as_a_count_without_the_reason()
    {
        var a = Rules(); a.Breaks.Clear();
        var b = Rules(); b.ClosedDates = ["2026-12-25", "2026-12-24"];
        var before = new List<CapacityOverride> { new() { Date = new DateOnly(2026, 12, 1), Places = 2, Reason = "Studiedag Jan" } };
        var after = new List<CapacityOverride> { new() { Date = new DateOnly(2026, 12, 1), Places = 2, Reason = "Studiedag Jan" }, new() { Weekday = 1, Places = 0, Reason = "dicht" } };
        var line = Shown(SchedulingAudit.Describe(a, b, before, after));
        Assert.Equal("pauzes: (geen) → 12:30-13:00; gesloten dagen: (geen) → 2026-12-24, 2026-12-25; afwijkingen: 1 → 2", line);
        Assert.DoesNotContain("Studiedag", line);
        var changed = new List<CapacityOverride> { new() { Date = new DateOnly(2026, 12, 1), Places = 1, Reason = "Studiedag Jan" } };
        Assert.Equal("afwijkingen: 1 gewijzigd", Shown(SchedulingAudit.Describe(Rules(), Rules(), before, changed)));
    }

    [Fact]
    public void A_very_long_line_is_cut_with_an_ellipsis()
    {
        var a = Rules(); var b = Rules();
        b.ClosedDates = Enumerable.Range(0, 500).Select(i => new DateOnly(2027, 1, 1).AddDays(i).ToString("yyyy-MM-dd")).ToList();
        var line = Shown(SchedulingAudit.Describe(a, b, NoOverrides, NoOverrides));
        Assert.Equal(AuditTexts.RulesMaxLength, line.Length);
        Assert.EndsWith("…", line);
    }

    [Fact]
    public async Task Saving_writes_only_the_changes_and_nothing_when_nothing_changed()
    {
        using var e = new TestEnv();
        var settings = new SchedulingSettings(e.Factory, Options.Create(SchedulingOptions.Standard()));
        await settings.EnsureStoredAsync("test");
        async Task<List<AuditEntry>> Lines()
        {
            using var db = e.Factory.CreateDbContext();
            return (await db.AuditLog.Where(x => x.Action == AuditKeys.RulesChanged).OrderBy(x => x.Id).ToListAsync()).Select(x => x.Shown()).ToList();
        }
        var changed = SchedulingOptions.Standard(); changed.MinDaysAhead = 2;
        await settings.SaveAsync(changed, [], "beheerder1");
        Assert.Equal("minimaal dagen vooruit: 1 → 2", Assert.Single(await Lines()).Details);
        var same = SchedulingOptions.Standard(); same.MinDaysAhead = 2;
        await settings.SaveAsync(same, [], "beheerder1");
        Assert.Single(await Lines());   // nothing changed: no new line
        var back = SchedulingOptions.Standard();
        await settings.SaveAsync(back, [], "beheerder1");
        Assert.Equal("minimaal dagen vooruit: 2 → 1", (await Lines())[^1].Details);
    }
}
