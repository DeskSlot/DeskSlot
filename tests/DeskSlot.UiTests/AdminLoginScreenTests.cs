using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The screens of /admin/ without the menu (login, login with an SSO session without rights, choose a new password)
/// keep the narrow page: margins and a maximum width, and the header has no empty label or button. Edge with the real
/// wwwroot files and a simulated server; screenshots in bin\...\screenshots\beheer-inloggen-*.png.
/// </summary>
public class AdminLoginScreenTests : UiTest
{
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

    /// <summary>me: the answer of /api/auth/me (null = 401); options: the answer of /api/sign-in-options.</summary>
    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page, List<string> Errors)> OpenAsync(string? me, string options, int width, ColorScheme scheme)
    {
        var root = Wwwroot();
        var errors = new List<string>();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = width, Height = 800 } })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                var (status, body) = path switch
                {
                    "/api/auth/me" => me is null ? (401, "{}") : (200, me),
                    "/api/sign-in-options" => (200, options),
                    "/api/announcement" => (204, ""),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForSelectorAsync("h1");
        return (pw, browser, page, errors);
    }

    private const string NoSso = """{"sso":false,"local":true}""";
    private const string SsoNoRights = """{"sso":true,"ssoAdminUrl":"/sso/login?returnUrl=%2Fadmin%2F","ssoSignedIn":true,"local":true}""";
    private const string MustChange = """{"name":"Beheerder","role":"Admin","mustChangePassword":true,"source":"local"}""";

    public static IEnumerable<object[]> Cases()
    {
        foreach (var scheme in new[] { "licht", "donker" })
        {
            yield return ["inloggen", null!, NoSso, 1300, scheme];
            yield return ["inloggen-sso-zonder-rechten", null!, SsoNoRights, 1300, scheme];
            yield return ["wachtwoord-wijzigen", MustChange, NoSso, 1300, scheme];
            yield return ["inloggen-smal", null!, SsoNoRights, 375, scheme];
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_screen_without_the_menu_has_its_margins_its_width_and_no_empty_header_label(string name, string? me, string options, int width, string scheme)
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync(me, options, width, scheme == "donker" ? ColorScheme.Dark : ColorScheme.Light);
        try
        {
            Assert.Equal(0, await p.Page.Locator("#admin-nav").CountAsync());
            Assert.False(await p.Page.Locator("#app").EvaluateAsync<bool>("e => e.classList.contains('framed')"));
            // The narrow page: at most 980 pixels wide, centred, with 16 pixels at the side on a phone.
            var main = (await p.Page.Locator("#app").BoundingBoxAsync())!;
            var h1 = (await p.Page.Locator("h1").BoundingBoxAsync())!;
            Assert.True(main.Width <= 980.5, $"width {main.Width}");
            Assert.True(h1.X >= 16, $"left {h1.X}");
            if (width > 1000) Assert.Equal(Math.Round((width - main.Width) / 2), Math.Round(main.X));
            // No empty name label and no Uitloggen in the header (the password screen shows the name and has
            // Uitloggen on the form).
            var who = (await p.Page.Locator("header #who").TextContentAsync() ?? "").Trim();
            Assert.Equal(who.Length > 0, await p.Page.Locator("header #who").IsVisibleAsync());
            Assert.Equal(name == "wachtwoord-wijzigen", who.Length > 0);
            Assert.False(await p.Page.Locator("header #logout").IsVisibleAsync());
            Assert.False(await p.Page.Locator("header #pw-open").IsVisibleAsync());   // Not on these screens either
            if (name == "inloggen-sso-zonder-rechten") Assert.True(await p.Page.Locator(".note[role=status]").IsVisibleAsync());
            if (name == "wachtwoord-wijzigen") Assert.Equal("Kies een nieuw wachtwoord", (await p.Page.InnerTextAsync("h1")).Trim());
            Assert.False(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-{name}-{scheme}.png"), FullPage = true });
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }
}
