using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The direct link /?service=12 opens the calendar of that service when it is one of the
/// tiles, with a line above the calendar that names the service and the assets; it goes through the choice screen; and
/// otherwise it gives the tiles. With the files from wwwroot and a fake server.
/// </summary>
public class BookingLinkScreenTests : UiTest
{
    private const string Tiles = """[{"id":1,"name":"Laptop vervangen","subtitle":"2022 en eerder","icon":"laptop","instructions":"","noAccess":null,"assets":[{"id":"W21001","type":"Laptop","purchased":"2021-03-01","year":null},{"id":"G19002","type":"Smartphone","purchased":null,"year":2019}]},{"id":2,"name":"Monitor vervangen","subtitle":"","icon":"monitor","instructions":"","noAccess":null,"assets":[]},{"id":3,"name":"Tablet vervangen","subtitle":"","icon":"tablet","instructions":"","noAccess":"NoAccess","assets":[]}]""";
    private const string Mine = """[{"id":"a1b2c3d4-0000-4000-8000-000000000009","serviceId":2,"serviceName":"Monitor vervangen","subtitle":"","date":"2026-12-01","time":"09:00","canChange":true,"canReschedule":true,"changeDeadlineHours":24}]""";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private sealed class Fake
    {
        public bool SignedIn { get; init; } = true;
        public string Mine { get; init; } = "[]";
        public List<string> Sent { get; } = new();
        public List<string> Errors { get; } = new();
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(Fake fake, string path, int width = 1000)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = width, Height = 900 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (fake.Errors) fake.Errors.Add(e); };
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var uri = new Uri(route.Request.Url);
            var p = uri.AbsolutePath;
            if (p.StartsWith("/api/"))
            {
                lock (fake.Sent) fake.Sent.Add(uri.PathAndQuery);
                var (status, body) = p switch
                {
                    "/api/announcement" => (204, ""),
                    "/api/me" => fake.SignedIn ? (200, """{"name":"Testgebruiker","sam":"USER1","source":"dev"}""") : (401, "{}"),
                    "/api/sign-in-options" => (200, """{"sso":true,"ssoUrl":"/sso/login?returnUrl=%2F","local":true}"""),
                    "/api/start-page" => (200, """{"title":"Afspraak maken","subtitle":"","body":""}"""),
                    "/api/services" => (200, Ui.TileList(Tiles, applied: true, filtered: true)),
                    "/api/my-reservations" => (200, fake.Mine),
                    "/api/availability" => (200, """{"year":2026,"month":12,"days":["2026-12-01"],"from":"2026-12-01","to":"2027-02-01","noFreeDays":false}"""),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = p == "/" ? Path.Combine(root, "index.html") : Path.Combine(root, p.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test" + path);
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1366)]
    public async Task The_link_opens_the_calendar_of_the_service_with_its_assets(int width)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/?service=1", width);
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync("#cal-for");
            Assert.Equal("Je maakt een afspraak voor Laptop vervangen (2022 en eerder): Laptop W21001 en Smartphone G19002.", (await page.InnerTextAsync("#cal-for")).Trim());
            Assert.Equal(1, await page.Locator("button.d.on").CountAsync());
            Assert.Contains(fake.Sent, s => s == "/api/availability?serviceId=1");
            // The address bar is the root again, so F5 and "Opnieuw beginnen" start normally.
            Assert.Equal("http://deskslot.test/", page.Url);
            // Back gives the tiles.
            await page.ClickAsync("[data-a=tiles]");
            await page.WaitForSelectorAsync(".tile");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Through_a_tile_the_line_is_there_too_and_without_assets_it_names_only_the_service()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/");
        try
        {
            var page = p.Page;
            await page.ClickAsync("button.tile[data-v='1']");
            await page.WaitForSelectorAsync("#cal-for");
            Assert.Contains("Laptop W21001 en Smartphone G19002.", await page.InnerTextAsync("#cal-for"));
            await page.ClickAsync("[data-a=tiles]");
            await page.ClickAsync("button.tile[data-v='2']");
            await page.WaitForSelectorAsync("#cal-for");
            Assert.Equal("Je maakt een afspraak voor Monitor vervangen.", (await page.InnerTextAsync("#cal-for")).Trim());
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData("/?service=99")]      // not one of the tiles
    [InlineData("/?service=3")]       // a tile without access
    [InlineData("/?service=abc")]     // no id
    [InlineData("/?service=0")]
    [InlineData("/?service=")]        // empty
    public async Task A_link_to_a_service_without_a_tile_gives_the_tiles(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, path);
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync(".tile");
            Assert.Equal(0, await page.Locator("#cal-for").CountAsync());
            Assert.DoesNotContain(fake.Sent, s => s.StartsWith("/api/availability"));
            // Every value of service leaves the address bar, also an invalid or an empty one.
            Assert.Equal("http://deskslot.test/", page.Url);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_link_to_a_service_with_an_appointment_shows_that_appointment()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { Mine = Mine };
        var p = await OpenAsync(fake, "/?service=2");
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync(".mine-actions");
            Assert.Contains("Je hebt al een afspraak voor deze dienst op", await page.InnerTextAsync("main"));
            Assert.Equal(0, await page.Locator("#cal-for").CountAsync());
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_choice_screen_keeps_the_link_for_after_signing_in()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { SignedIn = false };
        var p = await OpenAsync(fake, "/?service=1");
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync("a.btn");
            Assert.Equal("/sso/login?returnUrl=%2F%3Fservice%3D1", await page.GetAttributeAsync("a.btn", "href"));
            Assert.Equal("/api/dev/login?sam=DEMO&service=1", await page.GetAttributeAsync("main p a", "href"));
            // The address bar is clean, the button still brings the link back after signing in.
            Assert.Equal("http://deskslot.test/", page.Url);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Without_a_link_the_choice_screen_is_unchanged()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { SignedIn = false };
        var p = await OpenAsync(fake, "/?service=x");
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync("a.btn");
            Assert.Equal("/sso/login?returnUrl=%2F", await page.GetAttributeAsync("a.btn", "href"));
            Assert.Equal("/api/dev/login?sam=DEMO", await page.GetAttributeAsync("main p a", "href"));
            Assert.Equal("http://deskslot.test/", page.Url);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }
}
