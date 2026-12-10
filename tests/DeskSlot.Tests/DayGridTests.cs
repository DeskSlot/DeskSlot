using PdfSharp.Drawing;
using DeskSlot.Core;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>
/// In the day grid an appointment continues over its duration, and a long name stays within
/// its cell in part 1 and part 2 of the PDF "Afspraken per dag".
/// </summary>
public class DayGridTests
{
    private static readonly DateOnly Monday = new(2026, 10, 12);   // standard rules: 09:00-16:30, break 12:30-13:00, step 15
    private static readonly DateTime Printed = new(2026, 10, 5, 8, 15, 0);
    private static readonly ReportColors Colors = new("#0b4a8f", "#cfd9e6", "#eceff3", "#556070", "#e6eef9");

    private static GridRow Row(DayOverview o, string time) => o.Grid.Rows.Single(r => r.Time == time);

    [Fact]
    public async Task An_appointment_of_40_minutes_has_its_name_in_the_first_row_and_continues_in_the_next_two()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Lang Laptop", minutes: 40);
        var (o, _) = await env.Get(Monday, env.Laptop);
        Assert.Equal(new[] { "Lang Laptop" }, Row(o, "09:00").Cells[0]);
        Assert.Empty(Row(o, "09:00").Continued[0]);
        foreach (var t in new[] { "09:15", "09:30" })
        {
            Assert.Empty(Row(o, t).Cells[0]);
            Assert.Equal(new[] { "Lang Laptop" }, Row(o, t).Continued[0]);
        }
        Assert.Empty(Row(o, "09:45").Continued[0]);   // ended at 09:40; the margin does not count (as in Bezet)
        Assert.Equal(new[] { 1 }, o.Grid.Totals);      // the total counts appointments, not rows
    }

    [Fact]
    public async Task An_appointment_at_an_old_time_continues_in_the_same_way()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:25", "Oude Tijd");   // 09:25-09:50, off the step of 15
        var (o, _) = await env.Get(Monday, env.Laptop);
        Assert.Equal(new[] { "Oude Tijd" }, Row(o, "09:25").Cells[0]);
        Assert.Equal(new[] { "Oude Tijd" }, Row(o, "09:30").Continued[0]);
        Assert.Equal(new[] { "Oude Tijd" }, Row(o, "09:45").Continued[0]);
        Assert.Empty(Row(o, "10:00").Continued[0]);
    }

    [Fact]
    public async Task Two_appointments_at_once_in_one_service_and_more_services_stay_apart()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Eerste Laptop", minutes: 40);
        env.Add(Monday, "09:15", "Tweede Laptop", minutes: 40);
        env.Add(Monday, "09:00", "Een Telefoon", env.Phone, minutes: 20);
        var (o, _) = await env.Get(Monday);
        var laptop = o.Shown.ToList().FindIndex(s => s.Id == env.Laptop);
        var phone = o.Shown.ToList().FindIndex(s => s.Id == env.Phone);
        Assert.Equal(new[] { "Eerste Laptop" }, Row(o, "09:15").Continued[laptop]);
        Assert.Equal(new[] { "Tweede Laptop" }, Row(o, "09:15").Cells[laptop]);
        Assert.Equal(new[] { "Eerste Laptop", "Tweede Laptop" }, Row(o, "09:30").Continued[laptop]);   // in the order of their start
        Assert.Equal(new[] { "Een Telefoon" }, Row(o, "09:15").Continued[phone]);
        Assert.Empty(Row(o, "09:30").Continued[phone]);
        Assert.Equal(new[] { "Tweede Laptop" }, Row(o, "09:45").Continued[laptop]);
        Assert.Equal(new[] { 2, 1 }.OrderBy(x => x), o.Grid.Totals.OrderBy(x => x));
    }

    [Fact]
    public async Task A_pause_row_stays_a_pause_also_when_an_old_appointment_runs_into_it()
    {
        using var env = new DayEnv();
        env.Add(Monday, "12:20", "Voor Pauze");   // 12:20-12:45, an old appointment that runs into the break
        var (o, _) = await env.Get(Monday, env.Laptop);
        var pause = o.Grid.Rows.Single(r => r.Kind == GridRowKind.Pause);
        Assert.All(pause.Continued, c => Assert.Empty(c));
        Assert.Empty(Row(o, "13:00").Continued[0]);
    }

    [Fact]
    public async Task The_pdf_shows_the_continuation_in_the_right_rows()
    {
        using var env = new DayEnv();
        env.Add(Monday, "09:00", "Lang Laptop", minutes: 40);
        var (o, _) = await env.Get(Monday, env.Laptop);
        var pdf = DayReportPdf.Render(o, Printed, Colors);
        var words = PdfText.Words(pdf, 1);   // part 2 starts on a new page
        double Y(string time) => words.First(w => w.Text == time).Y;
        var arrows = words.Where(w => w.Text.StartsWith('↓')).Select(w => w.Y).ToList();
        Assert.Equal(2, arrows.Count);
        Assert.Contains(arrows, y => Math.Abs(y - Y("09:15")) < 1);
        Assert.Contains(arrows, y => Math.Abs(y - Y("09:30")) < 1);
        Assert.Contains("↓LangLaptop", PdfText.Squeeze(PdfText.Pages(pdf)[1]));
    }

    [Theory]
    [InlineData("Johanna Wilhelmina Maria Theodora van den Berghe-Oudenhoven tot Ravensteijn-Lichtenberg")]
    [InlineData("Van-der-Wiel-Oosterhout-Brandenburg-Kortenaer-Heemskerck-Lichtenvoorde-Zuidhorn")]
    [InlineData("jvanderwieloosterhoutbrandenburgkortenaerheemskercklichtenvoordezuidhorn")]
    public async Task A_long_name_stays_within_its_cell_in_part_1_and_part_2_also_with_six_services(string name)
    {
        Assert.True(name.Length >= 60);
        using var env = new DayEnv();
        var services = new List<int> { env.Laptop, env.Phone };
        using (var db = env.E.Factory.CreateDbContext())
        {
            for (var i = 0; i < 4; i++)
            {
                var s = new Service { Name = "Dienst " + i, Subtitle = "", SlotMinutes = 25, Active = true, SortOrder = 2 + i };
                db.Services.Add(s);
                db.SaveChanges();
                services.Add(s.Id);
            }
        }
        foreach (var s in services) env.Add(Monday, "09:00", name, s, minutes: 40, organization: name);
        var (o, _) = await env.Get(Monday);
        Assert.Equal(6, o.Shown.Count);
        var pdf = DayReportPdf.Render(o, Printed, Colors);
        const double cm = 72 / 2.54;
        const double left = 1.5 * cm;
        // Part 1: Tijd 3.2, Naam 7.5, Organisatie 6.0, Status 7.0, Aanwezig 3.0 cm.
        var part1 = Edges(left, 3.2, 7.5, 6.0, 7.0, 3.0);
        // Part 2: Tijd 2.4, six services, Bezet 2.3 cm.
        var col = (26.7 - 2.4 - 2.3) / 6;
        var part2 = Edges(left, 2.4, col, col, col, col, col, col, 2.3);

        var texts = PdfText.Pages(pdf);
        int inPart1 = 0, inPart2 = 0;
        for (var p = 0; p < texts.Count; p++)
        {
            var grid = texts[p].Contains("Deel 2");
            var edges = grid ? part2 : part1;
            var words = PdfText.Words(pdf, p);
            // A continuing appointment is italic, which PDFsharp simulates with a slanted text matrix; its start positions
            // are not read reliably here. It is on one line: every piece on the line of its arrow, ending in "…".
            var arrows = words.Where(w => w.Text == "↓").Select(w => w.Y).ToHashSet();
            if (grid)
            {
                Assert.Equal(2, arrows.Count);   // 09:15 and 09:30: one line per row, the same for all six services
                foreach (var y in arrows)
                    Assert.EndsWith(ReportPdfLayout_Ellipsis, string.Concat(words.Where(w => Math.Abs(w.Y - y) < 0.1 && w.X < part2[2]).Select(w => w.Text)));
            }
            foreach (var w in words)
            {
                if (w.Size != 9 || w.Text.Length < 2 || !name.Contains(w.Text) || arrows.Any(y => Math.Abs(w.Y - y) < 0.1)) continue;
                var cell = edges.Count(e => e <= w.X + 0.01) - 1;
                Assert.InRange(cell, 0, edges.Count - 2);
                // MigraDoc puts the text of a cell at the column edge and the border CellPadding to the left of it, so the
                // room of the text ends 2 × 3 points before the next edge.
                var end = w.X + Measure(w.Text, w.Size);
                var room = edges[cell + 1] - 6;
                Assert.True(end <= room + 0.01, $"'{w.Text}' op pagina {p + 1} loopt buiten de cel ({end:F1} > {room:F1}).");
                if (grid) inPart2++; else inPart1++;
            }
        }
        Assert.True(inPart1 > 10 && inPart2 > 10, $"deel 1: {inPart1}, deel 2: {inPart2}");

        List<double> Edges(double start, params double[] widthsCm)
        {
            var e = new List<double> { start };
            foreach (var w in widthsCm) e.Add(e[^1] + w * cm);
            return e;
        }
    }

    private const string ReportPdfLayout_Ellipsis = "…";

    private static double Measure(string text, double size)
    {
        var font = new XFont("Liberation Sans", size, XFontStyleEx.Regular);
        var gfx = XGraphics.CreateMeasureContext(new XSize(2000, 2000), XGraphicsUnit.Point, XPageDirection.Downwards);
        return gfx.MeasureString(text, font).Width;
    }
}
