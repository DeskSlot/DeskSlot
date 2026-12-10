using DeskSlot.Core;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// The lead time through the API, with a fixed clock on Monday 9 November 2026 (winter time, UTC+1) and
/// Minimaal dagen vooruit 0: started times are not offered, holding or booking one gives 400 SlotTooSoon, the lead
/// time is saved on the tab "Regels en capaciteit" with an audit line of only that field, and is validated.
/// </summary>
[Collection(WebCollection.Name)]
public class LeadTimeApiTests : IClassFixture<ClockApp>
{
    private static readonly DateTimeOffset NineForty = new(2026, 11, 9, 8, 40, 0, TimeSpan.Zero);   // 09:40 local
    private static readonly DateTime Nine = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);           // 09:00 local
    private static readonly DateTime Ten = new(2026, 11, 9, 9, 0, 0, DateTimeKind.Utc);            // 10:00 local

    private readonly ClockApp _app;
    public LeadTimeApiTests(ClockApp app) => _app = app;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ClockApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => { a.Clock.Now = NineForty; return AdminSession.LoginAsync(a, "voorbereiding"); });

    private async Task<HttpResponseMessage> PutRules(int minDays, int lead, int hold)
    {
        var admin = await Admin();
        var rules = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        var o = rules["options"]!.AsObject();
        o["minDaysAhead"] = minDays; o["leadTimeMinutes"] = lead; o["holdMinutes"] = hold;
        var body = new JsonObject { ["options"] = o.DeepClone(), ["overrides"] = rules["overrides"]!.DeepClone() };
        return await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/rules", body, AdminSession.Address));
    }

    private async Task<int> ServiceAsync()
    {
        var r = await (await Admin()).SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/services", new
        {
            name = "Voorbereidingstijd " + Guid.NewGuid().ToString("N")[..6], subtitle = "", icon = "laptop", description = "", instructions = "",
            slotMinutes = 25, visibleFrom = (string?)null, visibleUntil = (string?)null, changeDeadlineHours = 24, reminderDays = 1, active = true,
            showWithoutAccess = false, access = (object?)null
        }, AdminSession.Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (int)(await r.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    }

    private static HttpRequestMessage As(HttpMethod method, string path, string sam, object? body = null)
    {
        var r = Limits.Request(method, path, body);
        r.Headers.Add("Cookie", "dev_sam=" + sam);
        return r;
    }

    private async Task<List<DateTime>> Slots(int id, string sam)
    {
        var r = await _app.CreateClient().SendAsync(As(HttpMethod.Get, $"/api/slots?serviceId={id}&date=2026-11-09", sam));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonArray>())!
            .Select(s => DateTime.Parse((string)s!["startUtc"]!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)).ToList();
    }

    private async Task<(HttpStatusCode Status, string? Error, string? HoldId)> Hold(int id, string sam, DateTime startUtc)
    {
        var r = await _app.CreateClient().SendAsync(As(HttpMethod.Post, "/api/hold", sam, new { serviceId = id, startUtc, replaceReservationId = (Guid?)null }));
        var body = await r.Content.ReadFromJsonAsync<JsonObject>();
        return (r.StatusCode, (string?)body?["error"], (string?)body?["holdId"]);
    }

    private async Task<string?> LastRulesAudit()
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.Where(a => a.Action == AuditKeys.RulesChanged).OrderByDescending(a => a.Id).FirstOrDefaultAsync())?.Text();
    }

    [Fact]
    public async Task Started_times_are_not_offered_and_are_refused_when_holding_and_booking()
    {
        _app.Clock.Now = NineForty;
        var id = await ServiceAsync();
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await PutRules(0, 0, 60)).StatusCode);

            var slots = await Slots(id, "VOORB1");
            Assert.NotEmpty(slots);
            Assert.All(slots, s => Assert.True(s > NineForty.UtcDateTime));
            Assert.Equal(Ten.AddMinutes(-15), slots[0]);   // 09:45: the next start on the step of 15

            var started = await Hold(id, "VOORB1", Nine);
            Assert.Equal(HttpStatusCode.BadRequest, started.Status);
            Assert.Equal("SlotTooSoon", started.Error);

            var held = await Hold(id, "VOORB1", Ten);
            Assert.Equal(HttpStatusCode.OK, held.Status);
            _app.Clock.Now = new DateTimeOffset(Ten);   // 10:00 local: the held time starts now
            var book = await _app.CreateClient().SendAsync(As(HttpMethod.Post, "/api/book", "VOORB1", new { holdId = held.HoldId }));
            Assert.Equal(HttpStatusCode.BadRequest, book.StatusCode);
            Assert.Equal("SlotTooSoon", (string?)(await book.Content.ReadFromJsonAsync<JsonObject>())!["error"]);
        }
        finally
        {
            _app.Clock.Now = NineForty;
            Assert.Equal(HttpStatusCode.OK, (await PutRules(1, 0, 10)).StatusCode);
        }
    }

    [Fact]
    public async Task The_lead_time_is_saved_with_an_audit_line_hides_times_and_is_validated()
    {
        _app.Clock.Now = NineForty;
        var id = await ServiceAsync();
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await PutRules(0, 0, 60)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await PutRules(0, 30, 60)).StatusCode);
            Assert.Equal("minimale voorbereidingstijd (min.): 0 → 30", await LastRulesAudit());

            // 10:00 local starts in 20 minutes: within the lead time.
            Assert.Equal(Ten.AddMinutes(15), (await Slots(id, "VOORB2"))[0]);   // 10:15, the first start after 10:10
            Assert.Equal("SlotTooSoon", (await Hold(id, "VOORB2", Ten)).Error);

            var refused = await PutRules(0, 241, 60);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("De minimale voorbereidingstijd moet tussen 0 en 240 minuten liggen.", await refused.Content.ReadAsStringAsync());
        }
        finally
        {
            _app.Clock.Now = NineForty;
            Assert.Equal(HttpStatusCode.OK, (await PutRules(1, 0, 10)).StatusCode);
        }
    }
}
