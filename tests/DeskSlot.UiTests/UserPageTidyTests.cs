using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The branch gebruikerspagina-netter in Edge, with the real wwwroot files and a
/// simulated server (no running app): the list of times as a grid under Ochtend and Middag, the banner as wide as the
/// header, the countdown of the hold on the summary (with a test clock, the server two minutes ahead of the browser)
/// and the sentence at "Ook afmelden bij de aanbieder" on the tab SSO. Screenshots in bin\...\screenshots\.
/// </summary>
public class UserPageTidyTests : UiTest
{
    private const string Tiles = """[{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","instructions":"","noAccess":null}]""";
    private const string Availability = """{"year":2026,"month":11,"days":["2026-11-10","2026-11-11"],"from":"2026-11-10","to":"2027-01-10","noFreeDays":false}""";
    // The browser clock: Monday 9 November 2026 10:00 (local). The server is two minutes ahead.
    private static readonly DateTime BrowserNow = new(2026, 11, 9, 10, 0, 0);
    private static readonly TimeSpan ServerAhead = TimeSpan.FromMinutes(2);
    private const int HoldMinutes = 10;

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

    /// <summary>Times as the server labels them (HH:mm – HH:mm); the start of a morning time is before 12:00.</summary>
    private static string Slots(params string[] starts) =>
        "[" + string.Join(",", starts.Select(t => TimeOnly.Parse(t)).Select(s =>
            $"{{\"startUtc\":\"2026-11-10T{s.AddHours(-1):HH:mm}:00Z\",\"label\":\"{s:HH:mm} – {s.AddMinutes(25):HH:mm}\"}}")) + "]";

    private sealed class FakeServer
    {
        public string Slots { get; set; } = UserPageTidyTests.Slots("09:00", "09:30", "10:00", "10:30", "11:00", "11:30", "13:00", "13:30", "14:00");
        public string? Announcement { get; set; }
        public int Books { get; set; }
        public List<string> Errors { get; } = new();
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(FakeServer server, int width, string path = "/")
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = width, Height = 900 } });
        var page = await context.NewPageAsync();
        // A paused clock: only RunForAsync moves it, so the seconds in the assertions do not drift on a busy machine.
        // Installed a minute earlier: pausing at a moment that is already past gives "Cannot fast-forward to the past".
        await page.Clock.InstallAsync(new() { TimeDate = BrowserNow.AddMinutes(-1) });
        await page.Clock.PauseAtAsync(BrowserNow);
        page.PageError += (_, e) => { lock (server.Errors) server.Errors.Add(e); };
        page.Console += (_, m) => { if (m.Type == "error") lock (server.Errors) server.Errors.Add(m.Text); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var p = new Uri(route.Request.Url).AbsolutePath;
            if (p.StartsWith("/api/"))
            {
                if (p == "/api/announcement")
                {
                    if (server.Announcement is null) await route.FulfillAsync(new() { Status = 204 });
                    else await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = server.Announcement });
                    return;
                }
                if (p == "/api/book") server.Books++;
                var (status, body) = p switch
                {
                    "/api/me" => (200, """{"name":"Testgebruiker","sam":"USER1","source":"dev"}"""),
                    "/api/start-page" => (200, """{"title":"Afspraak maken","subtitle":"","body":""}"""),
                    "/api/services" => (200, Ui.TileList(Tiles)),
                    "/api/my-reservations" => (200, "[]"),
                    "/api/availability" => (200, Availability),
                    "/api/slots" => (200, server.Slots),
                    "/api/hold" => (200, HoldAnswer()),
                    "/api/book" => (200, """{"id":"0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0","invitation":false}"""),
                    "/api/auth/me" => (401, "{}"),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = p == "/" ? Path.Combine(root, "index.html") : Path.Combine(root, p.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (await Ui.TryFaviconAsync(route, root)) return;
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test" + path);
        return (pw, browser, page);
    }

    // The clock of the server runs two minutes ahead of the browser; the hold lasts HoldMinutes from the server's now.
    // The browser clock is a test clock that does not run by itself, so the server's "now" is the fixed start.
    private static string HoldAnswer()
    {
        var serverNow = BrowserNow.Add(ServerAhead);
        return $$"""{"holdId":"a1b2c3d4-0000-4000-8000-000000000001","expiresUtc":"{{serverNow.AddMinutes(HoldMinutes):yyyy-MM-ddTHH:mm:ss}}Z","nowUtc":"{{serverNow:yyyy-MM-ddTHH:mm:ss}}Z"}""";
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static async Task ToSlotsAsync(IPage page)
    {
        await page.WaitForSelectorAsync("text=Laptop vervangen");
        await page.ClickAsync("button.tile:has-text('Laptop vervangen')");
        await page.ClickAsync("button.d.on:text-is('10')");
        await page.WaitForSelectorAsync("button.slot");
    }

    private static async Task ToSummaryAsync(IPage page)
    {
        await ToSlotsAsync(page);
        await page.RunAndWaitForResponseAsync(() => page.ClickAsync("button.slot >> nth=0"), r => r.Url.EndsWith("/api/hold"));
        await page.WaitForSelectorAsync("button[data-a=yes]");
    }

    private static async Task<List<(double X, double Width)>> Boxes(IPage page, string selector)
    {
        var list = new List<(double, double)>();
        foreach (var b in await page.Locator(selector).AllAsync())
        {
            var box = (await b.BoundingBoxAsync())!;
            list.Add((Math.Round(box.X), Math.Round(box.Width)));
        }
        return list;
    }

    [Theory]
    [InlineData(375, 2, "telefoon")]
    [InlineData(1000, 4, "pc")]
    public async Task TL_the_times_are_equal_buttons_in_a_grid_under_Ochtend_and_Middag(int width, int perRow, string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        var server = new FakeServer();
        var p = await OpenAsync(server, width);
        try
        {
            await ToSlotsAsync(p.Page);
            // Real headings, in order, each with only its own times under it; the order of the buttons stays early to late.
            Assert.Equal(["Ochtend", "Middag"], await p.Page.Locator("h2.slot-group").AllTextContentsAsync());
            Assert.Equal(1, await p.Page.Locator("h1").CountAsync());
            var labels = await p.Page.Locator("button.slot").AllTextContentsAsync();
            Assert.Equal(["09:00 – 09:25", "09:30 – 09:55", "10:00 – 10:25", "10:30 – 10:55", "11:00 – 11:25", "11:30 – 11:55", "13:00 – 13:25", "13:30 – 13:55", "14:00 – 14:25"], labels);
            Assert.Equal(6, await p.Page.Locator("h2.slot-group:text-is('Ochtend') + .slots button.slot").CountAsync());
            Assert.Equal(3, await p.Page.Locator("h2.slot-group:text-is('Middag') + .slots button.slot").CountAsync());

            // Equal widths, perRow per row, columns straight under each other, no text outside the button.
            var boxes = await Boxes(p.Page, "button.slot");
            Assert.Single(boxes.Select(b => b.Width).Distinct());
            var columns = boxes.Select(b => b.X).Distinct().OrderBy(x => x).ToList();
            Assert.Equal(perRow, columns.Count);
            Assert.Equal(columns.Take(perRow), boxes.Take(perRow).Select(b => b.X));
            var overflow = await p.Page.EvaluateAsync<int>("() => [...document.querySelectorAll('button.slot')].filter(b => b.scrollWidth > b.clientWidth).length");
            Assert.Equal(0, overflow);
            Assert.False(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));

            // Tab order: the first morning time, the last morning time, then the first afternoon time.
            await p.Page.FocusAsync("button.slot >> nth=0");
            for (var i = 0; i < 6; i++) await p.Page.Keyboard.PressAsync("Tab");
            Assert.Equal("13:00 – 13:25", await p.Page.EvaluateAsync<string>("() => document.activeElement.textContent"));

            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"tijden-{name}.png"), FullPage = true });
            Assert.Empty(server.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Quarters_of_the_shared_step_are_shown_under_Ochtend_and_Middag()
    {
        // The times of the step of 15 that the server gives, the morning up to 11:30, 13:00 after the break.
        if (!OperatingSystem.IsWindows()) return;
        var morning = Enumerable.Range(0, 11).Select(i => new TimeOnly(9, 0).AddMinutes(15 * i).ToString("HH:mm")).ToArray();   // 09:00 to 11:30
        var afternoon = Enumerable.Range(0, 13).Select(i => new TimeOnly(13, 0).AddMinutes(15 * i).ToString("HH:mm")).ToArray(); // 13:00 to 16:00
        var server = new FakeServer { Slots = Slots([.. morning, .. afternoon]) };
        var p = await OpenAsync(server, 1000);
        try
        {
            await ToSlotsAsync(p.Page);
            Assert.Equal(["Ochtend", "Middag"], await p.Page.Locator("h2.slot-group").AllTextContentsAsync());
            var am = await p.Page.Locator("h2.slot-group:text-is('Ochtend') + .slots button.slot").AllTextContentsAsync();
            var pm = await p.Page.Locator("h2.slot-group:text-is('Middag') + .slots button.slot").AllTextContentsAsync();
            Assert.Equal(11, am.Count);
            Assert.Equal(["09:00 – 09:25", "09:15 – 09:40", "09:30 – 09:55"], am.Take(3));
            Assert.Equal("11:30 – 11:55", am[^1]);
            Assert.Equal(13, pm.Count);
            Assert.Equal("13:00 – 13:25", pm[0]);
            Assert.Equal("16:00 – 16:25", pm[^1]);
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "tijden-kwartieren.png"), FullPage = true });
            Assert.Empty(server.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task TL_a_heading_only_appears_when_it_has_times()
    {
        if (!OperatingSystem.IsWindows()) return;
        var server = new FakeServer { Slots = Slots("13:00", "13:30") };
        var p = await OpenAsync(server, 1000);
        try
        {
            await ToSlotsAsync(p.Page);
            Assert.Equal(["Middag"], await p.Page.Locator("h2.slot-group").AllTextContentsAsync());
            Assert.Equal(2, await p.Page.Locator("button.slot").CountAsync());
            Assert.Empty(server.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task MB_the_banner_text_is_as_wide_as_the_header_content_and_left_aligned()
    {
        if (!OperatingSystem.IsWindows()) return;
        var server = new FakeServer { Announcement = """{"level":"Warning","text":"Woensdag 12 november is de balie gesloten wegens een storing. Afspraken van die dag worden door de Servicedesk verzet; je hoeft zelf niets te doen."}""" };
        var p = await OpenAsync(server, 1400);
        try
        {
            await p.Page.WaitForSelectorAsync("#notice:not([hidden])");
            await p.Page.WaitForSelectorAsync("text=Laptop vervangen");
            var inner = (await p.Page.Locator(".notice-inner").BoundingBoxAsync())!;
            var mark = (await p.Page.Locator("header .mark").BoundingBoxAsync())!;
            var who = (await p.Page.Locator("header #who").BoundingBoxAsync())!;
            // Starts where the header content starts and runs to where it ends: the full width, not 760 pixels in the middle.
            Assert.Equal(Math.Round(mark.X), Math.Round(inner.X));
            Assert.Equal(Math.Round(who.X + who.Width), Math.Round(inner.X + inner.Width));
            Assert.True(inner.Width > 1200);
            // One line on a wide screen; the text starts at the left.
            var text = (await p.Page.Locator(".notice-level").BoundingBoxAsync())!;
            Assert.Equal(Math.Round(inner.X), Math.Round(text.X));
            Assert.True((await p.Page.Locator("#notice").BoundingBoxAsync())!.Height < 60);
            Assert.Equal("alert", await p.Page.GetAttributeAsync("#notice", "role"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "mededeling-breed.png") });
            Assert.Empty(server.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task HT_the_summary_counts_down_on_the_clock_of_the_server_and_blocks_booking_when_the_time_is_up()
    {
        if (!OperatingSystem.IsWindows()) return;
        var server = new FakeServer();
        var p = await OpenAsync(server, 1000);
        try
        {
            await ToSummaryAsync(p.Page);
            // The browser is two minutes behind the server; the countdown still starts at the full hold time.
            Assert.Equal("Deze tijd wordt nog 10 minuten voor je vastgehouden.", await p.Page.InnerTextAsync(".hold-left"));
            Assert.Equal("off", await p.Page.GetAttributeAsync(".hold-left", "aria-live"));
            Assert.Equal("", await p.Page.InnerTextAsync("#hold-note"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "samenvatting-aftellen.png"), FullPage = true });

            await p.Page.Clock.RunForAsync(17 * 1000);
            Assert.Equal("Deze tijd wordt nog 9 minuten en 43 seconden voor je vastgehouden.", await p.Page.InnerTextAsync(".hold-left"));
            Assert.Equal("", await p.Page.InnerTextAsync("#hold-note"));

            // At one minute left the note is filled once (role=status), the countdown itself stays silent.
            await p.Page.Clock.RunForAsync((9 * 60 - 17) * 1000);
            Assert.Equal("Deze tijd wordt nog 1 minuut voor je vastgehouden.", await p.Page.InnerTextAsync(".hold-left"));
            Assert.Equal("Nog 1 minuut om te boeken.", await p.Page.InnerTextAsync("#hold-note"));
            Assert.Equal("status", await p.Page.GetAttributeAsync("#hold-note", "role"));
            await p.Page.Clock.RunForAsync(30 * 1000);
            Assert.Equal("Deze tijd wordt nog 30 seconden voor je vastgehouden.", await p.Page.InnerTextAsync(".hold-left"));
            Assert.False(await p.Page.Locator("button[data-a=yes]").IsDisabledAsync());

            // Time up: the message of HoldExpired, "Ja, boeken" disabled, a button to choose a time again; no booking.
            await p.Page.Clock.RunForAsync(31 * 1000);
            await p.Page.WaitForSelectorAsync(".msg");
            Assert.Equal("Je tijd is verlopen. Kies opnieuw.", await p.Page.InnerTextAsync(".msg"));
            Assert.Equal(0, await p.Page.Locator(".hold-left").CountAsync());
            Assert.True(await p.Page.Locator("button[data-a=yes]").IsDisabledAsync());
            Assert.Equal("Opnieuw een tijd kiezen", await p.Page.InnerTextAsync("button.btn[data-a=slots]"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "samenvatting-verlopen.png"), FullPage = true });
            await p.Page.ClickAsync("button[data-a=yes]", new() { Force = true });
            await p.Page.Clock.RunForAsync(1000);
            Assert.Equal(0, server.Books);

            // Choosing again: back to the list of times, and a new hold counts down from the start.
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button.btn[data-a=slots]"), r => r.Url.Contains("/api/slots?"));
            await p.Page.WaitForSelectorAsync("button.slot");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button.slot >> nth=1"), r => r.Url.EndsWith("/api/hold"));
            await p.Page.WaitForSelectorAsync(".hold-left");
            Assert.Equal(0, await p.Page.Locator(".msg").CountAsync());
            Assert.False(await p.Page.Locator("button[data-a=yes]").IsDisabledAsync());
            Assert.Empty(server.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task HT_leaving_the_summary_stops_the_countdown()
    {
        if (!OperatingSystem.IsWindows()) return;
        var server = new FakeServer();
        var p = await OpenAsync(server, 1000);
        try
        {
            await ToSummaryAsync(p.Page);
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=slots]"), r => r.Url.Contains("/api/slots?"));
            await p.Page.WaitForSelectorAsync("button.slot");
            Assert.Null(await p.Page.EvaluateAsync<object?>("() => st.holdTimer"));
            // After the hold time the list is still the list: no message appears from an old timer.
            await p.Page.Clock.RunForAsync((HoldMinutes * 60 + 5) * 1000);
            Assert.Equal(0, await p.Page.Locator(".msg").CountAsync());
            Assert.True(await p.Page.Locator("button.slot").CountAsync() > 0);
            Assert.Empty(server.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task AT_the_sentence_at_Ook_afmelden_bij_de_aanbieder_mentions_signing_in_without_a_password()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await Ui.NewPageAsync(browser);
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/")) { await route.FulfillAsync(new() { Status = path == "/api/auth/me" ? 401 : 200, ContentType = "application/json", Body = "{}" }); return; }
            var f = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (await Ui.TryFaviconAsync(route, root)) return;
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForFunctionAsync("() => typeof ssoHtml === 'function'");
        // The tab SSO with a prepared state (the shape of GET /api/admin/sso), rendered by admin.js itself.
        var html = await page.EvaluateAsync<string>("""
            () => {
              st.sso = { options: { enabled: false, authority: "", clientId: "", scopes: "openid profile email", usePkce: true, providerSignOut: true,
                                    claimKey: "sub", claimEmail: "email", claimDisplayName: "name", claimOrganisation: "", claimDepartment: "", claimUsername: "",
                                    requireEmail: true, sessionHours: 8, privilegedSessionHours: 8, idleMinutes: 30, signInMode: "Keuzescherm" },
                         secret: "notSet", state: "Off", problem: null, fromConfiguration: false, linkedUsers: 0, testedAuthority: null,
                         callbackUrl: "https://deskslot.example.nl/signin-oidc", postLogoutUrl: "https://deskslot.example.nl/", endSession: null,
                         limits: { maxHours: 24, minIdle: 5, maxIdle: 480 }, map: [] };
              st.ssoDraft = Object.assign({}, st.sso.options, { clientSecret: "" });
              st.ssoTest = null; st.ssoConfirm = null;
              const el = document.createElement("div"); el.innerHTML = ssoHtml();
              return el.querySelector("label:has(#o-signout)").textContent.trim();
            }
            """);
        Assert.Equal("Ook afmelden bij de aanbieder (Afmelden beëindigt dan ook de sessie bij de aanbieder, zodat opnieuw aanmelden om het wachtwoord vraagt, behalve bij aanmelden zonder wachtwoord (geïntegreerde Windows-aanmelding))", html);
    }
}
