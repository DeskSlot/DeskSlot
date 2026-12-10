using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>An environment for the day overview: a database with two services and appointments written directly.</summary>
internal sealed class DayEnv : IDisposable
{
    public TestEnv E { get; } = new();
    public DayOverviewStore Store { get; }
    public int Laptop => E.ServiceId;
    public int Phone { get; }

    public DayEnv()
    {
        Store = new DayOverviewStore(E.Factory, new StaticSchedulingOptions(E.Opt), E.Time);
        using var db = E.Factory.CreateDbContext();
        var phone = new Service { Name = "Telefoon vervangen", Subtitle = "", SlotMinutes = 15, Active = true, SortOrder = 1 };
        db.Services.Add(phone);
        db.SaveChanges();
        Phone = phone.Id;
    }

    /// <summary>An appointment at a local time on a day, with an optional state in the calendar outbox.</summary>
    public Guid Add(DateOnly day, string localTime, string name, int? service = null, ReservationStatus status = ReservationStatus.Booked,
        CalendarSyncState? sync = null, int minutes = 25, string organization = "Organisatie A")
    {
        var start = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.Parse(localTime)), E.Tz);
        var r = new Reservation
        {
            Id = Guid.NewGuid(), Sam = "U" + Guid.NewGuid().ToString("N")[..8], Name = name, Email = "collega@voorbeeld.nl", Organization = organization,
            ServiceId = service ?? Laptop, StartUtc = start, EndUtc = start.AddMinutes(minutes), Status = status, TokenHash = Guid.NewGuid().ToString("N"),
            CreatedUtc = start, ModifiedUtc = start
        };
        using var db = E.Factory.CreateDbContext();
        db.Reservations.Add(r);
        if (sync is { } s) db.CalendarSync.Add(new CalendarSync { ReservationId = r.Id, State = s, NextAttemptUtc = start, UpdatedUtc = start });
        db.SaveChanges();
        return r.Id;
    }

    public void Cancel(Guid id)
    {
        using var db = E.Factory.CreateDbContext();
        db.Reservations.Single(r => r.Id == id).Status = ReservationStatus.Cancelled;
        db.SaveChanges();
    }

    public Task<(DayOverview Overview, IReadOnlyList<DayService> Choices)> Get(DateOnly day, params int[] filter) =>
        Store.GetAsync(day, filter.ToHashSet());

    public void Dispose() => E.Dispose();
}

public class DayOverviewTests
{
    private static readonly DateOnly Monday = new(2026, 10, 12);

    [Fact]
    public async Task The_day_is_sorted_early_to_late_and_cancelled_appointments_are_left_out()
    {
        using var env = new DayEnv();
        env.Add(Monday, "10:00", "Collega Laat");
        env.Add(Monday, "09:00", "Collega Vroeg", env.Phone);
        env.Add(Monday, "09:00", "Collega Ook", env.Laptop);
        env.Cancel(env.Add(Monday, "09:30", "Collega Geannuleerd"));
        env.Add(Monday.AddDays(1), "09:00", "Collega Morgen");

        var (o, _) = await env.Get(Monday);
        Assert.Equal(new[] { "Collega Ook", "Collega Vroeg", "Collega Laat" }, o.Lines.Select(l => l.Entry.Name));
        Assert.Equal("09:00 – 09:25", o.Lines[0].Time);
        Assert.Equal("Laptop vervangen (Test)", o.Lines[0].ServiceLabel);
        Assert.False(o.Empty);
        Assert.False(o.Closed);
        Assert.DoesNotContain(o.Lines, l => l.Entry.Name == "Collega Geannuleerd");
    }

    [Fact]
    public async Task A_filter_shows_only_the_chosen_services_but_the_choices_stay_complete()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Laptop");
        env.Add(Monday, "09:00", "Collega Telefoon", env.Phone);
        var (o, choices) = await env.Get(Monday, env.Phone);
        Assert.True(o.Filtered);
        Assert.Equal(new[] { "Collega Telefoon" }, o.Lines.Select(l => l.Entry.Name));
        Assert.Equal(new[] { env.Phone }, o.Shown.Select(s => s.Id));
        Assert.Equal(2, choices.Count);
        var (all, _) = await env.Get(Monday);
        Assert.False(all.Filtered);
        Assert.Equal(2, all.Lines.Count);
    }

    [Fact]
    public async Task A_service_without_appointments_has_an_empty_block()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Laptop");
        var (o, _) = await env.Get(Monday);
        Assert.Empty(o.Blocks.Single(b => b.Service.Id == env.Phone).Lines);
        Assert.Single(o.Blocks.Single(b => b.Service.Id == env.Laptop).Lines);
    }

    [Fact]
    public async Task An_inactive_service_with_an_appointment_is_still_shown()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Archief");
        using (var db = env.E.Factory.CreateDbContext()) { db.Services.Single(s => s.Id == env.Laptop).Active = false; db.SaveChanges(); }
        var (o, choices) = await env.Get(Monday);
        Assert.Contains(choices, s => s.Id == env.Laptop);
        Assert.Single(o.Lines);
        var (other, otherChoices) = await env.Get(Monday.AddDays(1));
        Assert.DoesNotContain(otherChoices, s => s.Id == env.Laptop);
        Assert.True(other.Empty);
    }

    [Fact]
    public async Task An_appointment_not_yet_in_the_desk_calendar_is_marked()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Wacht", sync: CalendarSyncState.Pending);
        env.Add(Monday, "09:30", "Collega Mislukt", sync: CalendarSyncState.Failed);
        env.Add(Monday, "10:00", "Collega Verstuurd", sync: CalendarSyncState.Synced);
        env.Add(Monday, "10:30", "Collega Zonder");
        var (o, _) = await env.Get(Monday);
        Assert.Equal(new[] { CalendarMark.Waiting, CalendarMark.Failed, CalendarMark.None, CalendarMark.None }, o.Lines.Select(l => l.Entry.Mark));
        Assert.Equal("Geboekt (nog niet in de agenda)", ReportTexts.StatusText(ReservationStatus.Booked, CalendarMark.Waiting));
        Assert.Equal("Verschenen", ReportTexts.StatusText(ReservationStatus.Attended, CalendarMark.None));
    }

    [Fact]
    public async Task A_new_appointment_shows_at_the_next_read_without_cache()
    {
        using var env = new DayEnv();
        Assert.True((await env.Get(Monday)).Overview.Empty);
        var id = env.Add(Monday, "09:00", "Collega Nieuw");
        Assert.Single((await env.Get(Monday)).Overview.Lines);
        env.Cancel(id);
        Assert.True((await env.Get(Monday)).Overview.Empty);
    }

    [Fact]
    public async Task A_day_without_appointments_is_empty_and_open()
    {
        using var env = new DayEnv();
        var (o, _) = await env.Get(Monday);
        Assert.True(o.Empty);
        Assert.False(o.Closed);
        Assert.NotEmpty(o.Grid.Rows);   // the empty grid of the day, with its breaks
        Assert.Contains(o.Grid.Rows, r => r.Kind == GridRowKind.Pause && r.Time == "12:30 – 13:00");
    }

    [Fact]
    public async Task A_closed_day_says_so_with_its_reason()
    {
        using var env = new DayEnv();
        env.E.Opt.ClosedDates.Add("2026-10-13");
        Assert.Equal((true, ""), DayOverviewBuilder.ClosedDay(new DateOnly(2026, 10, 13), env.E.Opt, new List<CapacityOverride>()));
        Assert.Equal((true, ""), DayOverviewBuilder.ClosedDay(new DateOnly(2026, 10, 17), env.E.Opt, new List<CapacityOverride>()));   // Saturday
        env.E.AddOverride(new CapacityOverride { Date = new DateOnly(2026, 10, 14), Places = 0, Reason = "Studiedag" });
        var (o, _) = await env.Get(new DateOnly(2026, 10, 14));
        Assert.True(o.Closed);
        Assert.Equal("Studiedag", o.ClosedReason);
        Assert.Equal("De balie is gesloten: Studiedag.", ReportTexts.ClosedText(o.ClosedReason));
        Assert.Equal("De balie is gesloten.", ReportTexts.ClosedText(""));
        Assert.Empty(o.Grid.Rows);
        Assert.True((await env.Get(new DateOnly(2026, 10, 13))).Overview.Closed);
    }

    [Fact]
    public async Task A_closed_part_of_the_day_is_marked_in_the_grid()
    {
        using var env = new DayEnv();
        env.E.AddOverride(new CapacityOverride { Date = Monday, From = new TimeOnly(14, 0), Places = 0, Reason = "Overleg" });
        var (o, _) = await env.Get(Monday);
        Assert.False(o.Closed);
        Assert.Contains(o.Grid.Rows, r => r.Kind == GridRowKind.Closed && r.Time == "14:00");
        Assert.DoesNotContain(o.Grid.Rows, r => r.Kind == GridRowKind.Closed && string.CompareOrdinal(r.Time, "14:00") < 0);
    }

    [Fact]
    public async Task The_grid_has_names_per_service_totals_and_the_taken_places_of_all_services()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Een");
        env.Add(Monday, "09:00", "Collega Twee");
        env.Add(Monday, "09:00", "Collega Drie", env.Phone, minutes: 15);
        var (o, _) = await env.Get(Monday, env.Laptop);
        var row = o.Grid.Rows.Single(r => r.Time == "09:00");
        Assert.Equal(new[] { "Collega Een", "Collega Twee" }, row.Cells[0]);
        Assert.Equal(3, row.Occupied);   // the phone appointment also takes a place
        Assert.Equal(5, row.Places);
        Assert.Equal(new[] { 2 }, o.Grid.Totals);
    }

    [Fact]
    public async Task A_day_in_the_past_is_shown_within_the_retention_period_and_not_beyond()
    {
        using var env = new DayEnv();
        var past = new DateOnly(2026, 3, 2);
        env.Add(past, "09:00", "Collega Vroeger");
        var (o, _) = await env.Get(past);
        Assert.Single(o.Lines);
        Assert.False(o.OutsideRetention);

        var old = new DateOnly(2025, 10, 3);   // more than one year before "today"
        env.Add(old, "09:00", "Collega Te Oud");
        var (gone, _) = await env.Get(old);
        Assert.True(gone.OutsideRetention);
        Assert.True(gone.Empty);
        Assert.Empty(gone.Grid.Rows);
        Assert.True(DayReportRules.WithinRetention(new DateOnly(2025, 10, 5), new DateOnly(2026, 10, 5)));
    }

    [Fact]
    public async Task Times_follow_the_time_zone_also_around_the_change_to_winter_time()
    {
        using var env = new DayEnv();
        env.Add(new DateOnly(2026, 10, 23), "09:00", "Collega Zomer");   // CEST, UTC+2
        env.Add(new DateOnly(2026, 10, 26), "09:00", "Collega Winter");  // CET, UTC+1
        var (summer, _) = await env.Get(new DateOnly(2026, 10, 23));
        var (winter, _) = await env.Get(new DateOnly(2026, 10, 26));
        Assert.Equal("09:00 – 09:25", summer.Lines.Single().Time);
        Assert.Equal("09:00 – 09:25", winter.Lines.Single().Time);
        Assert.Contains(winter.Grid.Rows, r => r.Time == "09:00" && r.Cells[0].Contains("Collega Winter"));
        Assert.Equal(7, summer.Lines.Single().Entry.StartUtc.Hour);
        Assert.Equal(8, winter.Lines.Single().Entry.StartUtc.Hour);
    }

    [Fact]
    public void The_next_workday_skips_weekends_and_closed_days_and_the_file_name_has_no_personal_data()
    {
        var opt = SchedulingOptions.Standard();
        Assert.Equal(new DateOnly(2026, 10, 19), DayReportRules.NextWorkday(new DateOnly(2026, 10, 16), opt));   // Friday -> Monday
        opt.ClosedDates.Add("2026-10-19");
        Assert.Equal(new DateOnly(2026, 10, 20), DayReportRules.NextWorkday(new DateOnly(2026, 10, 16), opt));
        Assert.Equal("afspraken-2026-10-22.pdf", DayReportRules.FileName(new DateOnly(2026, 10, 22)));
        Assert.Equal("donderdag 22 oktober 2026", ReportTexts.LongDate(new DateOnly(2026, 10, 22)));
    }
}

/// <summary>The PDF of the day (FO 8.2): read back with PdfText, so the content is checked, not only the format.</summary>
public class DayReportPdfTests
{
    private static readonly DateOnly Monday = new(2026, 10, 12);
    private static readonly DateTime Printed = new(2026, 10, 5, 8, 15, 0);

    private static async Task<(byte[] Pdf, DayOverview Overview)> Make(DayEnv env, DateOnly day, params int[] filter)
    {
        var (o, _) = await env.Get(day, filter);
        return (DayReportPdf.Render(o, Printed, new ReportColors("#0b4a8f", "#cfd9e6", "#eceff3", "#556070")), o);
    }

    [Fact]
    public async Task The_pdf_is_a_valid_landscape_a4_with_the_content_of_the_overview()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Een", organization: "Organisatie A");
        env.Add(Monday, "09:30", "Collega Twee", env.Phone, organization: "Organisatie B", sync: CalendarSyncState.Pending, minutes: 15);
        var (pdf, o) = await Make(env, Monday);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        var doc = PdfText.Open(pdf);
        Assert.True(doc.PageCount >= 2);   // part 1 and the grid
        Assert.All(doc.Pages.Cast<PdfSharp.Pdf.PdfPage>(), p => Assert.True(p.Width.Point > p.Height.Point));
        Assert.Equal(842, (int)Math.Round(doc.Pages[0].Width.Point));
        Assert.Equal(595, (int)Math.Round(doc.Pages[0].Height.Point));

        var text = PdfText.Compact(pdf);
        foreach (var expected in new[] { "Afspraken maandag 12 oktober 2026", "Afgedrukt op 5 oktober 2026 om 08:15", "Alle diensten",
                     "Deel 1: per dienst", "Laptop vervangen (Test): 1 afspraak", "Telefoon vervangen: 1 afspraak",
                     "09:00 – 09:25", "Collega Een", "Organisatie A", "Organisatie B", "Geboekt (nog niet in de agenda)",
                     "Deel 2: dagoverzicht", "Pauze", "Totaal", "Pagina 1 van" })
            Assert.Contains(PdfText.Squeeze(expected), text);
        foreach (var line in o.Lines) Assert.Contains(PdfText.Squeeze(line.Entry.Name), text);
        Assert.DoesNotContain("voorbeeld.nl", text);   // never an e-mail address (FO 8.2)
    }

    [Fact]
    public async Task A_day_older_than_a_year_has_the_fixed_note_and_never_says_there_are_no_appointments()
    {
        // Fixed one year (whatever the retention period); the note from about a month before it.
        var today = DateOnly.FromDateTime(Printed);                                      // 5 October 2026
        Assert.True(DayReportRules.ShowRetentionNote(new DateOnly(2025, 10, 3), today));   // older than a year
        Assert.True(DayReportRules.ShowRetentionNote(new DateOnly(2025, 10, 20), today));  // within a year, but nearly
        Assert.False(DayReportRules.ShowRetentionNote(new DateOnly(2025, 11, 5), today));  // more than a month from the limit
        Assert.False(DayReportRules.ShowRetentionNote(today, today));

        using var env = new DayEnv();
        var old = new DateOnly(2025, 10, 3);
        env.Add(old, "09:00", "Collega Te Oud");
        var (pdf, o) = await Make(env, old);
        Assert.True(o.OutsideRetention);
        var text = PdfText.Compact(pdf);
        Assert.Contains(PdfText.Squeeze(ReportTexts.RetentionNote), text);
        Assert.DoesNotContain(PdfText.Squeeze(ReportTexts.Empty), text);
        Assert.DoesNotContain(PdfText.Squeeze("Collega Te Oud"), text);

        // A recent day has no note.
        env.Add(Monday, "09:00", "Collega Een");
        Assert.DoesNotContain(PdfText.Squeeze(ReportTexts.RetentionNote), PdfText.Compact((await Make(env, Monday)).Pdf));
    }

    [Fact]
    public async Task The_font_is_the_embedded_liberation_sans()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Een");
        var (pdf, _) = await Make(env, Monday);
        var fonts = PdfText.Open(pdf).Pages[0].Resources.Elements.GetDictionary("/Font")!;
        var names = fonts.Elements.Keys.Select(k => fonts.Elements.GetDictionary(k)!.Elements.GetName("/BaseFont")).ToList();
        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.Contains("Liberation Sans", n));
    }

    [Fact]
    public async Task The_header_and_page_number_are_on_every_page_and_many_appointments_run_over_more_pages()
    {
        using var env = new DayEnv();
        env.E.Opt.Capacity = 50;
        var t = new TimeOnly(9, 0);
        for (var i = 0; i < 120; i++) env.Add(Monday, t.AddMinutes(30 * (i % 14)).ToString("HH:mm"), $"Collega {i:000}");
        var (pdf, _) = await Make(env, Monday);
        var pages = PdfText.Pages(pdf);
        Assert.True(pages.Count >= 4, $"{pages.Count} pagina's");
        for (var i = 0; i < pages.Count; i++)
        {
            var page = PdfText.Squeeze(pages[i]);
            Assert.Contains(PdfText.Squeeze("Afspraken maandag 12 oktober 2026"), page);
            Assert.Contains(PdfText.Squeeze($"Pagina {i + 1} van {pages.Count}"), page);
        }
        var all = PdfText.Compact(pdf);
        Assert.Contains("Collega000", all);
        Assert.Contains("Collega119", all);
        // The grid repeats its header row (with the time column) on a next page.
        Assert.True(pages.Count(p => PdfText.Squeeze(p).Contains("TijdLaptopvervangen(Test)")) >= 2);
    }

    [Fact]
    public async Task A_filter_leaves_the_other_services_out()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Laptop");
        env.Add(Monday, "09:00", "Collega Telefoon", env.Phone);
        var (pdf, _) = await Make(env, Monday, env.Phone);
        var text = PdfText.Compact(pdf);
        Assert.Contains("CollegaTelefoon", text);
        Assert.DoesNotContain("CollegaLaptop", text);
        Assert.Contains(PdfText.Squeeze("Diensten: Telefoon vervangen"), text);
    }

    [Fact]
    public async Task An_empty_and_a_closed_day_say_so()
    {
        using var env = new DayEnv();
        var empty = PdfText.Compact((await Make(env, Monday)).Pdf);
        Assert.Contains(PdfText.Squeeze(ReportTexts.Empty), empty);
        Assert.DoesNotContain(PdfText.Squeeze("Laptop vervangen (Test): 0 afspraken"), empty);   // the day says it once, no empty blocks

        env.E.AddOverride(new CapacityOverride { Date = Monday.AddDays(1), Places = 0, Reason = "Verbouwing" });
        var closed = PdfText.Compact((await Make(env, Monday.AddDays(1))).Pdf);
        Assert.Contains(PdfText.Squeeze("De balie is gesloten: Verbouwing."), closed);
    }

    [Fact]
    public async Task A_service_without_appointments_on_a_day_with_appointments_says_so()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Collega Een");
        var text = PdfText.Compact((await Make(env, Monday)).Pdf);
        Assert.Contains(PdfText.Squeeze("Telefoon vervangen: 0 afspraken"), text);
        Assert.Contains(PdfText.Squeeze(ReportTexts.NoAppointmentsService), text);
        Assert.DoesNotContain(PdfText.Squeeze(ReportTexts.Empty), text);
    }
    [Fact]
    public async Task Making_it_again_takes_a_new_appointment_along_and_leaves_a_cancelled_one_out()
    {
        using var env = new DayEnv();
        var first = env.Add(Monday, "09:00", "Collega Eerst");
        Assert.Contains("CollegaEerst", PdfText.Compact((await Make(env, Monday)).Pdf));
        env.Add(Monday, "10:00", "Collega Later");
        env.Cancel(first);
        var again = PdfText.Compact((await Make(env, Monday)).Pdf);
        Assert.Contains("CollegaLater", again);
        Assert.DoesNotContain("CollegaEerst", again);
    }

    [Fact]
    public async Task Many_services_spread_the_grid_over_more_pages_with_the_time_column_again()
    {
        using var env = new DayEnv();
        using (var db = env.E.Factory.CreateDbContext())
        {
            for (var i = 0; i < 7; i++) db.Services.Add(new Service { Name = $"Dienst {i}", SlotMinutes = 25, Active = true, SortOrder = 10 + i });
            db.SaveChanges();
        }
        var pages = PdfText.Pages((await Make(env, Monday)).Pdf).Select(PdfText.Squeeze).ToList();
        Assert.Contains(pages, p => p.Contains(PdfText.Squeeze("Deel 2: dagoverzicht (1 van 2)")));
        Assert.Contains(pages, p => p.Contains(PdfText.Squeeze("Deel 2: dagoverzicht (2 van 2)")) && p.Contains("TijdDienst4"));
    }
}
