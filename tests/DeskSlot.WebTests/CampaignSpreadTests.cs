using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Campaigns;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The made-up TOPdesk of Development, with a switch that lets the check before a mail get no answer.</summary>
public sealed class SwitchablePopulation(TopdeskAssets inner) : IPopulationSource
{
    public volatile bool Down;

    public async Task<IAssetPopulation> GetAsync() => new Wrapper(this, await ((IPopulationSource)inner).GetAsync());

    private sealed class Wrapper(SwitchablePopulation owner, IAssetPopulation inner) : IAssetPopulation
    {
        public Task<PopulationRead> ReadAsync(PopulationQuery query, IProgress<int>? progress, CancellationToken ct) => inner.ReadAsync(query, progress, ct);

        public Task<PopulationRead> ReadPersonAsync(string username, PopulationQuery query, CancellationToken ct) =>
            owner.Down ? Task.FromResult(new PopulationRead(false, "timeout", [], [])) : inner.ReadPersonAsync(username, query, ct);
    }
}

/// <summary>The app of <see cref="CampaignSendApp"/> with a switchable TOPdesk for the check before a mail.</summary>
public sealed class CampaignSpreadApp : AppFactory
{
    public RecordingMail Mail { get; } = new();
    public TestClock Clock { get; } = new();
    public SwitchablePopulation? Population { get; private set; }

    public CampaignSpreadApp() : base("Development") { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<IMailService>(Mail);
            s.AddSingleton<TimeProvider>(Clock);
            s.AddSingleton<IPopulationSource>(sp => Population = new SwitchablePopulation(sp.GetRequiredService<TopdeskAssets>()));
        });
    }
}

/// <summary>
/// The spreading with a small maximum. A mail that
/// waits (after a pause without Send As, or while TOPdesk gives no answer) is never held back by the number of the
/// day; a window made longer halfway lets the next mail go at its moment; the tab Verzending names a moment that holds
/// and never "today, 0 mails"; while TOPdesk gives no answer it says so.
/// </summary>
[Collection(WebCollection.Name)]
public class CampaignSpreadTests : IClassFixture<CampaignSpreadApp>
{
    private readonly CampaignSpreadApp _app;
    public CampaignSpreadTests(CampaignSpreadApp app) => _app = app;

    private static async Task<JsonObject> Json(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private int _logins;

    private async Task<Func<HttpMethod, string, object?, Task<HttpResponseMessage>>> AdminAsync()
    {
        var client = await AdminSession.LoginAsync(_app, "campagnespreid" + (++_logins));
        return (m, p, b) => client.SendAsync(Limits.Request(m, p, b, AdminSession.Address));
    }

    private BookingService Booking => _app.Services.GetRequiredService<BookingService>();
    private CampaignSender Sender => _app.Services.GetRequiredService<CampaignSender>();
    private IDbContextFactory<AppDbContext> Factory => _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    private void At(DateOnly day, int hour, int minute = 0) =>
        _app.Clock.Now = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), Booking.Zone), TimeSpan.Zero);

    private async Task<CampaignStatus> StatusAsync(int id)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return (await db.Campaigns.AsNoTracking().FirstAsync(c => c.Id == id)).Status;
    }

    [Fact]
    public async Task A_waiting_mail_goes_after_a_pause_and_after_TOPdesk_and_a_longer_window_lets_the_next_go_at_its_moment()
    {
        var tuesday = DateOnly.FromDateTime(DateTime.Today).AddDays(2);
        while (tuesday.DayOfWeek != DayOfWeek.Tuesday) tuesday = tuesday.AddDays(1);
        At(tuesday, 8);
        var send = await AdminAsync();
        var t = await Json(await send(HttpMethod.Get, "/api/admin/topdesk/templates", null));
        string Id(string name) => (string)t["templates"]!.AsArray().First(x => (string)x!["name"]! == name)!["id"]!;
        async Task<int> Service(string name, params string[] types) => (int)(await Json(await send(HttpMethod.Post, "/api/admin/services", new
        {
            name, subtitle = "spreiding", icon = "laptop", description = "", instructions = "", slotMinutes = 25, changeDeadlineHours = 24, reminderDays = 1, active = true,
            assetTypes = types.Select(x => new { templateId = Id(x), templateName = x, purchasedFrom = (string?)null, purchasedUntil = "2022-12-31" })
        })))["id"]!;
        var laptop = await Service("Spreid laptop", "Laptop");
        var both = await Service("Spreid beide", "Laptop", "Smartphone");
        var saved = await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        }, "test", false);
        Assert.True(saved.Ok, string.Join(" ", saved.Errors));
        await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");
        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Put, "/api/admin/topdesk/filter",
            new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true, organizationField = "", departmentField = "" })).StatusCode);

        object Body(int perDay, string until) => new
        {
            name = "Spreidproef", serviceIds = new[] { laptop, both }, startDate = tuesday.ToString("yyyy-MM-dd"), deadline = tuesday.AddDays(25).ToString("yyyy-MM-dd"),
            perSendDay = perDay, sendDays = new[] { 2 }, sendFrom = "09:00", sendUntil = until, reminderEveryDays = 7, maxReminders = 2
        };
        var id = (int)(await Json(await send(HttpMethod.Post, "/api/admin/campaigns", Body(2, "11:00"))))["campaign"]!["id"]!;
        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/preview", new { })).StatusCode);
        await PollAsync(send, id);
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/start", new { confirm = true }));
        Assert.Equal("started", (string)(await PollAsync(send, id))["status"]!);

        // Before the window: the next sending is today from 09:00, about 2 mails.
        var s = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.Equal("09:00", (string)s["nextAt"]!);
        Assert.Equal(2, (int)s["nextCount"]!);

        // 1. Without Send As the first mail waits and the campaign pauses. Resumed at 09:40, it goes at
        //    once, although the number of 09:40 (1) is already "used" by that same waiting mail.
        _app.Mail.DenySendAs = true;
        At(tuesday, 9);
        await Sender.RunOnceAsync();
        Assert.Equal(CampaignStatus.Paused, await StatusAsync(id));
        Assert.Empty(_app.Mail.Sent);
        _app.Mail.DenySendAs = false;
        At(tuesday, 9, 40);
        send = await AdminAsync();
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/resume", new { }));
        At(tuesday, 9, 41);
        await Sender.RunOnceAsync();
        Assert.Single(_app.Mail.Sent);
        // The second at its moment (10:00), not before; the tab says so.
        s = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.Equal("10:00", (string)s["nextAt"]!);
        Assert.Equal(1, (int)s["nextCount"]!);
        await Sender.RunOnceAsync();
        Assert.Single(_app.Mail.Sent);
        At(tuesday, 10);
        await Sender.RunOnceAsync();
        Assert.Equal(2, _app.Mail.Sent.Count);
        // Everything of today went: the next sending is not "today, 0 mails" but next Tuesday (the reminders).
        s = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.Equal(ReportTexts.LongDate(tuesday.AddDays(7)), (string)s["nextDay"]!);
        Assert.Equal("09:00", (string)s["nextAt"]!);
        Assert.Equal(2, (int)s["nextCount"]!);

        // 2. A week later TOPdesk gives no answer at the check: the reminder waits, the tab says so with the next attempt.
        _app.Mail.Sent.Clear();
        _app.Population!.Down = true;
        At(tuesday.AddDays(7), 9);
        await Sender.RunOnceAsync();
        Assert.Empty(_app.Mail.Sent);
        send = await AdminAsync();
        s = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.Equal("Er gaan nu geen mails uit: TOPdesk geeft geen antwoord. De app probeert het opnieuw na 09:05.", (string)s["notice"]!);
        _app.Population.Down = false;
        At(tuesday.AddDays(7), 9, 5);
        await Sender.RunOnceAsync();
        Assert.Single(_app.Mail.Sent);   // the waiting reminder goes, not held back by the number of 09:05
        s = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.True(s["notice"] is null, s.ToJsonString());

        // 3. The window made longer halfway, with a larger maximum (3 and until 23:00): the second reminder
        //    goes at its moment in the new window; the last one never after the window.
        At(tuesday.AddDays(7), 9, 30);
        await Json(await send(HttpMethod.Put, $"/api/admin/campaigns/{id}", Body(3, "14:00")));
        s = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.Equal("10:40", (string)s["nextAt"]!);   // mail 2 of 3 in 09:00–14:00: minute ceil(300/3) = 100
        await Sender.RunOnceAsync();
        Assert.Single(_app.Mail.Sent);
        At(tuesday.AddDays(7), 10, 40);
        await Sender.RunOnceAsync();
        Assert.Equal(2, _app.Mail.Sent.Count);
        Assert.Equal(new[] { "proef1@voorbeeld.nl", "proef2@voorbeeld.nl" }, _app.Mail.Sent.Select(m => m.To).OrderBy(x => x));
        Assert.All(_app.Mail.Sent, m => Assert.Contains("Deze herinnering is automatisch verstuurd", m.HtmlBody));
    }

    private static async Task<JsonObject> PollAsync(Func<HttpMethod, string, object?, Task<HttpResponseMessage>> send, int id)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        JsonObject p;
        do
        {
            await Task.Delay(100);
            p = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/preview", null));
        } while ((string)p["status"]! == "running" && DateTime.UtcNow < until);
        return p;
    }
}
