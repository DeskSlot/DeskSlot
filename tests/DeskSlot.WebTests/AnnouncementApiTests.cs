using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The announcement banner, through the real app.</summary>
[Collection(WebCollection.Name)]
public class AnnouncementApiTests : IClassFixture<ClockApp>
{
    private const string User = "user1";
    private readonly ClockApp _app;
    public AnnouncementApiTests(ClockApp app) => _app = app;

    private DateOnly Today => AnnouncementRules.Today(_app.Clock.Now, LocalTime.Zone(_app.Services.GetRequiredService<ISchedulingOptionsProvider>()));

    private Task Store(AnnouncementOptions o) => _app.Services.GetRequiredService<AnnouncementSettings>().SaveAsync(o, "test");

    // Public: without a session or test user.
    private async Task<HttpResponseMessage> Read() =>
        await _app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, "/api/announcement", address: "192.0.2.1"));

    private static AnnouncementOptions On(DateOnly? from = null, DateOnly? until = null, string text = "De balie is woensdag gesloten.") =>
        new() { Enabled = true, Level = AnnouncementRules.Outage, Text = text, From = from, Until = until };

    [Fact]
    public async Task The_public_reading_gives_level_and_text_only_while_the_banner_is_active()
    {
        await Store(new AnnouncementOptions());
        Assert.Equal(HttpStatusCode.NoContent, (await Read()).StatusCode);                       // off

        await Store(On());                                                                          // on, no dates
        var r = await Read();
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("no-store", r.Headers.CacheControl?.ToString());
        var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(["level", "text"], body.Select(p => p.Key).Order());
        Assert.Equal("Outage", (string)body["level"]!);
        Assert.Equal("De balie is woensdag gesloten.", (string)body["text"]!);

        await Store(On(from: Today.AddDays(1)));                                                   // before the first day
        Assert.Equal(HttpStatusCode.NoContent, (await Read()).StatusCode);
        await Store(On(until: Today));                                                             // on the last day
        Assert.Equal(HttpStatusCode.OK, (await Read()).StatusCode);
        await Store(On(until: Today.AddDays(-1)));                                                 // after the last day
        Assert.Equal(HttpStatusCode.NoContent, (await Read()).StatusCode);

        var off = On(); off.Enabled = false;                                                       // off with text and dates
        off.From = Today; off.Until = Today;
        await Store(off);
        Assert.Equal(HttpStatusCode.NoContent, (await Read()).StatusCode);
        await Store(new AnnouncementOptions());
    }

    [Fact]
    public async Task Html_in_the_text_comes_back_as_the_same_text()
    {
        await Store(On(text: "<b>vet</b> <img src=x onerror=alert(1)>"));
        var body = (await (await Read()).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("<b>vet</b> <img src=x onerror=alert(1)>", (string)body["text"]!);
        await Store(new AnnouncementOptions());
    }

    [Fact]
    public async Task An_admin_saves_with_validation_and_an_audit_line()
    {
        var client = await AdminSession.LoginAsync(_app, "mededeling");
        Task<HttpResponseMessage> Put(object b) => client.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/announcement", b, AdminSession.Address));
        var day = Today.ToString("yyyy-MM-dd");
        var earlier = Today.AddDays(-1).ToString("yyyy-MM-dd");

        var bad = await Put(new { enabled = true, level = "Info", text = "  ", from = day, until = earlier });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var errors = (await bad.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!.AsArray().Select(e => (string)e!).ToList();
        Assert.Equal([AnnouncementTexts.TextRequired, AnnouncementTexts.UntilBeforeFrom], errors);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new { enabled = true, level = "Info", text = new string('a', 301) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new { enabled = true, level = "Paars", text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new { enabled = true, level = "Info", text = "x", from = "12-11-2026" })).StatusCode);

        var ok = await Put(new { enabled = true, level = "Warning", text = "Vandaag tot 15:00 open", from = day, until = day });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = (await ok.Content.ReadFromJsonAsync<JsonObject>())!["announcement"]!;
        Assert.True((bool)saved["activeNow"]!);
        Assert.Equal(day, (string)saved["until"]!);
        var line = Assert.Single(await Limits.AuditAsync(_app, AuditTexts.AnnouncementChangedText), a => a.Who == "mededeling");
        Assert.Contains("tekst: (leeg) → \"Vandaag tot 15:00 open\"", line.Details);
        Assert.Equal(HttpStatusCode.OK, (await Read()).StatusCode);

        var off = await Put(new { enabled = false, level = "Warning", text = "Vandaag tot 15:00 open", from = (string?)null, until = (string?)null });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Read()).StatusCode);
    }

    [Fact]
    public async Task Without_the_admin_role_the_announcement_cannot_be_read_or_changed()
    {
        var body = new { enabled = true, level = "Outage", text = "Niet van een beheerder" };
        // a user with the normal user session (test user): no admin session
        var user = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/announcement", body, "192.0.2.2", User))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/announcement", address: "192.0.2.2", sam: User))).StatusCode);

        // desk staff: signed in, but not an admin
        const string name = "mededeling-balie", password = "Proef-wachtwoord-2026!";
        Assert.Null((await _app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync(name, name, "", Roles.Desk, password)).Error);
        var desk = _app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = name, password }, AdminSession.Address))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", new { old = password, @new = "Nieuw-proef-wachtwoord-2026!" }, AdminSession.Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/announcement", body, AdminSession.Address))).StatusCode);

        // an admin without the CSRF header
        var admin = await AdminSession.LoginAsync(_app, "mededeling-csrf");
        var noHeader = new HttpRequestMessage(HttpMethod.Put, "/api/admin/announcement") { Content = JsonContent.Create(body) };
        noHeader.Headers.Add(AppFactory.ClientAddressHeader, AdminSession.Address);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.SendAsync(noHeader)).StatusCode);

        Assert.DoesNotContain(await Limits.AuditAsync(_app, AuditTexts.AnnouncementChangedText), a => a.Details.Contains("Niet van een beheerder"));
        Assert.DoesNotContain("Niet van een beheerder", (await _app.Services.GetRequiredService<AnnouncementSettings>().GetAsync()).Text);
    }

}

/// <summary>The public reading outside Development: no session, own limit, also on the refusal pages.</summary>
[Collection(WebCollection.Name)]
public class AnnouncementPublicTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public AnnouncementPublicTests(ProductionApp app) => _app = app;

    private HttpClient Client() => _app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    [Fact]
    public async Task Without_signing_in_the_reading_gives_only_level_and_text_and_has_its_own_limit_per_address()
    {
        var s = _app.Services.GetRequiredService<AnnouncementSettings>();
        await s.SaveAsync(new AnnouncementOptions { Enabled = true, Level = AnnouncementRules.Info, Text = "Aanmelden lukt nu niet." }, "test");
        var client = Client();
        var r = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/announcement", address: "192.0.2.60"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("no-store", r.Headers.CacheControl?.ToString());
        var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(["level", "text"], body.Select(p => p.Key).Order());
        Assert.Equal("Aanmelden lukt nu niet.", (string)body["text"]!);

        // Its own limit per address (not the ceiling of the user APIs): 3000 in a minute, the next one 429.
        for (var i = 1; i < RateLimits.AnnouncementPerAddress; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/announcement", address: "192.0.2.61"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/announcement", address: "192.0.2.61"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/announcement", address: "192.0.2.61"))).StatusCode);
        // another address, and the user APIs of the same address, are not affected
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/announcement", address: "192.0.2.62"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/sign-in-options", address: "192.0.2.61"))).StatusCode);

        await s.SaveAsync(new AnnouncementOptions(), "test");
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/announcement", address: "192.0.2.63"))).StatusCode);
    }

    [Theory]
    [InlineData("/sso/refused?reden=geblokkeerd")]
    [InlineData("/sso/refused?reden=organisatie")]
    [InlineData("/sso/refused")]
    public async Task The_refusal_pages_carry_the_banner_and_its_scripts(string path)
    {
        var html = await (await Client().SendAsync(Limits.Request(HttpMethod.Get, path, address: "192.0.2.64"))).Content.ReadAsStringAsync();
        Assert.Contains("<body><div id=\"notice\" class=\"notice\" hidden></div>", html);
        // With ?v= behind the own files. This app runs as Production without a wwwroot next to the test
        // binaries, so there is no file to take a version from and the address stays as it is; AssetVersionTests checks
        // the version itself (Development, with the real wwwroot).
        Assert.Matches("<script src=\"/js/notice\\.js(\\?v=[A-Za-z0-9_-]+)?\"></script><script src=\"/js/notice-start\\.js(\\?v=[A-Za-z0-9_-]+)?\"></script></body>", html);
    }
}
