using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using Xunit.Abstractions;

namespace DeskSlot.WebTests;

/// <summary>
/// Database size: a temporary database with about 5 years of data (10,000 appointments, 2,000 users,
/// 50,000 audit lines), then the times of availability, slots, the day overview, the preview of the clean-up task and
/// a backup (VACUUM INTO), and the size of the file. Only on request (Category=Belasting); the data is made up.
/// </summary>
[Collection(WebCollection.Name)]
public class DatabaseSizeTests(ITestOutputHelper output)
{
    private const int Users = 2000, Appointments = 10_000, AuditLines = 50_000, ServicesCount = 4;
    // A bound against hanging only: on the development VM each step takes well under a second (see the report).
    private static readonly TimeSpan PerRequest = TimeSpan.FromSeconds(30);

    [LoadFact, Trait("Category", LoadSettings.Category)]
    public async Task Five_years_of_data_stay_fast_enough()
    {
        using var app = new LoadApp();
        var nl = CultureInfo.GetCultureInfo("nl-NL");
        var report = new StringBuilder();
        report.AppendLine("=== Databasegrootte: ongeveer 5 jaar aan gegevens ===");
        report.AppendLine(LoadRun.Machine());
        report.AppendLine("Let op: de tijden zijn pessimistisch, want de app en de test draaien op dezelfde machine.");

        var fill = Stopwatch.StartNew();
        var serviceIds = await FillAsync(app);
        fill.Stop();
        var settings = app.Services.GetRequiredService<SchedulingSettings>();
        var rules = settings.Current;
        if (LoadSettings.Step is { } step)
        {
            rules.StartStepMinutes = step;
            await settings.SaveAsync(rules, await settings.GetOverridesAsync(), "belastingtest");
        }
        report.AppendLine(string.Format(nl, "Stap voor begintijden: {0} minuten.", SlotGenerator.StartStep(settings.Current)));
        report.AppendLine(string.Format(nl, "Vullen: {0} afspraken, {1} gebruikers, {2} auditregels in {3:0.0} s.", Appointments, Users, AuditLines, fill.Elapsed.TotalSeconds));
        report.AppendLine(Sizes(app, nl));

        var run = new LoadRun(app.LoadClient());
        var admin = await Desk.LoginAsync(app, "groottebeheer", Roles.Admin);
        var times = new List<(string Name, List<double> Ms)>();

        async Task Measure(string name, int count, Func<Task<HttpStatusCode>> step)
        {
            var ms = new List<double>();
            for (var i = 0; i < count; i++)
            {
                var w = Stopwatch.StartNew();
                var status = await step();
                w.Stop();
                Assert.Equal(HttpStatusCode.OK, status);
                Assert.True(w.Elapsed < PerRequest, $"{name} duurde {w.Elapsed}.");
                ms.Add(w.Elapsed.TotalMilliseconds);
            }
            times.Add((name, ms));
        }

        await Measure("GET /api/availability (november 2026)", 5, async () => (HttpStatusCode)(await run.Get($"/api/availability?serviceId={serviceIds[0]}&year=2026&month=11", "GROOTTE")).Status);
        await Measure("GET /api/availability (eerste maand)", 5, async () => (HttpStatusCode)(await run.Get($"/api/availability?serviceId={serviceIds[0]}", "GROOTTE")).Status);
        await Measure("GET /api/slots (4 november 2026)", 5, async () => (HttpStatusCode)(await run.Get($"/api/slots?serviceId={serviceIds[0]}&date=2026-11-04", "GROOTTE")).Status);
        await Measure("GET /api/desk/day (4 november 2026)", 5, async () => (await Desk.Day(admin, "?date=2026-11-04")).StatusCode);
        await Measure("GET /api/desk/day (een dag een half jaar terug)", 5, async () => (await Desk.Day(admin, "?date=2026-05-06")).StatusCode);
        await Measure("GET /api/admin/retention/preview", 3, async () =>
            (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/retention/preview", address: Desk.Address))).StatusCode);
        // The tab Overzicht en export: a page within 2 seconds and an export of all rows within 10 seconds on a slow
        // development PC (on the VM a page takes well under a second); far above these something is wrong, not slow.
        object Bookings(bool all, string? search, int page) => new { all, from = all ? null : "2026-01-01", to = all ? null : "2026-12-31",
            services = Array.Empty<int>(), statuses = Array.Empty<string>(), search, page };
        async Task<HttpStatusCode> Within(TimeSpan limit, Func<Task<HttpResponseMessage>> call)
        {
            var w = Stopwatch.StartNew();
            using var r = await call();
            var body = await r.Content.ReadAsByteArrayAsync();
            w.Stop();
            Assert.True(w.Elapsed < limit, $"{r.RequestMessage?.RequestUri} duurde {w.Elapsed}, langer dan {limit}.");
            if (r.RequestMessage!.RequestUri!.AbsolutePath.EndsWith("/export", StringComparison.Ordinal))
                Assert.Equal(Appointments + 1, Encoding.UTF8.GetString(body).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
            return r.StatusCode;
        }
        var page = TimeSpan.FromSeconds(2);
        await Measure("POST /api/admin/bookings/search (alles, pagina 1)", 5, () => Within(page, () =>
            admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/search", Bookings(true, null, 1), Desk.Address))));
        await Measure("POST /api/admin/bookings/search (alles, pagina 200)", 5, () => Within(page, () =>
            admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/search", Bookings(true, null, 200), Desk.Address))));
        await Measure("POST /api/admin/bookings/search (2026, zoekterm)", 5, () => Within(page, () =>
            admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/search", Bookings(false, "gebruiker00", 1), Desk.Address))));
        await Measure("POST /api/admin/bookings/export (alle 10.000)", 2, () => Within(TimeSpan.FromSeconds(10), () =>
            admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/bookings/export", Bookings(true, null, 1), Desk.Address))));

        // The worst case of the first month: every place taken during the opening hours of every day of the
        // window, so every candidate start of every day is checked and none fits (after the export, which counts rows).
        var full = await FillWindowAsync(app, settings.Current);
        await Measure("GET /api/availability (eerste maand, alles vol)", 5, async () =>
        {
            var r = await run.Get($"/api/availability?serviceId={full}", "GROOTTE");
            Assert.True((bool)r.Body!["noFreeDays"]!);
            return (HttpStatusCode)r.Status;
        });

        await Measure("POST /api/admin/backup/run (VACUUM INTO)", 2, async () =>
            (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/backup/run", new { }, Desk.Address))).StatusCode);

        report.AppendLine("Tijden (ms): aantal, gemiddeld, p50, max");
        foreach (var (name, ms) in times)
        {
            var sorted = ms.OrderBy(x => x).ToList();
            report.AppendLine(string.Format(nl, "  {0,-50} {1,3} {2,9:0.0} {3,9:0.0} {4,9:0.0}", name, sorted.Count, sorted.Average(), LoadRun.Percentile(sorted, 0.5), sorted[^1]));
        }
        report.AppendLine(Sizes(app, nl));
        var backups = Directory.GetFiles(Path.Combine(app.Folder, "data", "backup"), "*.db");
        Assert.NotEmpty(backups);
        report.AppendLine(string.Format(nl, "Back-upbestand: {0:0.0} MB ({1}).", new FileInfo(backups.OrderBy(f => f, StringComparer.Ordinal).Last()).Length / 1e6, backups.Length == 1 ? "1 bestand" : backups.Length + " bestanden"));
        LoadAsserts.CleanLog(app);
        LoadAsserts.Wal(app);
        LoadRun.Publish(output, "databasegrootte", report.ToString());
    }

    private static string Sizes(AppFactory app, CultureInfo nl)
    {
        static double Mb(string f) => File.Exists(f) ? new FileInfo(f).Length / 1e6 : 0;
        return string.Format(nl, "Databasebestand: {0:0.0} MB, met het WAL-bestand {1:0.0} MB erbij.", Mb(app.DatabasePath), Mb(app.DatabasePath + "-wal"));
    }

    /// <summary>A service of 25 minutes and, on every workday of the window, as many appointments as places over the whole opening hours.</summary>
    private static async Task<int> FillWindowAsync(LoadApp app, SchedulingOptions o)
    {
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var zone = TimeZoneHelper.Find(o.TimeZoneId);
        await using var db = await factory.CreateDbContextAsync();
        var svc = new Service { Name = "Groottetest vol", Subtitle = "", Icon = "laptop", SlotMinutes = 25, Active = true };
        db.Services.Add(svc);
        await db.SaveChangesAsync();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(LoadSettings.Now.UtcDateTime, zone));
        var (from, to) = BookingWindow.For(today, o);
        var n = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            var s = TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(o.GetOpeningStart()), zone);
            var e = TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(o.GetOpeningEnd()), zone);
            for (var k = 0; k < o.Capacity; k++)
                db.Reservations.Add(new Reservation
                {
                    Id = Guid.NewGuid(), Sam = $"VOL{n++:0000}", Name = "Vol", Email = "vol@voorbeeld.nl", Organization = "Organisatie A",
                    ServiceId = svc.Id, StartUtc = s, EndUtc = e, Status = ReservationStatus.Booked,
                    TokenHash = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), CreatedUtc = s.AddDays(-14), ModifiedUtc = s.AddDays(-14)
                });
        }
        await db.SaveChangesAsync();
        return svc.Id;
    }

    /// <summary>
    /// Made-up data over 5 years up to the end of the booking window: appointments on workdays (about 8 a day, one
    /// per moment), in the past Attended, NoShow, Cancelled or Unregistered, from today on Booked; users with an
    /// identity; audit lines spread evenly. Nothing is cleaned up (the worst case: the clean-up task is off).
    /// </summary>
    private static async Task<int[]> FillAsync(LoadApp app)
    {
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var zone = TimeZoneHelper.Find("Europe/Amsterdam");
        var now = LoadSettings.Now.UtcDateTime;
        var start = new DateTime(2021, 11, 1, 0, 0, 0, DateTimeKind.Utc);

        await using var db = await factory.CreateDbContextAsync();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        var services = Enumerable.Range(1, ServicesCount).Select(i => new Service { Name = $"Groottetest {i}", Subtitle = "", Icon = "laptop", SlotMinutes = 25, Active = true }).ToList();
        db.Services.AddRange(services);
        var users = Enumerable.Range(0, Users).Select(i => new AppUser
        {
            Id = new Guid(i + 1, 0x5e1f, 0x4a11, new byte[8]).ToString(),
            DisplayName = $"Testgebruiker {i:0000}", Email = $"gebruiker{i:0000}@voorbeeld.nl",
            Organization = i % 3 == 0 ? "Organisatie B" : "Organisatie A", Department = $"Afdeling {i % 12}",
            FirstLoginUtc = start.AddDays(i % 1500), LastLoginUtc = now.AddDays(-(i % 400))
        }).ToList();
        db.Users.AddRange(users);
        db.UserIdentities.AddRange(users.Select((u, i) => new UserIdentity { UserId = u.Id, Provider = "https://idp.voorbeeld.nl", Value = $"sleutel-{i:0000}", CreatedUtc = u.FirstLoginUtc }));
        await db.SaveChangesAsync();

        var workdays = new List<DateOnly>();
        for (var d = DateOnly.FromDateTime(start); d <= new DateOnly(2027, 1, 4); d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) workdays.Add(d);
        var perDay = (int)Math.Ceiling(Appointments / (double)workdays.Count);
        var batch = new List<Reservation>();
        for (var i = 0; i < Appointments; i++)
        {
            var day = workdays[i / perDay];
            var local = day.ToDateTime(new TimeOnly(9, 0)).AddMinutes(30 * (i % perDay));
            var startUtc = TimeZoneInfo.ConvertTimeToUtc(local, zone);
            var user = users[i % Users];
            var status = startUtc > now ? ReservationStatus.Booked
                : (i % 10) switch { 0 => ReservationStatus.NoShow, 1 => ReservationStatus.Cancelled, 2 => ReservationStatus.Unregistered, _ => ReservationStatus.Attended };
            batch.Add(new Reservation
            {
                Id = Guid.NewGuid(), Sam = user.Id, Name = user.DisplayName, Email = user.Email, Organization = user.Organization,
                ServiceId = services[i % ServicesCount].Id, StartUtc = startUtc, EndUtc = startUtc.AddMinutes(25), Status = status,
                TokenHash = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), CreatedUtc = startUtc.AddDays(-14), ModifiedUtc = startUtc.AddDays(-14)
            });
            if (batch.Count == 2000) { db.Reservations.AddRange(batch); await db.SaveChangesAsync(); db.ChangeTracker.Clear(); batch.Clear(); }
        }
        db.Reservations.AddRange(batch);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var span = (now - start).TotalMinutes;
        for (var i = 0; i < AuditLines; i += 5000)
        {
            db.AuditLog.AddRange(Enumerable.Range(i, Math.Min(5000, AuditLines - i)).Select(k => new AuditEntry
            {
                WhenUtc = start.AddMinutes(span * k / AuditLines), Who = k % 7 == 0 ? "beheerder" : "systeem",
                Action = (k % 4) switch { 0 => "afspraak geboekt", 1 => "afspraak geannuleerd", 2 => "regels gewijzigd", _ => "back-up gemaakt" },
                Details = $"testregel {k}"
            }));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        return services.Select(s => s.Id).ToArray();
    }
}
