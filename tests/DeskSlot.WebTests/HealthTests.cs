using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Health;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>A probe the test switches: the real checks are covered by the unit tests.</summary>
public sealed class SwitchProbe : IHealthProbe
{
    public volatile bool Folder = true;
    public Task<bool> DatabaseReadableAsync(CancellationToken ct) => Task.FromResult(true);
    public bool DatabaseWritable() => true;
    public bool DataFolderWritable() => Folder;
}

/// <summary>Production, with a switchable probe and a test clock (the outcome is remembered for 10 seconds).</summary>
public sealed class HealthFaultApp : AppFactory
{
    public SwitchProbe Probe { get; } = new();
    public TestClock Clock { get; } = new() { Now = new DateTimeOffset(2026, 11, 2, 7, 0, 0, TimeSpan.Zero) };
    public HealthFaultApp() : base("Production") { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<IHealthProbe>(Probe);
            s.AddSingleton<TimeProvider>(Clock);
        });
    }
}

/// <summary>GET /health with the real checks, outside Development and without sign-in.</summary>
[Collection(WebCollection.Name)]
public class HealthTests(ProductionApp app) : IClassFixture<ProductionApp>
{
    private Task<HttpResponseMessage> Health(string address = "192.0.2.80") =>
        app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, "/health", address: address));

    [Fact]
    public async Task Health_answers_ok_without_sign_in_and_says_nothing_else()
    {
        var r = await Health();
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("ok", await r.Content.ReadAsStringAsync());
        Assert.Equal("text/plain", r.Content.Headers.ContentType?.MediaType);
        Assert.True(r.Headers.CacheControl?.NoStore, "Cache-Control: no-store");
        Assert.False(r.Headers.Contains("Set-Cookie"));
        var headers = string.Join("\n", r.Headers.Concat(r.Content.Headers).Select(h => h.Key + ": " + string.Join(",", h.Value)));
        Assert.DoesNotContain("Server:", headers);
        Assert.DoesNotContain("X-Powered-By", headers);
        Assert.DoesNotContain(AppVersionInfo.Current.Version, headers);
        Assert.DoesNotContain("Kestrel", headers);
    }

    [Fact]
    public async Task Health_is_not_touched_by_the_ip_restriction_or_another_origin()
    {
        var portal = app.Services.GetRequiredService<PortalSettings>();
        Assert.True((await portal.SetIpRestrictionAsync(["192.0.2.0/24"], "test")).Ok);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await Health("198.51.100.7")).StatusCode);
            var other = Limits.Request(HttpMethod.Get, "/health", address: "198.51.100.8");
            other.Headers.Add("Origin", "https://ergens-anders.voorbeeld.nl");
            other.Headers.Add("Sec-Fetch-Site", "cross-site");
            Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().SendAsync(other)).StatusCode);   // a GET needs no CSRF header
        }
        finally { await portal.ResetIpRestrictionAsync("test"); }
    }

    [Fact]
    public async Task Health_has_its_own_limit_of_60_per_minute_per_address()
    {
        for (var i = 0; i < RateLimits.HealthPerAddress; i++) Assert.Equal(HttpStatusCode.OK, (await Health("192.0.2.81")).StatusCode);
        await Limits.AssertTooMany(await Health("192.0.2.81"));
        Assert.Equal(HttpStatusCode.OK, (await Health("192.0.2.82")).StatusCode);   // another address is not affected
    }

    [Fact]
    public async Task The_start_of_the_app_is_event_1100_with_version_and_commit_only()
    {
        Assert.Equal(HttpStatusCode.OK, (await Health()).StatusCode);   // the app has started
        var (_, message) = Assert.Single(app.Events.Written, w => w.Id == 1100);
        Assert.StartsWith($"DeskSlot is gestart. Versie {AppVersionInfo.Current.Version}, commit ", message);
    }
}

/// <summary>/health when the data folder cannot be written: 503 "fout", event 1003 once, and 1900 after the recovery.</summary>
[Collection(WebCollection.Name)]
public class HealthFaultTests(HealthFaultApp app) : IClassFixture<HealthFaultApp>
{
    private async Task<(HttpStatusCode Status, string Body)> Health()
    {
        var r = await app.CreateClient().SendAsync(Limits.Request(HttpMethod.Get, "/health", address: "192.0.2.90"));
        return (r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_data_folder_that_cannot_be_written_gives_503_fout_and_events_1003_and_1900()
    {
        Assert.Equal((HttpStatusCode.OK, "ok"), await Health());
        app.Probe.Folder = false;
        app.Clock.Now = app.Clock.Now.AddSeconds(HealthRules.CacheFor.TotalSeconds);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "fout"), await Health());
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "fout"), await Health());   // remembered, no second event
        var fault = Assert.Single(app.Events.Written, w => w.Id == 1003);
        Assert.Contains(HealthTexts.DataFolderUnwritable, fault.Message);

        app.Probe.Folder = true;
        app.Clock.Now = app.Clock.Now.AddSeconds(HealthRules.CacheFor.TotalSeconds);
        Assert.Equal((HttpStatusCode.OK, "ok"), await Health());
        Assert.Contains("melding 1003", Assert.Single(app.Events.Written, w => w.Id == 1900).Message);
    }
}
