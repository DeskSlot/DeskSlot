using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// The page Auditlog through the API: admins only, POST with the filters in the body,
/// the default period, the export (CSV and Excel) with no-store, a file name without personal data and an audit line
/// without the search text, and the old GET that is gone.
/// </summary>
[Collection(WebCollection.Name)]
public class AuditLogApiTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    private Task<HttpResponseMessage> Search(HttpClient c, object body) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/auditlog/search", body, Desk.Address));

    private Task<HttpResponseMessage> Export(HttpClient c, object body) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/auditlog/export", body, Desk.Address));

    private async Task AddAsync(params AuditEntry[] lines)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        db.AuditLog.AddRange(lines);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task An_admin_searches_with_filters_and_the_page_opens_on_the_last_30_days()
    {
        var admin = await Desk.LoginAsync(app, "auditzoeker", Roles.Admin);
        var now = DateTime.UtcNow;
        await AddAsync(
            Audit.Entry("auditproef.anna", AuditEvents.PasswordChanged(), now.AddMinutes(-5)),
            Audit.Entry(AuditWho.System, AuditEvents.ReminderRun(3, 0, 0), now.AddMinutes(-4)),
            new AuditEntry { WhenUtc = now.AddMinutes(-3), Who = "systeem", Action = "oude auditproef", Details = "" },
            Audit.Entry("auditproef.anna", AuditEvents.PasswordChanged(), now.AddDays(-45)));

        var first = (await (await Search(admin, new { })).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.False((bool)first["all"]!);
        Assert.Equal(DateOnly.Parse((string)first["to"]!).AddDays(-29), DateOnly.Parse((string)first["from"]!));
        Assert.Equal(["Tijdstip", "Wie", "Soort", "Details", "Gebruiker", "Afspraak"], first["columns"]!.AsArray().Select(x => (string)x!));
        Assert.Contains(first["groups"]!.AsArray(), g => (string)g!["code"]! == "old");
        Assert.Equal(4, first["who"]!.AsArray().Count);

        async Task<int> Total(object body) => (int)(await (await Search(admin, body)).Content.ReadFromJsonAsync<JsonObject>())!["total"]!;
        Assert.Equal(1, await Total(new { whoText = "AUDITPROEF.ANNA" }));                // the last 30 days
        Assert.Equal(2, await Total(new { all = true, whoText = "auditproef.anna" }));
        Assert.Equal(1, await Total(new { all = true, kinds = new[] { "old" }, search = "auditproef" }));
        Assert.True(await Total(new { all = true, who = "system", kinds = new[] { "old" } }) >= 1);   // the old word "systeem" counts as systeem

        var bad = await Search(admin, new { all = true, kinds = new[] { "geen.sleutel" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Search(admin, new { all = true, page = 0 })).StatusCode);
        // The old reading of the last 100 lines is gone.
        Assert.NotEqual(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/auditlog", address: Desk.Address))).StatusCode);
    }

    [Fact]
    public async Task The_export_is_not_kept_has_a_file_name_without_names_and_an_audit_line_without_the_search_text()
    {
        var admin = await Desk.LoginAsync(app, "auditexporteur", Roles.Admin);
        await AddAsync(Audit.Entry("exportproef.ben", AuditEvents.PasswordChanged(), DateTime.UtcNow.AddMinutes(-1)));

        var r = await Export(admin, new { from = "2026-01-01", to = "2030-12-31", whoText = "exportproef", search = "wachtwoord", format = "csv" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl?.NoStore);
        Assert.Equal("deskslot-auditlog-2026-01-01-2030-12-31.csv", r.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var lines = Encoding.UTF8.GetString(await r.Content.ReadAsByteArrayAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("Tijdstip;Wie;Soort;Details;Gebruiker;Afspraak", lines[0]);
        Assert.Contains("exportproef.ben", lines[1]);

        var xlsx = await Export(admin, new { all = true, whoText = "exportproef", format = "xlsx" });
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal("deskslot-auditlog-alle.xlsx", xlsx.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal(HttpStatusCode.BadRequest, (await Export(admin, new { all = true, format = "pdf" })).StatusCode);

        var audit = await Limits.AuditAsync(app, AuditTexts.AuditLogExportedText);
        Assert.Equal(2, audit.Count(a => a.Who == "auditexporteur"));
        Assert.All(audit, a => Assert.DoesNotContain("wachtwoord", a.Details));
        Assert.All(audit, a => Assert.DoesNotContain("exportproef", a.Details));
        Assert.Contains(audit, a => a.Details.Contains("met filter op wie; met zoekterm; 1 regel; CSV"));
    }

    [Fact]
    public async Task A_line_about_a_user_names_the_user_on_the_page_and_in_the_export_and_the_users_page_finds_the_id()
    {
        var admin = await Desk.LoginAsync(app, "auditgebruiker", Roles.Admin);
        const string id = "7c1e5a90-0000-4000-8000-0000000000a1";
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            db.Users.Add(new AppUser { Id = id, DisplayName = "Proef Gebruikerslog", Username = "proef.gebruikerslog", Email = "proef@voorbeeld.nl", FirstLoginUtc = DateTime.UtcNow, LastLoginUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        await AddAsync(Audit.Entry("auditgebruiker", AuditEvents.UserRoleChanged(id, Roles.User, Roles.Desk), DateTime.UtcNow.AddMinutes(-1)));

        var page = (await (await Search(admin, new { search = "proef.gebruikerslog" })).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(1, (int)page["total"]!);
        var row = page["rows"]!.AsArray()[0]!.AsArray().Select(x => (string)x!).ToList();
        Assert.Equal("proef.gebruikerslog (id 7c1e5a90)", row[4]);
        Assert.Contains("gebruiker " + id, row[3]);

        var csv = await Export(admin, new { search = "7c1e5a90", format = "csv" });
        Assert.Contains(";proef.gebruikerslog (id 7c1e5a90);", Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync()));

        // The id is not a column of the users page, but the search field finds it.
        var users = (await (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/users/search", new { q = "7c1e5a90" }, Desk.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(id, (string)Assert.Single(users["users"]!.AsArray())!["id"]!);
    }

    [Fact]
    public async Task A_desk_user_gets_no_audit_log()
    {
        var desk = await Desk.LoginAsync(app, "auditbalie", Roles.Desk);
        Assert.Equal(HttpStatusCode.Forbidden, (await Search(desk, new { all = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Export(desk, new { all = true })).StatusCode);
    }
}
