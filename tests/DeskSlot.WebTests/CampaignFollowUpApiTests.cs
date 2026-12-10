using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Campaigns;

namespace DeskSlot.WebTests;

/// <summary>
/// Following a campaign with the made-up TOPdesk of Development: the tab Deelnemers
/// with its filter, search and export, Nieuwe deelnemers zoeken and Toevoegen (also after the deadline and for an ended
/// campaign), the outlook of the free places, the rights (the desk gets 403) and audit lines without names.
/// </summary>
[Collection(WebCollection.Name)]
public class CampaignFollowUpApiTests : IClassFixture<CampaignSendApp>
{
    private readonly CampaignSendApp _app;
    public CampaignFollowUpApiTests(CampaignSendApp app) => _app = app;

    private static async Task<JsonObject> Json(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private int _logins;
    private async Task<Func<HttpMethod, string, object?, Task<HttpResponseMessage>>> AdminAsync()
    {
        var client = await AdminSession.LoginAsync(_app, "campagnevolg" + (++_logins));
        return (m, p, b) => client.SendAsync(Limits.Request(m, p, b, AdminSession.Address));
    }

    private BookingService Booking => _app.Services.GetRequiredService<BookingService>();
    private IDbContextFactory<AppDbContext> Factory => _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    private void At(DateOnly day, int hour, int minute = 0) =>
        _app.Clock.Now = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), Booking.Zone), TimeSpan.Zero);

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

    private async Task<List<CampaignPerson>> PeopleAsync(int campaign)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.CampaignPeople.AsNoTracking().Where(p => p.CampaignId == campaign).OrderBy(p => p.Username).ToListAsync();
    }

    private async Task SetUntilAsync(int service, DateOnly until)
    {
        await using var db = await Factory.CreateDbContextAsync();
        foreach (var t in await db.ServiceAssetTypes.Where(x => x.ServiceId == service).ToListAsync()) t.PurchasedUntil = until;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Participants_export_new_people_and_the_outlook()
    {
        var tuesday = DateOnly.FromDateTime(DateTime.Today).AddDays(2);
        while (tuesday.DayOfWeek != DayOfWeek.Tuesday) tuesday = tuesday.AddDays(1);
        At(tuesday, 8);
        var send = await AdminAsync();

        var t = await Json(await send(HttpMethod.Get, "/api/admin/topdesk/templates", null));
        string Id(string name) => (string)t["templates"]!.AsArray().First(x => (string)x!["name"]! == name)!["id"]!;
        async Task<int> Service(string name, params string[] types) => (int)(await Json(await send(HttpMethod.Post, "/api/admin/services", new
        {
            name, subtitle = "volg", icon = "laptop", description = "", instructions = "", slotMinutes = 25, changeDeadlineHours = 24, reminderDays = 1, active = true,
            assetTypes = types.Select(x => new { templateId = Id(x), templateName = x, purchasedFrom = (string?)null, purchasedUntil = "2022-12-31" })
        })))["id"]!;
        var laptop = await Service("Volg laptop", "Laptop");
        var both = await Service("Volg beide", "Laptop", "Smartphone");
        Assert.True((await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        }, "test", false)).Ok);
        await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");
        Assert.Equal(HttpStatusCode.OK, (await send(HttpMethod.Put, "/api/admin/topdesk/filter",
            new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true, organizationField = "", departmentField = "" })).StatusCode);

        var id = (int)(await Json(await send(HttpMethod.Post, "/api/admin/campaigns", new
        {
            name = "Volgproef", serviceIds = new[] { laptop, both }, startDate = tuesday.ToString("yyyy-MM-dd"), deadline = tuesday.AddDays(20).ToString("yyyy-MM-dd"),
            perSendDay = 5, sendDays = new[] { 2 }, sendFrom = "09:00", sendUntil = "11:00", reminderEveryDays = 7, maxReminders = 1
        })))["campaign"]!["id"]!;

        // A concept: the list is empty (the screen says there are participants only after Starten); searching is refused.
        var concept = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "", search = "", page = 1 }));
        Assert.Equal("Concept", (string)concept["status"]!);
        Assert.Equal(0, (int)concept["total"]!);
        var notLive = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/newpeople", new { });
        Assert.Equal(HttpStatusCode.Conflict, notLive.StatusCode);
        Assert.Contains(CampaignFollowUpTexts.SearchNotLive, await notLive.Content.ReadAsStringAsync());

        // The preview gives the outlook of the free places next to the forecast of the sending.
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/preview", new { }));
        var preview = await PollAsync(send, id);
        Assert.Equal(2, (int)preview["invited"]!);
        Assert.StartsWith("Tot de uiterste datum is er ongeveer plaats voor ", (string)preview["room"]!);
        Assert.EndsWith("; 2 uitgenodigden hebben nog geen afspraak.", (string)preview["room"]!);
        Assert.Null(preview["roomWarning"]);
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/start", new { confirm = true }));
        Assert.Equal("started", (string)(await PollAsync(send, id))["status"]!);

        // The tab Deelnemers: all, a state, a search text in the body.
        var all = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "", search = "", page = 1 }));
        Assert.Equal(2, (int)all["total"]!);
        Assert.Equal(ParticipantTable.Columns, all["columns"]!.AsArray().Select(x => (string)x!));
        var row = all["rows"]!.AsArray().Select(r => r!.AsArray().Select(x => (string)x!).ToList()).First(r => r[1] == "PROEF2");
        Assert.Equal("proef2@voorbeeld.nl", row[2]);
        Assert.Equal("Volg beide (volg)", row[3]);
        Assert.Equal("Laptop W21002, Smartphone G20003", row[4]);
        Assert.Equal("Wacht op de uitnodiging", row[5]);
        Assert.Equal("", row[7]);
        var searched = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "Waiting", search = "proef1", page = 1 }));
        Assert.Equal(1, (int)searched["total"]!);
        Assert.Equal(0, (int)(await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "Booked", search = "", page = 1 })))["total"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "Iets", search = "", page = 1 })).StatusCode);

        // The invitations go; "uitgenodigd op" comes from the mails.
        var sender = _app.Services.GetRequiredService<CampaignSender>();
        At(tuesday, 10, 59);
        await sender.RunOnceAsync();
        send = await AdminAsync();   // the clock jumped: a fresh session
        all = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "Invited", search = "", page = 1 }));
        Assert.Equal(2, (int)all["total"]!);
        Assert.All(all["rows"]!.AsArray(), r => Assert.Equal(tuesday.ToString("yyyy-MM-dd"), (string)r![7]!));

        // The export: CSV and Excel, no-store, a file name without names, an audit line without names or search text.
        var csv = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants/export", new { state = "Invited", search = "proef", format = "csv" });
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("no-store", csv.Headers.CacheControl!.ToString());
        Assert.Equal($"deskslot-campagne-{id}-deelnemers.csv", csv.Content.Headers.ContentDisposition!.FileNameStar ?? csv.Content.Headers.ContentDisposition!.FileName);
        var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync());
        Assert.StartsWith("﻿Naam;Gebruikersnaam;E-mailadres;Dienst;Middelen;Stand;Reden;Uitgenodigd op;Laatste mail;Herinneringen\r\n", text);
        Assert.Contains("proef1@voorbeeld.nl", text);
        var xlsx = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants/export", new { state = "", search = "", format = "xlsx" });
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.BadRequest, (await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants/export", new { state = "", format = "pdf" })).StatusCode);

        // The tab Verzending: the outlook while the campaign runs.
        var sending = await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null));
        Assert.EndsWith("; 2 uitgenodigden hebben nog geen afspraak.", (string)sending["room"]!);
        Assert.True((bool)sending["canSearchNew"]!);

        // Toevoegen without a search of this admin is refused.
        var noSearch = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/newpeople/add", new { confirm = true });
        Assert.Equal(HttpStatusCode.Conflict, noSearch.StatusCode);
        Assert.Contains(CampaignFollowUpTexts.AddNeedsSearch, await noSearch.Content.ReadAsStringAsync());

        // PROEF1 dropped out at a check; the date limit is widened: PROEF4 (a laptop of 2026) is new, PROEF1 fits again
        // but is not added again (counted apart).
        await using (var db = await Factory.CreateDbContextAsync())
        {
            var anna = await db.CampaignPeople.FirstAsync(p => p.CampaignId == id && p.Username == "PROEF1");
            anna.State = CampaignPersonState.Dropped;
            anna.Reason = nameof(CampaignReason.NoFittingAsset);
            await db.SaveChangesAsync();
        }
        await SetUntilAsync(laptop, new DateOnly(2026, 12, 31));
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/newpeople", new { }));
        var found = await PollAsync(send, id);
        Assert.Equal("done", (string)found["status"]!);
        Assert.Equal("search", (string)found["mode"]!);
        Assert.Equal(1, (int)found["found"]!);
        Assert.Equal(1, (int)found["previouslyDropped"]!);
        Assert.Equal("PROEF4", (string)found["list"]!.AsArray().Single()!["username"]!);
        // M: PROEF2 (invited) and PROEF4 (new).
        Assert.EndsWith("; 2 uitgenodigden hebben nog geen afspraak.", (string)found["room"]!);
        var added = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/newpeople/add", new { confirm = true }));
        Assert.True((bool)added["started"]!);
        var done = await PollAsync(send, id);
        Assert.Equal("added", (string)done["status"]!);
        Assert.Equal(1, (int)done["added"]!);
        var people = await PeopleAsync(id);
        Assert.Equal(new[] { "PROEF1", "PROEF2", "PROEF4" }, people.Select(p => p.Username));
        Assert.Equal(CampaignPersonState.Dropped, people[0].State);
        Assert.Equal(CampaignPersonState.Waiting, people[2].State);
        Assert.Equal(laptop, people[2].ServiceId);

        // The new participant goes along in the ordinary sending (a send day, within the number per day).
        _app.Mail.Sent.Clear();
        At(tuesday.AddDays(7), 10, 59);
        await sender.RunOnceAsync();
        Assert.Contains(_app.Mail.Sent, m => m.To == "proef4@voorbeeld.nl");
        send = await AdminAsync();

        // A second search finds nobody new; Toevoegen then refuses.
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/newpeople", new { }));
        Assert.Equal(0, (int)(await PollAsync(send, id))["found"]!);

        // Niet gereageerd: one reminder at most, a term after the reminder.
        At(tuesday.AddDays(14), 10, 59);
        await sender.RunOnceAsync();
        At(tuesday.AddDays(21), 12);
        send = await AdminAsync();
        var none = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "NoResponse", search = "", page = 1 }));
        Assert.Contains(none["rows"]!.AsArray(), r => (string)r![1]! == "PROEF2");
        // Verzending counts with the same rule as the filter.
        Assert.Equal((int)none["total"]!, (int)(await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null)))["noResponse"]!);

        // After the deadline: searching is refused with a clear sentence.
        At(tuesday.AddDays(22), 9);
        send = await AdminAsync();
        var lateRows = (int)(await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "NoResponse", search = "", page = 1 })))["total"]!;
        Assert.True(lateRows > 0);
        Assert.Equal(lateRows, (int)(await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null)))["noResponse"]!);
        Assert.False((bool)(await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null)))["canSearchNew"]!);
        var late = await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/newpeople", new { });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains(CampaignFollowUpTexts.SearchDeadlinePassed, await late.Content.ReadAsStringAsync());

        // Ended: refused too; the list stays readable.
        await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/end", new { confirm = true }));
        Assert.Contains(CampaignFollowUpTexts.SearchNotLive, await (await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/newpeople", new { })).Content.ReadAsStringAsync());
        var ended = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "", search = "", page = 1 }));
        Assert.Equal(3, (int)ended["total"]!);
        Assert.False((bool)ended["cleaned"]!);
        Assert.Null((await Json(await send(HttpMethod.Get, $"/api/admin/campaigns/{id}/sending", null)))["room"]);

        // After the cleanup of the retention the list is empty, without an error.
        await using (var db = await Factory.CreateDbContextAsync())
        {
            await db.CampaignMails.Where(m => m.CampaignId == id).ExecuteDeleteAsync();
            await db.CampaignPeople.Where(p => p.CampaignId == id).ExecuteDeleteAsync();
        }
        var cleaned = await Json(await send(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "", search = "", page = 1 }));
        Assert.True((bool)cleaned["cleaned"]!);

        // The audit lines: only numbers, never a name, an address or the search text.
        await using var db2 = await Factory.CreateDbContextAsync();
        var lines = await db2.AuditLog.Where(a => a.Action.StartsWith("campaign.")).Select(a => a.Action + " " + a.Details).ToListAsync();
        Assert.Contains(lines, l => l.StartsWith(AuditKeys.CampaignNewSearched));
        Assert.Contains(lines, l => l.StartsWith(AuditKeys.CampaignPeopleAdded) && l.Contains("\"added\":1"));
        Assert.Equal(2, lines.Count(l => l.StartsWith(AuditKeys.CampaignPeopleExported)));
        Assert.All(lines, l =>
        {
            Assert.DoesNotContain("@", l);
            Assert.DoesNotContain("PROEF", l);
            Assert.DoesNotContain("Anna", l);
        });
    }

    [Fact]
    public async Task The_desk_gets_403_and_the_export_has_its_own_limit()
    {
        var desk = await Desk.LoginAsync(_app, "volg-balie", Roles.Desk);
        foreach (var (method, path) in new[]
        {
            (HttpMethod.Post, "/api/admin/campaigns/1/participants"), (HttpMethod.Post, "/api/admin/campaigns/1/participants/export"),
            (HttpMethod.Post, "/api/admin/campaigns/1/newpeople"), (HttpMethod.Post, "/api/admin/campaigns/1/newpeople/add")
        })
            Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(method, path, new { state = "", confirm = true }, Desk.Address))).StatusCode);

        // An unknown campaign: 404 (does not count as an export); the limit counts per admin, 6 per minute.
        var send = await AdminAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await send(HttpMethod.Post, "/api/admin/campaigns/999999/participants", new { state = "" })).StatusCode);
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 7; i++) codes.Add((await send(HttpMethod.Post, "/api/admin/campaigns/999999/participants/export", new { format = "csv" })).StatusCode);
        Assert.Equal(6, codes.Count(c => c == HttpStatusCode.NotFound));
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[^1]);
    }
}

/// <summary>The export of the tab Deelnemers stops above 50.000 rows with 422 and a Dutch message, without a file or an audit line.</summary>
[Collection(WebCollection.Name)]
public class CampaignExportTooManyTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    [Fact]
    public async Task More_than_the_maximum_rows_gives_422()
    {
        var admin = await Desk.LoginAsync(app, "campagnegrens", Roles.Admin);
        int id;
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            var c = new Campaign { Name = "Grens", Status = CampaignStatus.Running, StartDate = new DateOnly(2026, 12, 1), Deadline = new DateOnly(2026, 12, 31) };
            db.Campaigns.Add(c);
            await db.SaveChangesAsync();
            id = c.Id;
            var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
            db.CampaignPeople.AddRange(Enumerable.Range(0, CampaignFollowUp.MaxExportRows + 1).Select(i => new CampaignPerson
            {
                CampaignId = id, TopdeskId = "t" + i, Username = "G" + i, UsernameKey = "g" + i, DisplayName = "Grens " + i, Email = "", ServiceId = 1,
                State = CampaignPersonState.Waiting, AddedUtc = now, UpdatedUtc = now
            }));
            await db.SaveChangesAsync();
        }
        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants/export", new { state = "", format = "csv" }, Desk.Address));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var text = await r.Content.ReadAsStringAsync();
        Assert.Contains("TooManyRows", text);
        Assert.Contains("50001", text.Replace(".", ""));
        Assert.Empty(await Limits.AuditAsync(app, AuditTexts.CampaignPeopleExportedText));
    }
}

/// <summary>In an ended campaign a participant who was never mailed shows "Niet uitgenodigd
/// (campagne beëindigd)" in the list and in the export; the filter on Waiting still finds him, the stored state stays.</summary>
[Collection(WebCollection.Name)]
public class CampaignEndedWaitingTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    [Fact]
    public async Task An_ended_campaign_shows_waiting_as_never_invited_in_the_list_and_the_export()
    {
        var admin = await Desk.LoginAsync(app, "campagne-einde", Roles.Admin);
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        int id;
        await using (var db = await factory.CreateDbContextAsync())
        {
            var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
            var c = new Campaign { Name = "Einde", Status = CampaignStatus.Ended, EndedUtc = now, StartDate = new DateOnly(2026, 11, 1), Deadline = new DateOnly(2026, 11, 30) };
            db.Campaigns.Add(c);
            await db.SaveChangesAsync();
            id = c.Id;
            db.CampaignPeople.Add(new CampaignPerson { CampaignId = id, TopdeskId = "t1", Username = "EINDE1", UsernameKey = "einde1", DisplayName = "Einde, Anna", Email = "", ServiceId = 1, State = CampaignPersonState.Waiting, AddedUtc = now, UpdatedUtc = now });
            db.CampaignPeople.Add(new CampaignPerson { CampaignId = id, TopdeskId = "t2", Username = "EINDE2", UsernameKey = "einde2", DisplayName = "Einde, Bart", Email = "", ServiceId = 1, State = CampaignPersonState.Invited, AddedUtc = now, UpdatedUtc = now, LastMailUtc = now });
            await db.SaveChangesAsync();
        }

        var r = await admin.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants", new { state = "Waiting", search = "", page = 1 }, Desk.Address));
        var json = System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync())!;
        var row = Assert.Single(json["rows"]!.AsArray());
        Assert.Equal("EINDE1", (string)row![1]!);
        Assert.Equal(CampaignFollowUpTexts.WaitingEnded, (string)row[5]!);

        var all = await admin.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/campaigns/{id}/participants/export", new { state = "", format = "csv" }, Desk.Address));
        var csv = await all.Content.ReadAsStringAsync();
        Assert.Contains("Niet uitgenodigd (campagne beëindigd)", csv);
        Assert.Contains("Uitgenodigd, nog geen afspraak", csv);
        Assert.DoesNotContain("Wacht op de uitnodiging", csv);
        await using var check = await factory.CreateDbContextAsync();
        Assert.Equal(CampaignPersonState.Waiting, (await check.CampaignPeople.SingleAsync(p => p.CampaignId == id && p.Username == "EINDE1")).State);
    }
}
