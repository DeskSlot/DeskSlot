using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>Times on the admin screens in the time zone of the organisation, without "UTC".</summary>
[Collection(WebCollection.Name)]
public class LocalTimeTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    [Fact]
    public async Task The_audit_log_shows_local_time_without_utc_in_summer_and_winter()
    {
        var admin = await Desk.LoginAsync(app, "lokaletijd", Roles.Admin);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            db.AuditLog.Add(new AuditEntry { WhenUtc = new DateTime(2026, 7, 1, 12, 30, 5, DateTimeKind.Utc), Who = "test", Action = "zomertijd", Details = "" });
            db.AuditLog.Add(new AuditEntry { WhenUtc = new DateTime(2026, 10, 31, 22, 40, 57, DateTimeKind.Utc), Who = "test", Action = "wintertijd", Details = "" });
            await db.SaveChangesAsync();
        }
        var zone = TimeZoneHelper.Find(app.Services.GetRequiredService<ISchedulingOptionsProvider>().Current.TimeZoneId);
        // The page Auditlog reads with POST /api/admin/auditlog/search; a row is [time, who, kind, details, user, appointment].
        var rows = (await (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/auditlog/search", new { all = true }, Desk.Address))).Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.All(rows, r => Assert.DoesNotContain("UTC", (string)r![0]!));
        Assert.Equal(LocalTime.Format(new DateTime(2026, 7, 1, 12, 30, 5, DateTimeKind.Utc), zone, LocalTime.Seconds), (string)rows.Single(r => (string)r![2]! == "zomertijd")![0]!);
        Assert.Equal(LocalTime.Format(new DateTime(2026, 10, 31, 22, 40, 57, DateTimeKind.Utc), zone, LocalTime.Seconds), (string)rows.Single(r => (string)r![2]! == "wintertijd")![0]!);
    }

    [Fact]
    public async Task The_user_list_and_the_start_page_versions_have_no_utc()
    {
        var admin = await Desk.LoginAsync(app, "lokaletijd2", Roles.Admin);
        var users = await (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/users/search", new { q = "" }, Desk.Address))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("UTC", users);
        var start = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/start-page", address: Desk.Address))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("UTC", start);
    }
}
