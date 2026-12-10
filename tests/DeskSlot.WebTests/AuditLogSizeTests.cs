using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using Xunit.Abstractions;

namespace DeskSlot.WebTests;

/// <summary>
/// The page Auditlog with a large audit log: 250,000 lines over 5 years (more than the 60 months of the
/// longest retention period would hold with heavy use), then the times of a page with and without filters, with a
/// search text and of an export. Only on request (Category=Belasting, like the large load test); the data is made up.
/// A page without a text filter must stay under 2 seconds and an export under 10 seconds (like the export of the bookings); a search
/// text over everything is only measured (it shows every line once), with the bound against hanging.
/// </summary>
[Collection(WebCollection.Name)]
public class AuditLogSizeTests(ITestOutputHelper output)
{
    private const int Lines = 250_000, Reservations = 2_000;
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(60), Page = TimeSpan.FromSeconds(2), Export = TimeSpan.FromSeconds(10);

    [LoadFact, Trait("Category", LoadSettings.Category)]
    public async Task A_large_audit_log_stays_fast_enough()
    {
        using var app = new LoadApp();
        var nl = CultureInfo.GetCultureInfo("nl-NL");
        var report = new StringBuilder();
        report.AppendLine("=== Auditlog doorzoeken: 250.000 regels over 5 jaar ===");
        report.AppendLine(LoadRun.Machine());
        report.AppendLine("Let op: de tijden zijn pessimistisch, want de app en de test draaien op dezelfde machine.");
        var fill = Stopwatch.StartNew();
        await FillAsync(app);
        fill.Stop();
        report.AppendLine(string.Format(nl, "Vullen: {0} auditregels en {1} afspraken in {2:0.0} s.", Lines, Reservations, fill.Elapsed.TotalSeconds));

        var admin = await Desk.LoginAsync(app, "auditgrootte", Roles.Admin);
        var times = new List<(string Name, List<double> Ms, string Result)>();
        async Task Measure(string name, int count, string path, object body, TimeSpan limit, HttpStatusCode expected = HttpStatusCode.OK)
        {
            var ms = new List<double>();
            var result = "";
            for (var i = 0; i < count; i++)
            {
                var w = Stopwatch.StartNew();
                using var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, path, body, Desk.Address));
                var bytes = await r.Content.ReadAsByteArrayAsync();
                w.Stop();
                Assert.Equal(expected, r.StatusCode);
                Assert.True(w.Elapsed < limit, $"{name} duurde {w.Elapsed}, langer dan {limit}.");
                ms.Add(w.Elapsed.TotalMilliseconds);
                result = path.EndsWith("/search", StringComparison.Ordinal) && expected == HttpStatusCode.OK
                    ? System.Text.Json.Nodes.JsonNode.Parse(bytes)!["total"]!.ToString() + " regels"
                    : string.Format(nl, "{0:0.0} MB", bytes.Length / 1e6);
            }
            times.Add((name, ms, result));
        }

        const string S = "/api/admin/auditlog/search", E = "/api/admin/auditlog/export";
        await Measure("zoeken: laatste 30 dagen, pagina 1", 5, S, new { }, Page);
        await Measure("zoeken: alles, pagina 1", 5, S, new { all = true }, Page);
        await Measure("zoeken: alles, pagina 2000", 5, S, new { all = true, page = 2000 }, Page);
        await Measure("zoeken: alles, soort aanwezigheid", 5, S, new { all = true, kinds = new[] { AuditKeys.AttendanceSet } }, Page);
        await Measure("zoeken: alles, wie = systeem", 5, S, new { all = true, who = "system" }, Page);
        await Measure("zoeken: laatste 30 dagen, zoekterm", 5, S, new { search = "wachtwoord" }, Page);
        await Measure("zoeken: laatste 30 dagen, naam bevat", 5, S, new { whoText = "beheerder1" }, Page);
        await Measure("zoeken: 2026, zoekterm", 3, S, new { from = "2026-01-01", to = "2026-12-31", search = "wachtwoord" }, Hang);
        await Measure("zoeken: alles, zoekterm", 3, S, new { all = true, search = "wachtwoord" }, Hang);
        await Measure("export CSV: 200 dagen", 2, E, new { from = "2026-04-16", to = "2026-11-01", format = "csv" }, Export);
        await Measure("export Excel: 200 dagen", 2, E, new { from = "2026-04-16", to = "2026-11-01", format = "xlsx" }, Export);
        await Measure("export: alles (te veel, 422)", 2, E, new { all = true }, Page, HttpStatusCode.UnprocessableEntity);

        report.AppendLine("Tijden (ms): aantal, gemiddeld, p50, max, uitkomst");
        foreach (var (name, ms, result) in times)
        {
            var sorted = ms.OrderBy(x => x).ToList();
            report.AppendLine(string.Format(nl, "  {0,-45} {1,3} {2,9:0.0} {3,9:0.0} {4,9:0.0}  {5}", name, sorted.Count, sorted.Average(), LoadRun.Percentile(sorted, 0.5), sorted[^1], result));
        }
        LoadAsserts.CleanLog(app);
        LoadRun.Publish(output, "auditlog", report.ToString());
    }

    /// <summary>
    /// Made-up lines over 5 years up to the clock of the test, with keys and parameters like the app makes them: logins of
    /// a few admins, attendance and invitations about real appointments, reminder rounds of the system, failed logins
    /// with a typed name, and some old lines without a key.
    /// </summary>
    private static async Task FillAsync(LoadApp app)
    {
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var now = LoadSettings.Now.UtcDateTime;
        var start = now.AddYears(-5);
        await using var db = await factory.CreateDbContextAsync();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        var service = new Service { Name = "Auditgrootte", Subtitle = "", Icon = "laptop", SlotMinutes = 25, Active = true };
        db.Services.Add(service);
        await db.SaveChangesAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < Reservations; i++)
        {
            var s = start.AddDays(i % 1800).AddHours(8);
            var r = new Reservation
            {
                Id = Guid.NewGuid(), Sam = "R" + i, Name = "Collega " + i, Email = $"c{i}@voorbeeld.nl", Organization = "Organisatie A", ServiceId = service.Id,
                StartUtc = s, EndUtc = s.AddMinutes(25), Status = ReservationStatus.Attended, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = s, ModifiedUtc = s
            };
            ids.Add(r.Id);
            db.Reservations.Add(r);
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var span = (now - start).TotalMinutes;
        for (var i = 0; i < Lines; i += 10_000)
        {
            db.AuditLog.AddRange(Enumerable.Range(i, Math.Min(10_000, Lines - i)).Select(k =>
            {
                var when = start.AddMinutes(span * k / Lines);
                return (k % 10) switch
                {
                    0 or 1 => Audit.Entry("beheerder" + (k % 5), AuditEvents.LoginSucceeded(), when),
                    2 => Audit.Entry("beheerder" + (k % 5), AuditEvents.PasswordChanged(), when),
                    3 or 4 => Audit.Entry("balie" + (k % 3), AuditEvents.AttendanceSet(ids[k % ids.Count], ReservationStatus.Booked, ReservationStatus.Attended), when),
                    5 => Audit.Entry(AuditWho.System, AuditEvents.InvitationSent(ids[k % ids.Count]), when),
                    6 or 7 => Audit.Entry(AuditWho.System, AuditEvents.ReminderRun(k % 20, 0, 0), when),
                    8 => Audit.Entry("getypt" + (k % 50), AuditEvents.LoginFailedUnknownUser(), when),
                    _ => new AuditEntry { WhenUtc = when, Who = "systeem", Action = "back-up gemaakt", Details = "oude regel " + k }
                };
            }));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
    }
}
