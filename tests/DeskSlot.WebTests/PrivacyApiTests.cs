using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DeskSlot.Core;

namespace DeskSlot.WebTests;

/// <summary>The page "Gegevensoverzicht" through the real app: admins only, the periods follow the settings.</summary>
[Collection(WebCollection.Name)]
public class PrivacyApiTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public PrivacyApiTests(ProductionApp app) => _app = app;

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(HttpClient client)
    {
        var r = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/privacy", address: Desk.Address));
        return (r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Only_an_admin_gets_the_inventory_and_a_desk_user_gets_403()
    {
        var desk = await Desk.LoginAsync(_app, "privbalie", Roles.Desk);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(desk)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(_app.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))).Status);

        var admin = await Desk.LoginAsync(_app, "privbeheer", Roles.Admin);
        var (status, body) = await GetAsync(admin);
        Assert.Equal(HttpStatusCode.OK, status);
        var d = JsonNode.Parse(body)!;
        Assert.Equal(DataInventory.Title, (string?)d["title"]);
        Assert.Equal(DataInventory.Processings.Count, d["processings"]!.AsArray().Count);
        // Only settings, never data from the tables: not the names of the accounts that exist, no e-mail address.
        Assert.DoesNotContain("privbalie", body);
        Assert.DoesNotContain("privbeheer", body);
        Assert.DoesNotContain("@", body);
    }

    [Fact]
    public async Task The_retention_periods_follow_the_settings_at_once()
    {
        var admin = await Desk.LoginAsync(_app, "privtermijn", Roles.Admin);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/retention",
                new { enabled = true, time = "03:15", months = 18, auditMonths = 24 }, Desk.Address))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/backup",
                new { enabled = true, time = "01:30", dailyRetentionDays = 7, copyRetentionDays = 45 }, Desk.Address))).StatusCode);

            var d = JsonNode.Parse((await GetAsync(admin)).Body)!;
            var settings = d["settings"]!.AsArray();
            Assert.Equal("18 maanden", (string?)settings[0]!["value"]);
            Assert.Contains("afwijkend", (string?)settings[0]!["note"]);
            Assert.Equal("24 maanden", (string?)settings[1]!["value"]);
            Assert.StartsWith("aan, elke nacht om 03:15", (string?)settings[2]!["value"]);
            Assert.Equal("7 dagen", (string?)settings[3]!["value"]);
            Assert.Equal("45 dagen", (string?)settings[4]!["value"]);
            var reservations = d["processings"]!.AsArray().Single(p => (string?)p!["id"] == "reserveringen")!;
            Assert.Contains("18 maanden", (string?)reservations["retention"]);
        }
        finally
        {
            await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/retention", new { enabled = false, time = "02:30", months = 12, auditMonths = 12 }, Desk.Address));
            await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/backup", new { enabled = true, time = "01:30", dailyRetentionDays = 14, copyRetentionDays = 30 }, Desk.Address));
        }
    }
}
