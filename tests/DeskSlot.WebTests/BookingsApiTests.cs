using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The tab "Overzicht en export" through the API (part): admins only, POST, CSV export.</summary>
[Collection(WebCollection.Name)]
public class BookingsApiTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DevelopmentApp, Task<(HttpClient Admin, int Service)>> Setup = new();

    /// <summary>One admin and a few appointments per app (logging in has a limit per address).</summary>
    private Task<(HttpClient Admin, int Service)> Ready() => Setup.GetValue(app, async a =>
    {
        var admin = await Desk.LoginAsync(a, "boekingenbeheer", Roles.Admin);
        await using var db = await a.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var s = new Service { Name = "Boekingen test", Subtitle = "", SlotMinutes = 25, Active = true };
        db.Services.Add(s);
        await db.SaveChangesAsync();
        void Add(string sam, string name, DateTime start, ReservationStatus status) => db.Reservations.Add(new Reservation
        {
            Id = Guid.NewGuid(), Sam = sam, Name = name, Email = name.Length == 0 ? "" : sam.ToLowerInvariant() + "@example.nl",
            Organization = name.Length == 0 ? "" : "Organisatie A", ServiceId = s.Id, StartUtc = start, EndUtc = start.AddMinutes(25), Status = status,
            TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), CreatedUtc = start, ModifiedUtc = start
        });
        Add("BKA1", "Anna Boeking", new DateTime(2030, 3, 4, 8, 0, 0, DateTimeKind.Utc), ReservationStatus.Booked);
        Add("BKB1", "=1+1 Kwaad", new DateTime(2030, 3, 5, 8, 0, 0, DateTimeKind.Utc), ReservationStatus.Attended);
        Add("", "", new DateTime(2030, 3, 6, 8, 0, 0, DateTimeKind.Utc), ReservationStatus.Unregistered);
        for (var i = 0; i < 60; i++) Add($"BKP{i:00}", $"Pagina {i:00}", new DateTime(2030, 4, 1, 7, 0, 0, DateTimeKind.Utc).AddMinutes(30 * i), ReservationStatus.Booked);
        await db.SaveChangesAsync();
        return (admin, s.Id);
    });

    private static object Body(bool all = false, string? from = "2030-03-01", string? to = "2030-03-31", int[]? services = null, string[]? statuses = null, string? search = null, int page = 1) =>
        new { all, from, to, services, statuses, search, page };

    private static Task<HttpResponseMessage> Post(HttpClient c, string path, object body) => c.SendAsync(Limits.Request(HttpMethod.Post, path, body, Desk.Address));

    private static async Task<JsonObject> Search(HttpClient c, object body)
    {
        var r = await Post(c, "/api/admin/bookings/search", body);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static string[][] Rows(JsonObject d) => d["rows"]!.AsArray().Select(r => r!.AsArray().Select(v => (string)v!).ToArray()).ToArray();

    [Fact]
    public async Task An_admin_gets_the_list_with_the_columns_of_the_export()
    {
        var (admin, service) = await Ready();
        var d = await Search(admin, Body(services: [service]));
        Assert.Equal(3, (int)d["total"]!);
        Assert.Equal(BookingTable.Columns, d["columns"]!.AsArray().Select(c => (string)c!));
        var rows = Rows(d);
        Assert.Equal(["2030-03-04", "09:00", "Boekingen test", "", "Anna Boeking", "bka1@example.nl", "Organisatie A", "Geboekt", "", "0"], rows[0]);
        Assert.Equal([ReportTexts.Anonymous, "", "", ""], new[] { rows[2][4], rows[2][3], rows[2][5], rows[2][6] });
        Assert.Contains(d["statuses"]!.AsArray(), s => (string)s!["label"]! == "Niet geregistreerd");
    }

    [Fact]
    public async Task Filters_and_pages_of_fifty()
    {
        var (admin, service) = await Ready();
        Assert.Equal(1, (int)(await Search(admin, Body(from: "2030-03-05", to: "2030-03-05")))["total"]!);
        Assert.Equal(1, (int)(await Search(admin, Body(statuses: ["Attended"])))["total"]!);
        Assert.Equal("Anna Boeking", Rows(await Search(admin, Body(search: "anna")))[0][4]);
        var p1 = await Search(admin, Body(from: "2030-04-01", to: "2030-04-30", services: [service]));
        Assert.Equal((60, 2, 50), ((int)p1["total"]!, (int)p1["pages"]!, Rows(p1).Length));
        var p2 = await Search(admin, Body(from: "2030-04-01", to: "2030-04-30", services: [service], page: 2));
        Assert.Equal(10, Rows(p2).Length);
        Assert.Equal("Pagina 59", Rows(p2)[^1][4]);
        var all = await Search(admin, Body(all: true, from: null, to: null, services: [service]));
        Assert.Equal(63, (int)all["total"]!);
        var bad = await Post(admin, "/api/admin/bookings/search", Body(from: "2030-04-30", to: "2030-04-01"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains(BookingListTexts.FromAfterTo, await bad.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Desk_staff_and_ordinary_users_get_no_list_and_no_export()
    {
        await Ready();
        var desk = await Desk.LoginAsync(app, "boekingenbalie", Roles.Desk);
        foreach (var path in new[] { "/api/admin/bookings/search", "/api/admin/bookings/export" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(desk, path, Body())).StatusCode);
            var user = await app.CreateClient().SendAsync(Limits.Request(HttpMethod.Post, path, Body(), sam: "GEWOON1"));
            Assert.Contains(user.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        }
    }

    [Fact]
    public async Task The_search_text_never_goes_in_an_address()
    {
        var (admin, _) = await Ready();
        var get = await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/bookings/search?search=anna", address: Desk.Address));
        Assert.NotEqual(HttpStatusCode.OK, get.StatusCode);
        var getExport = await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/bookings/export?search=anna", address: Desk.Address));
        Assert.NotEqual(HttpStatusCode.OK, getExport.StatusCode);
    }

    [Fact]
    public async Task The_export_is_csv_with_no_store_the_same_rows_and_an_audit_line_without_names()
    {
        var (admin, service) = await Ready();
        var r = await Post(admin, "/api/admin/bookings/export", Body(services: [service], search: "a"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl?.NoStore);
        Assert.Contains("no-cache", r.Headers.Pragma.ToString());
        Assert.Equal("text/csv", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal("deskslot-afspraken-2030-03-01-2030-03-31.csv", r.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Datum;Tijd;Dienst;Gebruikersnaam;Naam;E-mailadres;Organisatie;Status;Geannuleerd door;Keer niet verschenen", lines[0]);
        Assert.Equal("2030-03-04;09:00;Boekingen test;;Anna Boeking;bka1@example.nl;Organisatie A;Geboekt;;0", lines[1]);
        Assert.Equal("2030-03-05;09:00;Boekingen test;;'=1+1 Kwaad;bkb1@example.nl;Organisatie A;Verschenen;;0", lines[2]);
        Assert.Equal(3, lines.Length);   // the search "a" does not find the anonymous row

        var audit = (await Limits.AuditAsync(app, AuditTexts.BookingsExportedText)).Last();
        Assert.Contains("2030-03-01 tot en met 2030-03-31", audit.Details);
        Assert.Contains("Boekingen test", audit.Details);
        Assert.Contains("alle statussen", audit.Details);
        Assert.Contains("met zoekterm", audit.Details);
        Assert.Contains("2 rijen", audit.Details);
        Assert.DoesNotContain("Anna", audit.Details);
        Assert.DoesNotContain("example.nl", audit.Details);
        Assert.DoesNotContain("zoekterm a", audit.Details);
    }

    [Fact]
    public async Task An_anonymous_appointment_is_exported_without_personal_data()
    {
        var (admin, service) = await Ready();
        var r = await Post(admin, "/api/admin/bookings/export", Body(from: "2030-03-06", to: "2030-03-06", services: [service]));
        var lines = (await r.Content.ReadAsStringAsync()).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal($"2030-03-06;09:00;Boekingen test;;{ReportTexts.Anonymous};;;Niet geregistreerd;;", lines[1]);
    }

    [Fact]
    public async Task The_export_needs_the_csrf_header()
    {
        var (admin, _) = await Ready();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/bookings/export") { Content = JsonContent.Create(Body()) };
        request.Headers.Add(AppFactory.ClientAddressHeader, Desk.Address);
        var r = await admin.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains(CsrfProtection.ErrorCode, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_export_says_who_cancelled_in_its_own_column()
    {
        var (admin, _) = await Ready();
        int service;
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            var s = new Service { Name = "Geannuleerd door test", Subtitle = "", SlotMinutes = 25, Active = true };
            db.Services.Add(s);
            await db.SaveChangesAsync();
            service = s.Id;
            void Add(string sam, int hour, ReservationStatus status, CancelledBy by) => db.Reservations.Add(new Reservation
            {
                Id = Guid.NewGuid(), Sam = sam, Name = "Naam " + sam, Email = "", Organization = "Organisatie A", ServiceId = s.Id,
                StartUtc = new DateTime(2030, 5, 6, hour, 0, 0, DateTimeKind.Utc), EndUtc = new DateTime(2030, 5, 6, hour, 25, 0, DateTimeKind.Utc),
                Status = status, CancelledBy = by, TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                CreatedUtc = DateTime.UtcNow, ModifiedUtc = DateTime.UtcNow
            });
            Add("GDA1", 7, ReservationStatus.Cancelled, CancelledBy.User);
            Add("GDA2", 8, ReservationStatus.Cancelled, CancelledBy.Desk);
            Add("GDA3", 9, ReservationStatus.Cancelled, CancelledBy.Moved);
            Add("GDA3", 10, ReservationStatus.Booked, CancelledBy.None);
            await db.SaveChangesAsync();
        }
        var r = await Post(admin, "/api/admin/bookings/export", Body(all: true, from: null, to: null, services: [service]));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var lines = (await r.Content.ReadAsStringAsync()).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith(";Status;Geannuleerd door;Keer niet verschenen", lines[0]);
        Assert.EndsWith(";Geannuleerd;Gebruiker;0", lines[1]);
        Assert.EndsWith(";Geannuleerd;Balie;0", lines[2]);
        Assert.EndsWith(";Geannuleerd;Verzet;0", lines[3]);
        Assert.EndsWith(";Geboekt;;0", lines[4]);
    }
}

/// <summary>The limit of 6 exports per admin per minute, and 422 above 50,000 rows (each its own app: the limits count per app).</summary>
[Collection(WebCollection.Name)]
public class BookingsExportLimitTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    [Fact]
    public async Task The_seventh_export_in_a_minute_gives_429()
    {
        var admin = await Desk.LoginAsync(app, "exportlimiet", Roles.Admin);
        var body = new { all = true, from = (string?)null, to = (string?)null, services = Array.Empty<int>(), statuses = Array.Empty<string>(), search = (string?)null, page = 1 };
        for (var i = 0; i < RateLimits.BookingsExportsPerAdmin; i++)
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/export", body, Desk.Address))).StatusCode);
        await Limits.AssertTooMany(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/export", body, Desk.Address)));
    }
}

[Collection(WebCollection.Name)]
public class BookingsExportTooManyTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    [Fact]
    public async Task More_than_the_maximum_rows_gives_422_with_a_dutch_message_and_no_file()
    {
        var admin = await Desk.LoginAsync(app, "exportgrens", Roles.Admin);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            var s = new Service { Name = "Grens", Subtitle = "", SlotMinutes = 25, Active = true };
            db.Services.Add(s);
            await db.SaveChangesAsync();
            var start = new DateTime(2020, 1, 1, 8, 0, 0, DateTimeKind.Utc);
            db.Reservations.AddRange(Enumerable.Range(0, BookingRules.MaxExportRows + 1).Select(i => new Reservation
            {
                Id = Guid.NewGuid(), Sam = "G" + i, Name = "Grens " + i, Email = "", Organization = "", ServiceId = s.Id,
                StartUtc = start.AddMinutes(i), EndUtc = start.AddMinutes(i + 25), Status = ReservationStatus.Attended,
                TokenHash = i.ToString("D64"), CreatedUtc = start, ModifiedUtc = start
            }));
            await db.SaveChangesAsync();
        }
        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/export",
            new { all = true, from = (string?)null, to = (string?)null, services = Array.Empty<int>(), statuses = Array.Empty<string>(), search = (string?)null, page = 1 }, Desk.Address));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var text = await r.Content.ReadAsStringAsync();
        Assert.Contains("TooManyRows", text);
        Assert.Contains("50001", text.Replace(".", ""));
        Assert.Empty(await Limits.AuditAsync(app, AuditTexts.BookingsExportedText));
    }
}
