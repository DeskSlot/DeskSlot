using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>One step of start times for all services (5, 10, 15, 20 or 30 minutes, default 15).</summary>
public class StartStepTests
{
    private static readonly DateOnly Monday = new(2026, 10, 12);
    private const string Message = "De stap voor begintijden moet 5, 10, 15, 20 of 30 minuten zijn.";

    [Theory]
    [InlineData(5, true)]
    [InlineData(10, true)]
    [InlineData(15, true)]
    [InlineData(20, true)]
    [InlineData(30, true)]
    [InlineData(0, false)]
    [InlineData(25, false)]
    [InlineData(60, false)]
    [InlineData(-15, false)]
    public void Only_the_five_choices_are_valid(int step, bool ok)
    {
        var o = SchedulingOptions.Standard();
        o.StartStepMinutes = step;
        var errors = RulesValidator.Validate(o);
        Assert.Equal(ok, !errors.Contains(Message));
        if (ok) Assert.Empty(errors);
    }

    [Fact]
    public void The_audit_line_names_only_the_changed_step()
    {
        var a = SchedulingOptions.Standard(); var b = SchedulingOptions.Standard();
        b.StartStepMinutes = 30;
        Assert.Equal("stap voor begintijden (min.): 15 → 30", AuditEvents.RulesChanged(SchedulingAudit.Describe(a, b, [], [])).Text);
    }

    [Fact]
    public async Task With_one_place_a_laptop_at_09_00_blocks_09_15_and_09_30_but_not_09_45()
    {
        using var e = new TestEnv();
        e.Opt.Capacity = 1;
        int laptop;
        using (var db = e.Factory.CreateDbContext())
        {
            var s = new Service { Name = "Laptop 40", Subtitle = "Test", Icon = "laptop", SlotMinutes = 40, ChangeDeadlineHours = 24, Active = true };
            db.Services.Add(s);
            db.SaveChanges();
            laptop = s.Id;
        }
        DateTime At(int h, int m) => TimeZoneInfo.ConvertTimeToUtc(Monday.ToDateTime(new TimeOnly(h, m)), e.Tz);
        var h0 = await e.Booking.CreateHoldAsync("AAAA", laptop, At(9, 0), null);
        Assert.True(h0.Ok, h0.Error);
        Assert.True((await e.Booking.BookAsync(h0.HoldId, "AAAA", "Naam", "aaaa@voorbeeld.nl", "Organisatie")).Ok);

        // 09:00-09:40 plus a margin of 5: occupied until 09:45.
        var free = (await e.Booking.GetAvailableSlotsAsync(laptop, Monday, "BBBB")).Select(s => s.StartUtc).ToList();
        Assert.DoesNotContain(At(9, 15), free);
        Assert.DoesNotContain(At(9, 30), free);
        Assert.Contains(At(9, 45), free);
        Assert.Equal("SlotNotAvailable", (await e.Booking.CreateHoldAsync("BBBB", laptop, At(9, 30), null)).Error);
        Assert.True((await e.Booking.CreateHoldAsync("BBBB", laptop, At(9, 45), null)).Ok);
    }

    [Fact]
    public async Task A_start_off_the_step_is_refused_when_holding()
    {
        using var e = new TestEnv();
        var off = TimeZoneInfo.ConvertTimeToUtc(Monday.ToDateTime(new TimeOnly(9, 25)), e.Tz);
        Assert.Equal("SlotNotAvailable", (await e.Booking.CreateHoldAsync("AAAA", e.ServiceId, off, null)).Error);
    }

    [Fact]
    public async Task An_appointment_at_an_old_time_stays_in_the_list_and_the_grid_and_is_no_conflict()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:25", "Oude Tijd");   // made under the old grid of 25 + 5; off the step of 15
        var (o, _) = await env.Get(Monday);
        Assert.Contains(o.Lines, l => l.Entry.Name == "Oude Tijd");
        var row = o.Grid.Rows.Single(r => r.Time == "09:25");
        Assert.Contains("Oude Tijd", row.Cells[0]);

        var report = (await new PeriodReportStore(env.E.Factory, new StaticSchedulingOptions(env.E.Opt), env.E.Booking, env.E.Time).ConflictsAsync()).Report!;
        Assert.DoesNotContain(report.Lines, l => l.Name == "Oude Tijd");
    }

    [Fact]
    public void Conflicts_check_the_break_and_the_hours_on_the_appointment_itself()
    {
        var opt = SchedulingOptions.Standard();   // 09:00-16:30, break 12:30-13:00
        var tz = TimeZoneHelper.Find(opt.TimeZoneId);
        var svc = new Service { Id = 1, Name = "Laptop", SlotMinutes = 25 };
        ReportEntry Entry(string time, string name)
        {
            var start = TimeZoneInfo.ConvertTimeToUtc(Monday.ToDateTime(TimeOnly.Parse(time)), tz);
            return new ReportEntry(Guid.NewGuid(), start, start.AddMinutes(25), 1, ReservationStatus.Booked, name, "Organisatie A", "U" + name, start);
        }
        var booked = new[] { Entry("09:25", "Oud"), Entry("12:20", "Pauze"), Entry("08:40", "Vroeg"), Entry("16:10", "Laat") };
        var report = PeriodReportBuilder.Conflicts(Monday, booked, new Dictionary<int, Service> { [1] = svc },
            new HashSet<(DateOnly, string)>(), opt, tz, []);
        Assert.DoesNotContain(report.Lines, l => l.Name == "Oud");
        Assert.Equal([ConflictKind.Pause], report.Lines.Single(l => l.Name == "Pauze").Kinds);
        Assert.Equal([ConflictKind.OutsideHours], report.Lines.Single(l => l.Name == "Vroeg").Kinds);
        Assert.Equal([ConflictKind.OutsideHours], report.Lines.Single(l => l.Name == "Laat").Kinds);
    }
}
