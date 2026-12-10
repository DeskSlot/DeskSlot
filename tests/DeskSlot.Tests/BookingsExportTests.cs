using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>The bookings overview and its CSV export (part).</summary>
public class BookingsExportTests
{
    // ---------- the CSV writer ----------

    [Fact]
    public void The_file_starts_with_a_bom_has_semicolons_crlf_and_the_dutch_column_names()
    {
        var text = CsvWriter.ToText(BookingTable.Columns, [["2026-11-04", "09:00", "Laptop", "ABCD", "Jan Test", "jan@example.nl", "Organisatie A", "Geboekt", "", "0"]]);
        Assert.Equal('﻿', text[0]);
        Assert.Equal("﻿Datum;Tijd;Dienst;Gebruikersnaam;Naam;E-mailadres;Organisatie;Status;Geannuleerd door;Keer niet verschenen\r\n2026-11-04;09:00;Laptop;ABCD;Jan Test;jan@example.nl;Organisatie A;Geboekt;;0\r\n", text);
        Assert.DoesNotContain("\n2026", text.Replace("\r\n2026", ""));   // every line ends with CRLF
    }

    [Fact]
    public void The_columns_are_fixed_and_a_row_has_the_same_order()
    {
        Assert.Equal(["Datum", "Tijd", "Dienst", "Gebruikersnaam", "Naam", "E-mailadres", "Organisatie", "Status", "Geannuleerd door", "Keer niet verschenen"], BookingTable.Columns);
        var r = new BookingRow("d", "t", "s", "c", "n", "e", "o", "st", "2", "by");
        Assert.Equal(["d", "t", "s", "c", "n", "e", "o", "st", "by", "2"], BookingTable.Values(r));
        Assert.Equal(BookingTable.Columns.Count, BookingTable.Values(r).Count);
        Assert.Equal(BookingTable.Columns.Count, BookingTable.Kinds.Count);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("gewoon", "gewoon")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("zeg \"hallo\"", "\"zeg \"\"hallo\"\"\"")]
    [InlineData("regel 1\r\nregel 2", "\"regel 1\r\nregel 2\"")]
    [InlineData("regel 1\nregel 2", "\"regel 1\nregel 2\"")]
    [InlineData("Organisatie, B", "Organisatie, B")]
    [InlineData("Café Zoë", "Café Zoë")]
    public void A_value_is_quoted_only_when_needed(string value, string expected) => Assert.Equal(expected, CsvWriter.Field(value));

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+31 6 123", "'+31 6 123")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1:A2)", "'@SUM(A1:A2)")]
    [InlineData("=HYPERLINK(\"http://voorbeeld.nl\";\"klik\")", "\"'=HYPERLINK(\"\"http://voorbeeld.nl\"\";\"\"klik\"\")\"")]
    [InlineData("\t=1+1", "'\t=1+1")]
    [InlineData("\r=1+1", "\"'\r=1+1\"")]
    [InlineData("\n=1+1", "\"'\n=1+1\"")]
    [InlineData("   =1+1", "'   =1+1")]
    // Spaces and then a tab or line break.
    [InlineData(" \t=1+1", "' \t=1+1")]
    [InlineData("  \t @x", "'  \t @x")]
    [InlineData(" \n=1+1", "\"' \n=1+1\"")]
    [InlineData("Jan =1+1", "Jan =1+1")]
    [InlineData("jan-test@example.nl", "jan-test@example.nl")]
    [InlineData("A-B", "A-B")]
    public void A_formula_is_never_a_formula_in_excel(string value, string expected) => Assert.Equal(expected, CsvWriter.Field(value));

    [Fact]
    public async Task The_writer_streams_rows_with_the_same_rules()
    {
        static async IAsyncEnumerable<IReadOnlyList<string>> Rows()
        {
            yield return ["=1+1", "a;b"];
            await Task.Yield();
            yield return ["", "x"];
        }
        var w = new StringWriter();
        await CsvWriter.WriteAsync(w, ["A", "B"], Rows());
        Assert.Equal("﻿A;B\r\n'=1+1;\"a;b\"\r\n;x\r\n", w.ToString());
    }

    // ---------- the filter ----------

    [Fact]
    public void A_day_a_period_and_all_are_valid_and_other_input_gives_a_dutch_message()
    {
        var (day, _) = BookingRules.Parse(false, "2026-11-04", "2026-11-04", null, null, null);
        Assert.Equal(new DateOnly(2026, 11, 4), day!.From);
        Assert.Equal(day.From, day.To);
        var (all, _) = BookingRules.Parse(true, "onzin", null, [1, 2], ["Booked", "Unregistered"], "  jan  ");
        Assert.True(all!.All);
        Assert.Equal("jan", all.Search);
        Assert.Equal([ReservationStatus.Booked, ReservationStatus.Unregistered], all.Statuses.Order());
        Assert.Equal(BookingListTexts.FromAfterTo, BookingRules.Parse(false, "2026-11-05", "2026-11-04", null, null, null).Error);
        Assert.Equal(BookingListTexts.BadPeriod, BookingRules.Parse(false, "2026-11-04", null, null, null, null).Error);
        Assert.Equal(BookingListTexts.BadPeriod, BookingRules.Parse(false, "4-11-2026", "2026-11-04", null, null, null).Error);
        Assert.Equal(BookingListTexts.BadStatus, BookingRules.Parse(true, null, null, null, ["Onbekend"], null).Error);
        Assert.Equal(BookingListTexts.BadStatus, BookingRules.Parse(true, null, null, null, ["booked"], null).Error);
        Assert.Equal(BookingListTexts.BadServices, BookingRules.Parse(true, null, null, Enumerable.Range(1, 201), null, null).Error);
        Assert.NotNull(BookingRules.Parse(true, null, null, null, null, new string('a', 101)).Error);
        Assert.Null(BookingRules.Parse(true, null, null, null, null, "   ").Filter!.Search);
    }

    [Fact]
    public void The_period_is_local_time_and_the_file_name_has_no_personal_data()
    {
        var zone = TimeZoneHelper.Find("Europe/Amsterdam");
        var f = BookingRules.Parse(false, "2026-10-25", "2026-10-25", null, null, null).Filter!;
        var (from, to) = BookingRules.UtcRange(f, zone);
        Assert.Equal(new DateTime(2026, 10, 24, 22, 0, 0), from);   // summer time until 03:00 that day
        Assert.Equal(new DateTime(2026, 10, 25, 23, 0, 0), to);     // then winter time
        Assert.Equal("deskslot-afspraken-2026-10-25-2026-10-25.csv", BookingRules.FileName(f));
        Assert.Equal("deskslot-afspraken-alle.csv", BookingRules.FileName(BookingRules.Parse(true, null, null, null, null, "jan").Filter!));
        Assert.Equal((null, null), BookingRules.UtcRange(BookingRules.Parse(true, null, null, null, null, null).Filter!, zone));
    }

    [Fact]
    public void The_limits_are_the_agreed_values()
    {
        Assert.Equal(50, BookingRules.PageSize);
        Assert.Equal(50_000, BookingRules.MaxExportRows);
        Assert.Equal(100, BookingRules.MaxSearchLength);
    }

    // ---------- the query on a real database ----------

    private sealed class Env : IDisposable
    {
        public TestEnv E { get; } = new();
        public BookingsStore Store { get; }
        public int Other { get; }
        public Env()
        {
            Store = new BookingsStore(E.Factory, new StaticSchedulingOptions(E.Opt));
            using var db = E.Factory.CreateDbContext();
            var s = new Service { Name = "Telefoon vervangen", Subtitle = "", SlotMinutes = 25, Active = false };
            db.Services.Add(s);
            db.Users.Add(new AppUser { Id = "11111111-0000-0000-0000-000000000001", DisplayName = "Anna Test", Username = "ANTE", Email = "anna@example.nl", Organization = "Organisatie A" });
            db.People.Add(new Person { Sam = "11111111-0000-0000-0000-000000000001", Email = "anna.nieuw@example.nl" });
            db.SaveChanges();
            Other = s.Id;
        }
        public void Add(string sam, string name, string email, DateTime startUtc, int service, ReservationStatus status)
        {
            using var db = E.Factory.CreateDbContext();
            db.Reservations.Add(new Reservation
            {
                Id = Guid.NewGuid(), Sam = sam, Name = name, Email = email, Organization = name.Length == 0 ? "" : "Organisatie A", ServiceId = service,
                StartUtc = startUtc, EndUtc = startUtc.AddMinutes(25), Status = status, TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                CreatedUtc = startUtc.AddDays(-7), ModifiedUtc = startUtc.AddDays(-7)
            });
            db.SaveChanges();
        }
        public void Dispose() => E.Dispose();
    }

    private static BookingFilter F(bool all = true, string? from = null, string? to = null, int[]? services = null, string[]? statuses = null, string? search = null) =>
        BookingRules.Parse(all, from, to, services, statuses, search).Filter!;

    private static Env Filled()
    {
        var e = new Env();
        e.Add("11111111-0000-0000-0000-000000000001", "Anna Test", "anna@example.nl", new DateTime(2026, 11, 4, 8, 0, 0, DateTimeKind.Utc), e.E.ServiceId, ReservationStatus.Booked);
        e.Add("BERT", "Bert Voorbeeld", "bert@example.nl", new DateTime(2026, 11, 3, 13, 30, 0, DateTimeKind.Utc), e.Other, ReservationStatus.Cancelled);
        e.Add("CARL", "Carla =1+1", "carla@example.nl", new DateTime(2026, 6, 1, 7, 0, 0, DateTimeKind.Utc), e.E.ServiceId, ReservationStatus.Attended);
        e.Add("", "", "", new DateTime(2025, 1, 6, 8, 0, 0, DateTimeKind.Utc), e.E.ServiceId, ReservationStatus.Unregistered);   // anonymous
        return e;
    }

    [Fact]
    public async Task All_rows_sorted_with_local_time_code_and_last_known_address()
    {
        using var e = Filled();
        var p = await e.Store.PageAsync(F(), 1);
        Assert.Equal(4, p.Total);
        Assert.Equal(["2025-01-06", "2026-06-01", "2026-11-03", "2026-11-04"], p.Rows.Select(r => r.Date));
        var anna = p.Rows[3];
        Assert.Equal("09:00", anna.Time);   // 08:00 UTC is 09:00 in Amsterdam (winter time)
        Assert.Equal("ANTE", anna.Code);
        Assert.Equal("anna.nieuw@example.nl", anna.Email);   // the last known address (People)
        Assert.Equal("Geboekt", anna.Status);
        var bert = p.Rows[2];
        Assert.Equal("", bert.Code);   // no user name known: an empty cell
        Assert.Equal("bert@example.nl", bert.Email);   // no People row: the address of the booking
        Assert.Equal("Geannuleerd", bert.Status);
        Assert.Equal("09:00", p.Rows[1].Time);   // 07:00 UTC is 09:00 in summer time
        var anonymous = p.Rows[0];
        Assert.Equal((ReportTexts.Anonymous, "", "", ""), (anonymous.Name, anonymous.Code, anonymous.Email, anonymous.Organization));
        Assert.Equal("Niet geregistreerd", anonymous.Status);
    }

    [Fact]
    public async Task The_filters_period_services_statuses_and_search_work_together()
    {
        using var e = Filled();
        Assert.Single((await e.Store.PageAsync(F(false, "2026-11-04", "2026-11-04"), 1)).Rows);
        Assert.Equal(2, (await e.Store.PageAsync(F(false, "2026-11-01", "2026-11-30"), 1)).Total);
        Assert.Equal("Bert Voorbeeld", Assert.Single((await e.Store.PageAsync(F(services: [e.Other]), 1)).Rows).Name);
        Assert.Equal(2, (await e.Store.PageAsync(F(statuses: ["Attended", "Unregistered"]), 1)).Total);
        Assert.Equal("Anna Test", Assert.Single((await e.Store.PageAsync(F(search: "ANNA"), 1)).Rows).Name);       // name, not case sensitive
        Assert.Equal("Anna Test", Assert.Single((await e.Store.PageAsync(F(search: "nieuw@"), 1)).Rows).Name);     // last known address
        Assert.Equal("Anna Test", Assert.Single((await e.Store.PageAsync(F(search: "ante"), 1)).Rows).Name);       // code
        Assert.Equal("Bert Voorbeeld", Assert.Single((await e.Store.PageAsync(F(search: "BERT@EXAMPLE"), 1)).Rows).Name);
        Assert.Equal(0, (await e.Store.PageAsync(F(search: "geanonimiseerd"), 1)).Total);   // an anonymous row is never found
        Assert.Equal(0, (await e.Store.PageAsync(F(false, "2026-11-01", "2026-11-30", statuses: ["Attended"]), 1)).Total);
    }

    [Fact]
    public async Task The_search_ignores_case_also_for_letters_with_an_accent_and_has_no_wildcards()
    {
        // Compared in .NET, after the database filtered period, services and statuses.
        using var e = new Env();
        var start = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        var names = new[] { "ZOË Test", "zoë Klein", "Élise Test", "Äne Test", "D'Artagnan Test", "Pro%cent Test", "Onder_streep Test", "Gewoon Test" };
        for (var i = 0; i < names.Length; i++) e.Add($"ACC{i}", names[i], $"acc{i}@example.nl", start.AddHours(i), e.E.ServiceId, ReservationStatus.Booked);
        async Task<string[]> Found(string term) => (await e.Store.PageAsync(F(search: term), 1)).Rows.Select(r => r.Name).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["ZOË Test", "zoë Klein"], await Found("zoë"));
        Assert.Equal(["ZOË Test", "zoë Klein"], await Found("ZOË"));
        Assert.Equal(["Élise Test"], await Found("élise"));
        Assert.Equal(["Élise Test"], await Found("É"));
        Assert.Equal(["Äne Test"], await Found("ä"));
        Assert.Equal(["D'Artagnan Test"], await Found("d'art"));
        Assert.Equal(["Pro%cent Test"], await Found("%"));
        Assert.Equal(["Onder_streep Test"], await Found("_"));
        Assert.Empty(await Found("%test"));   // no wildcard: "%test" is not in any name
        Assert.Equal(2, await e.Store.CountAsync(F(search: "ZOË")));
        var exported = new List<BookingRow>();
        await foreach (var r in e.Store.StreamAsync(F(search: "zoë"))) exported.Add(r);
        Assert.Equal(2, exported.Count);
        Assert.Equal(7, (await e.Store.PageAsync(F(search: "TEST"), 1)).Total);   // every name but "zoë Klein"
    }

    [Fact]
    public async Task With_a_search_text_the_total_counts_all_matches_and_a_page_has_fifty()
    {
        using var e = new Env();
        var start = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 120; i++) e.Add($"S{i:000}", i % 2 == 0 ? $"Even {i:000}" : $"Oneven {i:000}", $"s{i:000}@example.nl", start.AddMinutes(30 * i), e.E.ServiceId, ReservationStatus.Booked);
        var p1 = await e.Store.PageAsync(F(search: "even"), 1);   // "Even" and "Oneven": all 120
        var p3 = await e.Store.PageAsync(F(search: "oneven"), 2);   // 60 rows, page 2: 10
        Assert.Equal((120, 50), (p1.Total, p1.Rows.Count));
        Assert.Equal((60, 10), (p3.Total, p3.Rows.Count));
        Assert.Equal("Oneven 119", p3.Rows[^1].Name);
    }

    [Fact]
    public async Task Pages_of_fifty_and_the_stream_gives_every_row_once()
    {
        using var e = new Env();
        var start = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 120; i++) e.Add($"U{i:000}", $"Test {i:000}", $"t{i:000}@example.nl", start.AddMinutes(30 * i), e.E.ServiceId, ReservationStatus.Attended);
        var p1 = await e.Store.PageAsync(F(), 1);
        var p3 = await e.Store.PageAsync(F(), 3);
        Assert.Equal(120, p1.Total);
        Assert.Equal(50, p1.Rows.Count);
        Assert.Equal("Test 000", p1.Rows[0].Name);
        Assert.Equal(20, p3.Rows.Count);
        Assert.Equal("Test 119", p3.Rows[^1].Name);
        Assert.Empty((await e.Store.PageAsync(F(), 4)).Rows);
        var all = new List<BookingRow>();
        await foreach (var r in e.Store.StreamAsync(F())) all.Add(r);
        Assert.Equal(120, all.Count);
        Assert.Equal(120, all.Select(r => r.Name).Distinct().Count());
        Assert.Equal(120, await e.Store.CountAsync(F()));
    }
}
