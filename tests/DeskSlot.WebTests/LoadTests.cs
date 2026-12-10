using System.Globalization;
using Xunit.Abstractions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// Load test: the booking logic and SQLite under the peak of an action day, through the
/// real app in memory with a temporary database file (WAL, the same connection string and migrations as in
/// production), many test users (each its own name) from one address, as behind the ZTNA firewall. It does NOT test
/// IIS, the network or the ZTNA firewall. The small variant runs in every dotnet test; the large one only on request
/// (DESKSLOT_LOAD_USERS, Category=Belasting). The assertions are about correctness; times are only reported,
/// except a generous bound against a test that hangs.
/// </summary>
[Collection(WebCollection.Name)]
public class LoadTests(ITestOutputHelper output)
{
    private const int ScarcePlaces = 10;
    private const int SmallUsers = 30;
    private const int MixedUsersLarge = 200;
    // Small variant: every endpoint p95 under 5 seconds and the whole scenario under a minute (it takes about a second
    // on the development VM; the margin covers a busy machine). Large variant: only a bound against hanging.
    private static readonly TimeSpan SmallP95 = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SmallTotal = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LargeTotal = TimeSpan.FromMinutes(15);

    /// <summary>The user-specific limits: a normal user never reaches them in these scenarios.</summary>
    private static readonly string[] PerUserLimits = ["hold-per-user", "booking-per-user", "lookup-per-user"];
    private static readonly string[] Refusals = ["SlotNotAvailable", "DayNotBookable", "HoldNotFound", "HoldExpired", "AlreadyBooked", "NoFreeDays", "NoSlots"];

    // ---------- setup ----------

    private static async Task<int> AddServiceAsync(LoadApp app, string name, int minutes = 25)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var s = new Service { Name = name, Subtitle = "", Icon = "laptop", SlotMinutes = minutes, ChangeDeadlineHours = 24, Active = true };
        db.Services.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    /// <summary>The rules for a scenario, saved as the tab Regels en capaciteit would (window 3 to 9 November 2026).</summary>
    private static async Task RulesAsync(LoadApp app, int capacity, string end, params string[] closed)
    {
        var o = SchedulingOptions.Standard();
        o.Capacity = capacity;
        o.OpeningStart = "09:00";
        o.OpeningEnd = end;
        if (string.CompareOrdinal(end, "12:30") <= 0) o.Breaks.Clear();   // a morning only: the break of 12:30 falls outside
        o.MinDaysAhead = 1;
        o.MaxWeeksAhead = 1;
        o.ClosedDates = closed.ToList();
        if (LoadSettings.Step is { } step) o.StartStepMinutes = step;
        Assert.Empty(RulesValidator.Validate(o));
        var settings = app.Services.GetRequiredService<SchedulingSettings>();
        await settings.SaveAsync(o, await settings.GetOverridesAsync(), "belastingtest");
    }

    private static async Task<List<Reservation>> BookedAsync(LoadApp app)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Reservations.AsNoTracking().Where(r => r.Status == ReservationStatus.Booked).ToListAsync();
    }

    /// <summary>Starts all users at the same moment (barrier) and waits for all of them.</summary>
    private static async Task<T[]> AllAtOnce<T>(int users, Func<int, Task<T>> flow)
    {
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, users).Select(async i => { await go.Task; return await flow(i); }).ToList();
        go.SetResult();
        return await Task.WhenAll(tasks);
    }

    /// <summary>
    /// The busiest moment of the bookings: the most appointments at once, each occupying its time plus the
    /// margin (half open), with a sweep over the start and end points.
    /// </summary>
    private static int PeakAtOnce(IEnumerable<Reservation> booked, int marginMinutes)
    {
        var events = booked.SelectMany(r => new[] { (At: r.StartUtc, Delta: 1), (At: r.EndUtc.AddMinutes(marginMinutes), Delta: -1) })
            .OrderBy(e => e.At).ThenBy(e => e.Delta);
        int now = 0, peak = 0;
        foreach (var e in events) { now += e.Delta; peak = Math.Max(peak, now); }
        return peak;
    }

    private static Dictionary<string, int> Count(IEnumerable<string> outcomes) =>
        outcomes.GroupBy(o => o).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The pages a user opens first: the same requests as app.js when the booking page loads.</summary>
    private static async Task<Reply?> OpenPage(LoadRun run, string sam)
    {
        foreach (var path in new[] { "/api/me", "/api/start-page", "/api/services", "/api/my-reservations" })
        {
            var r = await run.Get(path, sam);
            if (!r.Ok) return r;
        }
        return null;
    }

    /// <summary>The checks of every scenario: no 5xx, every refusal a known one, no per-user limit, a clean log, WAL.</summary>
    private static void AssertCorrect(LoadApp app, LoadRun run, IEnumerable<string> outcomes)
    {
        Assert.Equal(0, run.ServerErrors);
        foreach (var o in outcomes)
            Assert.True(o is "geboekt" or "alleen gelezen" or "geannuleerd" or "verzet" or Reply.Overloaded || o.StartsWith("429:", StringComparison.Ordinal)
                || (o.StartsWith("geweigerd:", StringComparison.Ordinal) && Refusals.Contains(o["geweigerd:".Length..])), "Onverwachte uitkomst: " + o);
        foreach (var limit in PerUserLimits) Assert.False(run.RefusedPerLimit.ContainsKey(limit), $"De limiet per gebruiker {limit} sloeg toe bij een normale gebruiker.");
        LoadAsserts.CleanLog(app);
        LoadAsserts.Wal(app);
    }

    private static void AssertTimes(LoadRun run, bool large)
    {
        Assert.Empty(run.RefusedPerLimit);   // no limit at all for normal users, also in the large variant
        if (large) { Assert.True(run.Elapsed < LargeTotal, $"De run duurde {run.Elapsed}, langer dan de bovengrens {LargeTotal}."); return; }
        Assert.Equal(0, run.NoAnswer);
        Assert.True(run.Elapsed < SmallTotal, $"De run duurde {run.Elapsed}.");
        Assert.True(run.WorstP95 < SmallP95.TotalMilliseconds, $"p95 van het traagste eindpunt was {run.WorstP95:0} ms.");
    }

    // ---------- scenario A: a scarce service ----------

    /// <summary>
    /// One service with 10 places on one moment (Wednesday 4 November 2026, 09:00; the other days in the window are
    /// closed), and many users doing the whole flow at once: page, availability, slots, hold, book.
    /// </summary>
    private async Task ScarceAsync(int users, bool large)
    {
        using var app = new LoadApp();
        await RulesAsync(app, ScarcePlaces, "09:30", "2026-11-03", "2026-11-05", "2026-11-06", "2026-11-09");
        var serviceId = await AddServiceAsync(app, "Belasting schaars");
        var run = new LoadRun(app.LoadClient());
        var holds = 0;
        var holdThenNoBook = 0;

        run.Start();
        var outcomes = await AllAtOnce(users, async i =>
        {
            var sam = $"SCHAARS{i:0000}";
            if (await OpenPage(run, sam) is { } page) return page.Outcome;
            var a = await run.Get($"/api/availability?serviceId={serviceId}", sam);
            if (!a.Ok) return a.Outcome;
            var days = a.Body!["days"]!.AsArray();
            if (days.Count == 0) return "geweigerd:NoFreeDays";
            var s = await run.Get($"/api/slots?serviceId={serviceId}&date={(string)days[0]!}", sam);
            if (!s.Ok) return s.Outcome;
            var slots = s.Body!.AsArray();
            if (slots.Count == 0) return "geweigerd:NoSlots";
            var h = await run.Post("/api/hold", sam, new { serviceId, startUtc = (string)slots[0]!["startUtc"]! });
            if (!h.Ok) return h.Outcome;
            Interlocked.Increment(ref holds);
            var b = await run.Post("/api/book", sam, new { holdId = (string)h.Body!["holdId"]! });
            if (!b.Ok) Interlocked.Increment(ref holdThenNoBook);
            return b.Ok ? "geboekt" : b.Outcome;
        });

        var counts = Count(outcomes);
        LoadRun.Publish(output, $"scenario-a-{users}", run.Report($"Scenario A: schaarse dienst, {users} gebruikers, {ScarcePlaces} plekken op één moment", counts));

        var booked = outcomes.Count(o => o == "geboekt");
        var inDb = (await BookedAsync(app)).Where(r => r.ServiceId == serviceId).ToList();
        Assert.True(booked <= ScarcePlaces, $"{booked} boekingen op {ScarcePlaces} plekken.");
        Assert.Equal(booked, inDb.Count);
        Assert.Equal(inDb.Count, inDb.Select(r => r.Sam).Distinct().Count());
        // Never more holds than places; every granted hold became a booking, unless the booking itself got no answer
        // or a 429 (both reported). Without 429s and time-outs all places are booked.
        Assert.True(holds <= ScarcePlaces, $"{holds} holds op {ScarcePlaces} plekken.");
        Assert.Equal(holds, booked + holdThenNoBook);
        // Since the ceiling per address is 20000 (raised after this test): no 429 at all, also
        // with 2000 users, and all places booked. Only no answer (an overloaded test machine) may leave a place open.
        Assert.Empty(run.RefusedPerLimit);
        if (run.NoAnswer == 0) Assert.Equal(ScarcePlaces, booked);
        if (!large) Assert.Equal(ScarcePlaces, booked);
        AssertCorrect(app, run, outcomes);
        AssertTimes(run, large);
    }

    [Fact]
    public Task Scenario_A_small_a_scarce_service_is_never_overbooked() => ScarceAsync(SmallUsers, large: false);

    [LoadFact, Trait("Category", LoadSettings.Category)]
    public Task Scenario_A_large_a_scarce_service_is_never_overbooked() => ScarceAsync(LoadSettings.LargeUsers!.Value, large: true);

    // ---------- scenario B: one active appointment per user per service ----------

    /// <summary>Each user sends 6 hold-and-book flows for different times of the same service at once.</summary>
    private async Task OnePerUserAsync(int users, bool large)
    {
        const int parallel = 6;   // within the limits per user (hold 30, booking 10 per minute)
        using var app = new LoadApp();
        await RulesAsync(app, 50, "16:30");
        var serviceId = await AddServiceAsync(app, "Belasting één per gebruiker");
        var run = new LoadRun(app.LoadClient());
        var slots = (await run.Get($"/api/slots?serviceId={serviceId}&date=2026-11-04", "OPZET")).Body!.AsArray().Select(s => (string)s!["startUtc"]!).ToList();
        Assert.True(slots.Count >= parallel);

        run.Start();
        var outcomes = await AllAtOnce(users * parallel, async i =>
        {
            var sam = $"EEN{i / parallel:0000}";
            var h = await run.Post("/api/hold", sam, new { serviceId, startUtc = slots[i % parallel] });
            if (!h.Ok) return h.Outcome;
            var b = await run.Post("/api/book", sam, new { holdId = (string)h.Body!["holdId"]! });
            return b.Ok ? "geboekt" : b.Outcome;
        });

        LoadRun.Publish(output, $"scenario-b-{users}", run.Report($"Scenario B: {users} gebruikers met elk {parallel} boekpogingen tegelijk voor één dienst", Count(outcomes)));

        var inDb = (await BookedAsync(app)).Where(r => r.ServiceId == serviceId).ToList();
        for (var u = 0; u < users; u++)
        {
            var mine = outcomes.Skip(u * parallel).Take(parallel).Count(o => o == "geboekt");
            Assert.True(mine <= 1, $"Gebruiker {u} heeft {mine} geslaagde boekingen.");
            Assert.Equal(mine, inDb.Count(r => r.Sam == $"EEN{u:0000}"));
            // The last hold of a user is never removed by another one, so its booking succeeds (unless no answer).
            if (!large) Assert.Equal(1, mine);
        }
        AssertCorrect(app, run, outcomes);
        AssertTimes(run, large);
    }

    [Fact]
    public Task Scenario_B_small_one_active_appointment_per_user() => OnePerUserAsync(5, large: false);

    [LoadFact, Trait("Category", LoadSettings.Category)]
    public Task Scenario_B_large_one_active_appointment_per_user() => OnePerUserAsync(50, large: true);

    // ---------- scenario C: mixed traffic ----------

    /// <summary>
    /// Booking, cancelling, rescheduling and reading at once, over 3 services and the 5 workdays of the window, with 3
    /// places shared by all services. Three expired holds fill the first moment beforehand: they must not count.
    /// </summary>
    private async Task MixedAsync(int users, bool large)
    {
        const int capacity = 3;
        using var app = new LoadApp();
        await RulesAsync(app, capacity, "16:30");
        var services = new[] { await AddServiceAsync(app, "Belasting gemengd 1"), await AddServiceAsync(app, "Belasting gemengd 2"), await AddServiceAsync(app, "Belasting gemengd 3") };
        var days = new[] { "2026-11-03", "2026-11-04", "2026-11-05", "2026-11-06", "2026-11-09" };
        var run = new LoadRun(app.LoadClient());
        var grid = new Dictionary<string, List<string>>();
        foreach (var d in days)
            grid[d] = (await run.Get($"/api/slots?serviceId={services[0]}&date={d}", "OPZET")).Body!.AsArray().Select(s => (string)s!["startUtc"]!).ToList();

        // Expired holds on the first moment, filling all places, before the run.
        var first = DateTime.Parse(grid[days[0]][0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            for (var k = 0; k < capacity; k++)
                db.Holds.Add(new Hold { Id = Guid.NewGuid(), Sam = $"VERLOPEN{k}", ServiceId = services[0], StartUtc = first, EndUtc = first.AddMinutes(25), ExpiresUtc = LoadSettings.Now.UtcDateTime.AddMinutes(-1) });
            await db.SaveChangesAsync();
        }

        run.Start();
        var final = new string?[users];   // the reservation each user still has at the end
        var outcomes = await AllAtOnce(users, async i =>
        {
            var sam = $"MIX{i:0000}";
            var serviceId = services[i % 3];
            var day = days[i / 3 % days.Length];
            var slot = grid[day][i / 15 % 4];
            var action = i % 4;   // 0 book, 1 book and cancel, 2 book and reschedule, 3 only read
            if (await OpenPage(run, sam) is { } page) return page.Outcome;
            var a = await run.Get($"/api/availability?serviceId={serviceId}", sam);
            if (!a.Ok) return a.Outcome;
            var s = await run.Get($"/api/slots?serviceId={serviceId}&date={day}", sam);
            if (!s.Ok) return s.Outcome;
            if (action == 3)
            {
                var again = await run.Get("/api/my-reservations", sam);
                return again.Ok ? "alleen gelezen" : again.Outcome;
            }
            var h = await run.Post("/api/hold", sam, new { serviceId, startUtc = slot });
            if (!h.Ok) return h.Outcome;
            var b = await run.Post("/api/book", sam, new { holdId = (string)h.Body!["holdId"]! });
            if (!b.Ok) return b.Outcome;
            var id = (string)b.Body!["id"]!;
            final[i] = id;
            if (action == 1)
            {
                var c = await run.Post($"/api/reservations/{id}/cancel", sam, new { });
                if (!c.Ok) return c.Outcome;
                final[i] = null;
                return "geannuleerd";
            }
            if (action == 2)
            {
                var h2 = await run.Post("/api/hold", sam, new { serviceId, startUtc = grid[day][4 + i / 15 % 4], replaceReservationId = id });
                if (!h2.Ok) return "geboekt";   // moving was refused: the first appointment stays
                var b2 = await run.Post("/api/book", sam, new { holdId = (string)h2.Body!["holdId"]! });
                if (!b2.Ok) return "geboekt";
                final[i] = (string)b2.Body!["id"]!;
                return "verzet";
            }
            return "geboekt";
        });

        LoadRun.Publish(output, $"scenario-c-{users}", run.Report($"Scenario C: gemengd verkeer, {users} gebruikers, 3 diensten, 5 dagen, {capacity} plekken", Count(outcomes)));

        // Consistency of the database afterwards.
        var booked = await BookedAsync(app);
        Assert.DoesNotContain(booked.GroupBy(r => (r.Sam, r.ServiceId)), g => g.Count() > 1);
        // Never more at once than places, on any moment (the busiest moment, not per start time).
        var peak = PeakAtOnce(booked, SchedulingOptions.Standard().MarginMinutes);
        Assert.True(peak <= capacity, $"{peak} afspraken tegelijk bij {capacity} plekken.");
        var expected = final.Where(f => f != null).Select(f => Guid.Parse(f!)).OrderBy(g => g).ToList();
        Assert.Equal(expected, booked.Where(r => r.Sam.StartsWith("MIX", StringComparison.Ordinal)).Select(r => r.Id).OrderBy(g => g).ToList());
        // The expired holds did not count: the first moment was booked by someone who tried it.
        var triedFirst = Enumerable.Range(0, users).Any(i => i % 4 != 3 && days[i / 3 % days.Length] == days[0] && i / 15 % 4 == 0 && outcomes[i] is "geboekt" or "geannuleerd" or "verzet");
        if (!large) Assert.True(triedFirst, "Niemand kon het eerste moment boeken: tellen de verlopen holds mee?");
        AssertCorrect(app, run, outcomes);
        AssertTimes(run, large);
    }

    [Fact]
    public Task Scenario_C_small_mixed_traffic_keeps_the_database_consistent() => MixedAsync(SmallUsers, large: false);

    [LoadFact, Trait("Category", LoadSettings.Category)]
    public Task Scenario_C_large_mixed_traffic_keeps_the_database_consistent() => MixedAsync(MixedUsersLarge, large: true);

    // ---------- scenario D: two services of different duration ----------

    /// <summary>
    /// A phone service of 20 minutes and a laptop service of 40 share 3 places on one morning (Wednesday 4 November
    /// 2026, 09:00 to 10:30; the other days in the window are closed). Half of the users books a phone, half a laptop,
    /// spread over the times offered. Never more at once than places on any moment; every granted hold became a booking.
    /// </summary>
    private async Task DurationsAsync(int users, bool large)
    {
        const int capacity = 3;
        using var app = new LoadApp();
        await RulesAsync(app, capacity, "10:30", "2026-11-03", "2026-11-05", "2026-11-06", "2026-11-09");
        var phone = await AddServiceAsync(app, "Belasting telefoon", 20);
        var laptop = await AddServiceAsync(app, "Belasting laptop", 40);
        var run = new LoadRun(app.LoadClient());
        var holds = 0;
        var holdThenNoBook = 0;

        run.Start();
        var outcomes = await AllAtOnce(users, async i =>
        {
            var sam = $"DUUR{i:0000}";
            var serviceId = i % 2 == 0 ? phone : laptop;
            if (await OpenPage(run, sam) is { } page) return page.Outcome;
            var a = await run.Get($"/api/availability?serviceId={serviceId}", sam);
            if (!a.Ok) return a.Outcome;
            var days = a.Body!["days"]!.AsArray();
            if (days.Count == 0) return "geweigerd:NoFreeDays";
            var s = await run.Get($"/api/slots?serviceId={serviceId}&date={(string)days[0]!}", sam);
            if (!s.Ok) return s.Outcome;
            var slots = s.Body!.AsArray();
            if (slots.Count == 0) return "geweigerd:NoSlots";
            var h = await run.Post("/api/hold", sam, new { serviceId, startUtc = (string)slots[i / 2 % slots.Count]!["startUtc"]! });
            if (!h.Ok) return h.Outcome;
            Interlocked.Increment(ref holds);
            var b = await run.Post("/api/book", sam, new { holdId = (string)h.Body!["holdId"]! });
            if (!b.Ok) Interlocked.Increment(ref holdThenNoBook);
            return b.Ok ? "geboekt" : b.Outcome;
        });

        var counts = Count(outcomes);
        LoadRun.Publish(output, $"scenario-d-{users}", run.Report($"Scenario D: twee diensten van 20 en 40 minuten, {users} gebruikers, {capacity} plekken", counts));

        var booked = await BookedAsync(app);
        var peak = PeakAtOnce(booked, SchedulingOptions.Standard().MarginMinutes);
        Assert.True(peak <= capacity, $"{peak} afspraken tegelijk bij {capacity} plekken.");
        Assert.Equal(outcomes.Count(o => o == "geboekt"), booked.Count);
        Assert.Equal(booked.Count, booked.Select(r => r.Sam).Distinct().Count());
        Assert.Equal(holds, booked.Count + holdThenNoBook);
        if (!large)
        {
            Assert.Equal(0, holdThenNoBook);
            // Both durations were booked, and the morning is full at its busiest moment.
            Assert.Contains(booked, r => r.ServiceId == phone);
            Assert.Contains(booked, r => r.ServiceId == laptop);
            Assert.Equal(capacity, peak);
        }
        AssertCorrect(app, run, outcomes);
        AssertTimes(run, large);
    }

    [Fact]
    public Task Scenario_D_small_two_durations_never_more_at_once_than_places() => DurationsAsync(SmallUsers, large: false);

    [LoadFact, Trait("Category", LoadSettings.Category)]
    public Task Scenario_D_large_two_durations_never_more_at_once_than_places() => DurationsAsync(LoadSettings.LargeUsers!.Value, large: true);
}
