using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The announcement banner in Edge, with the real index.html, app.js, notice.js and admin.js and without
/// a running app: the API answers are made up by the test. A test clock moves the 5 minutes of the refresh forward.
/// </summary>
public class AnnouncementBannerTests : UiTest
{
    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    /// <summary>The answer of GET /api/announcement: null gives 204 (no banner).</summary>
    private sealed class FakeApi
    {
        public string? Announcement { get; set; }
        public int Reads { get; set; }
        /// <summary>false: /api/me gives 401 and the page shows the choice screen.</summary>
        public bool SignedIn { get; set; } = true;
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(FakeApi api, string path, ColorScheme scheme = ColorScheme.Light, int width = 1200)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = width, Height = 800 } })).NewPageAsync();
        await page.Clock.InstallAsync();
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var p = new Uri(route.Request.Url).AbsolutePath;
            if (p == "/api/announcement")
            {
                api.Reads++;
                if (api.Announcement is null) await route.FulfillAsync(new() { Status = 204 });
                else await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = api.Announcement });
                return;
            }
            if (p.StartsWith("/api/"))
            {
                var body = p switch
                {
                    "/api/me" => api.SignedIn ? """{"name":"Jan Voorbeeld","sam":"USER1","source":"dev"}""" : null,
                    "/api/sign-in-options" => """{"sso":true,"ssoUrl":"/sso/login?returnUrl=%2F","local":false}""",
                    "/api/start-page" => """{"title":"Afspraak maken","subtitle":"","body":""}""",
                    "/api/services" => Ui.TileList("[]"),
                    "/api/my-reservations" => "[]",
                    "/api/auth/me" => null,
                    _ => "{}"
                };
                await route.FulfillAsync(new() { Status = body is null ? 401 : 200, ContentType = "application/json", Body = body ?? "{}" });
                return;
            }
            var f = Path.Combine(root, p.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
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

    [Fact]
    public async Task The_banner_appears_at_the_top_as_text_and_disappears_and_returns_within_the_refresh_time()
    {
        if (!OperatingSystem.IsWindows()) return;
        var api = new FakeApi { Announcement = """{"level":"Outage","text":"<b>Storing</b> in de agenda\nRegel twee"}""" };
        var p = await OpenAsync(api, "/index.html");
        try
        {
            var banner = p.Page.Locator("#notice");
            await Assertions.Expect(banner).ToBeVisibleAsync();
            Assert.Equal("alert", await banner.GetAttributeAsync("role"));
            Assert.Contains("notice-outage", await banner.GetAttributeAsync("class"));
            // The HTML is shown as text: the tags are visible and no element was made from them.
            Assert.Equal("Storing: <b>Storing</b> in de agenda\nRegel twee", await banner.InnerTextAsync());
            Assert.Equal(0, await banner.Locator("b, script, img").CountAsync());
            // Full width, at the very top, above the header.
            var box = (await banner.BoundingBoxAsync())!;
            Assert.Equal(0, box.Y);
            Assert.Equal(1200, box.Width, 1);
            Assert.True(await p.Page.EvaluateAsync<bool>("() => document.getElementById('notice').nextElementSibling.tagName === 'HEADER'"));

            // Switched off by the admin: gone within 5 minutes, without reloading.
            api.Announcement = null;
            await p.Page.Clock.RunForAsync(5 * 60 * 1000 + 1000);
            await Assertions.Expect(banner).ToBeHiddenAsync();

            // Another one: back within the next 5 minutes, as a status message.
            api.Announcement = """{"level":"Info","text":"De balie is vandaag tot 15:00 open."}""";
            await p.Page.Clock.RunForAsync(5 * 60 * 1000 + 1000);
            await Assertions.Expect(banner).ToBeVisibleAsync();
            Assert.Equal("status", await banner.GetAttributeAsync("role"));
            Assert.Equal("Info: De balie is vandaag tot 15:00 open.", await banner.InnerTextAsync());
            Assert.Equal(3, api.Reads);   // one at the start and one per 5 minutes: nothing more
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_choice_screen_shows_the_banner_without_signing_in()
    {
        if (!OperatingSystem.IsWindows()) return;
        var api = new FakeApi { SignedIn = false, Announcement = """{"level":"Outage","text":"Aanmelden lukt nu niet door een storing."}""" };
        var p = await OpenAsync(api, "/index.html");
        try
        {
            await Assertions.Expect(p.Page.GetByText("Aanmelden met SSO")).ToBeVisibleAsync();
            var banner = p.Page.Locator("#notice");
            await Assertions.Expect(banner).ToBeVisibleAsync();
            Assert.Equal("Storing: Aanmelden lukt nu niet door een storing.", await banner.InnerTextAsync());
            Assert.Equal("alert", await banner.GetAttributeAsync("role"));
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task On_a_narrow_screen_the_text_wraps_without_scrolling_sideways_and_dark_uses_the_dark_tokens()
    {
        if (!OperatingSystem.IsWindows()) return;
        var text = string.Join(" ", Enumerable.Repeat("Woensdag 12 november is de balie gesloten wegens een storing.", 4));
        var api = new FakeApi { Announcement = $$"""{"level":"Warning","text":"{{text}}"}""" };
        var p = await OpenAsync(api, "/index.html", ColorScheme.Dark, 360);
        try
        {
            var banner = p.Page.Locator("#notice");
            await Assertions.Expect(banner).ToBeVisibleAsync();
            Assert.True((await banner.BoundingBoxAsync())!.Height > 60);   // several lines
            Assert.True(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
            var colours = await p.Page.EvaluateAsync<string[]>("() => { const s = getComputedStyle(document.getElementById('notice')); return [s.backgroundColor, s.color]; }");
            Assert.Equal("rgb(217, 138, 28)", colours[0]);   // --nt-warnbg in dark
            Assert.Equal("rgb(27, 19, 0)", colours[1]);      // --nt-warn
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_block_in_admin_shows_a_preview_that_follows_the_fields()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync(new FakeApi(), "/admin/index.html");
        try
        {
            await p.Page.WaitForFunctionAsync("() => typeof announcementHtml === 'function'");
            // Wait until the start-up of admin.js is done (/api/auth/me, the sign-in options, then render() with the
            // login form): otherwise that render() can come after the block below and replace it.
            await p.Page.WaitForSelectorAsync("#p");
            await p.Page.EvaluateAsync("""
                () => {
                  st.an = { enabled: false, level: 'Info', text: '', from: null, until: null, activeNow: false, today: '2026-11-12', maxLength: 300, levels: ['Info', 'Warning', 'Outage'] };
                  st.anDraft = { enabled: false, level: 'Info', text: '', from: '', until: '' };
                  app.innerHTML = announcementHtml();
                  updateAnnouncementPreview();
                }
                """);
            var preview = p.Page.Locator("#an-banner");
            await Assertions.Expect(preview).ToBeHiddenAsync();
            await Assertions.Expect(p.Page.Locator("#an-preview-empty")).ToBeVisibleAsync();
            Assert.Equal("Geen namen of persoonsgegevens", await p.Page.Locator("#an-text").GetAttributeAsync("placeholder"));
            Assert.Equal("300", await p.Page.Locator("#an-text").GetAttributeAsync("maxlength"));

            await p.Page.Locator("#an-text").FillAsync("<i>Gesloten</i>");
            await p.Page.Locator("#an-level").SelectOptionAsync("Outage");
            await Assertions.Expect(preview).ToBeVisibleAsync();
            Assert.Equal("Storing: <i>Gesloten</i>", await preview.InnerTextAsync());
            Assert.Null(await preview.GetAttributeAsync("role"));   // no live announcements while typing
            Assert.Contains("notice-outage", await preview.GetAttributeAsync("class"));
            Assert.Equal("15 van 300 tekens", await p.Page.Locator("#an-count").InnerTextAsync());
        }
        finally { await CloseAsync(p); }
    }
}
