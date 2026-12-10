using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// Deleting a service through the API: the roles, the CSRF header, 404 for an unknown or just deleted
/// service, 409 with the reason and the number, 400 for a wrong typed name, and the limit per admin.
/// </summary>
[Collection(WebCollection.Name)]
public class ServiceDeleteApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public ServiceDeleteApiTests(DevelopmentApp app) => _app = app;

    private static Task<HttpResponseMessage> Check(HttpClient c, int id) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/services/{id}/delete/check", new { }, Desk.Address));

    private static Task<HttpResponseMessage> Delete(HttpClient c, int id, string name) =>
        c.SendAsync(Limits.Request(HttpMethod.Post, $"/api/admin/services/{id}/delete", new { name }, Desk.Address));

    private async Task<int> InactiveAsync(string name)
    {
        var id = await Desk.ServiceAsync(_app, name);
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        (await db.Services.SingleAsync(s => s.Id == id)).Active = false;
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<JsonObject> Json(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonObject>())!;

    [Fact]
    public async Task Only_admins_and_never_without_the_csrf_header()
    {
        var id = await InactiveAsync("Verwijderproef rollen");
        var anonymous = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Check(anonymous, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Delete(anonymous, id, "Verwijderproef rollen")).StatusCode);
        var desk = await Desk.LoginAsync(_app, "verwijderbalie", "Desk");
        Assert.Equal(HttpStatusCode.Forbidden, (await Check(desk, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Delete(desk, id, "Verwijderproef rollen")).StatusCode);

        var admin = await Desk.LoginAsync(_app, "verwijderbeheer", Roles.Admin);
        var noHeader = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/services/{id}/delete") { Content = JsonContent.Create(new { name = "Verwijderproef rollen" }) };
        noHeader.Headers.Add(AppFactory.ClientAddressHeader, Desk.Address);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.SendAsync(noHeader)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Check(admin, id)).StatusCode);   // still there
    }

    [Fact]
    public async Task Check_then_delete_then_404_and_409_with_the_reason()
    {
        var admin = await Desk.LoginAsync(_app, "verwijderaar", Roles.Admin);
        var id = await InactiveAsync("Verwijderproef");
        await Desk.AddAsync(_app, id, new DateOnly(2020, 3, 2), "09:00", "Oude Afspraak");   // over and still Booked: goes with it
        var check = await Json(await Check(admin, id));
        Assert.True((bool)check["allowed"]!);
        Assert.Equal(1, (int)check["counts"]!["reservations"]!);
        Assert.Equal(1, (int)check["counts"]!["pastBooked"]!);

        var wrong = await Delete(admin, id, "Verwijderproef (kopie)");
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(ServiceTexts.DeleteNameMismatch, (string?)(await Json(wrong))["message"]);

        var ok = await Delete(admin, id, "Verwijderproef");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("De dienst Verwijderproef is verwijderd.", (string?)(await Json(ok))["message"]);
        // A second click (or a second window): it is already gone.
        var gone = await Delete(admin, id, "Verwijderproef");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(ServiceTexts.DeleteNotFound, (string?)(await Json(gone))["message"]);
        Assert.Equal(HttpStatusCode.NotFound, (await Check(admin, 999_999)).StatusCode);

        // Active, or with a future appointment: 409 with the reason and the number; nothing is deleted.
        var active = await Desk.ServiceAsync(_app, "Verwijderproef actief");
        var refusedActive = await Delete(admin, active, "Verwijderproef actief");
        Assert.Equal(HttpStatusCode.Conflict, refusedActive.StatusCode);
        Assert.Equal(ServiceTexts.DeleteActive, (string?)(await Json(refusedActive))["message"]);
        var future = await InactiveAsync("Verwijderproef toekomst");
        await Desk.AddAsync(_app, future, new DateOnly(2031, 3, 3), "09:00", "Nieuwe Afspraak", count: 2);
        var refused = await Delete(admin, future, "Verwijderproef toekomst");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await Json(refused);
        Assert.Equal(2, (int)body["future"]!);
        Assert.Contains("nog 2 toekomstige afspraken", (string?)body["message"]);
        Assert.False((bool)(await Json(await Check(admin, future)))["allowed"]!);
    }

    [Fact]
    public async Task Deleting_has_its_own_limit_per_admin()
    {
        var admin = await Desk.LoginAsync(_app, "verwijderlimiet", Roles.Admin);
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i <= RateLimits.ServiceDeletesPerAdmin; i++)
            codes.Add((await Delete(admin, 999_000 + i, "bestaat niet")).StatusCode);
        Assert.All(codes.Take(RateLimits.ServiceDeletesPerAdmin), c => Assert.Equal(HttpStatusCode.NotFound, c));
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[^1]);
    }

    [Fact]
    public async Task A_running_campaign_and_a_row_being_sent_are_named_in_the_check_and_refuse_the_deletion()
    {
        var admin = await Desk.LoginAsync(_app, "verwijdercampagne", Roles.Admin);
        var id = await InactiveAsync("Verwijderproef campagne");
        var reservation = await Desk.AddAsync(_app, id, new DateOnly(2020, 3, 2), "09:00", "Oude Afspraak");
        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        int campaign;
        await using (var db = await factory.CreateDbContextAsync())
        {
            var c = new Campaign { Name = "Verwijderproef ronde", Status = CampaignStatus.Running, StartDate = new DateOnly(2020, 3, 1), Deadline = new DateOnly(2020, 4, 1), CreatedUtc = DateTime.UtcNow, ModifiedUtc = DateTime.UtcNow };
            c.Services.Add(new CampaignService { ServiceId = id });
            db.Campaigns.Add(c);
            await db.SaveChangesAsync();
            campaign = c.Id;
        }
        var check = await Json(await Check(admin, id));
        Assert.False((bool)check["allowed"]!);
        Assert.Equal("Campaign", (string?)check["refusal"]);
        Assert.Equal(ServiceTexts.DeleteCampaign, (string?)check["message"]);
        var refused = await Delete(admin, id, "Verwijderproef campagne");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(ServiceTexts.DeleteCampaign, (string?)(await Json(refused))["message"]);

        // Ended, but a worker is sending a reminder for the old appointment right now.
        await using (var db = await factory.CreateDbContextAsync())
        {
            (await db.Campaigns.SingleAsync(c => c.Id == campaign)).Status = CampaignStatus.Ended;
            db.Reminders.Add(new Reminder { ReservationId = reservation, State = ReminderState.Pending, PlannedUtc = DateTime.UtcNow, NextAttemptUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow, LockedUntilUtc = DateTime.UtcNow.AddHours(1) });
            await db.SaveChangesAsync();
        }
        check = await Json(await Check(admin, id));
        Assert.Equal("Busy", (string?)check["refusal"]);
        Assert.Equal(ServiceTexts.DeleteBusy, (string?)check["message"]);
        Assert.Equal(HttpStatusCode.Conflict, (await Delete(admin, id, "Verwijderproef campagne")).StatusCode);

        // The worker is done (the claim is released): now it goes.
        await using (var db = await factory.CreateDbContextAsync())
        {
            (await db.Reminders.SingleAsync(r => r.ReservationId == reservation)).LockedUntilUtc = null;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await Delete(admin, id, "Verwijderproef campagne")).StatusCode);
    }
}
