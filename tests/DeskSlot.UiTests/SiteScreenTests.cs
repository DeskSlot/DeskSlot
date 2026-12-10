using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The site of DeskSlot (site/) in Edge, served from the files of the repository on a made-up address:
/// the slide shows with the buttons and the arrow keys, the live region, a visible focus, all slides without
/// JavaScript, no horizontal scrolling at phone width (light and dark), and videos that do not start by themselves.
/// The media (site/media) are not in Git: a missing one is answered with 404, the layout stands on width and height.
/// </summary>
public class SiteScreenTests : UiTest
{
    private const string Origin = "https://site.test";

    private static string SiteDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "site");
    }

    private static string Shots()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page, List<string> Errors)> OpenAsync(
        int width, ColorScheme scheme = ColorScheme.Light, bool javaScript = true)
    {
        var site = SiteDir();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = scheme, JavaScriptEnabled = javaScript });
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, e) => errors.Add(e);
        var outside = new List<string>();
        await page.RouteAsync("**/*", async r =>
        {
            var url = new Uri(r.Request.Url);
            if (url.GetLeftPart(UriPartial.Authority) != Origin) { outside.Add(r.Request.Url); await r.AbortAsync(); return; }
            var rel = url.AbsolutePath == "/" ? "index.html" : Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/'));
            var file = Path.GetFullPath(Path.Combine(site, rel));
            if (!file.StartsWith(site, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) { await r.FulfillAsync(new() { Status = 404 }); return; }
            var type = Path.GetExtension(file) switch
            {
                ".html" => "text/html; charset=utf-8", ".css" => "text/css", ".js" => "text/javascript", ".png" => "image/png",
                ".webm" => "video/webm", ".vtt" => "text/vtt", _ => "application/octet-stream"
            };
            await r.FulfillAsync(new() { Status = 200, ContentType = type, BodyBytes = await File.ReadAllBytesAsync(file) });
        });
        await page.GotoAsync(Origin + "/");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        Assert.Empty(outside);   // nothing from elsewhere
        return (pw, browser, page, errors);
    }

    private static Task<bool> VisibleAsync(IPage page, string selector) => page.Locator(selector).IsVisibleAsync();

    [Fact]
    public async Task The_booking_slide_show_works_with_buttons_and_arrow_keys()
    {
        var (pw, browser, page, errors) = await OpenAsync(1366);
        try
        {
            var show = page.Locator("[data-slideshow]").First;
            var status = show.Locator(".slide-status");
            Assert.Equal("Slide 1 of 4", await status.TextContentAsync());
            Assert.Equal("polite", await status.GetAttributeAsync("aria-live"));
            Assert.True(await VisibleAsync(page, "#booking-1"));
            Assert.False(await VisibleAsync(page, "#booking-2"));
            Assert.True(await show.Locator("[data-prev]").IsDisabledAsync());

            await show.Locator("[data-next]").ClickAsync();
            Assert.Equal("Slide 2 of 4", await status.TextContentAsync());
            Assert.True(await VisibleAsync(page, "#booking-2"));
            Assert.False(await VisibleAsync(page, "#booking-1"));

            await page.Keyboard.PressAsync("ArrowRight");
            await page.Keyboard.PressAsync("ArrowRight");
            Assert.Equal("Slide 4 of 4", await status.TextContentAsync());
            Assert.True(await show.Locator("[data-next]").IsDisabledAsync());
            // The focus stays in the slide show when Next becomes disabled.
            Assert.True(await page.EvaluateAsync<bool>("() => document.activeElement.closest('[data-slideshow]') !== null"));
            await page.Keyboard.PressAsync("ArrowLeft");
            Assert.Equal("Slide 3 of 4", await status.TextContentAsync());
            Assert.True(await VisibleAsync(page, "#booking-3"));

            // A visible focus ring on the buttons (keyboard).
            await show.Locator("[data-prev]").FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            await page.Keyboard.PressAsync("Shift+Tab");
            var outline = await page.EvaluateAsync<string>("() => getComputedStyle(document.activeElement).outlineStyle");
            Assert.Equal("solid", outline);
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task Without_JavaScript_all_slides_stand_under_each_other()
    {
        var (pw, browser, page, _) = await OpenAsync(1366, javaScript: false);
        try
        {
            Assert.Equal(14, await page.Locator(".slide").CountAsync());
            for (var i = 1; i <= 4; i++) Assert.True(await VisibleAsync(page, $"#booking-{i}"));
            for (var i = 1; i <= 5; i++) Assert.True(await VisibleAsync(page, $"#desk-{i}"));
            for (var i = 1; i <= 5; i++) Assert.True(await VisibleAsync(page, $"#campaign-{i}"));
            for (var i = 0; i < 3; i++) Assert.False(await VisibleAsync(page, $".slide-nav >> nth={i}"));
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Theory]
    [InlineData(ColorScheme.Light, "light")]
    [InlineData(ColorScheme.Dark, "dark")]
    public async Task At_phone_width_nothing_scrolls_sideways(ColorScheme scheme, string name)
    {
        var (pw, browser, page, errors) = await OpenAsync(390, scheme);
        try
        {
            var widths = await page.EvaluateAsync<int[]>("() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]");
            Assert.True(widths[0] <= widths[1], $"De pagina is {widths[0]} pixels breed op een scherm van {widths[1]}.");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"site-390-{name}.png"), FullPage = true });
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task The_videos_do_not_start_by_themselves_and_have_captions()
    {
        var (pw, browser, page, _) = await OpenAsync(1366);
        try
        {
            var videos = page.Locator("video");
            Assert.Equal(3, await videos.CountAsync());
            Assert.True(await page.EvaluateAsync<bool>("() => [...document.querySelectorAll('video')].every(v => v.paused && !v.autoplay && v.preload === 'none' && v.controls)"));
            Assert.True(await page.EvaluateAsync<bool>("() => [...document.querySelectorAll('video')].every(v => v.querySelector('track[kind=captions][srclang=en][default]'))"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "site-1366-light.png"), FullPage = true });
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }
}
