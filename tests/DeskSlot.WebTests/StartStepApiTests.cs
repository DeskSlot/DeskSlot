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
/// The step for start times through the API, with a fixed clock on Monday 9 November 2026 (winter time, UTC+1) and test
/// rules (open 09:00 to 16:30, a break from 12:00 to 13:00, margin 5) on Tuesday 10 November: a laptop of 40 minutes gets
/// 13:00 after the break, holding and booking 13:00 succeed, a start off the step is refused, a step of 25 gives 400,
/// and a change of the step gives an audit line with only that field.
/// </summary>
[Collection(WebCollection.Name)]
public class StartStepApiTests : IClassFixture<ClockApp>
{
    private static readonly DateTimeOffset NineForty = new(2026, 11, 9, 8, 40, 0, TimeSpan.Zero);   // Monday 09:40 local
    private static DateTime Tuesday(int h, int m) => new DateTime(2026, 11, 10, h, m, 0, DateTimeKind.Utc).AddHours(-1);

    private readonly ClockApp _app;
    public StartStepApiTests(ClockApp app) => _app = app;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ClockApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => { a.Clock.Now = NineForty; return AdminSession.LoginAsync(a, "beginstap"); });

    private async Task<HttpResponseMessage> PutRules(int step, string breakFrom = "12:00")
    {
        var admin = await Admin();
        var rules = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        var o = rules["options"]!.AsObject();
        o["startStepMinutes"] = step;
        o["openingStart"] = "09:00"; o["openingEnd"] = "16:30"; o["marginMinutes"] = 5;
        o["breaks"] = new JsonArray(new JsonObject { ["from"] = breakFrom, ["to"] = "13:00" });
        var body = new JsonObject { ["options"] = o.DeepClone(), ["overrides"] = rules["overrides"]!.DeepClone() };
        return await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/rules", body, AdminSession.Address));
    }

    private async Task<int> ServiceAsync(int minutes)
    {
        var r = await (await Admin()).SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/services", new
        {
            name = "Beginstap " + Guid.NewGuid().ToString("N")[..6], subtitle = "", icon = "laptop", description = "", instructions = "",
            slotMinutes = minutes, visibleFrom = (string?)null, visibleUntil = (string?)null, changeDeadlineHours = 24, reminderDays = 1, active = true,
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
        var r = await _app.CreateClient().SendAsync(As(HttpMethod.Get, $"/api/slots?serviceId={id}&date=2026-11-10", sam));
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
    public async Task A_laptop_of_40_minutes_starts_at_13_00_after_the_break_and_can_book_it()
    {
        _app.Clock.Now = NineForty;
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await PutRules(15)).StatusCode);
            var id = await ServiceAsync(40);
            var slots = await Slots(id, "STAP1");
            Assert.Contains(Tuesday(11, 15), slots);
            Assert.DoesNotContain(Tuesday(11, 30), slots);
            Assert.Contains(Tuesday(13, 0), slots);
            Assert.Equal(Tuesday(9, 0), slots[0]);
            Assert.Equal(Tuesday(15, 45), slots[^1]);

            var held = await Hold(id, "STAP1", Tuesday(13, 0));
            Assert.Equal(HttpStatusCode.OK, held.Status);
            var book = await _app.CreateClient().SendAsync(As(HttpMethod.Post, "/api/book", "STAP1", new { holdId = held.HoldId }));
            Assert.Equal(HttpStatusCode.OK, book.StatusCode);

            // A start off the step (09:25, the old grid of 25 + 5) is refused.
            var off = await Hold(id, "STAP2", Tuesday(9, 25));
            Assert.Equal(HttpStatusCode.BadRequest, off.Status);
            Assert.Equal("SlotNotAvailable", off.Error);
        }
        finally
        {
            Assert.Equal(HttpStatusCode.OK, (await PutRules(15, "12:30")).StatusCode);
        }
    }

    [Fact]
    public async Task The_step_is_saved_with_an_audit_line_and_validated()
    {
        _app.Clock.Now = NineForty;
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await PutRules(15)).StatusCode);
            var rules = (await (await (await Admin()).SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Equal(15, (int)rules["options"]!["startStepMinutes"]!);

            Assert.Equal(HttpStatusCode.OK, (await PutRules(30)).StatusCode);
            Assert.Equal("stap voor begintijden (min.): 15 → 30", await LastRulesAudit());
            var id = await ServiceAsync(25);
            Assert.All(await Slots(id, "STAP3"), s => Assert.Equal(0, s.Minute % 30));

            var refused = await PutRules(25);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("De stap voor begintijden moet 5, 10, 15, 20 of 30 minuten zijn.", await refused.Content.ReadAsStringAsync());
        }
        finally
        {
            Assert.Equal(HttpStatusCode.OK, (await PutRules(15, "12:30")).StatusCode);
        }
    }
}
