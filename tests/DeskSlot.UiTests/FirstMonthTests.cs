using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The calendar opens on the month the server picks: the first request has no year and month, the
/// month buttons ask for an explicit month, "‹" never goes before the current month, and without free days the
/// sentence is shown. Edge with the browser clock fixed on Saturday 31 October 2026, the real wwwroot files and
/// simulated answers of the server (no running app). Screenshot: bin\...\screenshots\kalender-zaterdag.png.
/// </summary>
public class FirstMonthTests : UiTest
{
    private const string Tiles = """
        [{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","instructions":"","noAccess":null},
         {"id":2,"name":"Monitor vervangen","subtitle":"","icon":"monitor","instructions":"","noAccess":null}]
        """;
    private const string Mine = """
        [{"id":"0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0","serviceId":3,"serviceName":"Telefoon vervangen","subtitle":"","date":"2026-11-03","time":"10:00","canChange":true,"canReschedule":true,"changeDeadlineHours":24}]
        """;
    private const string Window = "\"from\":\"2026-11-01\",\"to\":\"2027-01-02\"";

    // November and December 2026 have free workdays; October (Saturday 31 October is "today") has none.
    private static string Days(int month) => month switch
    {
        11 => "[\"2026-11-02\",\"2026-11-03\",\"2026-11-04\",\"2026-11-05\",\"2026-11-06\",\"2026-11-09\"]",
        12 => "[\"2026-12-01\",\"2026-12-02\"]",
        _ => "[]"
    };

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static string Shots()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(List<string> asked, List<string> errors)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1000, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 10, 31, 10, 0, 0));
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        page.Console += (_, m) => { if (m.Type == "error") lock (errors) errors.Add(m.Text); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var uri = new Uri(route.Request.Url);
            var path = uri.AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var body = path switch
                {
                    "/api/me" => """{"name":"Testgebruiker","sam":"USER1","source":"dev"}""",
                    "/api/start-page" => """{"title":"Afspraak maken","subtitle":"","body":""}""",
                    "/api/services" => Ui.TileList(Tiles),
                    "/api/my-reservations" => Mine,
                    "/api/availability" => Availability(q, asked),
                    _ => "{}"
                };
                await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = body });
                return;
            }
            var f = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (path == "/") f = Path.Combine(root, "index.html");
            if (await Ui.TryFaviconAsync(route, root)) return;
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/");
        await page.WaitForSelectorAsync("text=Laptop vervangen");
        return (pw, browser, page);
    }

    // The server side, simulated: without year and month it picks the month (service 2 has no free day at all).
    private static string Availability(System.Collections.Specialized.NameValueCollection q, List<string> asked)
    {
        lock (asked) asked.Add(string.Join("&", q.AllKeys.Select(k => k + "=" + q[k])));
        var service = q["serviceId"];
        if (q["year"] is null)
            return service == "2"
                ? "{\"year\":2026,\"month\":10,\"days\":[]," + Window + ",\"noFreeDays\":true}"
                : "{\"year\":2026,\"month\":11,\"days\":" + Days(11) + "," + Window + ",\"noFreeDays\":false}";
        var month = int.Parse(q["month"]!);
        return "{\"year\":" + q["year"] + ",\"month\":" + month + ",\"days\":" + (service == "2" ? "[]" : Days(month)) + "," + Window + ",\"noFreeDays\":null}";
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static async Task<string> Month(IPage page) => (await page.TextContentAsync(".nav strong"))!;
    private static Task WaitMonth(IPage page, string month) =>
        page.WaitForFunctionAsync("m => document.querySelector('.nav strong')?.textContent === m", month);
    private static Task<bool> Disabled(IPage page, string label) => page.Locator($"button[aria-label='{label}']").IsDisabledAsync();

    [Fact]
    public async Task On_a_saturday_the_calendar_opens_on_the_next_month_and_back_stops_at_the_window()
    {
        if (!OperatingSystem.IsWindows()) return;
        List<string> asked = new(), errors = new();
        var p = await OpenAsync(asked, errors);
        try
        {
            await p.Page.ClickAsync("button.tile:has-text('Laptop vervangen')");
            await p.Page.WaitForSelectorAsync(".cal");
            Assert.Equal("november 2026", await Month(p.Page));
            Assert.Equal("serviceId=1", asked[0]);
            Assert.Equal(1, await p.Page.Locator("button.d.on:text-is('2')").CountAsync());
            Assert.Equal(0, await p.Page.Locator(".warn").CountAsync());
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "kalender-zaterdag.png"), FullPage = true });

            // "‹" cannot go back: October has no day in the window and lies before it.
            Assert.True(await Disabled(p.Page, "Vorige maand"));
            await p.Page.ClickAsync("button[aria-label='Volgende maand']");
            await WaitMonth(p.Page, "december 2026");
            Assert.Equal("serviceId=1&year=2026&month=12", asked[^1]);
            await p.Page.ClickAsync("button[aria-label='Vorige maand']");
            await WaitMonth(p.Page, "november 2026");
            Assert.True(await Disabled(p.Page, "Vorige maand"));
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Without_free_days_the_sentence_and_the_current_month_are_shown()
    {
        if (!OperatingSystem.IsWindows()) return;
        List<string> asked = new(), errors = new();
        var p = await OpenAsync(asked, errors);
        try
        {
            await p.Page.ClickAsync("button.tile:has-text('Monitor vervangen')");
            await p.Page.WaitForSelectorAsync(".cal");
            Assert.Equal("oktober 2026", await Month(p.Page));
            Assert.Equal("Er zijn nu geen vrije momenten voor deze dienst.", (await p.Page.InnerTextAsync(".warn")).Trim());
            Assert.Equal(0, await p.Page.Locator("button.d.on").CountAsync());
            Assert.True(await Disabled(p.Page, "Vorige maand"));
            // The navigation works as before, and "‹" goes back to the current month, not further.
            await p.Page.ClickAsync("button[aria-label='Volgende maand']");
            await WaitMonth(p.Page, "november 2026");
            Assert.Equal("serviceId=2&year=2026&month=11", asked[^1]);
            Assert.False(await Disabled(p.Page, "Vorige maand"));
            await p.Page.ClickAsync("button[aria-label='Volgende maand']");
            await WaitMonth(p.Page, "december 2026");
            await p.Page.ClickAsync("button[aria-label='Vorige maand']");
            await WaitMonth(p.Page, "november 2026");
            await p.Page.ClickAsync("button[aria-label='Vorige maand']");
            await WaitMonth(p.Page, "oktober 2026");
            Assert.Equal("serviceId=2&year=2026&month=10", asked[^1]);
            Assert.True(await Disabled(p.Page, "Vorige maand"));
            Assert.Contains("Er zijn nu geen vrije momenten", await p.Page.InnerTextAsync("#app"));
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Rescheduling_opens_on_the_month_the_server_picks_for_that_appointment()
    {
        if (!OperatingSystem.IsWindows()) return;
        List<string> asked = new(), errors = new();
        var p = await OpenAsync(asked, errors);
        try
        {
            // The tile of the appointment's service is not in the list, so it shows only under "Je afspraken".
            await p.Page.EvaluateAsync("() => { st.services.push({ id: 3, name: 'Telefoon vervangen', subtitle: '', icon: 'phone', instructions: '', noAccess: null }); }");
            await p.Page.ClickAsync("button[data-a=change]");
            await p.Page.WaitForSelectorAsync(".cal");
            Assert.Equal("november 2026", await Month(p.Page));
            Assert.Equal("serviceId=3&replace=0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0", asked[0]);
            Assert.Contains("Je verplaatst je bestaande afspraak.", await p.Page.InnerTextAsync("#app"));
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }
}
