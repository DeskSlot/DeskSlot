using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// A local admin changes the password from the header (Wachtwoord wijzigen, next to
/// Uitloggen); an SSO user has no password in the app and sees no button. Edge with the real wwwroot files and a
/// simulated server: the button, the page in the frame, a refusal under the button, a change with Enter in the last
/// field, Annuleren back to the page you came from, and the focus. Screenshots in bin\...\screenshots\beheer-wachtwoord-*.png.
/// </summary>
public class PasswordChangeTests : UiTest
{
    private const string WrongPassword = "fout-wachtwoord-1234";
    private const string Refused = "Het huidige wachtwoord klopt niet.";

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

    private sealed class Fake
    {
        public string Source { get; init; } = "local";
        public List<string> Passwords { get; } = new();
        public List<string> Errors { get; } = new();
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(Fake fake, ColorScheme scheme = ColorScheme.Light)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = 1300, Height = 900 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (fake.Errors) fake.Errors.Add(e); };
        page.Console += (_, m) => { if (m.Type == "error" && !m.Text.StartsWith("Failed to load resource")) lock (fake.Errors) fake.Errors.Add(m.Text); };
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                var data = route.Request.PostData ?? "";
                if (path == "/api/auth/password") lock (fake.Passwords) fake.Passwords.Add(data);
                var (status, body) = path switch
                {
                    "/api/auth/me" => (200, $$"""{"name":"Proef","role":"Admin","mustChangePassword":false,"source":"{{fake.Source}}"}"""),
                    "/api/announcement" => (204, ""),
                    "/api/admin/rules" => (200, AdminFrameTests.Rules),
                    "/api/admin/overbooked" => (200, """{"overbooked":[]}"""),
                    "/api/desk/day" => (200, AdminFrameTests.Day),
                    "/api/auth/password" when data.Contains(WrongPassword) => (400, $$"""{"error":"{{Refused}}"}"""),
                    "/api/auth/password" => (200, "{}"),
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
        await page.WaitForSelectorAsync("#admin-nav");
        return (pw, browser, page);
    }

    private static Task<string?> FocusedId(IPage page) => page.EvaluateAsync<string?>("() => document.activeElement && document.activeElement.id");

    [Fact]
    public async Task Only_a_local_session_has_the_button()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var (source, visible) in new[] { ("local", true), ("sso", false) })
        {
            var fake = new Fake { Source = source };
            var p = await OpenAsync(fake);
            try
            {
                Assert.Equal(visible, await p.Page.Locator("header #pw-open").IsVisibleAsync());
                Assert.True(await p.Page.Locator("header #logout").IsVisibleAsync());
                Assert.Empty(fake.Errors);
            }
            finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
        }
    }

    [Fact]
    public async Task Annuleren_goes_back_and_the_focus_returns_to_the_button()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            var dayTitle = (await p.Page.InnerTextAsync("h1")).Trim();
            await p.Page.ClickAsync("#pw-open");
            await p.Page.WaitForSelectorAsync("#pw0");
            Assert.Equal("Wachtwoord wijzigen", (await p.Page.InnerTextAsync("h1")).Trim());
            Assert.Equal("pw0", await FocusedId(p.Page));
            // Inside the frame: the menu stays; the page itself is not in the menu.
            Assert.True(await p.Page.Locator("#admin-nav").IsVisibleAsync());
            Assert.Equal(0, await p.Page.Locator("#admin-nav [data-v=password]").CountAsync());
            foreach (var (id, auto) in new[] { ("pw0", "current-password"), ("pw1", "new-password"), ("pw2", "new-password") })
            {
                Assert.Equal(auto, await p.Page.GetAttributeAsync("#" + id, "autocomplete"));
                Assert.Equal(1, await p.Page.Locator($"label[for={id}]").CountAsync());
            }
            Assert.Contains("Minimaal 14 tekens", await p.Page.InnerTextAsync(".admin-content"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-wachtwoord-licht.png"), FullPage = true });

            // With the keyboard: Tab from the last field reaches Opslaan and then Annuleren.
            await p.Page.FocusAsync("#pw2");
            await p.Page.Keyboard.PressAsync("Tab");
            Assert.Equal("pwsave", await p.Page.EvaluateAsync<string>("() => document.activeElement.dataset.a"));
            await p.Page.Keyboard.PressAsync("Tab");
            Assert.Equal("pwcancel", await p.Page.EvaluateAsync<string>("() => document.activeElement.dataset.a"));
            await p.Page.Keyboard.PressAsync("Enter");
            await p.Page.WaitForSelectorAsync("#pw0", new() { State = WaitForSelectorState.Detached });
            Assert.Equal(dayTitle, (await p.Page.InnerTextAsync("h1")).Trim());
            Assert.Equal("pw-open", await FocusedId(p.Page));
            Assert.Empty(fake.Passwords);
            Assert.Empty(fake.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task A_refusal_stands_under_the_button_and_a_change_goes_back_with_the_message()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            var dayTitle = (await p.Page.InnerTextAsync("h1")).Trim();
            await p.Page.ClickAsync("#pw-open");
            await p.Page.WaitForSelectorAsync("#pw0");

            // Not the same twice: the screen refuses it without asking the server.
            await p.Page.FillAsync("#pw0", "huidig-wachtwoord-123");
            await p.Page.FillAsync("#pw1", "nieuw-wachtwoord-12345");
            await p.Page.FillAsync("#pw2", "ander-wachtwoord-12345");
            await p.Page.ClickAsync("[data-a=pwsave]");
            var msg = p.Page.Locator("[data-msg][role=alert]");
            await msg.WaitForAsync();
            Assert.Equal("De twee nieuwe wachtwoorden zijn niet gelijk.", (await msg.InnerTextAsync()).Trim());
            Assert.Empty(fake.Passwords);

            // A wrong current password: the refusal of the server under the row of Opslaan, with the focus; still on the page.
            await p.Page.FillAsync("#pw0", WrongPassword);
            await p.Page.FillAsync("#pw1", "nieuw-wachtwoord-12345");
            await p.Page.FillAsync("#pw2", "nieuw-wachtwoord-12345");
            await p.Page.ClickAsync("[data-a=pwsave]");
            await p.Page.WaitForFunctionAsync($"() => (document.querySelector('[data-msg][role=alert]') || {{}}).textContent === '{Refused}'");
            Assert.True(await p.Page.EvaluateAsync<bool>("() => document.querySelector('[data-msg][role=alert]').previousElementSibling.querySelector('[data-a=pwsave]') !== null"));
            Assert.Equal("page-msg", await FocusedId(p.Page));
            Assert.Equal("Wachtwoord wijzigen", (await p.Page.InnerTextAsync("h1")).Trim());

            // A valid change, with Enter in the last field: the message, back to the page, the focus on the button.
            await p.Page.FillAsync("#pw0", "huidig-wachtwoord-123");
            await p.Page.FillAsync("#pw1", "nieuw-wachtwoord-12345");
            await p.Page.FillAsync("#pw2", "nieuw-wachtwoord-12345");
            await p.Page.FocusAsync("#pw2");
            await p.Page.Keyboard.PressAsync("Enter");
            var ok = p.Page.Locator("[data-msg][role=status]");
            await ok.WaitForAsync();
            Assert.Equal("Je wachtwoord is gewijzigd. Je andere sessies zijn beëindigd.", (await ok.InnerTextAsync()).Trim());
            Assert.Equal(dayTitle, (await p.Page.InnerTextAsync("h1")).Trim());
            Assert.Equal("pw-open", await FocusedId(p.Page));
            Assert.Equal(2, fake.Passwords.Count);
            Assert.Contains("\"old\":\"huidig-wachtwoord-123\"", fake.Passwords[^1]);
            Assert.Contains("\"new\":\"nieuw-wachtwoord-12345\"", fake.Passwords[^1]);
            // The session goes on: still signed in, with the menu.
            Assert.True(await p.Page.Locator("#admin-nav").IsVisibleAsync());
            Assert.Empty(fake.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }
}
