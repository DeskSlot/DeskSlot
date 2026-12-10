using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>A clock the test moves forward; the app uses it through TimeProvider (also the cookie handling).</summary>
public sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Development app (cookie also over http) with a test clock.</summary>
public sealed class ClockApp : AppFactory
{
    public TestClock Clock { get; } = new();

    public ClockApp() : base("Development") { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s => s.AddSingleton<TimeProvider>(Clock));
    }
}

/// <summary>Absolute maximum duration of a local admin session: 8 hours after logging in.</summary>
[Collection(WebCollection.Name)]
public class SessionLimitTests : IClassFixture<ClockApp>
{
    private const string Password = "Proef-wachtwoord-2026!";
    private readonly ClockApp _app;

    public SessionLimitTests(ClockApp app) => _app = app;

    private async Task<HttpClient> LoggedIn(string name)
    {
        Assert.Null((await _app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync(name, name, "", Roles.Admin, Password)).Error);
        var client = _app.CreateClient();   // keeps the cookie
        var login = await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = name, password = Password }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return client;
    }

    /// <summary>Moves the clock forward in steps of 20 minutes with a request each time, so the 30 minutes without use never end the session.</summary>
    private async Task KeepBusy(HttpClient client, TimeSpan duration)
    {
        for (var passed = TimeSpan.Zero; passed + TimeSpan.FromMinutes(20) <= duration; passed += TimeSpan.FromMinutes(20))
        {
            _app.Clock.Now += TimeSpan.FromMinutes(20);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
        }
    }

    private async Task<List<AuditEntry>> SessionEnded(string name)
    {
        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        return (await db.AuditLog.Where(a => a.Who == name).ToListAsync()).Select(a => a.Shown()).Where(a => a.Action == AuditTexts.SessionEndedText).ToList();
    }

    [Fact]
    public async Task A_session_in_constant_use_ends_8_hours_after_logging_in()
    {
        var client = await LoggedIn("sessie1");
        var start = _app.Clock.Now;
        await KeepBusy(client, TimeSpan.FromHours(7) + TimeSpan.FromMinutes(40));   // still within 8 hours

        _app.Clock.Now = start + SessionLimit.MaxAge;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        var line = Assert.Single(await SessionEnded("sessie1"));
        Assert.Contains("maximale sessieduur van 8 uur", line.Details);

        // logging in again gives a new session of 8 hours
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = "sessie1", password = Password }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_does_not_extend_the_session()
    {
        var client = await LoggedIn("sessie2");
        var start = _app.Clock.Now;
        await KeepBusy(client, TimeSpan.FromHours(4));
        const string newPassword = "Nieuw-proef-wachtwoord-2026!";
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", new { old = Password, @new = newPassword }))).StatusCode);
        await KeepBusy(client, TimeSpan.FromHours(3) + TimeSpan.FromMinutes(40));

        _app.Clock.Now = start + SessionLimit.MaxAge;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Single(await SessionEnded("sessie2"));
    }
}
