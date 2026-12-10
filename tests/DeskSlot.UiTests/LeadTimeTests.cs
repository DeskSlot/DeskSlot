using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The lead time on the booking page: on the day itself (Minimaal dagen vooruit 0) the list shows only
/// the times the server still offers, without the started ones, and a time that started in the meantime (SlotTooSoon
/// when holding) gives the message and goes back to the calendar. Edge with the browser clock on Monday 9 November
/// 2026 09:40, the real wwwroot files and a simulated server that applies the rule of the real one (the filtering
/// itself is tested in LeadTimeTests and LeadTimeApiTests).
/// </summary>
public class LeadTimeTests : UiTest
{
    private const string Tiles = """[{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","instructions":"","noAccess":null}]""";
    private static readonly string[] AllTimes = ["09:00", "09:30", "10:00", "10:30", "11:00"];

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    // 09:40 local: 09:00 and 09:30 have started. The simulated server leaves them out, like the real one.
    private static string Slots()
    {
        var offered = AllTimes.Where(t => string.CompareOrdinal(t, "09:40") > 0)
            .Select(t => (Start: TimeOnly.Parse(t), Text: t))
            .Select(x => $"{{\"startUtc\":\"2026-11-09T{x.Start.AddHours(-1):HH:mm}:00Z\",\"label\":\"{x.Text} – {x.Start.AddMinutes(25):HH:mm}\"}}");
        return "[" + string.Join(",", offered) + "]";
    }

    [Fact]
    public async Task Started_times_are_not_listed_and_SlotTooSoon_goes_back_to_the_calendar()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        List<string> errors = new();
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1000, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 11, 9, 9, 40, 0));
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                var (status, body) = path switch
                {
                    "/api/me" => (200, """{"name":"Testgebruiker","sam":"USER1","source":"dev"}"""),
                    "/api/start-page" => (200, """{"title":"Afspraak maken","subtitle":"","body":""}"""),
                    "/api/services" => (200, Ui.TileList(Tiles)),
                    "/api/my-reservations" => (200, "[]"),
                    "/api/availability" => (200, """{"year":2026,"month":11,"days":["2026-11-09","2026-11-10"],"from":"2026-11-09","to":"2027-01-10","noFreeDays":false}"""),
                    "/api/slots" => (200, Slots()),
                    "/api/hold" => (400, """{"error":"SlotTooSoon"}"""),   // the time started while the user was looking
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = path == "/" ? Path.Combine(root, "index.html") : Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });

        await page.GotoAsync("http://deskslot.test/");
        await page.ClickAsync("button.tile:has-text('Laptop vervangen')");
        await page.ClickAsync("button.d.on:text-is('9')");
        await page.WaitForSelectorAsync("button.slot");
        var labels = await page.Locator("button.slot").AllTextContentsAsync();
        Assert.Equal(["10:00 – 10:25", "10:30 – 10:55", "11:00 – 11:25"], labels);
        Assert.DoesNotContain(labels, l => l.StartsWith("09:"));
        Assert.StartsWith("10:00", labels[0]);

        await page.ClickAsync("button.slot >> nth=0");
        await page.WaitForSelectorAsync(".cal");
        Assert.Contains("Deze tijd is al begonnen of begint te snel om nog te boeken. Kies een andere tijd.", await page.ContentAsync());
        Assert.Empty(errors);
    }
}
