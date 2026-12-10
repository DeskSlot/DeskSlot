using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Reminders;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>The rules of attendance: which status may become which, and when.</summary>
public class AttendanceRulesTests
{
    private static readonly DateTime Now = new(2026, 10, 12, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Started = Now.AddMinutes(-5), Later = Now.AddMinutes(30);

    [Theory]
    [InlineData(ReservationStatus.Booked, ReservationStatus.Attended, null)]
    [InlineData(ReservationStatus.Booked, ReservationStatus.NoShow, null)]
    [InlineData(ReservationStatus.Booked, ReservationStatus.Booked, null)]              // nothing changes
    [InlineData(ReservationStatus.Unregistered, ReservationStatus.Attended, null)]      // correction afterwards
    [InlineData(ReservationStatus.Unregistered, ReservationStatus.NoShow, null)]
    [InlineData(ReservationStatus.Unregistered, ReservationStatus.Booked, "NotAllowed")]
    [InlineData(ReservationStatus.Attended, ReservationStatus.NoShow, null)]            // a wrong click is corrected
    [InlineData(ReservationStatus.Attended, ReservationStatus.Booked, null)]
    [InlineData(ReservationStatus.NoShow, ReservationStatus.Attended, null)]
    [InlineData(ReservationStatus.NoShow, ReservationStatus.Booked, null)]
    [InlineData(ReservationStatus.Cancelled, ReservationStatus.Attended, "Cancelled")]
    [InlineData(ReservationStatus.Cancelled, ReservationStatus.Booked, "Cancelled")]
    [InlineData(ReservationStatus.Booked, ReservationStatus.Cancelled, "BadStatus")]    // never cancel through attendance
    [InlineData(ReservationStatus.Booked, ReservationStatus.Unregistered, "BadStatus")]
    public void The_allowed_transitions(ReservationStatus from, ReservationStatus to, string? error) =>
        Assert.Equal(error, AttendanceRules.Check(from, to, false, Started, Now));

    [Fact]
    public void Nothing_before_the_start_and_nothing_for_an_anonymous_appointment()
    {
        Assert.Equal("NotStarted", AttendanceRules.Check(ReservationStatus.Booked, ReservationStatus.Attended, false, Later, Now));
        Assert.Null(AttendanceRules.Check(ReservationStatus.Booked, ReservationStatus.Attended, false, Now, Now));   // from the start itself
        Assert.Equal("Anonymous", AttendanceRules.Check(ReservationStatus.Unregistered, ReservationStatus.Attended, true, Started, Now));
        Assert.Empty(AttendanceRules.Actions(ReservationStatus.Booked, started: false));
        Assert.Equal([ReservationStatus.Attended, ReservationStatus.NoShow], AttendanceRules.Actions(ReservationStatus.Booked, true));
        Assert.Equal([ReservationStatus.NoShow, ReservationStatus.Booked], AttendanceRules.Actions(ReservationStatus.Attended, true));
        Assert.Empty(AttendanceRules.Actions(ReservationStatus.Cancelled, true));
    }

    [Fact]
    public void Clearing_gives_booked_or_unregistered_when_another_booked_appointment_exists()
    {
        Assert.Equal(ReservationStatus.Booked, AttendanceRules.Cleared(otherBooked: false));
        Assert.Equal(ReservationStatus.Unregistered, AttendanceRules.Cleared(otherBooked: true));
    }

}

/// <summary>Attendance through BookingService, on a real SQLite database.</summary>
public class AttendanceServiceTests
{
    // TestEnv: now is 2026-10-05 06:00 UTC; slots on Monday 12 October. Move the clock past the appointment first.
    private static Reservation Get(TestEnv e, Guid id)
    {
        using var db = e.Factory.CreateDbContext();
        return db.Reservations.AsNoTracking().Single(r => r.Id == id);
    }

    private static List<AuditEntry> Audit(TestEnv e, string action)
    {
        using var db = e.Factory.CreateDbContext();
        return db.AuditLog.AsNoTracking().OrderBy(x => x.Id).ToList().Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }

    private static async Task<Guid> Book(TestEnv e, string sam, int slot = 2)
    {
        var r = await e.BookFor(sam, e.Slot(slot));
        Assert.True(r.Ok, r.Error);
        return r.Reservation!.Id;
    }

    private static void After(TestEnv e, int slot) => e.Time.Now = new DateTimeOffset(e.Slot(slot).StartUtc.AddMinutes(1), TimeSpan.Zero);

    [Fact]
    public async Task Attended_noshow_and_back_with_an_audit_line_without_names()
    {
        using var e = new TestEnv();
        var id = await Book(e, "ABCD");
        Assert.Equal("NotStarted", (await e.Booking.SetAttendanceAsync(id, ReservationStatus.Attended, "balie")).Error);

        After(e, 2);
        var r = await e.Booking.SetAttendanceAsync(id, ReservationStatus.NoShow, "balie");
        Assert.True(r.Ok);
        Assert.Equal(ReservationStatus.NoShow, Get(e, id).Status);
        Assert.Equal(ReservationStatus.Attended, (await e.Booking.SetAttendanceAsync(id, ReservationStatus.Attended, "balie")).Status);
        Assert.Equal(ReservationStatus.Booked, (await e.Booking.SetAttendanceAsync(id, ReservationStatus.Booked, "balie")).Status);

        var unchanged = await e.Booking.SetAttendanceAsync(id, ReservationStatus.Booked, "balie");
        Assert.True(unchanged.Ok);
        Assert.False(unchanged.Changed);

        var lines = Audit(e, AuditTexts.AttendanceSetText);
        Assert.Equal(3, lines.Count);   // no line when nothing changed
        Assert.All(lines, l => Assert.Equal("balie", l.Who));
        Assert.Contains($"afspraak {id}: Geboekt → Niet verschenen", lines.Select(l => l.Details));
        Assert.All(lines, l => Assert.DoesNotContain("Naam ABCD", l.Details));
        Assert.All(lines, l => Assert.DoesNotContain("voorbeeld.nl", l.Details));
    }

    [Fact]
    public async Task Unregistered_is_corrected_and_cleared_becomes_unregistered_when_the_user_booked_again()
    {
        using var e = new TestEnv();
        // An earlier appointment of the same user and service, already recorded as Attended, and a new Booked one.
        var first = Guid.NewGuid();
        using (var db = e.Factory.CreateDbContext())
        {
            var start = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
            db.Reservations.Add(new Reservation
            {
                Id = first, Sam = "ABCD", Name = "Naam ABCD", Email = "", Organization = "", ServiceId = e.ServiceId, StartUtc = start, EndUtc = start.AddMinutes(25),
                Status = ReservationStatus.Attended, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = start.AddDays(-7), ModifiedUtc = start
            });
            db.SaveChanges();
        }
        await Book(e, "ABCD", 2);

        // Clearing the first one cannot make it Booked: the unique index allows one Booked row.
        var cleared = await e.Booking.SetAttendanceAsync(first, ReservationStatus.Booked, "balie");
        Assert.True(cleared.Ok);
        Assert.Equal(ReservationStatus.Unregistered, Get(e, first).Status);
        // And an Unregistered one is corrected afterwards.
        Assert.Equal(ReservationStatus.NoShow, (await e.Booking.SetAttendanceAsync(first, ReservationStatus.NoShow, "balie")).Status);
    }

    [Fact]
    public async Task Cancelled_unknown_and_too_old_appointments_are_refused()
    {
        using var e = new TestEnv();
        var id = await Book(e, "ABCD");
        var other = await Book(e, "EFGH", 3);
        Assert.True((await e.Booking.CancelAsync(id, "ABCD")).Ok);
        After(e, 2);
        Assert.Equal("Cancelled", (await e.Booking.SetAttendanceAsync(id, ReservationStatus.Attended, "balie")).Error);
        Assert.Equal("NotFound", (await e.Booking.SetAttendanceAsync(Guid.NewGuid(), ReservationStatus.Attended, "balie")).Error);

        // More than a year later the day overview no longer shows it, so the desk cannot change it either.
        e.Time.Now = new DateTimeOffset(2027, 11, 1, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal("NotFound", (await e.Booking.SetAttendanceAsync(other, ReservationStatus.Attended, "balie")).Error);
    }

    [Fact]
    public async Task All_attended_takes_only_started_booked_appointments_of_the_list_with_one_audit_line()
    {
        using var e = new TestEnv();
        var a = await Book(e, "AAAA", 2);
        var b = await Book(e, "BBBB", 2);
        var noShow = await Book(e, "CCCC", 2);
        var later = await Book(e, "DDDD", 10);
        var notInList = await Book(e, "EEEE", 2);
        After(e, 2);
        Assert.True((await e.Booking.SetAttendanceAsync(noShow, ReservationStatus.NoShow, "balie")).Ok);

        var (error, changed) = await e.Booking.MarkAllAttendedAsync([a, b, noShow, later, Guid.NewGuid()], "balie");
        Assert.Null(error);
        Assert.Equal(new[] { a, b }.Order(), changed.Order());
        Assert.Equal(ReservationStatus.Attended, Get(e, a).Status);
        Assert.Equal(ReservationStatus.NoShow, Get(e, noShow).Status);      // a registration is never overwritten
        Assert.Equal(ReservationStatus.Booked, Get(e, later).Status);       // not started yet
        Assert.Equal(ReservationStatus.Booked, Get(e, notInList).Status);   // not shown, not changed
        var line = Assert.Single(Audit(e, AuditTexts.AttendanceAllText));
        Assert.StartsWith("2 afspraken: Geboekt → Verschenen; ", line.Details);
        Assert.Contains(a.ToString(), line.Details);

        Assert.Empty((await e.Booking.MarkAllAttendedAsync([a, b], "balie")).Changed);   // nothing left: no second line
        Assert.Single(Audit(e, AuditTexts.AttendanceAllText));
        Assert.Equal("TooMany", (await e.Booking.MarkAllAttendedAsync(Enumerable.Range(0, AttendanceRules.MaxBulk + 1).Select(_ => Guid.NewGuid()).ToList(), "balie")).Error);
    }
}

/// <summary>"Opnieuw uitnodigen": at most once per appointment, with the mail layer of the reminders.</summary>
public class InvitationTests
{
    private sealed class Env : IDisposable
    {
        public OutboxEnv O { get; } = new();
        public TestEnv E => O.E;
        public FakeMailService Mail { get; } = new();
        public StaticCalendarOptions Calendar { get; } = new(new CalendarOptions
        {
            Enabled = false,   // the link itself may be off: an invitation is a deliberate action (like the test mail)
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl",
            AllowedDomains = new() { "voorbeeld.nl" }
        });
        public StaticAppUrl AppUrl { get; } = new("https://deskslot.example.nl/");
        public InvitationService Service { get; }

        public Env()
        {
            Service = new InvitationService(E.Factory, new InvitationSettings(E.Factory), new ReminderSettings(E.Factory, new ReminderSignal()), Calendar, AppUrl,
                new StaticSchedulingOptions(E.Opt), Mail, O.Outbox, new MaintenanceGate(), E.Time);
        }

        public async Task<Guid> NoShow(string sam = "ABCD")
        {
            var r = await E.BookFor(sam, E.Slot(2));
            Assert.True(r.Ok, r.Error);
            E.Time.Now = new DateTimeOffset(E.Slot(2).StartUtc.AddMinutes(30), TimeSpan.Zero);
            Assert.True((await E.Booking.SetAttendanceAsync(r.Reservation!.Id, ReservationStatus.NoShow, "balie")).Ok);
            return r.Reservation.Id;
        }

        public Invitation Row(Guid id)
        {
            using var db = E.Factory.CreateDbContext();
            return db.Invitations.AsNoTracking().Single(x => x.ReservationId == id);
        }

        public void Dispose() => O.Dispose();
    }

    [Fact]
    public async Task One_invitation_per_appointment_with_date_and_service_only()
    {
        using var env = new Env();
        var id = await env.NoShow();
        Assert.True((await env.Service.RequestAsync(id, "balie")).Ok);
        Assert.Equal("AlreadyInvited", (await env.Service.RequestAsync(id, "balie")).Error);

        var run = await env.Service.RunOnceAsync();
        Assert.Equal(1, run.Sent);
        var (mail, _) = Assert.Single(env.Mail.Sent);
        Assert.Equal("abcd@voorbeeld.nl", mail.To);
        Assert.Equal("Nieuwe afspraak maken: Laptop vervangen (Test)", mail.Subject);
        Assert.Contains("maandag 12 oktober 2026", mail.HtmlBody);
        Assert.Contains("https://deskslot.example.nl/", mail.HtmlBody);
        Assert.DoesNotContain("10:00", mail.HtmlBody);   // no time of the missed appointment
        Assert.Equal(ReminderState.Sent, env.Row(id).State);

        // Still only once: not again after sending, and a second round sends nothing.
        Assert.Equal("AlreadyInvited", (await env.Service.RequestAsync(id, "balie")).Error);
        Assert.Equal(0, (await env.Service.RunOnceAsync()).Sent);
        Assert.Single(env.Mail.Sent);
    }

    [Fact]
    public async Task Only_after_noshow_and_only_when_mail_and_the_link_can_go()
    {
        using var env = new Env();
        var r = await env.E.BookFor("ABCD", env.E.Slot(2));
        Assert.Equal("NotNoShow", (await env.Service.RequestAsync(r.Reservation!.Id, "balie")).Error);
        Assert.Equal("NotFound", (await env.Service.RequestAsync(Guid.NewGuid(), "balie")).Error);

        var id = await env.NoShow("EFGH");
        env.AppUrl.Current = "";
        Assert.Equal("NoAppUrl", (await env.Service.RequestAsync(id, "balie")).Error);
        env.AppUrl.Current = "https://deskslot.example.nl/";
        env.Calendar.Current.Mailbox = "";
        Assert.Equal("MailNotConfigured", (await env.Service.RequestAsync(id, "balie")).Error);
    }

    [Fact]
    public async Task Cleared_before_sending_skips_and_send_as_missing_fails_and_can_be_tried_again_once()
    {
        using var env = new Env();
        var id = await env.NoShow();
        Assert.True((await env.Service.RequestAsync(id, "balie")).Ok);
        env.Mail.Results.Enqueue(FakeMailService.SendAsDenied());
        Assert.Equal(1, (await env.Service.RunOnceAsync()).Failed);
        Assert.Equal(ReminderState.Failed, env.Row(id).State);
        Assert.Equal(ReminderTexts.SendAsDenied, env.Row(id).LastErrorText);

        Assert.True((await env.Service.RequestAsync(id, "balie")).Ok);   // Failed: tried again, no second row
        Assert.Equal(ReminderState.Pending, env.Row(id).State);
        Assert.True((await env.E.Booking.SetAttendanceAsync(id, ReservationStatus.Attended, "balie")).Ok);
        Assert.Equal(1, (await env.Service.RunOnceAsync()).Skipped);
        Assert.Equal(ReminderState.Skipped, env.Row(id).State);
        Assert.Contains("draft-1", env.Mail.Deleted);   // the draft of the failed try is removed
        Assert.Empty(env.Mail.Sent);
    }

    [Fact]
    public void The_text_is_cleaned_the_values_encoded_and_only_date_and_service_filled()
    {
        var svc = new Service { Name = "Laptop", Subtitle = "<b>2026</b>" };
        var cal = "https://deskslot.example.nl/";
        var (subject, html) = InvitationMail.Build("<script>x</script>", svc, new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc), "Europe/Amsterdam",
            cal, new InvitationOptions { Text = "<p>{naam} {dienst} {datum} [{tijd}] [{instructies}] <img src=x onerror=alert(1)></p>" }, "");
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<b>2026</b>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("[] []", html);   // time and instructions stay empty
        Assert.Equal("Nieuwe afspraak maken: Laptop (<b>2026</b>)", subject);   // the subject is plain text of the mail header
    }

    // The link in the standard text says what the sentence says; an own text keeps the link text.
    [Fact]
    public void The_standard_text_has_the_link_Nieuwe_afspraak_maken_and_an_own_text_keeps_its_link_text()
    {
        var svc = new Service { Name = "Laptop" };
        var cal = "https://deskslot.example.nl/";
        var start = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        var (_, standard) = InvitationMail.Build("Jan", svc, start, "Europe/Amsterdam", cal, new InvitationOptions(), "");
        Assert.Contains(">" + InvitationTexts.LinkText + "</a>", standard);
        Assert.DoesNotContain(AppointmentTexts.LinkText, standard);
        Assert.Contains("Je kunt een nieuwe afspraak maken.", standard);

        var (_, own) = InvitationMail.Build("Jan", svc, start, "Europe/Amsterdam", cal, new InvitationOptions { Text = "<p>Bekijk het hier: {link}</p>" }, "");
        Assert.Contains(">" + AppointmentTexts.LinkText + "</a>", own);
        Assert.DoesNotContain(InvitationTexts.LinkText, own);
    }

    [Fact]
    public void The_appointment_and_the_reminder_keep_their_link_text()
    {
        Assert.Contains("Wil je de afspraak wijzigen of annuleren? Gebruik deze link: {link}", AppointmentTexts.DefaultTemplate);
        Assert.Contains("Wil je de afspraak wijzigen of annuleren? Gebruik deze link: {link}", ReminderTexts.DefaultTemplate);
        var html = AppointmentHtml.Build(MailFrame.Default, AppointmentTexts.DefaultTemplate,
            new AppointmentValues("Jan", "Laptop", "maandag 12 oktober 2026", "10:00", "", "https://deskslot.example.nl/"));
        Assert.Contains(">" + AppointmentTexts.LinkText + "</a>", html);
    }
}

/// <summary>The .xlsx export: the same table as the CSV, real dates and times, the same formula protection.</summary>
public class XlsxExportTests
{
    private static readonly IReadOnlyList<IReadOnlyList<string>> Rows =
    [
        ["2026-11-04", "09:00", "Laptop vervangen", "ABCD", "Jan Test", "jan@example.nl", "Organisatie A", "Geboekt", "", "0"],
        ["2026-11-05", "13:25", "=1+1", "+31", "-min", "@x", " =spatie", "Niet verschenen", "", "2"],
        ["2026-11-06", "16:00", "Café Zoë; \"a\"", "", ReportTexts.Anonymous, "", "", "Geannuleerd", "Balie", ""],
    ];

    /// <summary>Reads every cell back as the text the CSV has: dates as yyyy-MM-dd, times as HH:mm, numbers as digits.</summary>
    private static List<List<string>> ReadBack(byte[] xlsx, out List<List<(uint Style, bool Formula, string? Type)>> meta)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        var book = doc.WorkbookPart!;
        var formats = book.WorkbookStylesPart!.Stylesheet!.CellFormats!.Elements<CellFormat>().ToList();
        var result = new List<List<string>>();
        meta = new();
        foreach (var row in book.WorksheetParts.Single().Worksheet!.Descendants<Row>())
        {
            var values = new List<string>();
            var info = new List<(uint, bool, string?)>();
            foreach (var c in row.Elements<Cell>())
            {
                var style = c.StyleIndex?.Value ?? 0;
                var numFmt = formats[(int)style].NumberFormatId?.Value ?? 0;
                string text;
                if (c.DataType?.Value == CellValues.InlineString) text = c.InlineString!.InnerText;
                else if (numFmt == 164) text = DateTime.FromOADate(double.Parse(c.CellValue!.Text, System.Globalization.CultureInfo.InvariantCulture)).ToString("yyyy-MM-dd");
                else if (numFmt == 165) text = DateTime.FromOADate(double.Parse(c.CellValue!.Text, System.Globalization.CultureInfo.InvariantCulture)).ToString("HH:mm");
                else text = c.CellValue!.Text;
                values.Add(text);
                info.Add((style, c.CellFormula is not null, c.DataType is null ? null : c.DataType.Value == CellValues.InlineString ? "InlineString" : "Other"));
            }
            result.Add(values);
            meta.Add(info);
        }
        return result;
    }

    // The widths follow the content, between 8 and 60 characters; the header and filter stay.
    [Fact]
    public void The_column_widths_follow_the_content_within_bounds()
    {
        var mail = "een.heel.lange.naam.van.een.collega@afdeling.example.nl";            // 55 characters
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["2026-11-04", "09:00", "Laptop vervangen (ronde 2026, tweede helft)", "ABCD", "Jan Test", mail, new string('x', 200), "Niet geregistreerd", "", "12"],
        ];
        var xlsx = XlsxWriter.Write(BookingTable.Columns, BookingTable.Kinds, rows, BookingListTexts.SheetName);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        var sheet = doc.WorkbookPart!.WorksheetParts.Single().Worksheet!;
        var widths = sheet.Descendants<Column>().Select(c => c.Width!.Value).ToList();
        Assert.Equal(BookingTable.Columns.Count, widths.Count);
        Assert.Equal(12, widths[0]);                                                      // a date: 10 + 2
        Assert.Equal(XlsxWriter.MinWidth, widths[1]);                                     // a time: never below the minimum
        Assert.Equal("Laptop vervangen (ronde 2026, tweede helft)".Length + 2, widths[2]); // the service is no longer cut off
        Assert.Equal(mail.Length + 2, widths[5]);                                         // the e-mail address neither
        Assert.Equal(XlsxWriter.MaxWidth, widths[6]);                                     // a very long value: at most 60
        Assert.Equal("Geannuleerd door".Length + 4, widths[8]);                           // A header with room for the filter
        Assert.Equal("Keer niet verschenen".Length + 4, widths[9]);                       // the header with room for the filter
        Assert.All(sheet.Descendants<Column>(), c => Assert.True(c.CustomWidth!.Value));
        Assert.NotNull(sheet.Descendants<AutoFilter>().Single().Reference);
        Assert.Equal(BookingTable.Columns, ReadBack(xlsx, out _)[0]);
    }

    [Fact]
    public void The_workbook_has_exactly_the_columns_and_content_of_the_csv()
    {
        var xlsx = XlsxWriter.Write(BookingTable.Columns, BookingTable.Kinds, Rows, BookingListTexts.SheetName);
        var back = ReadBack(xlsx, out _);
        Assert.Equal(BookingTable.Columns, back[0]);
        // The CSV of the same table, unquoted again: the same values in the same order.
        var csv = CsvWriter.ToText(BookingTable.Columns, Rows).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(csv.Length, back.Count);
        for (var i = 0; i < Rows.Count; i++)
            Assert.Equal(Rows[i], back[i + 1]);
        Assert.Equal(string.Join(";", BookingTable.Columns), csv[0]);
    }

    [Fact]
    public void Dates_and_times_are_real_values_and_a_formula_is_never_written()
    {
        var xlsx = XlsxWriter.Write(BookingTable.Columns, BookingTable.Kinds, Rows, BookingListTexts.SheetName);
        ReadBack(xlsx, out var meta);
        var first = meta[1];
        Assert.Equal(XlsxWriter.StyleDate, first[0].Style);
        Assert.Null(first[0].Type);                         // a number, not text
        Assert.Equal(XlsxWriter.StyleTime, first[1].Style);
        Assert.All(meta.SelectMany(m => m), c => Assert.False(c.Formula));
    }

    [Fact]
    public void A_value_the_csv_neutralizes_gets_the_quote_prefix_and_stays_text()
    {
        var xlsx = XlsxWriter.Write(BookingTable.Columns, BookingTable.Kinds, Rows, BookingListTexts.SheetName);
        var back = ReadBack(xlsx, out var meta);
        for (var col = 0; col < BookingTable.Columns.Count; col++)
        {
            var value = Rows[1][col];
            if (BookingTable.Kinds[col] != CellKind.Text) continue;
            var expected = CsvWriter.Neutralize(value) != value ? XlsxWriter.StyleQuoted : XlsxWriter.StylePlain;
            Assert.Equal(expected, meta[2][col].Style);
            Assert.Equal("InlineString", meta[2][col].Type);
            Assert.Equal(value, back[2][col]);   // the value itself is unchanged (the apostrophe is the style)
        }
        Assert.Equal(XlsxWriter.StyleQuoted, meta[2][2].Style);   // "=1+1"
        Assert.Equal(XlsxWriter.StyleQuoted, meta[2][6].Style);   // " =spatie"
    }

    [Fact]
    public void Characters_xml_does_not_allow_are_left_out_and_a_bad_value_stays_text()
    {
        Assert.Equal("ab", XlsxWriter.XmlSafe("a\u0001b"));
        Assert.Equal("Zoë 😀", XlsxWriter.XmlSafe("Zoë 😀"));
        var cell = XlsxWriter.Cell("A2", "geen datum", CellKind.Date);
        Assert.Equal(CellValues.InlineString, cell.DataType!.Value);
        Assert.Equal("AA", XlsxWriter.Column(26));
        Assert.Equal("I1", XlsxWriter.Ref(8, 1));
    }
}

/// <summary>The PDF "Afspraken per dag" shows the registration: Ja or Nee in the column Aanwezig, otherwise the empty box.</summary>
public class AttendancePdfTests
{
    // The result is in the column Status; Aanwezig is always the empty box for paper (FO 8.2).
    [Fact]
    public async Task The_pdf_shows_the_result_in_status_and_leaves_the_box_empty()
    {
        using var env = new DayEnv();
        var monday = new DateOnly(2026, 10, 12);
        env.Add(monday, "09:00", "Collega Aanwezig", status: ReservationStatus.Attended);
        env.Add(monday, "09:30", "Collega Afwezig", status: ReservationStatus.NoShow);
        env.Add(monday, "10:00", "Collega Nog", status: ReservationStatus.Booked);
        env.Add(monday, "10:30", "Collega Vergeten", status: ReservationStatus.Unregistered);
        var (o, _) = await env.Get(monday);
        var text = PdfText.Compact(DayReportPdf.Render(o, new DateTime(2026, 10, 12, 12, 0, 0), new ReportColors("#0b4a8f", "#cfd9e6", "#eceff3", "#556070")));
        Assert.Contains(PdfText.Squeeze("Aanwezig"), text);
        Assert.Contains(PdfText.Squeeze("Collega Aanwezig"), text);
        foreach (var status in new[] { "Verschenen", "Niet verschenen", "Geboekt", "Niet geregistreerd" })
        {
            Assert.Contains(PdfText.Squeeze(status), text);
            Assert.DoesNotContain(PdfText.Squeeze(status + " Ja"), text);
            Assert.DoesNotContain(PdfText.Squeeze(status + " Nee"), text);
        }
    }
}

/// <summary>"Uitgenodigd op" in the notation of the tab Afspraken, not in ISO notation.</summary>
public class InvitedAtNotationTests
{
    [Theory]
    [InlineData(2026, 11, 5, 19, 39, "donderdag 5 november 2026 om 20:39")]   // winter time, UTC+1
    [InlineData(2026, 10, 12, 8, 5, "maandag 12 oktober 2026 om 10:05")]     // summer time, UTC+2
    public void The_moment_is_written_out_like_the_rest_of_the_tab(int y, int m, int d, int h, int min, string expected) =>
        Assert.Equal(expected, ReportTexts.DateAndTime(new DateTime(y, m, d, h, min, 0, DateTimeKind.Utc), TimeZoneHelper.Find("Europe/Amsterdam")));
}
