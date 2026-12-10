using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// In Edge: one user, two tabs, the same service and time. The second tab replaces the hold of
/// the first (one hold per user, as BookingService.CreateHoldAsync; the web test TwoTabsTests checks that on the real
/// server), so "Ja, boeken" in the first tab gets HoldNotFound. The screen then shows the text of ERR.HoldNotFound and
/// goes back to the calendar; the second tab books. Simulated server, real wwwroot files.
/// Screenshot: bin\...\screenshots\twee-tabbladen.png.
/// </summary>
public class TwoTabsTests : UiTest
{
    private const string Text = "Deze tijd wordt niet meer voor je vastgehouden: je hebt te lang gewacht, of je hebt in een ander tabblad een tijd gekozen. Kies opnieuw.";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    [Fact]
    public async Task The_first_tab_says_the_time_is_no_longer_held()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        string? currentHold = null;
        var booked = false;
        var gate = new object();
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1000, Height = 900 } });
        var errors = new List<string>();
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                int status = 200;
                string body;
                lock (gate)
                {
                    switch (path)
                    {
                        case "/api/me": body = """{"name":"Testgebruiker","sam":"USER1","source":"dev"}"""; break;
                        case "/api/start-page": body = """{"title":"Afspraak maken","subtitle":"","body":""}"""; break;
                        case "/api/services": body = Ui.TileList("""[{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","instructions":"","noAccess":null}]"""); break;
                        case "/api/my-reservations":
                            body = booked ? """[{"id":"0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0","serviceId":1,"serviceName":"Laptop vervangen","subtitle":"","date":"2026-11-10","time":"09:00","canChange":true,"canReschedule":true,"changeDeadlineHours":24}]""" : "[]";
                            break;
                        case "/api/availability": body = """{"year":2026,"month":11,"days":["2026-11-10"],"from":"2026-11-03","to":"2027-01-04","noFreeDays":false}"""; break;
                        case "/api/slots": body = """[{"startUtc":"2026-11-10T08:00:00Z","label":"09:00 – 09:25"}]"""; break;
                        case "/api/hold":
                            currentHold = Guid.NewGuid().ToString();           // one hold per user: the newest wins
                            body = $$"""{"holdId":"{{currentHold}}","expiresUtc":"2026-11-02T10:10:00Z"}""";
                            break;
                        case "/api/book":
                            var holdId = System.Text.Json.Nodes.JsonNode.Parse(route.Request.PostData!)!["holdId"]!.GetValue<string>();
                            if (holdId == currentHold) { booked = true; currentHold = null; body = """{"id":"0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0","invitation":false}"""; }
                            else { status = 400; body = """{"error":"HoldNotFound"}"""; }
                            break;
                        default: body = "{}"; break;
                    }
                }
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = path == "/" ? Path.Combine(root, "index.html") : Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });

        async Task<IPage> ToSummary()
        {
            var page = await context.NewPageAsync();
            await page.Clock.SetFixedTimeAsync(new DateTime(2026, 11, 2, 10, 0, 0));
            page.PageError += (_, e) => { lock (errors) errors.Add(e); };
            await page.GotoAsync("http://deskslot.test/");
            await page.ClickAsync("button.tile:has-text('Laptop vervangen')");
            await page.ClickAsync("button.d.on:text-is('10')");
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("button.slot"), r => r.Url.EndsWith("/api/hold"));
            await page.WaitForSelectorAsync("button[data-a=yes]");
            return page;
        }

        var tab1 = await ToSummary();
        var tab2 = await ToSummary();   // the same time in a second tab: replaces the hold of the first

        await tab1.RunAndWaitForResponseAsync(() => tab1.ClickAsync("button[data-a=yes]"), r => r.Url.EndsWith("/api/book"));
        await tab1.WaitForSelectorAsync(".msg");
        Assert.Equal(Text, await tab1.InnerTextAsync(".msg"));
        await tab1.WaitForSelectorAsync(".cal");                        // back to the calendar to choose again
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots"));
        await tab1.ScreenshotAsync(new() { Path = Path.Combine(AppContext.BaseDirectory, "screenshots", "twee-tabbladen.png"), FullPage = true });

        await tab2.RunAndWaitForResponseAsync(() => tab2.ClickAsync("button[data-a=yes]"), r => r.Url.EndsWith("/api/book"));
        Assert.True(booked);
        Assert.Empty(errors);
    }
}
