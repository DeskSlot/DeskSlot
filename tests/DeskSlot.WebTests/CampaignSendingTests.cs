using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Campaigns;
using DeskSlot.Data.Retention;

namespace DeskSlot.WebTests;

/// <summary>The app in Development with the made-up TOPdesk, a recording mail service and a test clock.</summary>
public sealed class CampaignSendApp : AppFactory
{
    public RecordingMail Mail { get; } = new();
    public TestClock Clock { get; } = new();

    public CampaignSendApp() : base("Development") { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<IMailService>(Mail);
            s.AddSingleton<TimeProvider>(Clock);
        });
    }
}

/// <summary>
/// The sending of a campaign with the made-up TOPdesk of Development (PROEF1 with
/// an old laptop, PROEF2 with laptop and phone): starting after a preview, the mails spread over the window, a booking
/// and a cancellation, the reminder, dropping at the check before a mail, Send As missing (pause and 1009, 1900 after
/// resuming), the test mail, editing while running, ending by itself and the retention. Never a name or an address in
/// the audit log.
/// </summary>
[Collection(WebCollection.Name)]
public class CampaignSendingTests : IClassFixture<CampaignSendApp>
{
    private readonly CampaignSendApp _app;
    public CampaignSendingTests(CampaignSendApp app) => _app = app;

    private static async Task<JsonObject> Json(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private int _logins;

    /// <summary>A fresh admin session at the time of the clock (the clock jumps, so a session would expire).</summary>
    private async Task<Func<HttpMethod, string, object?, Task<HttpResponseMessage>>> AdminAsync()
    {
        var client = await AdminSession.LoginAsync(_app, "campagneverzend" + (++_logins));
        return (m, p, b) => client.SendAsync(Limits.Request(m, p, b, AdminSession.Address));
    }

    private BookingService Booking => _app.Services.GetRequiredService<BookingService>();
    private CampaignSender Sender => _app.Services.GetRequiredService<CampaignSender>();
    private IDbContextFactory<AppDbContext> Factory => _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    /// <summary>Sets the clock to this local day and time (in the time zone of the app).</summary>
    private void At(DateOnly day, int hour, int minute = 0) =>
        _app.Clock.Now = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), Booking.Zone), TimeSpan.Zero);

    private async Task<List<CampaignPerson>> PeopleAsync(int campaign)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.CampaignPeople.AsNoTracking().Where(p => p.CampaignId == campaign).OrderBy(p => p.Username).ToListAsync();
    }

    private async Task<Campaign> CampaignAsync(int id)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.Campaigns.AsNoTracking().FirstAsync(c => c.Id == id);
    }

    [Fact]
    public async Task A_campaign_starts_sends_spread_tracks_bookings_reminds_drops_pauses_without_send_as_and_ends()
    {
        // A Tuesday at least two days from now, at 08:00.
        var tuesday = DateOnly.FromDateTime(DateTime.Today).AddDays(2);
        while (tuesday.DayOfWeek != DayOfWeek.Tuesday) tuesday = tuesday.AddDays(1);
        At(tuesday, 8);
        var send = await AdminAsync();

        // The services, the allowed domains, the mail settings, the web address and the TOPdesk filter.
        var t = await Json(await send(HttpMethod.Get, "/api/admin/topdesk/templates", null));
        string Id(string name) => (string)t["templates"]!.AsArray().First(x => (string)x!["name"]! == name)!["id"]!;
        async Task<int> Service(string name, params string[] types)
        {
            var r = await Json(await send(HttpMethod.Post, "/api/admin/services", new
            {
                name, subtitle = "verzend", icon = "laptop", description = "", instructions = "", slotMinutes = 25, changeDeadlineHours = 24, reminderDays = 1, active = true,
                assetTypes = types.Select(x => new { templateId = Id(x), templateName = x, purchasedFrom = (string?)null, purchasedUntil = "2022-12-31" })
            }));
            return (int)r["id"]!;
        }
        var laptop = await Service("Verzend laptop", "Laptop");
        var both = await Service("Verzend beide", "Laptop", "Smartphone");
        var r0 = await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        }, "test", false);
        Assert.True(r0.Ok, string.Join(" ", r0.Errors));
        await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");

        var created = await Json(await send(HttpMethod.Post, "/api/admin/campaigns", new
        {
            name = "Verzendproef", serviceIds = new[] { laptop, both }, startDate = tuesday.ToString("yyyy-MM-dd"), deadline = tuesday.AddDays(20).ToString("yyyy-MM-dd"),
            perSendDay = 2, sendDays = new[] { 2 }, sendFrom = "09:00", sendUntil = "11:00", reminderEveryDays = 7, maxReminders = 2
        }));
        var id = (int)created["campaign"]!["id"]!;
        Assert.Equal("", (string)created["campaign"]!["subjectPrefix"]!);

        // Starting needs the TOPdesk filter, then a preview of this admin.
        var noFilter = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/start", new { confirm = true });
        Assert.Equal(HttpStatusCode.Conflict, noFilter.StatusCode);
        Assert.Contains(CampaignSendTexts.StartNeedsFilter, await noFilter.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Put, "/api/admin/topdesk/filter",
            new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true, organizationField = "", departmentField = "" })).StatusCode);
        var noPreview = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/start", new { confirm = true });
        Assert.Equal(HttpStatusCode.Conflict, noPreview.StatusCode);
        Assert.Contains(CampaignSendTexts.StartNeedsPreview, await noPreview.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/preview", new { })).StatusCode);
        var preview = await PollAsync(send, id);
        Assert.Equal("done", (string)preview["status"]!);
        Assert.Equal(2, (int)preview["invited"]!);
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/start", new { confirm = true }));
        var started = await PollAsync(send, id);
        Assert.Equal("started", (string)started["status"]!);
        Assert.Equal(2, (int)started["started"]!);
        Assert.Equal(CampaignStatus.Running, (await CampaignAsync(id)).Status);
        var people = await PeopleAsync(id);
        Assert.Equal(new[] { "PROEF1", "PROEF2" }, people.Select(p => p.Username));
        Assert.All(people, p => Assert.Equal(CampaignPersonState.Waiting, p.State));
        Assert.Equal(laptop, people[0].ServiceId);
        Assert.Equal(both, people[1].ServiceId);
        Assert.Equal("proef1@voorbeeld.nl", people[0].Email);

        // A service is in at most one running campaign.
        var other = await send(HttpMethod.Post, "/api/admin/campaigns", new
        {
            name = "Tweede", serviceIds = new[] { laptop }, startDate = tuesday.ToString("yyyy-MM-dd"), deadline = tuesday.AddDays(20).ToString("yyyy-MM-dd"),
            perSendDay = 2, sendDays = new[] { 2 }, sendFrom = "09:00", sendUntil = "11:00", reminderEveryDays = 7, maxReminders = 2
        });
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        Assert.Contains(CampaignTexts.ServiceInOther, await other.Content.ReadAsStringAsync());

        // Before the window nothing goes; at 09:00 one of two (spread), at 10:30 the second.
        _app.Mail.Sent.Clear();
        await Sender.RunOnceAsync();
        Assert.Empty(_app.Mail.Sent);
        At(tuesday, 9);
        await Sender.RunOnceAsync();
        await Sender.RunOnceAsync();
        Assert.Single(_app.Mail.Sent);
        At(tuesday, 10, 30);
        await Sender.RunOnceAsync();
        Assert.Equal(2, _app.Mail.Sent.Count);
        var mail = _app.Mail.Sent.Single(m => m.To == "proef1@voorbeeld.nl");
        Assert.Equal("Kies een tijd voor de vervanging van: Laptop W21001", mail.Subject);
        Assert.Contains($"https://deskslot.example.nl/?service={laptop}", mail.HtmlBody);
        Assert.Contains("Beste Anna,", mail.HtmlBody);
        Assert.DoesNotContain("Neem mee", mail.HtmlBody);
        Assert.Contains("Laptop W21002 en Smartphone G20003", _app.Mail.Sent.Single(m => m.To == "proef2@voorbeeld.nl").HtmlBody);
        people = await PeopleAsync(id);
        Assert.All(people, p => Assert.Equal(CampaignPersonState.Invited, p.State));
        // Nothing more on this day: the reminders are due next week.
        await Sender.RunOnceAsync();
        Assert.Equal(2, _app.Mail.Sent.Count);

        // A booking for the service of the participant counts as booked (by the e-mail address: a test user has no row in Users).
        // A day far enough ahead to cancel again (the change deadline of the service is 24 hours).
        var day = tuesday.AddDays(3);
        while ((await Booking.GetAvailableSlotsAsync(laptop, day)).Count == 0) day = day.AddDays(1);
        var slot = (await Booking.GetAvailableSlotsAsync(laptop, day)).First();
        var hold = await Booking.CreateHoldAsync("PROEF1", laptop, slot.StartUtc);
        Assert.True(hold.Ok, hold.Error);
        var booked = await Booking.BookAsync(hold.HoldId, "PROEF1", "Proef, Anna", "Proef1@Voorbeeld.nl", "Organisatie A");
        Assert.True(booked.Ok, booked.Error);
        var anna = (await PeopleAsync(id))[0];
        Assert.Equal(CampaignPersonState.Booked, anna.State);
        Assert.Equal(booked.Reservation!.Id, anna.ReservationId);
        // Cancelled again: back to invited, so the reminders come back.
        Assert.True((await Booking.CancelAsync(booked.Reservation.Id, "PROEF1")).Ok);
        anna = (await PeopleAsync(id))[0];
        Assert.Equal(CampaignPersonState.Invited, anna.State);
        Assert.Null(anna.ReservationId);

        // The status for the tab Verzending: only numbers.
        send = await AdminAsync();
        var status = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.Equal(2, (int)status["invited"]!);
        Assert.Equal(2, (int)status["invitationsSent"]!);
        Assert.DoesNotContain("@", status.ToJsonString());

        // Editing while running: the services are fixed, the deadline and the number per day may change.
        var fixedServices = await send(HttpMethod.Put, $"/api/admin/campaigns/{id}", new
        {
            name = "Verzendproef", serviceIds = new[] { laptop }, startDate = tuesday.ToString("yyyy-MM-dd"), deadline = tuesday.AddDays(20).ToString("yyyy-MM-dd"),
            perSendDay = 2, sendDays = new[] { 2 }, sendFrom = "09:00", sendUntil = "11:00", reminderEveryDays = 7, maxReminders = 2
        });
        Assert.Equal(HttpStatusCode.BadRequest, fixedServices.StatusCode);
        Assert.Contains(CampaignSendTexts.FixedWhileRunning, await fixedServices.Content.ReadAsStringAsync());
        await Json(await send(HttpMethod.Put, $"/api/admin/campaigns/{id}", new
        {
            name = "Verzendproef", serviceIds = new[] { laptop, both }, startDate = tuesday.ToString("yyyy-MM-dd"), deadline = tuesday.AddDays(20).ToString("yyyy-MM-dd"),
            perSendDay = 3, sendDays = new[] { 2 }, sendFrom = "09:00", sendUntil = "11:00", reminderEveryDays = 7, maxReminders = 2
        }));

        // The test mail: only within the allowed domains, with test data.
        var outside = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/testmail", new { kind = "reminder", address = "iemand@example.org" });
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        var before = _app.Mail.Sent.Count;
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/testmail", new { kind = "reminder", address = "test@voorbeeld.nl" }));
        Assert.Equal(before + 1, _app.Mail.Sent.Count);
        Assert.StartsWith("Herinnering:", _app.Mail.Sent[^1].Subject);
        Assert.Contains("Beste Jan,", _app.Mail.Sent[^1].HtmlBody);

        // A week later: the reminder. The Soort of the laptop service now ends in 2018: PROEF1 no longer fits and drops
        // at the check just before the mail, with the reason; PROEF2 (the combined service) gets the reminder.
        await using (var db = await Factory.CreateDbContextAsync())
        {
            var type = await db.ServiceAssetTypes.FirstAsync(x => x.ServiceId == laptop);
            type.PurchasedUntil = new DateOnly(2018, 12, 31);
            await db.SaveChangesAsync();
        }
        _app.Mail.Sent.Clear();
        At(tuesday.AddDays(7), 10, 50);
        await Sender.RunOnceAsync();
        people = await PeopleAsync(id);
        Assert.Equal(CampaignPersonState.Dropped, people[0].State);
        Assert.Equal(nameof(CampaignReason.NoFittingAsset), people[0].Reason);
        var reminder = Assert.Single(_app.Mail.Sent);
        Assert.Equal("proef2@voorbeeld.nl", reminder.To);
        Assert.StartsWith("Herinnering:", reminder.Subject);
        Assert.Equal(1, people[1].RemindersSent);

        // Without Send As: the campaign pauses by itself, event 1009; nothing is lost. After resuming the mail goes, and 1900.
        _app.Mail.DenySendAs = true;
        At(tuesday.AddDays(14), 10, 50);
        await Sender.RunOnceAsync();
        var paused = await CampaignAsync(id);
        Assert.Equal(CampaignStatus.Paused, paused.Status);
        Assert.Equal(CampaignPauseReasons.SendAs, paused.PauseReason);
        Assert.Contains(_app.Events.Written, e => e.Id == 1009);
        Assert.Equal(1, (await PeopleAsync(id))[1].RemindersSent);
        _app.Mail.DenySendAs = false;
        send = await AdminAsync();
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/resume", new { }));
        await Sender.RunOnceAsync();
        Assert.Equal(2, (await PeopleAsync(id))[1].RemindersSent);
        Assert.Contains(_app.Events.Written, e => e.Id == 1900 && e.Message.Contains("1009"));

        // Pausing by an admin: nothing goes; 30 days after the deadline the campaign ends by itself.
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/pause", new { }));
        Assert.Equal(CampaignStatus.Paused, (await CampaignAsync(id)).Status);
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/resume", new { }));
        At(tuesday.AddDays(20 + 31), 12);
        await Sender.RunOnceAsync();
        var ended = await CampaignAsync(id);
        Assert.Equal(CampaignStatus.Ended, ended.Status);

        // The retention: 3 months after Beëindigd the participants and their mails go; the campaign stays.
        var retention = _app.Services.GetRequiredService<RetentionService>();
        Assert.Equal(0, (await retention.PreviewAsync()).CampaignPeople);
        _app.Clock.Now = _app.Clock.Now.AddMonths(4);
        Assert.Equal(2, (await retention.PreviewAsync()).CampaignPeople);
        await retention.RunAsync("test");
        Assert.Empty(await PeopleAsync(id));
        await using (var db = await Factory.CreateDbContextAsync())
        {
            Assert.Equal(0, await db.CampaignMails.CountAsync(m => m.CampaignId == id));
            Assert.True(await db.Campaigns.AnyAsync(c => c.Id == id));
            // The audit lines of the campaign: only its name and numbers.
            var lines = await db.AuditLog.AsNoTracking().Where(a => a.Action.StartsWith("campaign.")).Select(a => a.Details ?? "").ToListAsync();
            Assert.Contains(await db.AuditLog.AsNoTracking().Select(a => a.Action).ToListAsync(), a => a == AuditKeys.CampaignStarted);
            Assert.All(lines, l => { Assert.DoesNotContain("@", l); Assert.DoesNotContain("PROEF", l); Assert.DoesNotContain("Anna", l); });
        }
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
