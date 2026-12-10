using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The message near the button in Edge, with the real wwwroot files and a simulated server: after an action the message stands
/// directly under the row of the button that was clicked (also a toolbar), a refusal as an alert with the focus on it,
/// a success as a status that stays. For every kind of saving: a refused and a successful attempt.
/// Screenshots in light and dark: bin\...\screenshots\melding-*.png.
/// </summary>
public class MessageNearButtonTests : UiTest
{
    private const string Day = """{"date":"2026-11-09","label":"maandag 9 november 2026","today":"2026-11-09","tomorrow":"2026-11-10","nextWorkday":"2026-11-10","outsideRetention":false,"retentionNote":null,"closed":false,"closedReason":"","empty":false,"filtered":false,"maxAppointments":1000,"services":[{"id":1,"label":"Laptop vervangen (2022)"}],"shown":[{"label":"Laptop vervangen (2022)","count":1}],"invitePossible":false,"inviteNote":null,"unrecorded":{"total":0,"days":[]},"entries":[{"id":"r1","time":"09:00","name":"Jan Voorbeeld","organization":"Organisatie A","service":"Laptop vervangen (2022)","status":"Booked","mark":null,"actions":["Attended","NoShow"],"invite":null,"canInvite":false}]}""";
    private const string LogoPresent = """{"present":true,"maxKb":512,"type":"PNG","size":70,"width":1,"height":1}""";
    // A PNG of 1 by 1 pixel.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private sealed class Fake
    {
        /// <summary>Changing requests to these paths are refused with 400 and a sentence.</summary>
        public HashSet<string> Fail { get; } = new();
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

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(Fake fake, ColorScheme scheme = ColorScheme.Light)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = 1500, Height = 1000 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (fake.Errors) fake.Errors.Add(e); };
        await page.AddInitScriptAsync(AppDialogs.AutoAccept);
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                bool fail;
                lock (fake.Fail) fail = method != "GET" && fake.Fail.Contains(path);
                var (status, body) = fail ? (400, $$"""{"errors":["Geweigerd door de server: {{path}}."],"message":"Geweigerd door de server: {{path}}."}""") : (method, path) switch
                {
                    (_, "/api/auth/me") => (200, """{"name":"Proef","role":"Admin","mustChangePassword":false,"source":"local"}"""),
                    (_, "/api/announcement") => (204, ""),
                    ("GET", "/api/admin/rules") => (200, AdminFrameTests.Rules),
                    ("GET", "/api/admin/overbooked") => (200, """{"overbooked":[]}"""),
                    ("POST", "/api/admin/rules/check") => (200, """{"overbooked":[]}"""),
                    ("GET", "/api/desk/day") => (200, Day),
                    ("POST", "/api/desk/attendance/all") => (200, """{"changed":1}"""),
                    ("GET", "/api/admin/services") => (200, AdminPanelTests.Services),
                    ("GET", "/api/admin/access/values") => (200, "null"),
                    ("POST", "/api/admin/access/check") => (200, "null"),
                    ("GET", "/api/admin/services/1/personal") => (200, "null"),
                    ("GET", "/api/admin/settings") => (200, AdminFrameTests.Settings),
                    ("PUT", "/api/admin/settings") => (200, """{"changes":"gewijzigd"}"""),
                    ("GET", "/api/admin/backup") => (200, AdminFrameTests.Backup),
                    ("GET", "/api/admin/logo") => (200, AdminFrameTests.Logo),
                    ("POST", "/api/admin/logo") => (200, LogoPresent),
                    ("GET", "/api/admin/retention") => (200, TimeFieldTests.Retention),
                    ("GET", "/api/admin/calendar") => (200, AdminFrameTests.Calendar),
                    ("PUT", "/api/admin/calendar") => (200, """{"changes":"gewijzigd","switchedOff":false}"""),
                    ("GET", "/api/admin/calendar/status") => (200, AdminFrameTests.CalendarStatus),
                    ("GET", "/api/admin/calendar/reminders") => (200, ReminderBlockTests.Reminders),
                    ("GET", "/api/admin/calendar/invitation") => (200, AdminFrameTests.Invitation),
                    ("GET", "/api/admin/calendar/dayreport") => (200, AdminFrameTests.DayReport),
                    ("GET", "/api/admin/sso") => (200, AdminFrameTests.Sso),
                    ("PUT", "/api/admin/sso") => (200, """{"changes":"gewijzigd"}"""),
                    ("GET", "/api/admin/start-page") => (200, AdminFrameTests.StartPage),
                    ("GET", "/api/admin/announcement") => (200, AdminFrameTests.Announcement),
                    ("POST", "/api/admin/users/search") => (200, AdminPanelTests.Users),
                    ("GET", "/api/admin/access") => (200, AdminPanelTests.Access),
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
        await page.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached });
        await page.WaitForFunctionAsync("() => !!window.Quill");
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    /// <summary>Opens a page ("page" or "page:tab") the way the menu does.</summary>
    private static async Task GoAsync(IPage page, string where)
    {
        var parts = where.Split(':');
        await page.EvaluateAsync("id => act('tab', id)", parts[0]);
        await page.WaitForSelectorAsync($".nav-item[data-v={parts[0]}][aria-current=page]", new() { State = WaitForSelectorState.Attached });
        if (parts.Length > 1) await page.EvaluateAsync("([pg, sub]) => showSub(pg, sub)", new[] { parts[0], parts[1] });
    }

    /// <summary>Where the message stands: right after the row of the button, the role, and whether it has the focus.</summary>
    private sealed record Placed(bool AfterRow, bool SamePanel, string Role, bool Focused, string Text, bool Visible);

    private static async Task<Placed> ClickAsync(IPage page, string button)
    {
        // The message of the previous action goes first, so the wait below sees the new one.
        await page.EvaluateAsync("() => document.querySelectorAll('[data-msg]').forEach(x => x.remove())");
        await page.ClickAsync(button);
        await page.WaitForSelectorAsync("[data-msg]:visible");
        var r = await page.EvaluateAsync<System.Text.Json.JsonElement>("""
            sel => {
              const b = document.querySelector(sel) || null;
              const m = [...document.querySelectorAll("[data-msg]")].find(x => !x.closest("[hidden]"));
              const row = b && (b.closest(".toolbar") || b.closest(".row"));
              const panel = x => x && x.closest(".subpanel, .side-panel, .admin-content");
              return { afterRow: !!row && m.previousElementSibling === row, samePanel: !!b && panel(b) === panel(m),
                       role: m.getAttribute("role"), focused: document.activeElement === m, text: m.textContent,
                       visible: m.offsetParent !== null };
            }
            """, button);
        return new Placed(r.GetProperty("afterRow").GetBoolean(), r.GetProperty("samePanel").GetBoolean(), r.GetProperty("role").GetString()!,
            r.GetProperty("focused").GetBoolean(), r.GetProperty("text").GetString()!, r.GetProperty("visible").GetBoolean());
    }

    private static async Task<bool> StillThereAsync(IPage page, string text)
    {
        await page.WaitForTimeoutAsync(1500);
        return await page.Locator("[data-msg]", new() { HasTextString = text }).IsVisibleAsync();
    }

    /// <summary>Each kind of saving: the page, the button, the path the server refuses, and whether the button is still there after a success.</summary>
    public static TheoryData<string, string, string, string?> Cases => new()
    {
        { "rules", "button[data-a=save]", "/api/admin/rules", "button[data-a=save]" },
        { "startPage:texts", "button[data-a=spsave]", "/api/admin/start-page", "button[data-a=spsave]" },
        { "settings:general", "button[data-a=settingssave]", "/api/admin/settings", "button[data-a=settingssave]" },
        { "sso:connection", "#panel-sso-connection button[data-a=ssosave]", "/api/admin/sso", "#panel-sso-connection button[data-a=ssosave]" },
        { "sso:claims", "#panel-sso-claims button[data-a=ssosave]", "/api/admin/sso", "#panel-sso-claims button[data-a=ssosave]" },
        { "sso:sessions", "#panel-sso-sessions button[data-a=ssosave]", "/api/admin/sso", "#panel-sso-sessions button[data-a=ssosave]" },
        { "calendar:connection", "#panel-calendar-connection button[data-a=calsave]", "/api/admin/calendar", null },
        { "calendar:text", "#panel-calendar-text button[data-a=calsave]", "/api/admin/calendar", null },
        { "users:access", "button[data-a=orgsave]", "/api/admin/access", "button[data-a=orgsave]" },
        { "users:access", "button[data-a=sepsave]", "/api/admin/access/separator", "button[data-a=sepsave]" },
        { "day", "#d-all", "/api/desk/attendance/all", "#d-all" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_refused_and_a_successful_save_stand_under_the_button(string where, string button, string path, string? after)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, where);
            lock (fake.Fail) fake.Fail.Add(path);
            var refused = await ClickAsync(p.Page, button);
            Assert.Equal("alert", refused.Role);
            Assert.True(refused.Focused, $"{where}: de focus staat niet op de melding");
            Assert.Contains(path, refused.Text);
            // Agenda en e-mail keeps its own place in the chosen tab (near the buttons); elsewhere right under the row.
            if (where.StartsWith("calendar")) Assert.True(refused.SamePanel, $"{where}: de melding staat niet in het tabblad van de knop");
            else Assert.True(refused.AfterRow, $"{where}: de melding staat niet direct onder de rij met de knop");

            lock (fake.Fail) fake.Fail.Clear();
            var ok = await ClickAsync(p.Page, button);
            Assert.Equal("status", ok.Role);
            Assert.False(ok.Focused);
            if (where.StartsWith("calendar")) Assert.True(ok.SamePanel);
            else if (after != null) Assert.True(ok.AfterRow, $"{where}: de succesmelding staat niet onder de rij met de knop");
            Assert.True(await StillThereAsync(p.Page, ok.Text), $"{where}: de succesmelding blijft niet staan");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_service_save_stands_under_the_button_and_the_success_under_the_toolbar()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "services");
            await p.Page.ClickAsync("[data-a=editsvc][data-v='1']");
            await p.Page.WaitForSelectorAsync("#svc-panel");
            lock (fake.Fail) fake.Fail.Add("/api/admin/services/1");
            var refused = await ClickAsync(p.Page, "button[data-a=savesvc]");
            Assert.Equal("alert", refused.Role);
            Assert.True(refused.Focused);
            Assert.True(refused.AfterRow, "de melding staat niet onder de knoppen van het paneel");

            lock (fake.Fail) fake.Fail.Clear();
            await p.Page.ClickAsync("button[data-a=savesvc]");
            await p.Page.WaitForSelectorAsync("[data-msg][role=status]");
            // The panel closes: the message stands under the toolbar above the list.
            Assert.True(await p.Page.EvaluateAsync<bool>("() => document.querySelector('[data-msg]').previousElementSibling === document.querySelector('[role=toolbar]')"));
            Assert.True(await StillThereAsync(p.Page, "opgeslagen"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_logo_without_a_file_marks_the_field_and_a_saved_logo_says_so_under_the_button()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "settings:logo");
            var refused = await ClickAsync(p.Page, "button[data-a=logosave]");
            Assert.Equal("alert", refused.Role);
            Assert.True(refused.Focused);
            Assert.True(refused.AfterRow);
            Assert.Equal("true", await p.Page.GetAttributeAsync("#lg-file", "aria-invalid"));
            Assert.Contains("page-msg", await p.Page.GetAttributeAsync("#lg-file", "aria-describedby"));

            lock (fake.Fail) fake.Fail.Add("/api/admin/logo");
            await p.Page.SetInputFilesAsync("#lg-file", new FilePayload { Name = "logo.png", MimeType = "image/png", Buffer = Png });
            refused = await ClickAsync(p.Page, "button[data-a=logosave]");
            Assert.Equal("alert", refused.Role);
            Assert.True(refused.AfterRow);
            Assert.Null(await p.Page.GetAttributeAsync("#lg-file", "aria-invalid"));   // the server refused: no field code

            lock (fake.Fail) fake.Fail.Clear();
            await p.Page.SetInputFilesAsync("#lg-file", new FilePayload { Name = "logo.png", MimeType = "image/png", Buffer = Png });
            var ok = await ClickAsync(p.Page, "button[data-a=logosave]");
            Assert.Equal("status", ok.Role);
            Assert.True(ok.AfterRow);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Another_page_from_the_menu_keeps_the_message_at_the_top()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            // A failing load of a page (from the menu): the message stands at the top of the page.
            await p.Page.RouteAsync("**/api/admin/auditlog/search", r => r.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = """{"errors":["Laden mislukt."]}""" }));
            await p.Page.ClickAsync(".nav-item[data-v=audit]");
            await p.Page.WaitForSelectorAsync("[data-msg]");
            Assert.True(await p.Page.EvaluateAsync<bool>("() => document.querySelector('.admin-content').firstElementChild.matches('[data-msg][role=alert]')"));
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData(ColorScheme.Light, "licht")]
    [InlineData(ColorScheme.Dark, "donker")]
    public async Task Screenshots_of_a_refused_and_a_successful_save(ColorScheme scheme, string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, scheme);
        try
        {
            foreach (var (where, button, path) in new[] { ("rules", "button[data-a=save]", "/api/admin/rules"), ("settings:general", "button[data-a=settingssave]", "/api/admin/settings") })
            {
                await GoAsync(p.Page, where);
                lock (fake.Fail) fake.Fail.Add(path);
                await ClickAsync(p.Page, button);
                var shot = where.Split(':')[0];
                await p.Page.Locator("#page-msg").ScrollIntoViewIfNeededAsync();
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"melding-{shot}-geweigerd-{name}.png") });
                lock (fake.Fail) fake.Fail.Clear();
                await ClickAsync(p.Page, button);
                await p.Page.Locator("#page-msg").ScrollIntoViewIfNeededAsync();
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"melding-{shot}-gelukt-{name}.png") });
            }
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }
}
