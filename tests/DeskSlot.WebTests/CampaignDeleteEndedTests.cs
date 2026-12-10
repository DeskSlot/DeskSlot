using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// An ended campaign is deleted with its services, participants
/// and mails after the typed name; the appointments stay. Never a running, paused or concept campaign by this way; a
/// wrong name changes nothing; the desk gets 403; the audit line has only the name and the numbers.
/// </summary>
[Collection(WebCollection.Name)]
public class CampaignDeleteEndedTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    private IDbContextFactory<AppDbContext> Factory => app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

    private async Task<(int Campaign, Guid Reservation)> CampaignAsync(string name, CampaignStatus status)
    {
        await using var db = await Factory.CreateDbContextAsync();
        var s = new Service { Name = "Verwijderproef " + name, Subtitle = "", SlotMinutes = 25, Active = true };
        db.Services.Add(s);
        await db.SaveChangesAsync();
        var start = new DateTime(2030, 3, 4, 8, 0, 0, DateTimeKind.Utc);
        var r = new Reservation
        {
            Id = Guid.NewGuid(), Sam = "VERW1", Name = "Proef, Anna", Email = "verw1@voorbeeld.nl", Organization = "Organisatie A", ServiceId = s.Id,
            StartUtc = start, EndUtc = start.AddMinutes(25), TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = start, ModifiedUtc = start
        };
        db.Reservations.Add(r);
        var c = new Campaign { Name = name, Status = status, StartDate = new DateOnly(2026, 12, 1), Deadline = new DateOnly(2026, 12, 31), Services = { new CampaignService { ServiceId = s.Id } } };
        db.Campaigns.Add(c);
        await db.SaveChangesAsync();
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var people = Enumerable.Range(1, 3).Select(i => new CampaignPerson
        {
            CampaignId = c.Id, TopdeskId = "t" + i, Username = "VERW" + i, UsernameKey = "verw" + i, DisplayName = "Proef " + i, Email = $"verw{i}@voorbeeld.nl",
            ServiceId = s.Id, State = i == 1 ? CampaignPersonState.Booked : CampaignPersonState.Invited, AddedUtc = now, UpdatedUtc = now,
            ReservationId = i == 1 ? r.Id : null
        }).ToList();
        db.CampaignPeople.AddRange(people);
        await db.SaveChangesAsync();
        db.CampaignMails.AddRange(people.Select(p => new CampaignMail
        {
            PersonId = p.Id, CampaignId = c.Id, Kind = CampaignMailKind.Invitation, State = ReminderState.Sent, CreatedUtc = now, SentUtc = now, NextAttemptUtc = now, UpdatedUtc = now
        }));
        db.CampaignMails.Add(new CampaignMail
        {
            PersonId = people[2].Id, CampaignId = c.Id, Kind = CampaignMailKind.Reminder, Number = 1, State = ReminderState.Sent, CreatedUtc = now, SentUtc = now, NextAttemptUtc = now, UpdatedUtc = now
        });
        await db.SaveChangesAsync();
        return (c.Id, r.Id);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        client.SendAsync(Limits.Request(HttpMethod.Post, path, body, Desk.Address));

    [Fact]
    public async Task An_ended_campaign_is_deleted_with_its_people_and_mails_after_the_typed_name()
    {
        var (id, reservation) = await CampaignAsync("Laptops proef verwijderen", CampaignStatus.Ended);
        var (live, _) = await CampaignAsync("Laptops proef lopend", CampaignStatus.Running);
        var admin = await Desk.LoginAsync(app, "campagneverwijder", Roles.Admin);
        var desk = await Desk.LoginAsync(app, "campagneverwijder-balie", Roles.Desk);

        // The desk: 403 on both.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(desk, $"/api/admin/campaigns/{id}/ended/check", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(desk, $"/api/admin/campaigns/{id}/ended/delete", new { name = "Laptops proef verwijderen" })).StatusCode);

        // The check: the numbers, nothing changes.
        var check = (await (await Post(admin, $"/api/admin/campaigns/{id}/ended/check", new { })).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)check["allowed"]!);
        Assert.Equal(3, (int)check["people"]!);
        Assert.Equal(4, (int)check["mails"]!);
        Assert.False((bool)(await (await Post(admin, $"/api/admin/campaigns/{live}/ended/check", new { })).Content.ReadFromJsonAsync<JsonObject>())!["allowed"]!);

        // A running campaign: refused, even with the right name.
        var running = await Post(admin, $"/api/admin/campaigns/{live}/ended/delete", new { name = "Laptops proef lopend" });
        Assert.Equal(HttpStatusCode.Conflict, running.StatusCode);
        Assert.Contains(CampaignTexts.OnlyEnded, await running.Content.ReadAsStringAsync());

        // A wrong name (another case counts as wrong): nothing changes.
        var wrong = await Post(admin, $"/api/admin/campaigns/{id}/ended/delete", new { name = "laptops proef verwijderen" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains(CampaignTexts.WrongName, await wrong.Content.ReadAsStringAsync());
        await using (var db = await Factory.CreateDbContextAsync())
            Assert.Equal(3, await db.CampaignPeople.CountAsync(p => p.CampaignId == id));

        // The right name (spaces at the ends do not matter): gone with its services, people and mails; the appointment stays.
        var ok = await Post(admin, $"/api/admin/campaigns/{id}/ended/delete", new { name = "  Laptops proef verwijderen " });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("Deelnemers verwijderd: 3. Mails verwijderd: 4.", await ok.Content.ReadAsStringAsync());
        await using (var db = await Factory.CreateDbContextAsync())
        {
            Assert.False(await db.Campaigns.AnyAsync(c => c.Id == id));
            Assert.False(await db.CampaignServices.AnyAsync(s => s.CampaignId == id));
            Assert.False(await db.CampaignPeople.AnyAsync(p => p.CampaignId == id));
            Assert.False(await db.CampaignMails.AnyAsync(m => m.CampaignId == id));
            Assert.True(await db.Reservations.AnyAsync(r => r.Id == reservation && r.Status == ReservationStatus.Booked));
            Assert.Equal(3, await db.CampaignPeople.CountAsync(p => p.CampaignId == live));   // the other campaign is untouched

            // The audit line: only the name and the numbers, never a participant.
            var line = await db.AuditLog.Where(a => a.Action == AuditKeys.CampaignDeleted).OrderByDescending(a => a.Id).FirstAsync();
            Assert.Contains("\"people\":3", line.Details);
            Assert.Contains("\"mails\":4", line.Details);
            Assert.DoesNotContain("@", line.Details);
            Assert.DoesNotContain("VERW", line.Details);
            Assert.DoesNotContain("Proef", line.Details.Replace("Laptops proef verwijderen", ""));
        }

        // A second time: 404.
        Assert.Equal(HttpStatusCode.NotFound, (await Post(admin, $"/api/admin/campaigns/{id}/ended/delete", new { name = "Laptops proef verwijderen" })).StatusCode);
    }

    [Fact]
    public async Task The_check_says_whether_mails_of_the_campaign_were_made_or_sent_today_and_yesterday_does_not_count()
    {
        var (id, _) = await CampaignAsync("Laptops proef vandaag", CampaignStatus.Ended);
        var admin = await Desk.LoginAsync(app, "campagnevandaag", Roles.Admin);
        async Task<bool> MailedToday() =>
            (bool)(await (await Post(admin, $"/api/admin/campaigns/{id}/ended/check", new { })).Content.ReadFromJsonAsync<JsonObject>())!["mailedToday"]!;
        var booking = app.Services.GetRequiredService<BookingService>();
        var dayStart = TimeZoneInfo.ConvertTimeToUtc(booking.Today.ToDateTime(TimeOnly.MinValue), booking.Zone);
        var now = app.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;

        // The mails of the helper are from 1 December 2026: not today.
        Assert.False(await MailedToday());

        // Made and sent yesterday (just before the start of today in the time zone of the app): still not today.
        async Task SetFirst(DateTime created, DateTime? sent)
        {
            await using var db = await Factory.CreateDbContextAsync();
            var m = await db.CampaignMails.Where(x => x.CampaignId == id).OrderBy(x => x.Id).FirstAsync();
            m.CreatedUtc = created;
            m.SentUtc = sent;
            await db.SaveChangesAsync();
        }
        await SetFirst(dayStart.AddMinutes(-1), dayStart.AddMinutes(-1));
        Assert.False(await MailedToday());

        // Sent today (made yesterday, sent after a retry): today.
        await SetFirst(dayStart.AddMinutes(-1), now);
        Assert.True(await MailedToday());

        // Made today, not sent yet (waiting): today as well, it already counts for "one mail per person per day".
        await SetFirst(now, null);
        Assert.True(await MailedToday());
    }
}
