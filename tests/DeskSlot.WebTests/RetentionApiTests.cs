using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The block "Bewaartermijn" on the Settings tab, through the real app.</summary>
[Collection(WebCollection.Name)]
public class RetentionApiTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public RetentionApiTests(ProductionApp app) => _app = app;

    private static async Task<JsonObject> GetAsync(HttpClient client)
    {
        var r = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/retention", address: AdminSession.Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, object body) =>
        client.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/retention", body, AdminSession.Address));

    private static Task<HttpResponseMessage> Preview(HttpClient client) =>
        client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/retention/preview", address: AdminSession.Address));

    private static Task<HttpResponseMessage> Run(HttpClient client, bool confirm = true) =>
        client.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/retention/run", new { confirm }, AdminSession.Address));

    [Fact]
    public async Task The_task_is_off_by_default_with_the_agreed_values()
    {
        var r = await GetAsync(await AdminSession.LoginAsync(_app, "retstandaard"));
        Assert.False((bool)r["enabled"]!);
        Assert.Equal("02:30", (string)r["time"]!);
        Assert.Equal(12, (int)r["months"]!);
        Assert.Equal(12, (int)r["auditMonths"]!);
        Assert.Null((string?)r["next"]);
        Assert.Equal(3, (int)r["limits"]!["minMonths"]!);
        Assert.Equal(60, (int)r["limits"]!["maxMonths"]!);
    }

    [Fact]
    public async Task Saving_validates_the_limits_and_writes_an_audit_line()
    {
        var client = await AdminSession.LoginAsync(_app, "retinstellen");
        var bad = await Put(client, new { enabled = true, time = "24:00", months = 2, auditMonths = 61 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var errors = (await bad.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!.AsArray().Select(e => (string)e!).ToList();
        Assert.Equal(3, errors.Count);
        Assert.Contains("De bewaartermijn van de auditlog moet tussen 3 en 60 maanden liggen.", errors);
        Assert.False((bool)(await GetAsync(client))["enabled"]!);

        var ok = await Put(client, new { enabled = true, time = "03:15", months = 3, auditMonths = 60 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = (await ok.Content.ReadFromJsonAsync<JsonObject>())!["retention"]!;
        Assert.True((bool)saved["enabled"]!);
        Assert.EndsWith("03:15", (string)saved["next"]!);
        var line = Assert.Single(await Limits.AuditAsync(_app, AuditTexts.RetentionSettingsText), a => a.Who == "retinstellen");
        Assert.Equal("retinstellen", line.Who);

        // back to the defaults, so the other tests in this class see them
        Assert.Equal(HttpStatusCode.OK, (await Put(client, new { enabled = false, time = "02:30", months = 12, auditMonths = 12 })).StatusCode);
    }

    [Fact]
    public async Task Preview_and_run_give_the_same_numbers_and_the_run_needs_a_confirmation()
    {
        var client = await AdminSession.LoginAsync(_app, "retnu");
        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            var service = await db.Services.Select(s => s.Id).FirstAsync();
            var end = DateTime.UtcNow.AddMonths(-13);
            db.Reservations.Add(new Reservation { Id = Guid.NewGuid(), Sam = "OUD1", Name = "Oude Naam", Email = "oud1@voorbeeld.nl", Organization = "Organisatie A",
                ServiceId = service, StartUtc = end.AddMinutes(-25), EndUtc = end, Status = ReservationStatus.Booked, TokenHash = Guid.NewGuid().ToString("N") });
            db.AuditLog.Add(new AuditEntry { WhenUtc = DateTime.UtcNow.AddMonths(-14), Who = "x", Action = "oude regel", Details = "" });
            await db.SaveChangesAsync();
        }

        var preview = await Preview(client);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var p = (await preview.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((int)p["reservations"]! >= 1);
        Assert.True((int)p["auditLines"]! >= 1);

        var refused = await Run(client, confirm: false);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("RetentionConfirmRequired", await refused.Content.ReadAsStringAsync());

        var run = await Run(client);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = (await run.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(p.ToJsonString(), body["counts"]!.ToJsonString());
        Assert.Equal("retnu", (string)body["retention"]!["lastWho"]!);
        Assert.True((bool)body["retention"]!["lastOk"]!);
        Assert.Single(await Limits.AuditAsync(_app, AuditTexts.RetentionDoneText), a => a.Who == "retnu");
        await using (var db = await factory.CreateDbContextAsync())
            Assert.False(await db.Reservations.AnyAsync(r => r.Sam == "OUD1" || r.Name == "Oude Naam"));

        // A second preview finds nothing more.
        var again = (await (await Preview(client)).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(0, (int)again["reservations"]!);
    }

    [Fact]
    public async Task During_a_backup_the_run_is_refused_with_409_and_a_dutch_message()
    {
        var client = await AdminSession.LoginAsync(_app, "retbackup");
        var gate = _app.Services.GetRequiredService<MaintenanceGate>();
        Assert.True(gate.TryEnter(MaintenanceTask.Backup));
        try
        {
            var r = await Run(client);
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Equal("RetentionBackupRunning", (string)body["error"]!);
            Assert.Equal(RetentionTexts.BackupRunning, (string)body["message"]!);
            Assert.True((bool)(await GetAsync(client))["backupRunning"]!);
        }
        finally { gate.Release(); }
    }

    [Fact]
    public async Task A_desk_user_gets_403_on_every_retention_endpoint()
    {
        var desk = await Desk.LoginAsync(_app, "retbalie", Roles.Desk);
        foreach (var (m, path, body) in new (HttpMethod, string, object?)[]
                 {
                     (HttpMethod.Get, "/api/admin/retention", null), (HttpMethod.Put, "/api/admin/retention", new { enabled = true, time = "02:30", months = 12, auditMonths = 12 }),
                     (HttpMethod.Get, "/api/admin/retention/preview", null), (HttpMethod.Post, "/api/admin/retention/run", new { confirm = true })
                 })
            Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(m, path, body, Desk.Address))).StatusCode);
    }

    [Fact]
    public async Task The_fourth_run_and_the_eleventh_preview_in_a_minute_give_429()
    {
        var client = await AdminSession.LoginAsync(_app, "retlimiet");
        for (var i = 0; i < RateLimits.RetentionRunsPerAdmin; i++) Assert.Equal(HttpStatusCode.OK, (await Run(client)).StatusCode);
        await Limits.AssertTooMany(await Run(client));
        for (var i = 0; i < RateLimits.RetentionPreviewsPerAdmin; i++) Assert.Equal(HttpStatusCode.OK, (await Preview(client)).StatusCode);
        await Limits.AssertTooMany(await Preview(client));
        // another admin is not affected
        Assert.Equal(HttpStatusCode.OK, (await Preview(await AdminSession.LoginAsync(_app, "retander"))).StatusCode);
    }
}
