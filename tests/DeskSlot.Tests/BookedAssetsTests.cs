using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Tests;

/// <summary>
/// The assets with the appointment: stored at booking as Soort and asset id,
/// taken over when moving, cleared at the anonymisation; the placeholder {middelen}; the desk page and the PDF.
/// </summary>
public class BookedAssetsTests
{
    private static readonly IReadOnlyList<BookedAsset> Two = [new("Laptop", "W22007"), new("Smartphone", "G20005")];

    [Fact]
    public void The_column_holds_only_Soort_and_asset_id_and_reading_is_tolerant()
    {
        var stored = BookedAssets.Serialize(Two);
        Assert.Equal("""[{"type":"Laptop","id":"W22007"},{"type":"Smartphone","id":"G20005"}]""", stored);
        Assert.Equal(Two, BookedAssets.Parse(stored));
        Assert.Null(BookedAssets.Serialize([]));
        Assert.Null(BookedAssets.Serialize(null));
        foreach (var bad in new[] { null, "", "  ", "niet-json", "{}", "[1,2]", "[null]" }) Assert.Empty(BookedAssets.Parse(bad));
        // Control characters go, long values are cut, at most ten, an asset without an id does not count.
        var many = Enumerable.Range(1, 12).Select(i => new BookedAsset("Laptop\n", "W" + i)).Append(new BookedAsset("Laptop", "  ")).ToList();
        var clean = BookedAssets.Parse(BookedAssets.Serialize(many));
        Assert.Equal(BookedAssets.MaxCount, clean.Count);
        Assert.All(clean, a => Assert.Equal("Laptop", a.Type));
        Assert.Equal(BookedAssets.MaxLength, BookedAssets.Parse(BookedAssets.Serialize([new("L", new string('x', 300))]))[0].Id.Length);
    }

    [Fact]
    public void The_sentence_is_a_list_after_Neem_mee_that_reads_with_any_template_name()
    {
        Assert.Equal("", BookedAssets.Sentence([]));
        Assert.Equal("Neem mee: Laptop W22007.", BookedAssets.Sentence([Two[0]]));
        Assert.Equal("Neem mee: Laptop W22007 en Smartphone G20005.", BookedAssets.Sentence(Two));
        Assert.Equal("Neem mee: Laptop W22007, AV-middelen AV1234 en Mini-PC M22001.",
            BookedAssets.Sentence([Two[0], new("AV-middelen", "AV1234"), new("Mini-PC", "M22001")]));
        Assert.Equal("Neem mee: W22007.", BookedAssets.Sentence([new("", "W22007")]));
        Assert.Equal("Laptop W22007, Smartphone G20005", BookedAssets.List(Two));
    }

    private static string Fill(string template, IReadOnlyList<BookedAsset>? assets) =>
        AppointmentHtml.Content(template, new AppointmentValues("Jan Voorbeeld", "Laptop vervangen", "maandag 12 oktober 2026", "10:00", "", "https://deskslot.example.nl/",
            Assets: assets), new MailColors());

    [Fact]
    public void Middelen_is_the_whole_sentence_and_without_assets_its_paragraph_goes()
    {
        var t = "<p>Eerst.</p><p>{middelen}</p><p>Daarna.</p>";
        var with = Fill(t, Two);
        Assert.Contains("Neem mee: Laptop W22007 en Smartphone G20005.", with);
        Assert.DoesNotContain("{middelen}", with);
        var without = Fill(t, []);
        Assert.DoesNotContain("middelen", without);
        Assert.DoesNotContain("Neem mee", without);
        Assert.Contains("Eerst.", without);
        Assert.Contains("Daarna.", without);
        // Not filled in (null): stays as typed, like {reden} outside the cancellation.
        Assert.Contains("{middelen}", Fill(t, null));
        // A value with a placeholder or HTML stays text.
        var odd = Fill(t, [new("<b>Laptop</b>", "{link}")]);
        Assert.Contains("&lt;b&gt;Laptop&lt;/b&gt; {link}", odd);
    }

    [Fact]
    public void The_texts_of_the_app_have_the_sentence_and_the_mails_fill_it_from_the_reservation()
    {
        Assert.Contains("{middelen}", AppointmentTexts.DefaultTemplate);
        Assert.Contains("{middelen}", ReminderTexts.DefaultTemplate);
        Assert.Contains("middelen", AppointmentHtml.Placeholders);
        var start = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        var svc = new Service { Name = "Laptop vervangen", SlotMinutes = 25 };
        var r = new Reservation { Id = Guid.NewGuid(), Name = "Jan Voorbeeld", Email = "jan@voorbeeld.nl", StartUtc = start, EndUtc = start.AddMinutes(25), Assets = BookedAssets.Serialize(Two) };
        Assert.Contains("Neem mee: Laptop W22007 en Smartphone G20005.", CalendarAppointment.Build(r, svc, "Europe/Amsterdam", new CalendarOptions(), "").Body);
        r.Assets = null;
        Assert.DoesNotContain("Neem mee", CalendarAppointment.Build(r, svc, "Europe/Amsterdam", new CalendarOptions(), "").Body);
        Assert.DoesNotContain("{middelen}", CalendarAppointment.Build(r, svc, "Europe/Amsterdam", new CalendarOptions(), "").Body);
        var (_, reminder) = ReminderMail.Build("Jan Voorbeeld", svc, start, "Europe/Amsterdam", "", new ReminderOptions(), assets: Two);
        Assert.Contains("Neem mee: Laptop W22007 en Smartphone G20005.", reminder);
        var (_, plain) = ReminderMail.Build("Jan Voorbeeld", svc, start, "Europe/Amsterdam", "", new ReminderOptions());
        Assert.DoesNotContain("middelen", plain);
        // An own text without {middelen} does not change.
        var own = new ReminderOptions { Text = "<p>Tot dan, {naam}.</p>" };
        Assert.DoesNotContain("Neem mee", ReminderMail.Build("Jan", svc, start, "Europe/Amsterdam", "", own, assets: Two).Html);
    }

    private const string Address = "https://topdesk.voorbeeld.nl";

    private static async Task FilterOnAsync(TestEnv env)
    {
        var s = new TopdeskSettings(env.Factory, new SecretProtector(new EphemeralDataProtectionProvider(), NullLogger<SecretProtector>.Instance), env.Time);
        Assert.True((await s.SaveAsync(new TopdeskOptions { Address = Address, LoginName = "api" }, "app-wachtwoord-voorbeeld", "beheerder")).Ok);
        await s.RecordTestAsync(Address, true, AuditEvents.TopdeskTestOk(Address), "beheerder");
        Assert.True((await s.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true }, "beheerder")).Ok);
        using var db = env.Factory.CreateDbContext();
        db.ServiceAssetTypes.Add(new ServiceAssetType { ServiceId = env.ServiceId, SortOrder = 1, TemplateId = TopdeskSamples.Laptop, TemplateName = "Laptop", PurchasedUntil = new DateOnly(2022, 12, 31) });
        db.SaveChanges();
    }

    private static readonly AssetLookup OldLaptop = new(AssetLookupOutcome.Found, [new AssetItem("W22007", TopdeskSamples.Laptop, new DateTime(2022, 8, 31, 22, 0, 0, DateTimeKind.Utc))]);

    private static async Task<BookResult> BookAsync(TestEnv env, string sam, TimeSlot slot, AssetLookup? lookup, Guid? replace = null)
    {
        var who = new AccessSubject(sam, null, null);
        var h = await env.Booking.CreateHoldAsync(sam, env.ServiceId, slot.StartUtc, replace, who);
        Assert.True(h.Ok, h.Error);
        return await env.Booking.BookAsync(h.HoldId, sam, "Naam " + sam, "x@voorbeeld.nl", "Organisatie", who, lookup);
    }

    [Fact]
    public async Task A_booking_stores_the_assets_of_its_tile_and_moving_takes_them_over()
    {
        using var env = new TestEnv();
        await FilterOnAsync(env);
        var booked = await BookAsync(env, "U1", env.Slot(2), OldLaptop);
        Assert.True(booked.Ok, booked.Error);
        Assert.Equal([new BookedAsset("Laptop", "W22007")], BookedAssets.Parse(booked.Reservation!.Assets));

        // Moving: the new appointment takes over the assets of the old one, also without (or with other) assets now.
        var moved = await BookAsync(env, "U1", env.Slot(4), AssetLookup.Unknown, booked.Reservation.Id);
        Assert.True(moved.Ok, moved.Error);
        using var db = env.Factory.CreateDbContext();
        Assert.Equal(booked.Reservation.Assets, (await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == moved.Reservation!.Id)).Assets);

        // Without a lookup, with a person unknown or without fitting assets: nothing stored.
        foreach (var (sam, lookup) in new[] { ("U2", (AssetLookup?)null), ("U3", AssetLookup.Unknown), ("U4", AssetLookup.NoAnswer("timeout")) })
            Assert.Null((await BookAsync(env, sam, env.Slot(6), lookup)).Reservation!.Assets);
    }

    [Fact]
    public async Task With_the_filter_off_a_booking_stores_no_assets()
    {
        using var env = new TestEnv();
        Assert.Null((await BookAsync(env, "U1", env.Slot(2), OldLaptop)).Reservation!.Assets);
    }

    [Fact]
    public async Task The_anonymisation_clears_the_assets()
    {
        using var e = new RetentionEnv();
        var old = e.AddReservation("ABCD", e.Cutoff.AddDays(-3), ReservationStatus.Attended);
        using (var db = e.Db())
        {
            db.Reservations.Single(r => r.Id == old.Id).Assets = BookedAssets.Serialize(Two);
            db.SaveChanges();
        }
        Assert.Equal(1, (await e.Service.RunAsync("beheerder1")).Counts.Reservations);
        using var check = e.Db();
        Assert.Null((await check.Reservations.AsNoTracking().SingleAsync(r => r.Id == old.Id)).Assets);
        // An already anonymous row with only assets is picked again (it still had a personal detail).
        using (var db = e.Db())
        {
            db.Reservations.Single(r => r.Id == old.Id).Assets = BookedAssets.Serialize(Two);
            db.SaveChanges();
        }
        Assert.Equal(1, (await e.Service.RunAsync("beheerder1")).Counts.Reservations);
    }

    private static readonly DateOnly Monday = new(2026, 10, 12);
    private static readonly DateTime Printed = new(2026, 10, 5, 8, 15, 0);
    private static readonly ReportColors Colors = new("#0b4a8f", "#cfd9e6", "#eceff3", "#556070", "#e6eef9");

    [Fact]
    public async Task The_desk_sees_the_assets_in_the_day_overview_and_in_part_1_of_the_pdf_only_when_there_are_any()
    {
        using var env = new DayEnv();
        var id = env.Add(Monday, "09:00", "Jan Voorbeeld");
        env.Add(Monday, "09:30", "Piet Proef");
        var (without, _) = await env.Get(Monday);
        Assert.DoesNotContain(ReportTexts.ColAssets, PdfText.Pages(DayReportPdf.Render(without, Printed, Colors))[0]);

        using (var db = env.E.Factory.CreateDbContext())
        {
            db.Reservations.Single(r => r.Id == id).Assets = BookedAssets.Serialize([new("Laptop", "W22007"), new("Smartphone", "G20005-MET-EEN-HEEL-LANGE-MIDDEL-ID-ZONDER-SPATIES")]);
            db.SaveChanges();
        }
        var (o, _) = await env.Get(Monday);
        var line = o.Lines.Single(l => l.Entry.Id == id);
        Assert.Equal("Laptop W22007, Smartphone G20005-MET-EEN-HEEL-LANGE-MIDDEL-ID-ZONDER-SPATIES", line.Entry.Assets);
        Assert.Equal("", o.Lines.Single(l => l.Entry.Id != id).Entry.Assets);

        var pdf = DayReportPdf.Render(o, Printed, Colors);
        var page = PdfText.Squeeze(PdfText.Pages(pdf)[0]);
        Assert.Contains(ReportTexts.ColAssets, page);
        Assert.Contains("LaptopW22007", page);
        // The long value stays within its cell (AddFitted): Tijd 3.2, Naam 6.0, Organisatie 4.5, Middelen 5.0, Status 5.0, Aanwezig 3.0 cm.
        const double cm = 72 / 2.54;
        var edges = new List<double> { 1.5 * cm };
        foreach (var w in new[] { 3.2, 6.0, 4.5, 5.0, 5.0, 3.0 }) edges.Add(edges[^1] + w * cm);
        var pieces = PdfText.Words(pdf, 0).Where(w => w.Size == 9 && w.Text.Length > 1 && "G20005-MET-EEN-HEEL-LANGE-MIDDEL-ID-ZONDER-SPATIES".Contains(w.Text)).ToList();
        Assert.NotEmpty(pieces);
        foreach (var w in pieces)
        {
            Assert.Equal(3, edges.Count(e => e <= w.X + 0.01) - 1);   // in the column Middelen
            var font = new PdfSharp.Drawing.XFont("Liberation Sans", w.Size, PdfSharp.Drawing.XFontStyleEx.Regular);
            var gfx = PdfSharp.Drawing.XGraphics.CreateMeasureContext(new PdfSharp.Drawing.XSize(2000, 2000), PdfSharp.Drawing.XGraphicsUnit.Point, PdfSharp.Drawing.XPageDirection.Downwards);
            Assert.True(w.X + gfx.MeasureString(w.Text, font).Width <= edges[4] - 6 + 0.01, $"'{w.Text}' loopt buiten de cel");
        }
    }
}
