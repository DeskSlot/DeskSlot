using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PdfSharp.Drawing;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;
using DeskSlot.Data.Retention;

namespace DeskSlot.Tests;

/// <summary>
/// Who cancelled: the three ways of cancelling set the value, the anonymisation keeps it,
/// the export has the column, the progress report counts moved apart, and older data gets a value once.
/// </summary>
public class CancelledByTests
{
    private static Reservation Read(TestEnv e, Guid id)
    {
        using var db = e.Factory.CreateDbContext();
        return db.Reservations.AsNoTracking().Single(r => r.Id == id);
    }

    [Fact]
    public async Task The_user_the_desk_and_a_move_each_set_their_own_value()
    {
        using var e = new TestEnv();
        var cancelled = (await e.BookFor("ABCD", e.Slot(2))).Reservation!.Id;
        Assert.True((await e.Booking.CancelAsync(cancelled, "ABCD")).Ok);
        Assert.Equal((ReservationStatus.Cancelled, CancelledBy.User), (Read(e, cancelled).Status, Read(e, cancelled).CancelledBy));

        var moved = (await e.BookFor("EFGH", e.Slot(3))).Reservation!.Id;
        var after = await e.BookFor("EFGH", e.Slot(6), moved);
        Assert.True(after.Ok, after.Error);
        Assert.Equal((ReservationStatus.Cancelled, CancelledBy.Moved), (Read(e, moved).Status, Read(e, moved).CancelledBy));
        Assert.Equal(CancelledBy.None, Read(e, after.Reservation!.Id).CancelledBy);   // the new appointment is not cancelled

        var desk = (await e.BookFor("IJKL", e.Slot(4))).Reservation!.Id;
        var (error, _) = await e.Booking.CancelByDeskAsync(new[] { desk }, "De balie is gesloten.", null, "balie", all: false);
        Assert.Null(error);
        Assert.Equal((ReservationStatus.Cancelled, CancelledBy.Desk), (Read(e, desk).Status, Read(e, desk).CancelledBy));

        // Every new cancellation has its value, so the takeover of older data finds nothing.
        Assert.Equal(0, (await e.Booking.FillCancelledByAsync()).Total);
    }

    [Fact]
    public async Task The_anonymisation_keeps_who_cancelled()
    {
        using var e = new RetentionEnv();
        await e.SetAsync();
        var r = e.AddReservation("ABCD", e.Cutoff.AddDays(-1), ReservationStatus.Cancelled);
        using (var db = e.Db())
        {
            db.Reservations.Single(x => x.Id == r.Id).CancelledBy = CancelledBy.Desk;
            db.SaveChanges();
        }
        Assert.Equal(RetentionRunStatus.Ok, (await e.Service.RunAsync("beheerder1")).Status);
        using var check = e.Db();
        var a = check.Reservations.AsNoTracking().Single(x => x.Id == r.Id);
        Assert.Equal(("", ReservationStatus.Cancelled, CancelledBy.Desk), (a.Name, a.Status, a.CancelledBy));
    }

    [Fact]
    public void The_column_text_is_empty_unless_cancelled_and_an_older_row_counts_as_the_user()
    {
        Assert.Equal("Gebruiker", BookingListTexts.CancelledByText(ReservationStatus.Cancelled, CancelledBy.User));
        Assert.Equal("Balie", BookingListTexts.CancelledByText(ReservationStatus.Cancelled, CancelledBy.Desk));
        Assert.Equal("Verzet", BookingListTexts.CancelledByText(ReservationStatus.Cancelled, CancelledBy.Moved));
        Assert.Equal("Gebruiker", BookingListTexts.CancelledByText(ReservationStatus.Cancelled, CancelledBy.None));
        Assert.Equal("", BookingListTexts.CancelledByText(ReservationStatus.Booked, CancelledBy.None));
        Assert.Equal("", BookingListTexts.CancelledByText(ReservationStatus.Attended, CancelledBy.Desk));
    }

    [Fact]
    public async Task The_overview_and_the_export_have_the_column_also_for_an_anonymous_row()
    {
        using var e = new TestEnv();
        var desk = (await e.BookFor("ABCD", e.Slot(2))).Reservation!.Id;
        await e.Booking.CancelByDeskAsync(new[] { desk }, "Gesloten.", null, "balie", all: false);
        var moved = (await e.BookFor("EFGH", e.Slot(3))).Reservation!.Id;
        await e.BookFor("EFGH", e.Slot(6), moved);
        using (var db = e.Factory.CreateDbContext())
        {
            var r = db.Reservations.Single(x => x.Id == desk);
            (r.Sam, r.Name, r.Email, r.Organization) = ("", "", "", "");   // as after the anonymisation
            db.SaveChanges();
        }

        var store = new BookingsStore(e.Factory, new StaticSchedulingOptions(e.Opt));
        var (filter, _) = BookingRules.Parse(true, null, null, null, null, null);
        var rows = new List<BookingRow>();
        await foreach (var r in store.StreamAsync(filter!)) rows.Add(r);
        var at = BookingTable.Columns.ToList().IndexOf("Geannuleerd door");
        Assert.Equal(BookingTable.Columns.ToList().IndexOf("Status") + 1, at);
        Assert.Equal(new[] { "Balie", "Verzet", "" }, rows.Select(r => BookingTable.Values(r)[at]).ToArray());
        Assert.Equal(ReportTexts.Anonymous, rows[0].Name);

        var csv = CsvWriter.ToText(BookingTable.Columns, rows.Select(BookingTable.Values));
        Assert.Contains(";Status;Geannuleerd door;Keer niet verschenen\r\n", csv);
        Assert.Contains(";Geannuleerd;Verzet;", csv);
        var xlsx = XlsxWriter.Write(BookingTable.Columns, BookingTable.Kinds, rows.Select(BookingTable.Values).ToList(), BookingListTexts.SheetName);
        using var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        var cells = doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>()
            .Select(r => r.Elements<DocumentFormat.OpenXml.Spreadsheet.Cell>().Select(c => c.InlineString?.InnerText ?? c.CellValue?.Text ?? "").ToList()).ToList();
        Assert.Equal("Geannuleerd door", cells[0][at]);
        Assert.Equal("Balie", cells[1][at]);
        Assert.Equal("Verzet", cells[2][at]);
    }

    [Fact]
    public void Progress_counts_the_user_the_desk_and_moved_apart_and_the_columns_add_up_to_the_total()
    {
        var now = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
        var start = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        ReportEntry E(ReservationStatus s, CancelledBy by = CancelledBy.None) =>
            new(Guid.NewGuid(), start, start.AddMinutes(25), 1, s, "n", "o", "s", now, by);
        var entries = new[]
        {
            E(ReservationStatus.Booked), E(ReservationStatus.Cancelled, CancelledBy.User), E(ReservationStatus.Cancelled, CancelledBy.None),
            E(ReservationStatus.Cancelled, CancelledBy.Desk), E(ReservationStatus.Cancelled, CancelledBy.Moved), E(ReservationStatus.Cancelled, CancelledBy.Moved)
        };
        var r = PeriodReportBuilder.Progress(new(2026, 10, 12), new(2026, 10, 12), [new DayService(1, "Laptop", 25)], entries, now);
        var row = Assert.Single(r.Rows);
        Assert.Equal((1, 2, 1, 2), (row.Booked, row.CancelledByUser, row.CancelledByDesk, row.Moved));
        Assert.Equal(6, row.Total);
        Assert.Equal(row, r.Totals with { Label = row.Label });
    }

    [Fact]
    public void The_progress_pdf_has_the_new_columns_and_every_header_word_stays_in_its_cell()
    {
        var row = new ProgressRow("Laptop vervangen (Uitgifte 2021 en eerder)", 1200, 30, 4000, 120, 15, 300, 45, 210);
        var pdf = PeriodReportPdf.Progress(new ProgressReport(new(2026, 10, 1), new(2026, 12, 31), [row], row with { Label = ReportTexts.Total }),
            new DateTime(2026, 12, 4, 10, 0, 0), new ReportColors("#0b4a8f", "#cfd9e6", "#eceff3", "#556070"));
        var text = string.Join(" ", PdfText.Pages(pdf));
        foreach (var t in new[] { PeriodReportTexts.ColCancelledByUser, PeriodReportTexts.ColCancelledByDesk, PeriodReportTexts.ColMoved })
            Assert.Contains(PdfText.Squeeze(t), PdfText.Squeeze(text));
        Assert.DoesNotContain("Geannuleerd Totaal", text);   // the old single column is gone

        const double cm = 72 / 2.54;
        var edges = new List<double> { 1.5 * cm };
        foreach (var w in new[] { 5.4, 2.3, 2.9, 2.2, 2.2, 2.3, 2.6, 2.6, 1.8, 2.4 }) edges.Add(edges[^1] + w * cm);
        var bold = new XFont("Liberation Sans", 9, XFontStyleEx.Bold);
        var gfx = XGraphics.CreateMeasureContext(new XSize(2000, 2000), XGraphicsUnit.Point, XPageDirection.Downwards);
        var headerWords = PdfText.Words(pdf).Where(w => w.Size == 9 && w.Text.Length > 1 && w.Text.All(char.IsLetter)
            && (PeriodReportTexts.ColCancelledByUser + " " + PeriodReportTexts.ColToRegister + " " + PeriodReportTexts.ColNoShow).Contains(w.Text)).ToList();
        Assert.NotEmpty(headerWords);
        foreach (var w in headerWords)
        {
            var cell = edges.Count(x => x <= w.X + 0.01) - 1;
            Assert.InRange(cell, 0, edges.Count - 2);
            var end = w.X + gfx.MeasureString(w.Text, bold).Width;
            Assert.True(end <= edges[cell + 1] - 6 + 0.01, $"'{w.Text}' loopt buiten de cel ({end:F1} > {edges[cell + 1] - 6:F1}).");
        }
    }

    [Fact]
    public async Task Older_cancelled_appointments_get_the_desk_moved_or_the_user_once_after_the_update()
    {
        using var t = new TempDatabase();
        using (var db = t.Context())
        {
            var all = db.Database.GetMigrations().ToList();
            var previous = all[all.IndexOf(all.Single(m => m.EndsWith("_CancelledBy"))) - 1];
            db.GetService<IMigrator>().Migrate(previous);
            db.Database.ExecuteSqlRaw("INSERT INTO Services (Name, Subtitle, Icon, Description, Instructions, AppointmentText, SlotMinutes, ChangeDeadlineHours, ReminderDays, Active, SortOrder, ShowWithoutAccess, ShowWhenCombined) " +
                "VALUES ('Laptop vervangen', '', 'laptop', '', '', '', 25, 24, 1, 1, 1, 0, 0)");
            void Insert(string id, string sam, int status, string created, string modified) => db.Database.ExecuteSql(
                $"INSERT INTO Reservations (Id, Sam, Name, Email, Organization, ServiceId, StartUtc, EndUtc, Status, TokenHash, CreatedUtc, ModifiedUtc) VALUES ({id}, {sam}, 'Naam', '', '', 1, '2026-11-02 08:00:00', '2026-11-02 08:25:00', {status}, {"X" + id}, {created}, {modified})");
            Insert("11111111-1111-1111-1111-111111111111", "ABCD", 3, "2026-10-01 08:00:00", "2026-10-02 09:00:00");   // the desk
            Insert("22222222-2222-2222-2222-222222222222", "EFGH", 3, "2026-10-01 08:00:00", "2026-10-03 10:15:30.1234567");   // moved ...
            Insert("33333333-3333-3333-3333-333333333333", "EFGH", 0, "2026-10-03 10:15:30.1234567", "2026-10-03 10:15:30.1234567");   // ... to this one
            Insert("44444444-4444-4444-4444-444444444444", "IJKL", 3, "2026-10-01 08:00:00", "2026-10-04 11:00:00");   // the user
            Insert("55555555-5555-5555-5555-555555555555", "MNOP", 1, "2026-10-01 08:00:00", "2026-10-04 11:00:00");   // attended: never
            db.Database.ExecuteSqlRaw("INSERT INTO DeskCancellations (ReservationId, Reason, RequestedUtc, State, Attempts, NextAttemptUtc, UpdatedUtc) " +
                "VALUES ('11111111-1111-1111-1111-111111111111', 'Gesloten.', '2026-10-02 09:00:00', 2, 0, '2026-10-02 09:00:00', '2026-10-02 09:00:00')");
        }
        using (var db = t.Context())
            Assert.Equal(MigrationStatus.Ready, DatabaseMigrator.Migrate(db, new DateTime(2026, 12, 4, 12, 0, 0)).Status);

        var factory = new TestFactory($"Data Source={t.DbPath}");
        var booking = new BookingService(factory, new StaticSchedulingOptions(SchedulingOptions.Standard()), new FixedTime(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new CancelledByFill(1, 1, 1), await booking.FillCancelledByAsync());
        using (var db = factory.CreateDbContext())
        {
            CancelledBy By(string id) => db.Reservations.AsNoTracking().Single(r => r.Id == Guid.Parse(id)).CancelledBy;
            Assert.Equal(CancelledBy.Desk, By("11111111-1111-1111-1111-111111111111"));
            Assert.Equal(CancelledBy.Moved, By("22222222-2222-2222-2222-222222222222"));
            Assert.Equal(CancelledBy.None, By("33333333-3333-3333-3333-333333333333"));
            Assert.Equal(CancelledBy.User, By("44444444-4444-4444-4444-444444444444"));
            Assert.Equal(CancelledBy.None, By("55555555-5555-5555-5555-555555555555"));
        }
        // A second start changes nothing.
        Assert.Equal(0, (await booking.FillCancelledByAsync()).Total);
    }
}
