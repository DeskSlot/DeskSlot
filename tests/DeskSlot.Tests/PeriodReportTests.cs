
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>
/// The extra reports, with a fixed clock (Monday 5 October 2026, test week 12 to 16 October): the
/// content from the builders (on a real SQLite database through PeriodReportStore), and the PDFs read back.
/// </summary>
public class PeriodReportTests
{
    private static readonly DateOnly Monday = new(2026, 10, 12);
    private static readonly DateTime Printed = new(2026, 10, 5, 8, 0, 0);
    private static readonly ReportColors Colors = new("#0b4a8f", "#cfd9e6", "#eceff3", "#556070");

    private static PeriodReportStore Store(DayEnv env) => new(env.E.Factory, new StaticSchedulingOptions(env.E.Opt), env.E.Booking, env.E.Time);

    private static void SetStatus(DayEnv env, Guid id, ReservationStatus status, string? sam = null)
    {
        using var db = env.E.Factory.CreateDbContext();
        var r = db.Reservations.Single(x => x.Id == id);
        r.Status = status;
        if (sam is not null) r.Sam = sam;
        db.SaveChanges();
    }

    [Fact]
    public async Task Week_counts_per_day_and_service_with_occupancy_closed_days_and_deviations()
    {
        using var env = new DayEnv();
        env.E.Opt.ClosedDates.Add("2026-10-16");
        env.E.AddOverride(new CapacityOverride { Date = Monday.AddDays(3), Places = 3, Reason = "Training" });
        env.Add(Monday, "09:00", "Jan Voorbeeld");
        env.Add(Monday, "10:00", "Piet Proef");
        env.Add(Monday.AddDays(1), "09:00", "Klaas Test", env.Phone, minutes: 15);
        env.Cancel(env.Add(Monday.AddDays(2), "09:00", "Geannuleerd Persoon"));

        var r = (await Store(env).WeekAsync(Monday.AddDays(2))).Report!;
        Assert.Equal(Monday, r.Monday);
        Assert.Equal(5, r.Days.Count);
        Assert.Equal([2, 0], r.Days[0].PerService);
        Assert.Equal([0, 1], r.Days[1].PerService);
        Assert.Equal(0, r.Days[2].Total);                  // the cancelled one does not count
        Assert.Equal(3, r.Total);
        // 09:00 to 16:30 without the break of 12:30 to 13:00: 84 steps of 5 minutes at 5 places = 420; two appointments of 25 minutes = 10.
        Assert.Equal(2, r.Days[0].Percent);
        Assert.Equal(0, r.Days[2].Percent);
        Assert.True(r.Days[4].Closed);
        Assert.Null(r.Days[4].Percent);
        Assert.Contains(r.Days[3].Deviations, d => d.Contains("3 plekken") && d.Contains("Training"));
        Assert.Empty(r.Days[0].Deviations);

        var text = string.Join(" ", PdfText.Pages(PeriodReportPdf.Week(r, Printed, Colors)));
        Assert.Contains("Weekoverzicht week 42: maandag 12 tot en met vrijdag 16 oktober 2026", text);
        Assert.Contains("2%", text);
        Assert.Contains("De balie is gesloten.", text);
        Assert.Contains("Afwijkend aantal plekken", text);
        Assert.Contains("Training", text);
        Assert.DoesNotContain("Jan Voorbeeld", text);       // the week overview has no names
    }

    [Fact]
    public void Occupancy_is_capped_at_the_places_and_null_without_places()
    {
        var opt = SchedulingOptions.Standard();
        opt.Capacity = 1;
        var tz = TimeZoneHelper.Find(opt.TimeZoneId);
        DateTime U(string t) => TimeZoneInfo.ConvertTimeToUtc(Monday.ToDateTime(TimeOnly.Parse(t)), tz);
        var two = new[] { "09:00", "09:00" }.Select(t => new ReportEntry(Guid.NewGuid(), U(t), U(t).AddMinutes(25), 1, ReservationStatus.Booked, "a", "", "a", U(t))).ToList();
        Assert.Equal(6, PeriodReportBuilder.Occupancy(Monday, two, opt, tz, []));   // 5 of 84, not 10
        Assert.Null(PeriodReportBuilder.Occupancy(Monday, two, opt, tz, [new CapacityOverride { Date = Monday, Places = 0 }]));
    }

    [Fact]
    public async Task Progress_counts_every_status_per_service_with_a_total()
    {
        using var env = new DayEnv();
        var a = env.Add(Monday, "09:00", "A");
        var b = env.Add(Monday, "10:00", "B");
        var c = env.Add(Monday, "11:00", "C");
        var d = env.Add(Monday.AddDays(1), "09:00", "D", env.Phone);
        var e = env.Add(Monday.AddDays(1), "10:00", "E", env.Phone);
        env.Add(Monday.AddDays(2), "09:00", "F");
        SetStatus(env, a, ReservationStatus.Attended);
        SetStatus(env, b, ReservationStatus.NoShow);
        SetStatus(env, c, ReservationStatus.Unregistered);
        SetStatus(env, d, ReservationStatus.Cancelled);
        // "Now" is Tuesday 13 October 12:00: E (Tuesday 10:00, Booked) is over but not registered; F still to come.
        env.E.Time.Now = new DateTimeOffset(2026, 10, 13, 10, 0, 0, TimeSpan.Zero);

        var r = (await Store(env).ProgressAsync(Monday, Monday.AddDays(4))).Report!;
        var laptop = r.Rows.Single(x => x.Label.StartsWith("Laptop"));
        var phone = r.Rows.Single(x => x.Label.StartsWith("Telefoon"));
        Assert.Equal((1, 0, 1, 1, 1, 0), (laptop.Booked, laptop.ToRegister, laptop.Attended, laptop.NoShow, laptop.Unregistered, laptop.CancelledByUser + laptop.CancelledByDesk + laptop.Moved));
        Assert.Equal((0, 1, 0, 0, 0, 1), (phone.Booked, phone.ToRegister, phone.Attended, phone.NoShow, phone.Unregistered, phone.CancelledByUser));
        Assert.Equal(6, r.Totals.Total);

        var text = string.Join(" ", PdfText.Pages(PeriodReportPdf.Progress(r, Printed, Colors)));
        Assert.Contains("Bezetting en voortgang", text);
        Assert.Contains("Gereserveerd", text);
        Assert.Contains("Nog niet ingepland", text);   // the lead says why that column is missing (TOPdesk)
        Assert.Contains("Totaal", text);

        var empty = (await Store(env).ProgressAsync(new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 5))).Report!;
        Assert.True(empty.Empty);
        Assert.Contains(PeriodReportTexts.EmptyPeriod, string.Join(" ", PdfText.Pages(PeriodReportPdf.Progress(empty, Printed, Colors))));
    }

    [Fact]
    public async Task NoShows_list_the_count_the_invitation_and_a_new_appointment()
    {
        using var env = new DayEnv();
        var first = env.Add(Monday, "09:00", "Jan Voorbeeld", organization: "Organisatie A");
        var second = env.Add(Monday.AddDays(1), "09:00", "Jan Voorbeeld", organization: "Organisatie A");
        var other = env.Add(Monday, "10:00", "Piet Proef", env.Phone);
        var anonymous = env.Add(Monday, "11:00", "");
        SetStatus(env, first, ReservationStatus.NoShow, "JANV");
        SetStatus(env, second, ReservationStatus.NoShow, "JANV");
        SetStatus(env, other, ReservationStatus.NoShow, "PIET");
        SetStatus(env, anonymous, ReservationStatus.NoShow, "");
        // Jan books the laptop again after the second time; Piet got an invitation.
        var again = env.Add(Monday.AddDays(3), "09:00", "Jan Voorbeeld");
        using (var db = env.E.Factory.CreateDbContext())
        {
            var r = db.Reservations.Single(x => x.Id == again);
            r.Sam = "JANV";
            r.CreatedUtc = new DateTime(2026, 10, 14, 8, 0, 0, DateTimeKind.Utc);
            db.Invitations.Add(new Invitation { ReservationId = other, State = ReminderState.Sent, SentUtc = new DateTime(2026, 10, 12, 19, 39, 0, DateTimeKind.Utc) });
            db.SaveChanges();
        }

        var report = (await Store(env).NoShowsAsync(Monday, Monday.AddDays(4))).Report!;
        Assert.Equal(4, report.Lines.Count);
        var jan = report.Lines.Where(l => l.Name == "Jan Voorbeeld").ToList();
        Assert.All(jan, l => Assert.Equal(2, l.Count));
        Assert.True(jan.Single(l => l.Date == Monday.AddDays(1)).NewAppointment);
        var piet = report.Lines.Single(l => l.Name == "Piet Proef");
        Assert.False(piet.NewAppointment);
        Assert.Equal("Verstuurd op maandag 12 oktober 2026 om 21:39", piet.Invitation);
        Assert.Equal("Nee", jan[0].Invitation);
        var anon = report.Lines.Single(l => l.Name == ReportTexts.Anonymous);
        Assert.Null(anon.Count);

        var text = string.Join(" ", PdfText.Pages(PeriodReportPdf.NoShows(report, Printed, Colors)));
        Assert.Contains("Niet verschenen, maandag 12 oktober 2026 tot en met vrijdag 16 oktober 2026", text);
        Assert.Contains("Jan Voorbeeld", text);
        Assert.Contains("Organisatie A", text);
        Assert.DoesNotContain("@", text);                 // never an e-mail address (FO 8.2)
        Assert.Contains("geen gevolgen", text);
    }

    [Fact]
    public async Task Conflicts_reuse_the_closed_day_the_break_and_hours_checks_and_the_overbooking_check()
    {
        using var env = new DayEnv();
        var closed = env.Add(Monday.AddDays(1), "09:00", "Op gesloten dag");
        var pause = env.Add(Monday, "12:35", "In de pauze");
        var late = env.Add(Monday, "16:40", "Na sluiting");
        var off = env.Add(Monday, "09:25", "Oude tijd");   // off the step of 15, within the hours: no conflict
        var fine = env.Add(Monday, "10:00", "Past gewoon");
        var past = env.Add(new DateOnly(2026, 10, 2), "09:00", "Voorbij");
        var over1 = env.Add(Monday.AddDays(2), "09:00", "Overboekt een");
        var over2 = env.Add(Monday.AddDays(2), "09:00", "Overboekt twee");
        env.E.Opt.ClosedDates.Add("2026-10-13");
        env.E.Opt.Capacity = 1;

        var report = (await Store(env).ConflictsAsync()).Report!;
        ConflictLine Line(string name) => report.Lines.Single(l => l.Name == name);
        Assert.Equal([ConflictKind.ClosedDay], Line("Op gesloten dag").Kinds);
        Assert.Equal([ConflictKind.Pause], Line("In de pauze").Kinds);
        Assert.Equal([ConflictKind.OutsideHours], Line("Na sluiting").Kinds);
        Assert.Equal([ConflictKind.Overbooked], Line("Overboekt een").Kinds);
        Assert.Equal([ConflictKind.Overbooked], Line("Overboekt twee").Kinds);
        Assert.DoesNotContain(report.Lines, l => l.Name is "Past gewoon" or "Voorbij" or "Oude tijd");
        _ = (closed, pause, late, off, fine, past, over1, over2);

        var text = string.Join(" ", PdfText.Pages(PeriodReportPdf.Conflicts(report, Printed, Colors)));
        Assert.Contains("in een pauze", text);
        Assert.Contains("meer afspraken dan plekken", text);
        Assert.Contains("Blokkades in de agenda van de balie staan hier niet in", text);

        env.E.Opt.ClosedDates.Clear();
        env.E.Opt.Capacity = 5;
        env.Cancel(pause); env.Cancel(late); env.Cancel(off);
        var none = (await Store(env).ConflictsAsync()).Report!;
        Assert.True(none.Empty);
        Assert.Contains(PeriodReportTexts.EmptyConflicts, string.Join(" ", PdfText.Pages(PeriodReportPdf.Conflicts(none, Printed, Colors))));
    }

    [Fact]
    public async Task A_list_above_the_maximum_is_refused()
    {
        using var env = new DayEnv();
        using (var db = env.E.Factory.CreateDbContext())
        {
            for (var i = 0; i < PeriodReportRules.MaxRows + 1; i++)
            {
                var start = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc).AddMinutes(i);
                db.Reservations.Add(new Reservation { Id = Guid.NewGuid(), Sam = "S" + i, Name = "N" + i, ServiceId = env.Laptop, StartUtc = start, EndUtc = start.AddMinutes(25),
                    Status = ReservationStatus.NoShow, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = start, ModifiedUtc = start });
            }
            db.SaveChanges();
        }
        var read = await Store(env).NoShowsAsync(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 2));
        Assert.True(read.TooLarge);
        Assert.Null(read.Report);
        // The message names the real number and the real limit.
        Assert.Equal(PeriodReportRules.MaxRows + 1, read.Rows);
        Assert.False(read.Entries);
        Assert.Equal("Dit rapport zou 1.001 regels bevatten; een rapport bevat ten hoogste 1.000 regels. Kies een kortere periode.",
            PeriodReportTexts.Limit(PeriodReportTexts.TooManyRows, read.Rows, PeriodReportRules.MaxRows));
        Assert.Equal("Dit rapport zou 50.001 afspraken tellen; een rapport telt ten hoogste 50.000 afspraken. Kies een kortere periode.",
            PeriodReportTexts.Limit(PeriodReportTexts.TooManyEntries, 50_001, PeriodReportRules.MaxEntries));
    }

    // ---------- the week picker, the limits and the empty week ----------

    [Theory]
    [InlineData("2026-11-09", 46)]
    [InlineData("2026-11-13", 46)]
    [InlineData("2026-12-28", 53)]   // 2026 starts on a Thursday: 53 weeks
    [InlineData("2027-01-01", 53)]   // still week 53 of 2026
    [InlineData("2027-01-04", 1)]
    [InlineData("2025-12-29", 1)]    // Monday of week 1 of 2026
    [InlineData("2027-12-31", 52)]
    public void Week_numbers_follow_iso_8601(string date, int week) =>
        Assert.Equal(week, PeriodReportRules.WeekNumber(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Previous_and_next_week_over_the_turn_of_the_year()
    {
        Assert.Equal(new DateOnly(2027, 1, 4), PeriodReportRules.ShiftWeek(new DateOnly(2026, 12, 28), 1));
        Assert.Equal(new DateOnly(2026, 12, 28), PeriodReportRules.ShiftWeek(new DateOnly(2027, 1, 4), -1));
        Assert.Equal(new DateOnly(2026, 11, 2), PeriodReportRules.ShiftWeek(new DateOnly(2026, 11, 12), -1));   // any day: the Monday
        Assert.Equal(new DateOnly(2026, 11, 9), PeriodReportRules.ShiftWeek(new DateOnly(2026, 11, 9), 0));
    }

    [Fact]
    public void The_week_label_is_short_within_a_month_and_full_over_a_month_or_a_year()
    {
        Assert.Equal("Week 46: maandag 9 t/m vrijdag 13 november 2026", PeriodReportTexts.WeekLabel(new DateOnly(2026, 11, 9)));
        Assert.Equal("Week 49: maandag 30 november t/m vrijdag 4 december 2026", PeriodReportTexts.WeekLabel(new DateOnly(2026, 11, 30)));
        Assert.Equal("Week 53: maandag 28 december 2026 t/m vrijdag 1 januari 2027", PeriodReportTexts.WeekLabel(new DateOnly(2026, 12, 28)));
        Assert.Equal("Weekoverzicht week 53: maandag 28 december 2026 tot en met vrijdag 1 januari 2027", PeriodReportTexts.WeekTitleOf(new DateOnly(2026, 12, 28)));
    }

    private static WeekReport EmptyWeek(DateOnly monday, bool closedFriday = false) => new(monday, [new DayService(1, "Laptop vervangen", 25)],
        Enumerable.Range(0, 5).Select(i => closedFriday && i == 4
            ? new WeekDay(monday.AddDays(i), true, "Studiedag", [0], 0, null, [])
            : new WeekDay(monday.AddDays(i), false, "", [0], 0, 0, [])).ToList(), [0], 0);

    [Fact]
    public void A_week_without_appointments_shows_only_the_sentence_in_the_size_of_the_other_text()
    {
        var pdf = PeriodReportPdf.Week(EmptyWeek(new DateOnly(2026, 12, 28)), Printed, Colors);
        var text = string.Join(" ", PdfText.Pages(pdf));
        Assert.Contains(PeriodReportTexts.EmptyWeek, text);
        Assert.DoesNotContain(PeriodReportTexts.ColOccupancy, text);   // no table with only zeros
        // The sentence in the size of the text of the tables (9 pt), no longer larger.
        var words = PdfText.Words(pdf);
        Assert.Equal(9, words.First(w => w.Text == "geen").Size, 1);
        Assert.DoesNotContain(words, w => w.Size > 9.5 && w.Size < 12);

        // With a closed day the table stays: that day has something to show.
        var closed = string.Join(" ", PdfText.Pages(PeriodReportPdf.Week(EmptyWeek(new DateOnly(2026, 12, 28), closedFriday: true), Printed, Colors)));
        Assert.Contains(PeriodReportTexts.EmptyWeek, closed);
        Assert.Contains(PeriodReportTexts.ColOccupancy, closed);
        Assert.Contains("Studiedag", closed);
    }

    [Fact]
    public void An_empty_period_gives_the_sentence_in_the_size_of_the_other_text()
    {
        var pdf = PeriodReportPdf.Progress(new ProgressReport(new(2027, 3, 1), new(2027, 3, 5), [], new ProgressRow("Totaal", 0, 0, 0, 0, 0, 0, 0, 0)), Printed, Colors);
        Assert.Contains(PeriodReportTexts.EmptyPeriod, string.Join(" ", PdfText.Pages(pdf)));
        Assert.DoesNotContain(PdfText.Words(pdf), w => w.Size > 9.5 && w.Size < 12);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_long_title_wraps_in_its_own_column_with_room_to_the_printed_moment_and_the_logo(bool withLogo)
    {
        // The longest title (a week over the turn of the year) and a logo of the largest size.
        var logo = withLogo ? new ReportLogo(TestPng.Make(4000, 1100), 4000, 1100) : null;
        var pdf = PeriodReportPdf.Week(EmptyWeek(new DateOnly(2026, 12, 28)), Printed, Colors, logo);
        var words = PdfText.Words(pdf);
        var title = words.Where(w => Math.Abs(w.Size - ReportPdfLayoutProbe.TitleSize) < 0.01).ToList();
        Assert.Equal(PeriodReportTexts.WeekTitleOf(new DateOnly(2026, 12, 28)), string.Join(" ", title.Select(w => w.Text)));
        var printed = words.First(w => w.Text == "Afgedrukt");
        const double cm = 72 / 2.54;
        // Every word of the title ends at least the fixed gap before "Afgedrukt op".
        foreach (var w in title)
            Assert.True(w.X + ReportPdfLayoutProbe.Width(w.Text) <= printed.X - ReportPdfLayoutProbe.GapCm * cm + 0.5, "title word runs into the printed moment: " + w.Text);
        // The printed moment stays left of the logo space (or the right margin without a logo), on the first line of the title.
        var printedEnd = words.Where(w => w.Size < 8.5 && Math.Abs(w.Y - printed.Y) < 0.1).Max(w => w.X + ReportPdfLayoutProbe.Width(w.Text, 8, bold: false));
        var right = (1.5 + 26.7 - (withLogo ? 4.0 + 0.4 : 0)) * cm;
        Assert.True(printedEnd <= right + 0.5);
        Assert.True(Math.Abs(printed.Y - title[0].Y) < 8);
        // With the logo the title takes two lines; then the top margin grows, so the content starts lower.
        var lines = title.Select(w => Math.Round(w.Y)).Distinct().Count();
        Assert.Equal(withLogo ? 2 : 1, lines);
        var lead = words.First(w => w.Text == "Per");
        Assert.True(lead.Y < title.Min(w => w.Y) - 14);
    }


    [Fact]
    public void Periods_and_file_names()
    {
        Assert.Equal(new DateOnly(2026, 10, 12), PeriodReportRules.MondayOf(new DateOnly(2026, 10, 18)));
        Assert.Equal(new DateOnly(2026, 10, 12), PeriodReportRules.MondayOf(new DateOnly(2026, 10, 12)));
        Assert.False(PeriodReportRules.ValidPeriod(new(2026, 10, 2), new(2026, 10, 1)));
        Assert.False(PeriodReportRules.ValidPeriod(new(2020, 1, 1), new(2026, 1, 1)));
        Assert.Equal("niet-verschenen-2026-10-01-tot-en-met-2026-10-31.pdf",
            PeriodReportRules.FileName(PeriodReportTexts.KindNoShow, new(2026, 10, 1), new(2026, 10, 31)));
        Assert.Equal("conflicten-vanaf-2026-10-05.pdf", PeriodReportRules.FileName(PeriodReportTexts.KindConflicts, new(2026, 10, 5)));
    }
}

/// <summary>The logo of the PDFs: the check on the content, the fit and the PDF with and without a logo.</summary>
public class LogoTests
{
    [Fact]
    public void A_png_is_recognised_by_its_content_with_its_size()
    {
        var c = LogoRules.Check(TestPng.Make(120, 30));
        Assert.True(c.Ok);
        Assert.Equal((LogoType.Png, 120, 30), (c.Type, c.Width, c.Height));
    }

    [Fact]
    public void A_jpeg_header_is_read_to_the_frame()
    {
        // SOI, an APP0 segment, then SOF0 with height 40 and width 160 (not decodable: only the check of the header).
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x4A, 0x46, 0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x28, 0x00, 0xA0, 0x01, 0x01, 0x11, 0x00, 0xFF, 0xD9];
        var c = LogoRules.Check(jpeg);
        Assert.True(c.Ok);
        Assert.Equal((LogoType.Jpeg, 160, 40), (c.Type, c.Width, c.Height));
    }

    [Theory]
    [InlineData("GIF89a...........")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("Dit is gewoon tekst met de naam logo.png")]
    public void Other_content_is_refused_whatever_the_name(string content)
    {
        var c = LogoRules.Check(System.Text.Encoding.UTF8.GetBytes(content));
        Assert.False(c.Ok);
        Assert.Equal(LogoTexts.WrongType, c.Error);
    }

    [Fact]
    public void Size_and_pixel_limits_give_a_message()
    {
        Assert.Equal("Het bestand is te groot: hooguit 512 KB.", LogoRules.Check(new byte[LogoRules.MaxBytes + 1]).Error);
        Assert.Equal(LogoTexts.Empty, LogoRules.Check([]).Error);
        Assert.Contains("te klein", LogoRules.Check(TestPng.Make(8, 8)).Error);
        Assert.Contains("te groot", LogoRules.Check(TestPng.Make(4001, 16)).Error);
        var broken = TestPng.Make(40, 20)[..20];
        Assert.Equal(LogoTexts.Damaged, LogoRules.Check(broken).Error);
    }

    [Fact]
    public void The_logo_keeps_its_proportions_in_the_fixed_space()
    {
        var (w, h) = LogoRules.Fit(600, 150, 4.0, 1.1);
        Assert.Equal(4.0, w, 3);
        Assert.Equal(1.0, h, 3);
        var (w2, h2) = LogoRules.Fit(800, 100, 4.0, 1.1);
        Assert.Equal(4.0, w2, 3);
        Assert.Equal(0.5, h2, 3);
    }

    [Fact]
    public void The_pdf_has_an_image_only_with_a_logo_and_the_text_stays_the_same()
    {
        var o = DayOverviewBuilder.Build(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 5), [new DayService(1, "Laptop vervangen", 25)], [], null,
            SchedulingOptions.Standard(), TimeZoneHelper.Find("Europe/Amsterdam"), []);
        var printed = new DateTime(2026, 10, 5, 8, 0, 0);
        var without = DayReportPdf.Render(o, printed, new ReportColors());
        var png = TestPng.Make(120, 30);
        var with = DayReportPdf.Render(o, printed, new ReportColors(), new ReportLogo(png, 120, 30));
        bool HasImage(byte[] pdf) => PdfText.Open(pdf).Pages[0].Resources.Elements.GetDictionary("/XObject") is { Elements.Count: > 0 };
        Assert.False(HasImage(without));
        Assert.True(HasImage(with));
        Assert.Equal(PdfText.Pages(without), PdfText.Pages(with));
        Assert.True(HasImage(PeriodReportPdf.Conflicts(new ConflictReport(new DateOnly(2026, 10, 5), []), printed, new ReportColors(), new ReportLogo(png, 120, 30))));
    }

    [Fact]
    public async Task The_logo_is_stored_in_the_database_with_audit_lines_without_content()
    {
        using var env = new TestEnv();
        var logo = new LogoSettings(env.Factory);
        Assert.Null(await logo.GetAsync());
        Assert.Equal(LogoTexts.WrongType, await logo.SaveAsync("<svg/>"u8.ToArray(), "beheerder"));
        Assert.Null(await logo.SaveAsync(TestPng.Make(120, 30), "beheerder"));
        Assert.Null(await logo.SaveAsync(TestPng.Make(200, 50), "beheerder"));
        var stored = await logo.GetAsync();
        Assert.Equal((200, 50), (stored!.Width, stored.Height));
        Assert.True(await logo.RemoveAsync("beheerder"));
        Assert.False(await logo.RemoveAsync("beheerder"));
        Assert.Null(await logo.GetAsync());

        using var db = env.Factory.CreateDbContext();
        var lines = (await db.AuditLog.OrderBy(a => a.Id).ToListAsync()).Where(a => a.ActionText() == AuditTexts.LogoChangedText).Select(a => a.Text()).ToList();
        Assert.Equal(3, lines.Count);
        Assert.StartsWith("toegevoegd; PNG;", lines[0]);
        Assert.StartsWith("vervangen; PNG;", lines[1]);
        Assert.Equal("verwijderd", lines[2]);
        Assert.All(lines, l => Assert.DoesNotContain("iVBOR", l));   // never the content (base64 of a PNG starts so)
    }
}

/// <summary>Measures text with the embedded font of the PDFs, as the layout does.</summary>
internal static class ReportPdfLayoutProbe
{
    public const double TitleSize = 13;
    public const double GapCm = 0.6;
    public static double Width(string text, double size = TitleSize, bool bold = true)
    {
        // A first PDF sets the font resolver of the layout.
        PeriodReportPdf.Conflicts(new ConflictReport(new DateOnly(2026, 10, 5), []), new DateTime(2026, 10, 5), new ReportColors());
        var font = new PdfSharp.Drawing.XFont("Liberation Sans", size, bold ? PdfSharp.Drawing.XFontStyleEx.Bold : PdfSharp.Drawing.XFontStyleEx.Regular);
        return PdfSharp.Drawing.XGraphics.CreateMeasureContext(new PdfSharp.Drawing.XSize(2000, 2000), PdfSharp.Drawing.XGraphicsUnit.Point, PdfSharp.Drawing.XPageDirection.Downwards)
            .MeasureString(text, font).Width;
    }
}
