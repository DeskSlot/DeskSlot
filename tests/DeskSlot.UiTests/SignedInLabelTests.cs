using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The label at the top right of the user page, in Edge with the real index.html and
/// app.js and without a running app: the API answers are made up by the test. Before signing in there is no label;
/// after signing in the same texts as before.
/// </summary>
public class SignedInLabelTests : UiTest
{
    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    /// <summary><paramref name="me"/> is the answer of /api/me; null gives 401 (not signed in: the choice screen).</summary>
    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(string? me)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1200, Height = 800 } })).NewPageAsync();
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var p = new Uri(route.Request.Url).AbsolutePath;
            if (p == "/api/announcement") { await route.FulfillAsync(new() { Status = 204 }); return; }
            if (p.StartsWith("/api/"))
            {
                var body = p switch
                {
                    "/api/me" => me,
                    "/api/sign-in-options" => """{"sso":true,"ssoUrl":"/sso/login?returnUrl=%2F","local":false}""",
                    "/api/start-page" => """{"title":"Afspraak maken","subtitle":"","body":""}""",
                    "/api/services" => Ui.TileList("[]"),
                    "/api/my-reservations" => "[]",
                    _ => "{}"
                };
                await route.FulfillAsync(new() { Status = body is null ? 401 : 200, ContentType = "application/json", Body = body ?? "{}" });
                return;
            }
            var f = Path.Combine(root, p.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (p == "/") f = Path.Combine(root, "index.html");
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/");
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    [Fact]
    public async Task The_choice_screen_shows_no_label()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync(null);
        try
        {
            await Assertions.Expect(p.Page.GetByText("Aanmelden met SSO")).ToBeVisibleAsync();
            var who = p.Page.Locator("#who");
            Assert.Equal("", await who.TextContentAsync());
            await Assertions.Expect(who).ToBeHiddenAsync();
            Assert.Equal(0, await p.Page.GetByText("Testversie", new() { Exact = false }).CountAsync());
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_user_signed_in_with_sso_sees_the_name_and_sign_out()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("""{"name":"Jan Voorbeeld","username":"jan.voorbeeld","sam":"1592b1e5","source":"sso"}""");
        try
        {
            var who = p.Page.Locator("#who");
            await Assertions.Expect(who).ToHaveTextAsync("Ingelogd als Jan Voorbeeld (jan.voorbeeld)");
            await Assertions.Expect(who).ToBeVisibleAsync();
            await Assertions.Expect(p.Page.Locator("header").GetByRole(AriaRole.Button, new() { Name = "Afmelden" })).ToBeVisibleAsync();
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_test_user_in_development_keeps_the_word_testversie()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("""{"name":"Jan Voorbeeld","sam":"USER1","source":"dev"}""");
        try
        {
            var who = p.Page.Locator("#who");
            await Assertions.Expect(who).ToHaveTextAsync("Ingelogd als Jan Voorbeeld (USER1) · testversie");
            await Assertions.Expect(who).ToBeVisibleAsync();
            Assert.Equal(0, await p.Page.Locator("header").GetByRole(AriaRole.Button, new() { Name = "Afmelden" }).CountAsync());
        }
        finally { await CloseAsync(p); }
    }
}
