using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The dialog of the app instead of the windows of the browser (BE3), in Edge with the real wwwroot files
/// and a simulated server: the name and description, the first focus on the safe button, Tab and Shift+Tab inside the
/// dialog, Escape as the safe choice, the page behind it out of use, the focus back to the button, a refused address
/// of a link that stays in the dialog, the user page, and a narrow screen. Screenshots: bin\...\screenshots\dialoog-*.png.
/// </summary>
public class AppDialogTests : UiTest
{
    private const string Mine = """[{"id":"0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0","serviceId":1,"serviceName":"Laptop vervangen","subtitle":"","date":"2026-11-20","time":"09:00","canChange":true,"canReschedule":true,"changeDeadlineHours":24}]""";
    private const string Tiles = """[{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","instructions":"","noAccess":null}]""";

    private sealed class Fake
    {
        public List<(string Method, string Path)> Sent { get; } = new();
        public List<string> Errors { get; } = new();
    }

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

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(Fake fake, string path, int width = 1500, ColorScheme scheme = ColorScheme.Light)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = width, Height = 900 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (fake.Errors) fake.Errors.Add(e); };
        // A window of the browser may never come again: it would fail the test.
        page.Dialog += (_, d) => { lock (fake.Errors) fake.Errors.Add("browservenster: " + d.Message); _ = d.DismissAsync(); };
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var p = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (p.StartsWith("/api/"))
            {
                if (method != "GET") lock (fake.Sent) fake.Sent.Add((method, p));
                var (status, body) = (method, p) switch
                {
                    (_, "/api/auth/me") => (200, """{"name":"Proef","role":"Admin","mustChangePassword":false,"source":"local"}"""),
                    (_, "/api/announcement") => (204, ""),
                    ("GET", "/api/admin/rules") => (200, AdminFrameTests.Rules),
                    ("GET", "/api/admin/overbooked") => (200, """{"overbooked":[]}"""),
                    ("GET", "/api/desk/day") => (200, AdminPanelTests.Day),
                    ("POST", "/api/admin/users/search") => (200, AdminPanelTests.Users),
                    ("GET", "/api/admin/access") => (200, AdminPanelTests.Access),
                    ("GET", "/api/admin/start-page") => (200, AdminFrameTests.StartPage),
                    ("GET", "/api/admin/announcement") => (200, AdminFrameTests.Announcement),
                    ("GET", "/api/me") => (200, """{"name":"Testgebruiker","sam":"USER1","source":"dev"}"""),
                    ("GET", "/api/start-page") => (200, """{"title":"Afspraak maken","subtitle":"","body":""}"""),
                    ("GET", "/api/services") => (200, Ui.TileList(Tiles)),
                    ("GET", "/api/my-reservations") => (200, Mine),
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

    private static async Task<(IPlaywright, IBrowser, IPage)> OpenAdminAsync(Fake fake, int width = 1500, ColorScheme scheme = ColorScheme.Light)
    {
        var p = await OpenAsync(fake, "/admin/index.html", width, scheme);
        await p.Page.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached });
        await p.Page.WaitForFunctionAsync("() => !!window.Quill");
        return p;
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static Task<string> FocusedAsync(IPage page) =>
        page.EvaluateAsync<string>("() => { const a = document.activeElement; return a.id || a.textContent.trim(); }");

    private static async Task OpenUserPanelAsync(IPage page)
    {
        await page.EvaluateAsync("() => act('tab', 'users')");
        await page.ClickAsync("[data-a=useropen][data-v=u1]");
        await page.WaitForSelectorAsync("#user-panel");
    }

    [Fact]
    public async Task The_dialog_has_a_name_the_focus_on_the_safe_button_Tab_round_inside_and_Escape_changes_nothing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAdminAsync(fake);
        try
        {
            var page = p.Item3;
            await OpenUserPanelAsync(page);
            await page.ClickAsync("#user-panel button[data-a=userblock]");
            var d = page.Locator(AppDialogs.Open);
            await d.WaitForAsync();
            // The name and the description, as an alertdialog that is modal (the rest of the page is inert).
            Assert.Equal("alertdialog", await d.GetAttributeAsync("role"));
            Assert.Equal("Gebruiker blokkeren", await page.EvaluateAsync<string>("() => document.getElementById(document.querySelector('dialog[open]').getAttribute('aria-labelledby')).textContent"));
            Assert.StartsWith("Deze gebruiker blokkeren?", await page.EvaluateAsync<string>("() => document.getElementById(document.querySelector('dialog[open]').getAttribute('aria-describedby')).textContent"));
            Assert.True(await page.EvaluateAsync<bool>("() => document.querySelector('dialog[open]').matches(':modal')"));
            Assert.Equal(["Blokkeren", "Annuleren"], await AppDialogs.ButtonsAsync(page));
            // The first focus on the safe button; Tab and Shift+Tab stay inside the dialog.
            Assert.Equal("Annuleren", await FocusedAsync(page));
            await page.Keyboard.PressAsync("Tab");
            Assert.Equal("Blokkeren", await FocusedAsync(page));
            await page.Keyboard.PressAsync("Tab");
            Assert.Equal("Annuleren", await FocusedAsync(page));
            await page.Keyboard.PressAsync("Shift+Tab");
            Assert.Equal("Blokkeren", await FocusedAsync(page));
            await page.Keyboard.PressAsync("Shift+Tab");
            Assert.Equal("Annuleren", await FocusedAsync(page));
            // The page behind it cannot be used: a click on the menu does not open another page.
            await page.Mouse.ClickAsync(40, 200);
            Assert.True(await d.IsVisibleAsync());
            // Escape = Annuleren: nothing is sent, the panel stays (Escape does not close it), the focus back on Blokkeren.
            await page.Keyboard.PressAsync("Escape");
            await page.Locator("dialog.app-dialog").WaitForAsync(new() { State = WaitForSelectorState.Detached });
            Assert.DoesNotContain(fake.Sent, s => s.Path.EndsWith("/block"));
            Assert.True(await page.Locator("#user-panel").IsVisibleAsync());
            await page.WaitForFunctionAsync("() => document.activeElement.matches('#user-panel button[data-a=userblock]')");

            // Blokkeren: the request goes.
            await page.ClickAsync("#user-panel button[data-a=userblock]");
            await page.RunAndWaitForResponseAsync(() => AppDialogs.AnswerAsync(page, "Blokkeren"), r => r.Url.EndsWith("/api/admin/users/u1/block"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_refused_address_of_a_link_stays_in_the_dialog_and_a_good_one_becomes_the_link()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAdminAsync(fake);
        try
        {
            var page = p.Item3;
            await page.EvaluateAsync("() => act('tab', 'startPage')");
            await page.EvaluateAsync("() => showSub('startPage', 'texts')");
            var editor = page.Locator("#sp-editor .ql-editor");
            var link = page.Locator("#sp-toolbar .ql-link");
            // Without a selection: one sentence and Sluiten.
            await editor.ClickAsync();
            await page.Keyboard.PressAsync("End");
            await link.ClickAsync();
            Assert.Equal(["Sluiten"], await AppDialogs.ButtonsAsync(page));
            Assert.Contains("Selecteer eerst de tekst", (await AppDialogs.AnswerAsync(page, "Sluiten")).Text);

            await editor.ClickAsync();
            await page.Keyboard.TypeAsync("Meer informatie");
            await page.Keyboard.PressAsync("Control+A");
            await link.ClickAsync();
            var input = page.Locator($"{AppDialogs.Open} input");
            await input.WaitForAsync();
            Assert.Equal("https://", await input.InputValueAsync());
            Assert.True(await page.EvaluateAsync<bool>($"() => document.activeElement === document.querySelector('{AppDialogs.Open} input')"));
            await input.FillAsync("ftp://voorbeeld.nl");
            await page.ClickAsync($"{AppDialogs.Open} [data-dialog=ok]");
            // Refused: the same sentence in the dialog, the field marked and with the focus; the dialog stays open.
            await Assertions.Expect(page.Locator($"{AppDialogs.Open} [role=alert]")).ToHaveTextAsync("Alleen adressen die beginnen met https:// of mailto: zijn toegestaan.");
            Assert.Equal("true", await input.GetAttributeAsync("aria-invalid"));
            await input.FillAsync("https://voorbeeld.nl/info");
            await AppDialogs.AnswerAsync(page, "Toevoegen");
            Assert.Equal("https://voorbeeld.nl/info", await page.Locator("#sp-editor .ql-editor a").First.GetAttributeAsync("href"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task On_the_user_page_cancelling_an_appointment_asks_in_the_dialog()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/");
        try
        {
            var page = p.Item3;
            var cancel = page.Locator("button[data-a=cancel]").First;
            await cancel.ClickAsync();
            Assert.Equal(["Ja, annuleren", "Nee, terug"], await AppDialogs.ButtonsAsync(page));
            Assert.Equal("Nee, terug", await FocusedAsync(page));
            var (title, text) = await AppDialogs.AnswerAsync(page, "Nee, terug");
            Assert.Equal("Afspraak annuleren", title);
            Assert.Equal("Weet je zeker dat je deze afspraak wilt annuleren?", text.Trim());
            Assert.DoesNotContain(fake.Sent, s => s.Path.EndsWith("/cancel"));
            await page.WaitForFunctionAsync("() => document.activeElement.matches('button[data-a=cancel]')");

            await page.Locator("button[data-a=cancel]").First.ClickAsync();
            await page.RunAndWaitForResponseAsync(() => AppDialogs.AnswerAsync(page, "Ja, annuleren"), r => r.Url.EndsWith("/cancel"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task On_a_narrow_screen_the_dialog_fits_without_scrolling_sideways()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAdminAsync(fake, 375);
        try
        {
            var page = p.Item3;
            await OpenUserPanelAsync(page);
            await page.ClickAsync("#user-panel button[data-a=userblock]");
            var box = (await page.Locator(AppDialogs.Open).BoundingBoxAsync())!;
            Assert.True(box.X >= 15.5 && box.X + box.Width <= 375 - 15.5, $"dialoog {box.X} tot {box.X + box.Width}");
            Assert.Equal(0, await page.EvaluateAsync<int>("() => { const r = document.querySelector('dialog[open]').getBoundingClientRect(); return [...document.querySelectorAll('dialog[open] *')].filter(e => e.getBoundingClientRect().right > r.right + 1).length; }"));
            Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "dialoog-smal.png") });
            await AppDialogs.AnswerAsync(page, "Annuleren");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData(ColorScheme.Light, "licht")]
    [InlineData(ColorScheme.Dark, "donker")]
    public async Task Screenshots_of_a_question_and_a_warning_while_saving(ColorScheme scheme, string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAdminAsync(fake, 1300, scheme);
        try
        {
            var page = p.Item3;
            await OpenUserPanelAsync(page);
            await page.ClickAsync("#user-panel button[data-a=userblock]");
            await page.Locator(AppDialogs.Open).WaitForAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"dialoog-blokkeren-{name}.png") });
            await AppDialogs.AnswerAsync(page, "Annuleren");
            // A warning while saving, with a list (built by the page itself here: the same function as on Regels).
            _ = page.EvaluateAsync("() => askConfirm({ title: DLG_TXT.overTitle, text: ['Let op: op 2 momenten zijn er dan meer afspraken dan plekken.'], list: ['2026-11-12 09:00: 6 afspraken, 5 plekken', '2026-11-12 09:30: 6 afspraken, 5 plekken'], after: [OVER_TXT.confirmFooter], save: true })");
            await page.Locator(AppDialogs.Open).WaitForAsync();
            Assert.Equal(["Niet opslaan", "Toch opslaan"], await AppDialogs.ButtonsAsync(page));
            Assert.Equal("Niet opslaan", await FocusedAsync(page));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"dialoog-opslaan-{name}.png") });
            await AppDialogs.AnswerAsync(page, "Niet opslaan");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }
}
