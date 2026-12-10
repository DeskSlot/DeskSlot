using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// The page Campagnes: a campaign as a concept and its preview, with the made-up
/// TOPdesk of Development (six made-up persons, DevTopdesk.Population). Nothing is sent and nothing of a person is stored.
/// </summary>
[Collection(WebCollection.Name)]
public class CampaignApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public CampaignApiTests(DevelopmentApp app) => _app = app;

    private static async Task<JsonObject> Json(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonObject>())!;

    private async Task<(Func<HttpMethod, string, object?, Task<HttpResponseMessage>> Send, int Laptop, int Both)> SetUpAsync(string admin)
    {
        var client = await AdminSession.LoginAsync(_app, admin);
        Task<HttpResponseMessage> Send(HttpMethod m, string path, object? body = null) => client.SendAsync(Limits.Request(m, path, body, AdminSession.Address));
        var t = await Json(await Send(HttpMethod.Get, "/api/admin/topdesk/templates"));
        string Id(string name) => (string)t["templates"]!.AsArray().First(x => (string)x!["name"]! == name)!["id"]!;
        async Task<int> Service(string name, params (string Template, string Name)[] types)
        {
            var r = await Send(HttpMethod.Post, "/api/admin/services", new
            {
                name, subtitle = admin, icon = "laptop", description = "", instructions = "", slotMinutes = 25, changeDeadlineHours = 24, reminderDays = 1, active = true,
                assetTypes = types.Select(x => new { templateId = x.Template, templateName = x.Name, purchasedFrom = (string?)null, purchasedUntil = "2022-12-31" })
            });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return (int)(await Json(r))["id"]!;
        }
        var laptop = await Service("Campagne laptop", (Id("Laptop"), "Laptop"));
        var both = await Service("Campagne beide", (Id("Laptop"), "Laptop"), (Id("Smartphone"), "Smartphone"));
        await Service("Campagne telefoon", (Id("Smartphone"), "Smartphone"));
        // The allowed recipient domains (empty: nobody would get a mail).
        var calendar = _app.Services.GetRequiredService<CalendarSettings>();
        var options = await calendar.GetAsync();
        if (!options.AllowedDomains.Contains("voorbeeld.nl"))
        {
            options.AllowedDomains.Add("voorbeeld.nl");
            Assert.True((await calendar.SaveAsync(options, "test", confirmEnable: true)).Ok);
        }
        // The fields of a test environment (in the code they stay empty).
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, "/api/admin/topdesk/filter",
            new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true, organizationField = "department", departmentField = "personExtraFieldB" })).StatusCode);
        return ((m, p, b) => Send(m, p, b), laptop, both);
    }

    private static object Campaign(string name, IEnumerable<int> services, int every = 7) => new
    {
        name, serviceIds = services, startDate = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd"), deadline = DateTime.Today.AddDays(60).ToString("yyyy-MM-dd"),
        perSendDay = 2, sendDays = new[] { 1, 2, 3, 4, 5 }, sendFrom = "09:00", sendUntil = "11:00", reminderEveryDays = every, maxReminders = 2
    };

    [Fact]
    public async Task A_campaign_is_saved_changed_and_deleted_with_audit_lines_without_persons()
    {
        var (send, laptop, both) = await SetUpAsync("campagnebeheer1");
        var list = await Json(await send(HttpMethod.Get, "/api/admin/campaigns", null));
        var usable = list["services"]!.AsArray().Select(s => (int)s!["id"]!).ToList();
        Assert.Contains(laptop, usable);
        // The seeded services have no Soorten: they cannot be in a campaign.
        await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            var withTypes = await db.ServiceAssetTypes.Select(t => t.ServiceId).Distinct().ToListAsync();
            Assert.All(usable, id => Assert.Contains(id, withTypes));
        }
        Assert.Equal(7, (int)list["defaults"]!["reminderEveryDays"]!);

        var bad = await send(HttpMethod.Post, "/api/admin/campaigns", Campaign("", [laptop]));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains(CampaignTexts.NameMissing, await bad.Content.ReadAsStringAsync());
        var created = await Json(await send(HttpMethod.Post, "/api/admin/campaigns", Campaign("Laptops proef", [laptop, both])));
        var id = (int)created["campaign"]!["id"]!;
        Assert.Equal("Concept", (string)created["campaign"]!["status"]!);

        // A term below 3 days asks for a confirmation (409), then saves.
        var short_ = await send(HttpMethod.Put, $"/api/admin/campaigns/{id}", Campaign("Laptops proef", [laptop, both], every: 2));
        Assert.Equal(HttpStatusCode.Conflict, short_.StatusCode);
        Assert.Equal("ConfirmShortTerm", (string)(await Json(short_))["error"]!);
        var body = (JsonObject)JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Campaign("Laptops proef", [laptop, both], every: 2)))!;
        body["confirmShortTerm"] = true;
        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Put, $"/api/admin/campaigns/{id}", body)).StatusCode);
        Assert.Equal(2, (int)(await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}", null)))["reminderEveryDays"]!);

        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/delete", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await send(HttpMethod.Get, $"/api/admin/campaigns/{id}", null)).StatusCode);
        await using var db2 = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var lines = await db2.AuditLog.Where(a => a.Action.StartsWith("campaign.")).Select(a => a.Action + " " + a.Details).ToListAsync();
        Assert.Contains(lines, l => l.StartsWith(AuditKeys.CampaignCreated));
        Assert.Contains(lines, l => l.StartsWith(AuditKeys.CampaignChanged) && l.Contains(AuditCampaignFields.ReminderEvery));
        Assert.Contains(lines, l => l.StartsWith(AuditKeys.CampaignDeleted));
    }

    [Fact]
    public async Task The_preview_reads_the_made_up_topdesk_and_gives_the_reasons()
    {
        var (send, laptop, both) = await SetUpAsync("campagnebeheer2");
        var id = (int)(await Json(await send(HttpMethod.Post, "/api/admin/campaigns", Campaign("Voorbeeld proef", [laptop, both]))))["campaign"]!["id"]!;
        Assert.Equal("none", (string)(await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/preview", null)))["status"]!);
        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/preview", new { })).StatusCode);
        JsonObject p;
        var until = DateTime.UtcNow.AddSeconds(30);
        do
        {
            await Task.Delay(100);
            p = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/preview", null));
        } while ((string)p["status"]! == "running" && DateTime.UtcNow < until);
        Assert.Equal("done", (string)p["status"]!);
        Assert.Equal(5, (int)p["personsRead"]!);
        var people = p["list"]!.AsArray().ToDictionary(x => (string)x!["email"]!, x => x!);
        // PROEF1 an old laptop: the laptop service; PROEF2 laptop and phone: the combined service; PROEF3 only a phone:
        // the phone service is not in the campaign; PROEF4 a new laptop; the fifth has no user name.
        Assert.Equal("Invited", (string)people["proef1@voorbeeld.nl"]["reason"]!);
        Assert.StartsWith("Campagne laptop", (string)people["proef1@voorbeeld.nl"]["service"]!);
        Assert.Equal("Laptop W21001", (string)people["proef1@voorbeeld.nl"]["assets"]!);
        Assert.Equal("Invited", (string)people["proef2@voorbeeld.nl"]["reason"]!);
        Assert.StartsWith("Campagne beide", (string)people["proef2@voorbeeld.nl"]["service"]!);
        Assert.Equal("NoFittingAsset", (string)people["proef3@voorbeeld.nl"]["reason"]!);
        Assert.Equal("NoFittingAsset", (string)people["proef4@voorbeeld.nl"]["reason"]!);
        Assert.Equal("InvalidUsername", (string)people["proef5@voorbeeld.nl"]["reason"]!);
        Assert.Equal(2, (int)p["invited"]!);
        // Every person read has exactly one outcome: invited plus all reasons is the number read.
        Assert.Equal(5, p["list"]!.AsArray().Count);
        Assert.Equal(5, (int)p["invited"]! + p["reasons"]!.AsArray().Sum(x => (int)x!["count"]!));
        Assert.True((int)p["personsWithAssets"]! <= 5);
        // Not invited for want of a fitting asset: the oldest asset with its year, as the tiles see it.
        Assert.Contains("(aangeschaft ", (string)people["proef4@voorbeeld.nl"]["assets"]!);
        // Only a location: information, no reason; the archived person: its own count.
        Assert.Contains("1 middel hangt alleen aan een locatie", (string)p["onlyLocation"]!);
        Assert.Equal(1, (int)p["assetCounts"]!.AsArray().Single(x => ((string)x!["text"]!).StartsWith("Middel zonder actieve persoon"))!["count"]!);
        Assert.Contains("verzenddag", (string)p["forecast"]!);
        // The audit line has only numbers.
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var line = await db.AuditLog.Where(a => a.Action == AuditKeys.CampaignPreviewed).Select(a => a.Details).FirstAsync();
        Assert.DoesNotContain("@", line!);
        Assert.DoesNotContain("Anna", line);
        Assert.DoesNotContain("PROEF1", line);
        // Another admin does not see this preview.
        var other = await AdminSession.LoginAsync(_app, "campagnebeheer3");
        var seen = await Json(await other.SendAsync(Limits.Request(HttpMethod.Get, $"/api/admin/campaigns/{id}/preview", null, AdminSession.Address)));
        Assert.Equal("none", (string)seen["status"]!);
    }

    [Fact]
    public async Task A_service_without_soorten_cannot_be_in_a_campaign()
    {
        var (send, _, _) = await SetUpAsync("campagnebeheer4");
        int seeded;
        await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            var withTypes = await db.ServiceAssetTypes.Select(t => t.ServiceId).ToListAsync();
            seeded = await db.Services.Where(s => !withTypes.Contains(s.Id)).Select(s => s.Id).FirstAsync();
        }
        var r = await send(HttpMethod.Post, "/api/admin/campaigns", Campaign("Zonder Soorten", [seeded]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(CampaignTexts.ServiceNotUsable, await r.Content.ReadAsStringAsync());
    }
}
