using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The frame of the admin in Edge, with the real wwwroot files and a simulated server (no running
/// app): the menu per role, the menu behind "Menu" on a narrow screen, the keyboard, the tabs within a page, input that
/// stays when switching tabs, a save button per tab that saves only that tab, the warnings above the tabs, and
/// screenshots in light and dark (bin\...\screenshots\beheer-*.png).
/// </summary>
public class AdminFrameTests : UiTest
{
    internal const string Rules = """{"options":{"capacity":5,"marginMinutes":5,"openingStart":"08:30","openingEnd":"17:00","minDaysAhead":1,"maxWeeksAhead":9,"leadTimeMinutes":0,"holdMinutes":10,"breaks":[],"closedDates":[]},"overrides":[]}""";
    internal const string Day = """{"date":"2026-11-09","label":"maandag 9 november 2026","today":"2026-11-09","tomorrow":"2026-11-10","nextWorkday":"2026-11-10","outsideRetention":false,"retentionNote":null,"closed":false,"closedReason":"","empty":true,"filtered":false,"maxAppointments":1000,"services":[],"shown":[],"invitePossible":true,"inviteNote":null,"unrecorded":{"total":0,"days":[]},"entries":[]}""";
    internal const string ReportDefaults = """{"today":"2026-11-09","week":"2026-11-09","progressFrom":"2026-10-01","progressTo":"2026-12-31","noShowFrom":"2026-10-10","noShowTo":"2026-11-09","maxRows":1000}""";
    internal const string Settings = """{"localLogin":true,"canDisableLocalLogin":false,"ipRanges":["0.0.0.0"],"noRestriction":true,"warnNoRestriction":true,"organizationName":"Reserveringssysteem","timeZone":"Europe/Amsterdam","timeZones":[{"id":"Europe/Amsterdam","name":"Amsterdam"}],"clientIp":"192.0.2.10","clientIpAllowed":true,"maxRanges":50,"maxNameLength":80,"appUrl":"https://deskslot.example.nl/","appUrlExample":"https://deskslot.example.nl/","appUrlMax":200,"appUrlEmpty":null,"appUrlWarning":"Het webadres van de app (https://deskslot.example.nl/) is niet de naam waarop je dit beheer gebruikt (localhost). De links in de e-mails en de aanmelding met SSO moeten dezelfde naam gebruiken.","version":{"app":"0.1.0","commit":"fa0e8da0123456789","runtime":".NET 10.0.14"}}""";
    internal const string Backup = """{"enabled":true,"time":"01:30","dailyRetentionDays":14,"copyRetentionDays":30,"lastAttempt":"2026-11-07 01:30","lastOk":true,"lastReason":null,"lastSuccess":"2026-11-07 01:30","lastFile":"app-daily-20261107-013000.db","next":"2026-11-10 01:30","retryAt":null,"retriesDone":0,"maxRetries":3,"running":false,"warnOld":true,"warnOff":false,"files":[],"listProblem":null,"limits":{"minDaily":1,"maxDaily":90,"minCopies":1,"maxCopies":365}}""";
    internal const string Logo = """{"present":false,"maxKb":512}""";
    internal const string Calendar = """{"enabled":true,"kind":"ExchangeOnPremises","kinds":[{"id":"ExchangeOnPremises","name":"Exchange on-premises (EWS)"}],"serviceUrl":"https://mail.voorbeeld.nl/EWS/Exchange.asmx","urlExample":"https://mail.voorbeeld.nl/EWS/Exchange.asmx","mailbox":"balie@voorbeeld.nl","kerberosOnly":true,"allowedDomains":["voorbeeld.nl"],"location":"","category":"Reservering Servicedesk","pendingFuture":0,"maxDomains":50,"development":false,"devEmailDomain":null,"traceFolder":null,"appointmentText":"<p>Oude tekst</p>","defaultTemplate":"<p>x</p>","placeholders":["naam"],"appUrl":"https://deskslot.example.nl/","appUrlExample":"https://deskslot.example.nl/"}""";
    internal const string CalendarStatus = """{"pausedUntil":"2026-11-09 10:15","pauseReason":"De naam mail.voorbeeld.nl is niet gevonden in DNS.","lastSuccess":null,"pending":2,"failed":[],"warnings":[]}""";
    internal const string Blocked = "Het serviceaccount mag niet versturen als de balie-postbus.";
    internal const string Invitation = """{"text":"","defaultTemplate":"<p>x</p>","note":null}""";
    internal const string DayReport = """{"enabled":false,"recipients":[],"sendTime":"16:00","for":"NextWorkday","subject":"[DeskSlot] Afspraken voor {dag} {datum}","text":"","defaultTemplate":"<p>x</p>","defaultSubject":"x","maxRecipients":10,"status":{"lastDate":null,"lastState":null,"lastSent":null,"lastReason":null,"lastRecipients":0,"next":null,"nextReport":null,"notPossible":null}}""";
    internal const string Sso = """{"options":{"enabled":false,"authority":"https://adfs.example.nl/adfs","clientId":"proef-client","scopes":"openid profile email","usePkce":true,"providerSignOut":true,"claimKey":"sub","claimEmail":"email","claimDisplayName":"name","claimOrganisation":"","claimDepartment":"","claimUsername":"","requireEmail":true,"sessionHours":8,"privilegedSessionHours":8,"idleMinutes":30,"signInMode":"Keuzescherm"},"secret":"set","state":"Off","problem":null,"fromConfiguration":false,"linkedUsers":3,"testedAuthority":"https://adfs.example.nl/adfs","callbackUrl":"https://deskslot.example.nl/signin-oidc","postLogoutUrl":"https://deskslot.example.nl/","endSession":true,"limits":{"maxHours":24,"minIdle":5,"maxIdle":480}}""";
    internal const string Topdesk = """{"address":"https://topdesk.example.nl","loginName":"api-deskslot","password":"set","configured":true,"tested":null,"waitUntil":null}""";
    internal const string TopdeskTest = """{"ok":false,"note":"De test leest alleen; er wordt niets gewijzigd in TOPdesk.","steps":[{"name":"a. Adres en account","status":"Ok","text":"https://topdesk.example.nl, loginnaam api-deskslot."},{"name":"e. Aanmelden bij de API","status":"Failed","text":"Aanmelden geweigerd (401)."}]}""";
    internal const string StartPage = """{"current":{"title":"Afspraak maken","subtitle":"","body":""},"versions":[{"number":1,"time":"2026-11-09 08:00","who":"Beheerder","action":"gewijzigd","title":"Afspraak maken","subtitle":"","body":""}]}""";
    internal const string Announcement = """{"enabled":false,"level":"Info","text":"","from":null,"until":null,"activeNow":false,"today":"2026-11-09","maxLength":300,"levels":["Info","Warning","Outage"]}""";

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
        public string Role { get; init; } = "Admin";
        public bool SsoConfirm { get; set; }
        /// <summary>The PUT of TOPdesk answers as after another address with the filter on.</summary>
        public bool TopdeskAddressChanged { get; set; }
        public bool SsoAddressChanged { get; set; }
        public List<(string Method, string Path, string Body)> Sent { get; } = new();
        public List<string> Errors { get; } = new();
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(Fake fake, int width = 1300, ColorScheme scheme = ColorScheme.Light, int height = 900)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = width, Height = height } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (fake.Errors) fake.Errors.Add(e); };
        // A refused request (the 409 of the SSO question) is logged by the browser; that is not an error of the page.
        page.Console += (_, m) => { if (m.Type == "error" && !m.Text.StartsWith("Failed to load resource")) lock (fake.Errors) fake.Errors.Add(m.Text); };
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                if (method != "GET") lock (fake.Sent) fake.Sent.Add((method, path, route.Request.PostData ?? ""));
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (200, $$"""{"name":"Proef","role":"{{fake.Role}}","mustChangePassword":false,"source":"local"}"""),
                    (_, "/api/announcement") => (204, ""),
                    ("GET", "/api/admin/rules") => (200, Rules),
                    ("GET", "/api/admin/overbooked") => (200, """{"overbooked":[]}"""),
                    ("GET", "/api/desk/day") => (200, Day),
                    ("GET", "/api/desk/reports") => (200, ReportDefaults),
                    ("GET", "/api/admin/settings") => (200, Settings),
                    ("GET", "/api/admin/backup") => (200, Backup),
                    ("GET", "/api/admin/logo") => (200, Logo),
                    ("GET", "/api/admin/retention") => (200, TimeFieldTests.Retention),
                    ("GET", "/api/admin/calendar") => (200, Calendar),
                    ("PUT", "/api/admin/calendar") => (200, """{"changes":"gewijzigd","switchedOff":false}"""),
                    ("GET", "/api/admin/calendar/status") => (200, CalendarStatus),
                    ("GET", "/api/admin/calendar/reminders") => (200, ReminderBlockTests.Reminders.Replace("\"blocked\":null", $"\"blocked\":\"{Blocked}\"")),
                    ("GET", "/api/admin/calendar/invitation") => (200, Invitation),
                    ("GET", "/api/admin/calendar/dayreport") => (200, DayReport),
                    ("GET", "/api/admin/sso") => (200, Sso),
                    ("PUT", "/api/admin/sso") when fake.SsoConfirm && !(route.Request.PostData ?? "").Contains("\"confirmIdentityChange\":true") =>
                        (409, """{"error":"ConfirmIdentityChange","linkedUsers":3,"message":"Er zijn 3 gebruikers gekoppeld aan de huidige sleutelclaim."}"""),
                    ("PUT", "/api/admin/sso") when fake.SsoAddressChanged =>
                        (200, $$"""{"changes":"gewijzigd","secretWiped":true,"turnedOff":true,"message":"{{DeskSlot.Core.SsoPortalTexts.SecretWipedAddress}}"}"""),
                    ("PUT", "/api/admin/sso") => (200, """{"changes":"gewijzigd"}"""),
                    ("GET", "/api/admin/topdesk") => (200, Topdesk),
                    ("PUT", "/api/admin/topdesk") when fake.TopdeskAddressChanged =>
                        (200, $$"""{"changes":"gewijzigd","passwordWiped":true,"message":"Het adres is gewijzigd: het opgeslagen applicatiewachtwoord is gewist.","filterOff":true}"""),
                    ("PUT", "/api/admin/topdesk") => (200, """{"changes":"gewijzigd","passwordWiped":false,"message":null}"""),
                    ("POST", "/api/admin/topdesk/test") => (200, TopdeskTest),
                    ("GET", "/api/admin/start-page") => (200, StartPage),
                    ("GET", "/api/admin/announcement") => (200, Announcement),
                    ("POST", "/api/admin/auditlog/search") => (200, AuditLogTabTests.Empty),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var file = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = file.EndsWith(".js") ? "text/javascript" : file.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(file), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached });
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static async Task GoAsync(IPage page, string id)
    {
        await page.ClickAsync($".nav-item[data-v={id}]");
        await page.WaitForSelectorAsync($".nav-item[data-v={id}][aria-current=page]", new() { State = WaitForSelectorState.Attached });
    }

    private static async Task<List<string>> TabsAsync(IPage page) => (await page.Locator("[role=tab]").AllInnerTextsAsync()).ToList();

    private static Task<bool> PanelVisibleAsync(IPage page, string pageId, string tab) => page.Locator($"#panel-{pageId}-{tab}").IsVisibleAsync();

    [Fact]
    public async Task An_admin_sees_four_groups_and_starts_on_Afspraken()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var p = await OpenAsync(fake, scheme: scheme);
            try
            {
                Assert.Equal(["Dagelijks werk", "Inrichting", "Koppelingen", "Beheer"], await p.Page.Locator(".nav-group-label").AllTextContentsAsync());
                Assert.Equal(["Afspraken", "Rapporten", "Overzicht en export", "Campagnes", "Diensten", "Regels en capaciteit", "Startpagina", "SSO", "Agenda en e-mail",
                    "TOPdesk", "Gebruikers", "Instellingen", "Auditlog", "Gegevensoverzicht"], await p.Page.Locator(".nav-item").AllInnerTextsAsync());
                // Everyone starts on Afspraken; the chosen page is marked with aria-current (and bold, a bar).
                Assert.Equal("day", await p.Page.GetAttributeAsync(".nav-item[aria-current=page]", "data-v"));
                Assert.Equal(1, await p.Page.Locator(".nav-item[aria-current]").CountAsync());
                Assert.Equal("700", await p.Page.EvalOnSelectorAsync<string>(".nav-item[aria-current=page]", "e => getComputedStyle(e).fontWeight"));
                Assert.Equal("16px", await p.Page.EvalOnSelectorAsync<string>(".nav-item", "e => getComputedStyle(e).fontSize"));
                // Uitloggen in the header, with the same text as before.
                Assert.True(await p.Page.Locator("header #logout").IsVisibleAsync());
                Assert.Equal("Uitloggen", (await p.Page.InnerTextAsync("header #logout")).Trim());
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-menu-beheerder-{(scheme == ColorScheme.Dark ? "donker" : "licht")}.png") });
            }
            finally { await CloseAsync(p); }
        }
        Assert.Empty(fake.Errors);
    }

    [Fact]
    public async Task Desk_staff_see_only_Afspraken_and_Rapporten()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { Role = "Desk" };
        var p = await OpenAsync(fake);
        try
        {
            Assert.Equal(["Dagelijks werk"], await p.Page.Locator(".nav-group-label").AllTextContentsAsync());
            Assert.Equal(["Afspraken", "Rapporten"], await p.Page.Locator(".nav-item").AllInnerTextsAsync());
            await GoAsync(p.Page, "reports");
            Assert.Equal("Rapporten", (await p.Page.InnerTextAsync("h1")).Trim());
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-menu-balie-licht.png") });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    // From 900 pixels the menu stays in view while a long page scrolls; the header scrolls away.
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1366, 768)]
    public async Task The_menu_stays_in_view_while_a_long_page_scrolls(int width, int height)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var p = await OpenAsync(fake, width, scheme, height);
            try
            {
                await GoAsync(p.Page, "calendar");
                await p.Page.ClickAsync("#tab-calendar-reminders");
                Assert.True(await p.Page.EvaluateAsync<bool>($"() => document.documentElement.scrollHeight > {height} + 400"));
                await p.Page.EvaluateAsync("() => window.scrollTo(0, document.documentElement.scrollHeight)");
                await p.Page.WaitForFunctionAsync("() => window.scrollY > 300");
                // The header has scrolled away, the menu has not.
                var header = await p.Page.Locator("header").BoundingBoxAsync();
                Assert.True(header!.Y + header.Height <= 0);
                // With the page Campagnes the menu is taller than 720 - 62 pixels: then the menu scrolls by
                // itself (its own scroll bar), the page does not move.
                var y = await p.Page.EvaluateAsync<double>("() => window.scrollY");
                await p.Page.EvaluateAsync("() => { const m = document.querySelector('.admin-side'); m.scrollTop = m.scrollHeight; }");
                Assert.Equal(y, await p.Page.EvaluateAsync<double>("() => window.scrollY"));
                var item = await p.Page.Locator(".nav-item[data-v=audit]").BoundingBoxAsync();
                Assert.True(item!.Y >= 0 && item.Y + item.Height <= height, $"menu at {item.Y}");
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-menu-vast-{width}-{(scheme == ColorScheme.Dark ? "donker" : "licht")}.png") });
                // A click at that place (without scrolling first) opens the page.
                await p.Page.Mouse.ClickAsync(item.X + item.Width / 2, item.Y + item.Height / 2);
                await p.Page.WaitForSelectorAsync(".nav-item[data-v=audit][aria-current=page]", new() { State = WaitForSelectorState.Attached });
                Assert.Equal("Auditlog", (await p.Page.InnerTextAsync("h1")).Trim());
            }
            finally { await CloseAsync(p); }
        }
        Assert.Empty(fake.Errors);
    }

    [Fact]
    public async Task On_a_low_screen_the_menu_scrolls_by_itself()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, 1280, ColorScheme.Light, 500);
        try
        {
            var side = p.Page.Locator(".admin-side");
            Assert.True(await side.EvaluateAsync<bool>("e => e.scrollHeight > e.clientHeight"));
            Assert.True(await side.EvaluateAsync<bool>("e => e.getBoundingClientRect().height <= window.innerHeight"));
            await side.EvaluateAsync("e => e.scrollTop = e.scrollHeight");
            var last = await p.Page.Locator(".nav-item[data-v=privacy]").BoundingBoxAsync();
            Assert.True(last!.Y >= 0 && last.Y + last.Height <= 500, $"last item at {last.Y}");
            // The item itself is at that place (nothing covers it), so a click reaches it.
            Assert.Equal("privacy", await p.Page.EvaluateAsync<string>($"() => document.elementFromPoint({last.X + last.Width / 2}, {last.Y + last.Height / 2})?.closest('.nav-item')?.dataset.v"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-menu-laag.png") });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task On_a_narrow_screen_the_menu_is_behind_a_button_and_Escape_closes_it()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, width: 375);
        try
        {
            var toggle = p.Page.Locator("#menu-toggle");
            Assert.True(await toggle.IsVisibleAsync());
            Assert.Equal("false", await toggle.GetAttributeAsync("aria-expanded"));
            Assert.Equal("admin-nav", await toggle.GetAttributeAsync("aria-controls"));
            Assert.False(await p.Page.Locator("#admin-nav").IsVisibleAsync());
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-smal-dicht.png") });

            await toggle.ClickAsync();
            Assert.Equal("true", await toggle.GetAttributeAsync("aria-expanded"));
            Assert.True(await p.Page.Locator("#admin-nav").IsVisibleAsync());
            Assert.Equal("day", await p.Page.EvaluateAsync<string>("() => document.activeElement.dataset.v"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-smal-open.png") });

            await p.Page.Keyboard.PressAsync("Escape");
            Assert.Equal("false", await toggle.GetAttributeAsync("aria-expanded"));
            Assert.False(await p.Page.Locator("#admin-nav").IsVisibleAsync());
            Assert.Equal("menu-toggle", await p.Page.EvaluateAsync<string>("() => document.activeElement.id"));

            // Choosing a page closes the menu again.
            await toggle.ClickAsync();
            await GoAsync(p.Page, "rules");
            Assert.False(await p.Page.Locator("#admin-nav").IsVisibleAsync());
            Assert.False(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_keyboard_opens_a_page_and_the_arrow_keys_choose_a_tab()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await p.Page.FocusAsync(".nav-item[data-v=settings]");
            await p.Page.Keyboard.PressAsync("Enter");
            await p.Page.WaitForSelectorAsync(".nav-item[data-v=settings][aria-current=page]");
            Assert.Equal(["Algemeen", "Logo", "Back-up", "Bewaartermijn"], await TabsAsync(p.Page));
            Assert.Equal("true", await p.Page.GetAttributeAsync("#tab-settings-general", "aria-selected"));
            Assert.Equal(1, await p.Page.Locator("[role=tab][tabindex='0']").CountAsync());

            await p.Page.FocusAsync("#tab-settings-general");
            await p.Page.Keyboard.PressAsync("ArrowRight");
            Assert.Equal("tab-settings-logo", await p.Page.EvaluateAsync<string>("() => document.activeElement.id"));
            Assert.True(await PanelVisibleAsync(p.Page, "settings", "logo"));
            Assert.False(await PanelVisibleAsync(p.Page, "settings", "general"));
            await p.Page.Keyboard.PressAsync("End");
            Assert.True(await PanelVisibleAsync(p.Page, "settings", "retention"));
            await p.Page.Keyboard.PressAsync("ArrowRight");   // wraps around
            Assert.True(await PanelVisibleAsync(p.Page, "settings", "general"));
            await p.Page.Keyboard.PressAsync("ArrowLeft");
            Assert.True(await PanelVisibleAsync(p.Page, "settings", "retention"));
            await p.Page.Keyboard.PressAsync("Home");
            Assert.True(await PanelVisibleAsync(p.Page, "settings", "general"));
            Assert.Equal("tabpanel", await p.Page.GetAttributeAsync("#panel-settings-general", "role"));
            Assert.Equal("tab-settings-general", await p.Page.GetAttributeAsync("#panel-settings-general", "aria-labelledby"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_pages_have_their_tabs_and_the_warnings_stand_above_them_on_every_tab()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var p = await OpenAsync(fake, scheme: scheme);
            var mode = scheme == ColorScheme.Dark ? "donker" : "licht";
            try
            {
                await GoAsync(p.Page, "settings");
                foreach (var tab in new[] { "general", "logo", "backup", "retention" })
                {
                    await p.Page.ClickAsync($"#tab-settings-{tab}");
                    Assert.True(await p.Page.Locator("#i-ranges-warn").IsVisibleAsync());
                    Assert.True(await p.Page.Locator("#b-warn").IsVisibleAsync());
                }
                Assert.Equal(0, await p.Page.Locator("#backup-form .warn").CountAsync());   // moved, not doubled
                await p.Page.ClickAsync("#tab-settings-general");
                Assert.True(await p.Page.Locator("#i-version").IsVisibleAsync());   // Versie at the bottom of Algemeen
                // Webadres van de app on Algemeen, with the warning about another host name (a status, no block).
                Assert.Equal("https://deskslot.example.nl/", await p.Page.InputValueAsync("#panel-settings-general #i-appurl"));
                Assert.Equal("status", await p.Page.GetAttributeAsync("#panel-settings-general #i-appurl-warn", "role"));
                Assert.Contains("(localhost)", await p.Page.InnerTextAsync("#i-appurl-warn"));
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-instellingen-{mode}.png"), FullPage = true });

                await GoAsync(p.Page, "calendar");
                Assert.Equal(["Overzicht", "Verbinding", "Afspraaktekst", "Herinneringen", "Opnieuw uitnodigen", "Annuleren door de balie", "Dagrapport", "Meldingen"], await TabsAsync(p.Page));
                foreach (var tab in new[] { "overview", "connection", "text", "reminders", "invitation", "cancellation", "dayreport", "alerts" })
                {
                    await p.Page.ClickAsync($"#tab-calendar-{tab}");
                    Assert.True(await p.Page.Locator("#c-paused").IsVisibleAsync());
                    Assert.True(await p.Page.Locator("#rem-blocked").IsVisibleAsync());
                }
                Assert.Equal(1, await p.Page.Locator("#rem-blocked").CountAsync());
                // Webadres van de app is no longer a field here, only a sentence with the value and where to change it.
                Assert.Equal(0, await p.Page.Locator("#c-appurl").CountAsync());
                Assert.Contains("https://deskslot.example.nl/", await p.Page.InnerTextAsync("#panel-calendar-connection #c-appurl-now"));
                Assert.Contains("pagina Instellingen, tabblad Algemeen", await p.Page.InnerTextAsync("#c-appurl-now"));
                await p.Page.ClickAsync("#tab-calendar-overview");
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-agenda-{mode}.png"), FullPage = true });

                await GoAsync(p.Page, "sso");
                Assert.Equal(["Verbinding", "Claims", "Sessies en aanmelden"], await TabsAsync(p.Page));
                Assert.Equal(3, await p.Page.Locator("button[data-a=ssosave]").CountAsync());
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-sso-{mode}.png"), FullPage = true });

                await GoAsync(p.Page, "startPage");
                Assert.Equal(["Mededeling", "Teksten", "Vorige versies"], await TabsAsync(p.Page));
                Assert.Empty(fake.Errors);
            }
            finally { await CloseAsync(p); }
        }
    }

    [Fact]
    public async Task Input_stays_when_switching_tabs_and_a_page_from_the_menu_opens_on_its_first_tab()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "settings");
            await p.Page.FillAsync("#i-name", "Nog niet opgeslagen");
            await p.Page.ClickAsync("#tab-settings-backup");
            await p.Page.FillAsync("#b-daily", "21");
            await p.Page.ClickAsync("#tab-settings-general");
            Assert.Equal("Nog niet opgeslagen", await p.Page.InputValueAsync("#i-name"));
            Assert.Equal("21", await p.Page.InputValueAsync("#b-daily"));

            // The chosen tab stays while working on the page; from the menu the page starts on its first tab.
            await p.Page.ClickAsync("#tab-settings-retention");
            await GoAsync(p.Page, "rules");
            await GoAsync(p.Page, "settings");
            Assert.True(await PanelVisibleAsync(p.Page, "settings", "general"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_web_address_is_edited_on_Algemeen_with_the_keyboard_and_saved_with_its_Opslaan()
    {
        // The field on the page Instellingen, tabblad Algemeen, with its label, help and the example.
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "settings");
            Assert.Equal("Webadres van de app", (await p.Page.Locator("label[for=i-appurl]").TextContentAsync())!.Trim());
            Assert.Equal("i-appurl-help", await p.Page.GetAttributeAsync("#i-appurl", "aria-describedby"));
            Assert.Contains("https://deskslot.example.nl/", await p.Page.InnerTextAsync("#i-appurl-help"));

            await p.Page.FocusAsync("#i-appurl");
            await p.Page.Keyboard.PressAsync("Control+A");
            await p.Page.Keyboard.TypeAsync("https://reserveren.voorbeeld.nl/");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#panel-settings-general button[data-a=settingssave]"),
                r => r.Url.EndsWith("/api/admin/settings") && r.Request.Method == "PUT");
            var body = JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/settings").Body)!;
            Assert.Equal("https://reserveren.voorbeeld.nl/", (string)body["appUrl"]!);
            Assert.Equal("Reserveringssysteem", (string)body["organizationName"]!);   // the other fields as before
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Calendar_Opslaan_on_Afspraaktekst_saves_only_the_text_and_keeps_the_typed_url_on_screen()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "calendar");
            await p.Page.ClickAsync("#tab-calendar-connection");
            await p.Page.FillAsync("#c-url", "https://andere.voorbeeld.nl/EWS/Exchange.asmx");
            await p.Page.ClickAsync("#tab-calendar-text");
            await p.Page.ClickAsync("#c-appt-editor .ql-editor");
            await p.Page.Keyboard.PressAsync("Control+A");
            await p.Page.Keyboard.TypeAsync("Nieuwe tekst");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#panel-calendar-text button[data-a=calsave]"), r => r.Url.EndsWith("/api/admin/calendar") && r.Request.Method == "PUT");
            var body = JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/calendar").Body)!;
            Assert.Equal("https://mail.voorbeeld.nl/EWS/Exchange.asmx", (string)body["serviceUrl"]!);   // the saved value
            Assert.Equal("<p>Nieuwe tekst</p>", (string)body["appointmentText"]!);
            Assert.Null(body["appUrl"]);   // Not part of the calendar settings any more
            Assert.Equal("voorbeeld.nl", (string)body["allowedDomains"]![0]!);
            // The message stands in the tab where was saved; the typed URL is still on the screen (not saved).
            await p.Page.WaitForSelectorAsync("#panel-calendar-text #c-msg");
            Assert.Equal(1, await p.Page.Locator("#c-msg").CountAsync());
            Assert.Equal("https://andere.voorbeeld.nl/EWS/Exchange.asmx", await p.Page.InputValueAsync("#c-url"));

            // And the other way round: Opslaan on Verbinding sends the saved text, not an edited one.
            await p.Page.ClickAsync("#tab-calendar-connection");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#panel-calendar-connection button[data-a=calsave]"), r => r.Url.EndsWith("/api/admin/calendar") && r.Request.Method == "PUT");
            body = JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/calendar").Body)!;
            Assert.Equal("https://andere.voorbeeld.nl/EWS/Exchange.asmx", (string)body["serviceUrl"]!);
            Assert.Equal("<p>Oude tekst</p>", (string)body["appointmentText"]!);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Sso_Opslaan_on_Claims_saves_only_the_claims_and_asks_there_after_another_key_claim()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { SsoConfirm = true };
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "sso");
            await p.Page.FillAsync("#o-authority", "https://andere.example.nl/adfs");
            await p.Page.FillAsync("#o-secret", "geheim-dat-niet-mee-mag");
            await p.Page.ClickAsync("#tab-sso-claims");
            await p.Page.FillAsync("#o-ckey", "objectguid");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#panel-sso-claims button[data-a=ssosave]"), r => r.Url.EndsWith("/api/admin/sso"));
            // The question after another key claim stands on Claims.
            await p.Page.WaitForSelectorAsync("#panel-sso-claims button[data-a=ssosaveconfirm]");
            Assert.True(await PanelVisibleAsync(p.Page, "sso", "claims"));
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#panel-sso-claims button[data-a=ssosaveconfirm]"), r => r.Url.EndsWith("/api/admin/sso"));
            var body = JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/sso").Body)!;
            Assert.True((bool)body["confirmIdentityChange"]!);
            Assert.Equal("objectguid", (string)body["options"]!["claimKey"]!);
            Assert.Equal("https://adfs.example.nl/adfs", (string)body["options"]!["authority"]!);   // the saved value
            Assert.Equal("", (string?)body["clientSecret"] ?? "");                                  // the secret only from Verbinding
            Assert.Equal(8, (int)body["options"]!["sessionHours"]!);
            // The unsaved address is still on the screen.
            Assert.Equal("https://andere.example.nl/adfs", await p.Page.InputValueAsync("#o-authority"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Sso_another_address_says_the_secret_is_wiped_and_sso_is_off()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { SsoAddressChanged = true };
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "sso");
            await p.Page.FillAsync("#o-authority", "https://andere.example.nl/adfs");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#panel-sso-connection button[data-a=ssosave]"),
                r => r.Url.EndsWith("/api/admin/sso") && r.Request.Method == "PUT");
            await p.Page.WaitForSelectorAsync("[role=status]:has-text('SSO staat uit. Zet het weer aan na een geslaagde verbindingstest met het nieuwe adres.')");
            Assert.Contains(DeskSlot.Core.SsoPortalTexts.SecretWipedAddress, await p.Page.InnerTextAsync("[role=status]:has-text('geslaagde verbindingstest met het nieuwe adres')"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Topdesk_saves_without_sending_the_stored_password_and_shows_the_test()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "topdesk");
            Assert.Equal(["Verbinding", "Filter"], await TabsAsync(p.Page));
            // The stored password is never on the screen: an empty field with a placeholder.
            Assert.Equal("", await p.Page.InputValueAsync("#td-password"));
            Assert.Contains("opgeslagen", await p.Page.GetAttributeAsync("#td-password", "placeholder") ?? "");
            await p.Page.FillAsync("#td-login", "ander-account");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=tdsave]"), r => r.Url.EndsWith("/api/admin/topdesk") && r.Request.Method == "PUT");
            var body = JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/topdesk").Body)!;
            Assert.Equal("ander-account", (string)body["loginName"]!);
            Assert.Equal("https://topdesk.example.nl", (string)body["address"]!);
            Assert.Equal("", (string?)body["password"] ?? "");
            await p.Page.WaitForSelectorAsync("[role=status]:has-text('De instellingen zijn opgeslagen.')");
            // Another address wiped the password and switched the filter off; the message says both.
            fake.TopdeskAddressChanged = true;
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=tdsave]"), r => r.Url.EndsWith("/api/admin/topdesk") && r.Request.Method == "PUT");
            await p.Page.WaitForSelectorAsync("[role=status]:has-text('Het TOPdesk-filter staat uit. Zet het weer aan op het tabblad Filter na een geslaagde verbindingstest.')");
            Assert.Contains("Het adres is gewijzigd: het opgeslagen applicatiewachtwoord is gewist.", await p.Page.InnerTextAsync("[role=status]:has-text('TOPdesk-filter staat uit')"));
            fake.TopdeskAddressChanged = false;
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=tdtest]"), r => r.Url.EndsWith("/api/admin/topdesk/test"));
            await p.Page.WaitForSelectorAsync("#td-test-outcome");
            Assert.Contains("niet in orde", await p.Page.InnerTextAsync("#td-test-outcome"));
            Assert.Contains("Mislukt", await p.Page.InnerTextAsync("#panel-topdesk-connection table"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-topdesk.png"), FullPage = true });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_menu_and_the_tabs_are_not_printed()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "settings");
            await p.Page.EmulateMediaAsync(new() { Media = Media.Print });
            Assert.False(await p.Page.Locator("#admin-nav").IsVisibleAsync());
            Assert.False(await p.Page.Locator(".subtabs").IsVisibleAsync());
            Assert.False(await p.Page.Locator("header").IsVisibleAsync());
        }
        finally { await CloseAsync(p); }
    }
}
