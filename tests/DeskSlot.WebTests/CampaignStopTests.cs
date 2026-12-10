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

/// <summary>
/// The made-up TOPdesk of Development for the check before a mail, which can give no answer (Down) or wait until the
/// test lets it go (Hold): the moment a beheerder clicks Pauzeren, Beëindigen or Verwijderen during a round.
/// </summary>
public sealed class GatedPopulation(TopdeskAssets inner) : IPopulationSource
{
    public volatile bool Down;
    private TaskCompletionSource? _entered, _release;

    /// <summary>The next check waits; the returned task ends when the worker is waiting in it.</summary>
    public Task Hold()
    {
        _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return _entered.Task;
    }

    public void Release() => _release?.TrySetResult();

    public async Task<IAssetPopulation> GetAsync() => new Wrapper(this, await ((IPopulationSource)inner).GetAsync());

    private sealed class Wrapper(GatedPopulation owner, IAssetPopulation inner) : IAssetPopulation
    {
        public Task<PopulationRead> ReadAsync(PopulationQuery query, IProgress<int>? progress, CancellationToken ct) => inner.ReadAsync(query, progress, ct);

        public async Task<PopulationRead> ReadPersonAsync(string username, PopulationQuery query, CancellationToken ct)
        {
            if (owner.Down) return new PopulationRead(false, "timeout", [], []);
            if (owner._release is { Task.IsCompleted: false } release)
            {
                owner._entered!.TrySetResult();
                await release.Task;
            }
            return await inner.ReadPersonAsync(username, query, ct);
        }
    }
}

public sealed class CampaignStopApp : AppFactory
{
    public RecordingMail Mail { get; } = new();
    public TestClock Clock { get; } = new();
    public GatedPopulation? Population { get; private set; }

    public CampaignStopApp() : base("Development") { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<IMailService>(Mail);
            s.AddSingleton<TimeProvider>(Clock);
            s.AddSingleton<IPopulationSource>(sp => Population = new GatedPopulation(sp.GetRequiredService<TopdeskAssets>()));
        });
    }
}

/// <summary>
/// Pauzeren, Beëindigen and Verwijderen during a round of the worker
/// stop the campaign before the next mail. The worker looks again just before Exchange (after reading TOPdesk); a mail
/// that was claimed stays waiting without an attempt; deleting an ended campaign waits while one of its mails is being
/// sent, not for a mail that only waits.
/// </summary>
[Collection(WebCollection.Name)]
public class CampaignStopTests : IClassFixture<CampaignStopApp>
{
    private readonly CampaignStopApp _app;
    public CampaignStopTests(CampaignStopApp app) => _app = app;

    private static async Task<JsonObject> Json(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static int _logins, _runs;

    private async Task<Func<HttpMethod, string, object?, Task<HttpResponseMessage>>> AdminAsync()
    {
        var client = await AdminSession.LoginAsync(_app, "campagnestop" + Interlocked.Increment(ref _logins));
        return (m, p, b) => client.SendAsync(Limits.Request(m, p, b, AdminSession.Address));
    }

    private BookingService Booking => _app.Services.GetRequiredService<BookingService>();
    private CampaignSender Sender => _app.Services.GetRequiredService<CampaignSender>();
    private GatedPopulation Population => (GatedPopulation)_app.Services.GetRequiredService<IPopulationSource>();
    private CampaignStore Store => _app.Services.GetRequiredService<CampaignStore>();
    private IDbContextFactory<AppDbContext> Factory => _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    private void At(DateOnly day, int hour, int minute = 0) =>
        _app.Clock.Now = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), Booking.Zone), TimeSpan.Zero);

    /// <summary>A running campaign on its own Tuesday (never one mail per person per day over two tests), with its own service.</summary>
    private async Task<(int Id, DateOnly Day)> StartedCampaignAsync()
    {
        var n = Interlocked.Increment(ref _runs);
        var day = DateOnly.FromDateTime(DateTime.Today).AddDays(2 + 21 * n);
        while (day.DayOfWeek != DayOfWeek.Tuesday) day = day.AddDays(1);
        At(day, 8);
        var send = await AdminAsync();
        var t = await Json(await send(HttpMethod.Get, "/api/admin/topdesk/templates", null));
        var laptop = (string)t["templates"]!.AsArray().First(x => (string)x!["name"]! == "Laptop")!["id"]!;
        var service = (int)(await Json(await send(HttpMethod.Post, "/api/admin/services", new
        {
            name = "Stopproef " + n, subtitle = "", icon = "laptop", description = "", instructions = "", slotMinutes = 25, changeDeadlineHours = 24, reminderDays = 1, active = true,
            assetTypes = new[] { new { templateId = laptop, templateName = "Laptop", purchasedFrom = (string?)null, purchasedUntil = "2022-12-31" } }
        })))["id"]!;
        if (n == 1)
        {
            var saved = await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
            {
                ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
            }, "test", false);
            Assert.True(saved.Ok, string.Join(" ", saved.Errors));
            await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");
            Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Put, "/api/admin/topdesk/filter",
                new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true, organizationField = "", departmentField = "" })).StatusCode);
        }
        var id = (int)(await Json(await send(HttpMethod.Post, "/api/admin/campaigns", new
        {
            name = "Stopcampagne " + n, serviceIds = new[] { service }, startDate = day.ToString("yyyy-MM-dd"), deadline = day.AddDays(20).ToString("yyyy-MM-dd"),
            perSendDay = 100, sendDays = new[] { 2 }, sendFrom = "09:00", sendUntil = "09:30", reminderEveryDays = 7, maxReminders = 2
        })))["campaign"]!["id"]!;
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/preview", new { }));
        await PollAsync(send, id);
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/start", new { confirm = true }));
        Assert.Equal("started", (string)(await PollAsync(send, id))["status"]!);
        _app.Mail.Sent.Clear();
        return (id, day);
    }

    private async Task<List<CampaignMail>> MailsAsync(int id)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.CampaignMails.AsNoTracking().Where(m => m.CampaignId == id).ToListAsync();
    }

    /// <summary>One round in which the check before the first mail waits; <paramref name="meanwhile"/> runs while it waits.</summary>
    private async Task RoundWithAsync(Func<Task> meanwhile)
    {
        var waiting = Population.Hold();
        var round = Task.Run(() => Sender.RunOnceAsync());
        await waiting.WaitAsync(TimeSpan.FromSeconds(30));
        try { await meanwhile(); }
        finally { Population.Release(); }
        await round.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Pauzeren_while_TOPdesk_is_read_sends_nothing_keeps_the_mail_waiting_and_Hervatten_sends_it()
    {
        var (id, day) = await StartedCampaignAsync();
        // First a mail that waits for a retry: TOPdesk gives no answer at the check.
        Population.Down = true;
        At(day, 9, 20);
        await Sender.RunOnceAsync();
        Population.Down = false;
        var before = await MailsAsync(id);
        Assert.NotEmpty(before);
        Assert.All(before, m => Assert.Equal(ReminderState.Pending, m.State));

        At(day, 9, 29);
        await RoundWithAsync(async () => Assert.Null(await Store.PauseAsync(id, "test")));
        Assert.Empty(_app.Mail.Sent);
        var after = await MailsAsync(id);
        Assert.Equal(before.Select(m => m.Id).Order(), after.Select(m => m.Id).Order());
        Assert.All(after, m =>
        {
            Assert.Equal(ReminderState.Pending, m.State);
            Assert.Null(m.LockedUntilUtc);
            Assert.Equal(before.First(b => b.Id == m.Id).Attempts, m.Attempts);
        });
        await using (var db = await Factory.CreateDbContextAsync())
            Assert.DoesNotContain(await db.CampaignPeople.Where(p => p.CampaignId == id).Select(p => p.State).ToListAsync(), s => s == CampaignPersonState.Dropped);

        Assert.Null(await Store.ResumeAsync(id, "test"));
        await Sender.RunOnceAsync();
        Assert.NotEmpty(_app.Mail.Sent);
        var sent = await MailsAsync(id);
        Assert.All(before, b => Assert.Equal(ReminderState.Sent, sent.First(m => m.Id == b.Id).State));
    }

    [Fact]
    public async Task Beeindigen_while_TOPdesk_is_read_sends_nothing_and_leaves_no_mail_that_counts()
    {
        var (id, day) = await StartedCampaignAsync();
        At(day, 9, 20);
        await RoundWithAsync(async () => Assert.Null(await Store.EndAsync(id, "test")));
        Assert.Empty(_app.Mail.Sent);
        // The mail made in this round is gone again: nothing counts for the day, nobody dropped out.
        Assert.Empty(await MailsAsync(id));
        await using var db = await Factory.CreateDbContextAsync();
        Assert.All(await db.CampaignPeople.Where(p => p.CampaignId == id).ToListAsync(), p => Assert.Equal(CampaignPersonState.Waiting, p.State));
    }

    [Fact]
    public async Task Verwijderen_waits_for_a_mail_that_is_being_sent_and_not_for_a_mail_that_waits()
    {
        var (id, day) = await StartedCampaignAsync();
        // A waiting mail (no answer of TOPdesk) does not stop the deleting later on.
        Population.Down = true;
        At(day, 9, 20);
        await Sender.RunOnceAsync();
        Population.Down = false;
        At(day, 9, 29);
        await RoundWithAsync(async () =>
        {
            // While the worker holds the claim: ended, but deleting is refused, in the check and in the deleting itself.
            Assert.Null(await Store.EndAsync(id, "test"));
            var check = await Store.CheckDeleteEndedAsync(id);
            Assert.False(check!.Allowed);
            Assert.Equal(CampaignTexts.StillSending, check.Reason);
            var refused = await Store.DeleteEndedAsync(id, (await Store.GetAsync(id))!.Name, "test");
            Assert.Equal(EndedDeleteOutcome.Busy, refused.Outcome);
            Assert.Equal("Er wordt nog iets verstuurd voor deze campagne; probeer het over een paar minuten opnieuw.", refused.Message);
        });
        Assert.Empty(_app.Mail.Sent);
        var waiting = await MailsAsync(id);
        Assert.NotEmpty(waiting);
        Assert.All(waiting, m => Assert.Null(m.LockedUntilUtc));
        var check = await Store.CheckDeleteEndedAsync(id);
        Assert.True(check!.Allowed);
        Assert.Equal(EndedDeleteOutcome.Deleted, (await Store.DeleteEndedAsync(id, (await Store.GetAsync(id))!.Name, "test")).Outcome);
    }

    [Fact]
    public async Task A_campaign_deleted_while_TOPdesk_is_read_gives_no_mail_and_no_error()
    {
        var (id, day) = await StartedCampaignAsync();
        At(day, 9, 20);
        // The rows gone while the worker reads TOPdesk (by hand this cannot be reached: Verwijderen waits for the claim).
        await RoundWithAsync(async () =>
        {
            await using var db = await Factory.CreateDbContextAsync();
            await db.CampaignMails.Where(m => m.CampaignId == id).ExecuteDeleteAsync();
            await db.CampaignPeople.Where(p => p.CampaignId == id).ExecuteDeleteAsync();
            await db.CampaignServices.Where(s => s.CampaignId == id).ExecuteDeleteAsync();
            await db.Campaigns.Where(c => c.Id == id).ExecuteDeleteAsync();
        });
        Assert.Empty(_app.Mail.Sent);
        Assert.Empty(await MailsAsync(id));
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
