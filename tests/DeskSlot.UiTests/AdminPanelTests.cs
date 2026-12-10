using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The toolbar and the detail panel in Edge, with the real wwwroot files and a simulated server: the toolbar with flat buttons and the
/// arrow keys, the detail panel of Diensten (three tabs, one Opslaan for the whole service) and of Gebruikers (role and
/// blocking), the focus when a panel opens and closes, Escape only without changes, the panel over the list on a
/// narrower screen, the date filter of Overzicht en export and the icon picker with equal tiles.
/// Screenshots in light and dark: bin\...\screenshots\beheer-*.png.
/// </summary>
public class AdminPanelTests : UiTest
{
    internal const string Services = """
        [{"id":1,"name":"Laptop vervangen","subtitle":"2022","icon":"laptop","description":"","instructions":"","appointmentText":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"futureReservations":3,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""},
         {"id":2,"name":"Telefoon vervangen","subtitle":"","icon":"phone","description":"","instructions":"","appointmentText":"","slotMinutes":15,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"futureReservations":0,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""}]
        """;
    internal const string Users = """{"total":2,"max":200,"organizations":["Organisatie A"],"departments":["AB/CD"],"users":[{"id":"u1","name":"Jan Voorbeeld","username":"jvb","email":"jan@voorbeeld.nl","organization":"Organisatie A","department":"AB/CD","role":"User","blocked":false,"firstLogin":"2026-10-01 08:00","lastLogin":"2026-11-09 08:00","identities":1},{"id":"u2","name":"Fatima Proef","username":"fpr","email":"fatima@voorbeeld.nl","organization":"Organisatie A","department":"AB/CD","role":"Desk","blocked":false,"firstLogin":"2026-10-02 08:00","lastLogin":"2026-11-09 07:55","identities":1}]}""";
    internal const string Access = """{"allowedOrganizations":[],"knownOrganizations":["Organisatie A"],"departmentSeparator":"/"}""";
    internal const string Day = """{"date":"2026-11-09","label":"maandag 9 november 2026","today":"2026-11-09","tomorrow":"2026-11-10","nextWorkday":"2026-11-10","outsideRetention":false,"retentionNote":null,"closed":false,"closedReason":"","empty":true,"filtered":false,"maxAppointments":1000,"services":[],"shown":[],"invitePossible":true,"inviteNote":null,"unrecorded":{"total":0,"days":[]},"entries":[]}""";
    internal const string Bookings = """{"columns":["Datum","Tijd","Dienst","Gebruikersnaam","Naam","E-mailadres","Organisatie","Status","Geannuleerd door","Keer niet verschenen"],"rows":[["2026-11-09","09:00","Laptop vervangen (2022)","JVB","Jan Voorbeeld","jan@voorbeeld.nl","Organisatie A","Geboekt","",""]],"total":1,"page":1,"pages":1,"services":[{"id":1,"label":"Laptop vervangen (2022)"}],"statuses":[{"code":"Booked","label":"Geboekt"}]}""";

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
        public List<(string Method, string Path, string Body)> Sent { get; } = new();
        public List<string> Errors { get; } = new();
        /// <summary>Whether user u1 is blocked: Blokkeren and Deblokkeren change it, the list follows.</summary>
        public bool Blocked { get; set; }
    }

    private static string UsersOf(Fake fake)
    {
        if (!fake.Blocked) return Users;
        var i = Users.IndexOf("\"blocked\":false", StringComparison.Ordinal);
        return Users[..i] + "\"blocked\":true" + Users[(i + "\"blocked\":false".Length)..];
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(Fake fake, int width = 1500, ColorScheme scheme = ColorScheme.Light)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = width, Height = 1000 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (fake.Errors) fake.Errors.Add(e); };
        await page.AddInitScriptAsync(AppDialogs.AutoAccept);
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                if (method != "GET") lock (fake.Sent) fake.Sent.Add((method, path, route.Request.PostData ?? ""));
                if (method == "POST" && path == "/api/admin/users/u1/block") fake.Blocked = true;
                if (method == "POST" && path == "/api/admin/users/u1/unblock") fake.Blocked = false;
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (200, """{"name":"Proef","role":"Admin","mustChangePassword":false,"source":"local"}"""),
                    (_, "/api/announcement") => (204, ""),
                    ("GET", "/api/admin/rules") => (200, """{"options":{"capacity":5,"marginMinutes":5,"openingStart":"08:30","openingEnd":"17:00","minDaysAhead":1,"maxWeeksAhead":9,"leadTimeMinutes":0,"holdMinutes":10,"breaks":[],"closedDates":[]},"overrides":[]}"""),
                    ("GET", "/api/admin/overbooked") => (200, """{"overbooked":[]}"""),
                    ("GET", "/api/desk/day") => (200, Day),
                    ("GET", "/api/admin/services") => (200, Services),
                    ("PUT", "/api/admin/services/1") => (200, "{}"),
                    ("GET", "/api/admin/access/values") => (200, "null"),
                    ("POST", "/api/admin/access/check") => (200, "null"),
                    ("GET", "/api/admin/services/1/personal") or ("GET", "/api/admin/services/2/personal") => (200, "null"),
                    ("POST", "/api/admin/users/search") => (200, UsersOf(fake)),
                    ("GET", "/api/admin/access") => (200, Access),
                    ("POST", "/api/admin/bookings/search") => (200, Bookings),
                    ("POST", "/api/admin/auditlog/search") => (200, AuditLogTabTests.Empty),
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

    private static async Task GoAsync(IPage page, string id)
    {
        await page.EvaluateAsync("id => act('tab', id)", id);
        await page.WaitForSelectorAsync($".nav-item[data-v={id}][aria-current=page]", new() { State = WaitForSelectorState.Attached });
    }

    private static Task<string> FocusedAsync(IPage page) => page.EvaluateAsync<string>("() => document.activeElement.id || document.activeElement.textContent.trim()");

    [Fact]
    public async Task The_toolbars_hold_the_existing_buttons_with_one_tab_stop_and_the_arrow_keys()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            Task<IReadOnlyList<string>> Tools() => p.Page.Locator("[role=toolbar] button").AllTextContentsAsync();
            // Afspraken (the start page): the quick dates and the PDF; no Alles verschenen on an empty day.
            Assert.Equal("Acties", await p.Page.GetAttributeAsync("[role=toolbar]", "aria-label"));
            Assert.Equal(["Vandaag", "Morgen", "Volgende werkdag", "PDF maken"], await Tools());
            await GoAsync(p.Page, "services");
            Assert.Equal(["Nieuwe dienst"], await Tools());
            await GoAsync(p.Page, "bookings");
            Assert.Equal(["Exporteren naar Excel", "Exporteren naar CSV"], await Tools());
            Assert.Equal(1, await p.Page.Locator("button[data-a=bksearch]").CountAsync());   // Zoeken stays with the filters
            // Gegevensoverzicht (Afdrukken in the toolbar): in PrivacyPageTests, with the data of that page.
            foreach (var none in new[] { "users" })
            {
                await GoAsync(p.Page, none);
                Assert.Equal(0, await p.Page.Locator("[role=toolbar]").CountAsync());   // no empty toolbar
            }
            // The page Auditlog has its export in the toolbar.
            await GoAsync(p.Page, "audit");
            Assert.Equal(["Exporteren naar Excel", "Exporteren naar CSV"], await Tools());

            // One tab stop; the arrow keys, Home and End move within the toolbar.
            await GoAsync(p.Page, "day");
            Assert.Equal(1, await p.Page.Locator("[role=toolbar] button[tabindex='0']").CountAsync());
            await p.Page.FocusAsync("[role=toolbar] button >> nth=0");
            await p.Page.Keyboard.PressAsync("ArrowRight");
            Assert.Equal("Morgen", await FocusedAsync(p.Page));
            await p.Page.Keyboard.PressAsync("End");
            Assert.Equal("PDF maken", await FocusedAsync(p.Page));
            await p.Page.Keyboard.PressAsync("ArrowRight");
            Assert.Equal("Vandaag", await FocusedAsync(p.Page));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_service_opens_in_a_panel_with_four_tabs_and_one_Opslaan_for_the_whole_service()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var p = await OpenAsync(fake, scheme: scheme);
            try
            {
                await GoAsync(p.Page, "services");
                await p.Page.ClickAsync("[data-a=editsvc][data-v='1']");
                await p.Page.WaitForSelectorAsync("#svc-panel");
                Assert.Equal("svc-panel-title", await FocusedAsync(p.Page));
                Assert.True(await p.Page.Locator(".split-list").IsVisibleAsync());   // the list stays next to the panel
                Assert.Equal("true", await p.Page.GetAttributeAsync("[data-a=editsvc][data-v='1']", "aria-current"));
                Assert.Equal(["Algemeen", "Toegang", "Afspraaktekst", "Middelen"], await p.Page.Locator("#svc-panel [role=tab]").AllTextContentsAsync());
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-diensten-paneel-{(scheme == ColorScheme.Dark ? "donker" : "licht")}.png"), FullPage = true });

                if (scheme == ColorScheme.Light)
                {
                    // A change on Algemeen and on Afspraaktekst, one Opslaan: both go with the whole service.
                    await p.Page.FillAsync("#s-name", "Laptop omruilen");
                    await p.Page.ClickAsync("#tab-svc-text");
                    await p.Page.ClickAsync("#s-appt-editor .ql-editor");
                    await p.Page.Keyboard.TypeAsync("Eigen tekst");
                    await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=savesvc]"), r => r.Url.EndsWith("/api/admin/services/1"));
                    var body = JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/services/1").Body)!;
                    Assert.Equal("Laptop omruilen", (string)body["name"]!);
                    Assert.Equal("<p>Eigen tekst</p>", (string)body["appointmentText"]!);
                    // Closed after saving: the focus goes back to the link of the row.
                    await p.Page.WaitForSelectorAsync("#svc-panel", new() { State = WaitForSelectorState.Detached });
                    Assert.Equal("[data-a=editsvc][data-v=\"1\"]", await p.Page.EvaluateAsync<string>("() => document.activeElement.matches('[data-a=editsvc][data-v=\"1\"]') ? '[data-a=editsvc][data-v=\"1\"]' : ''"));
                }
                Assert.Empty(fake.Errors);
            }
            finally { await CloseAsync(p); }
        }
    }

    [Fact]
    public async Task Escape_closes_the_service_panel_only_without_changes()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "services");
            await p.Page.ClickAsync("[data-a=editsvc][data-v='2']");
            await p.Page.WaitForSelectorAsync("#svc-panel");
            await p.Page.Keyboard.PressAsync("Escape");
            await p.Page.WaitForSelectorAsync("#svc-panel", new() { State = WaitForSelectorState.Detached });
            Assert.True(await p.Page.EvaluateAsync<bool>("() => document.activeElement.matches('[data-a=editsvc][data-v=\"2\"]')"));

            await p.Page.ClickAsync("[data-a=editsvc][data-v='2']");
            await p.Page.WaitForSelectorAsync("#svc-panel");
            await p.Page.FillAsync("#s-sub", "gewijzigd");
            await p.Page.Keyboard.PressAsync("Escape");
            await p.Page.WaitForTimeoutAsync(300);
            Assert.True(await p.Page.Locator("#svc-panel").IsVisibleAsync());   // nothing lost
            Assert.Equal("gewijzigd", await p.Page.InputValueAsync("#s-sub"));
            await p.Page.ClickAsync("#svc-panel button[data-a=cancelsvc] >> nth=0");   // Terug naar de lijst: as before, no question
            await p.Page.WaitForSelectorAsync("#svc-panel", new() { State = WaitForSelectorState.Detached });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task On_a_narrower_screen_the_panel_takes_the_place_of_the_list_with_a_back_button()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var width in new[] { 1100, 375 })   // below 1200 pixels
        {
            var p = await OpenAsync(fake, width);
            try
            {
                await GoAsync(p.Page, "services");
                await p.Page.ClickAsync("[data-a=editsvc][data-v='1']");
                await p.Page.WaitForSelectorAsync("#svc-panel");
                Assert.False(await p.Page.Locator(".split-list").IsVisibleAsync());
                Assert.True(await p.Page.Locator("#svc-panel .panel-head button[data-a=cancelsvc]").IsVisibleAsync());
                Assert.False(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
                if (width == 375) await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-diensten-paneel-smal.png"), FullPage = true });
                await p.Page.ClickAsync("#svc-panel .panel-head button[data-a=cancelsvc]");
                await p.Page.WaitForSelectorAsync(".split-list");
                Assert.True(await p.Page.Locator(".split-list").IsVisibleAsync());
            }
            finally { await CloseAsync(p); }
        }
        Assert.Empty(fake.Errors);
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(1366)]
    public async Task On_a_laptop_the_list_and_the_panel_stand_side_by_side_and_everything_fits(int width)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, width);
        try
        {
            await GoAsync(p.Page, "services");
            await p.Page.ClickAsync("[data-a=editsvc][data-v='1']");
            await p.Page.WaitForSelectorAsync("#svc-panel");
            Assert.True(await p.Page.Locator(".split-list").IsVisibleAsync());
            var panel = (await p.Page.Locator("#svc-panel").BoundingBoxAsync())!;
            var list = (await p.Page.Locator(".split-list").BoundingBoxAsync())!;
            Assert.InRange(panel.Width, 479.5, 560.5);
            Assert.True(list.Width >= 400, $"list {list.Width}");
            Assert.True(list.X + list.Width <= panel.X);   // side by side, not over each other
            // In the panel: two fields per row, nothing sticks out, no sideways scrolling of the page.
            Assert.Equal(2, await p.Page.EvaluateAsync<int>("() => getComputedStyle(document.querySelector('#svc-panel .grid')).gridTemplateColumns.split(' ').length"));
            Assert.Equal(0, await p.Page.EvaluateAsync<int>("() => { const r = document.querySelector('#svc-panel').getBoundingClientRect(); return [...document.querySelectorAll('#svc-panel *')].filter(e => e.getBoundingClientRect().right > r.right + 1).length; }"));
            Assert.False(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-diensten-paneel-{width}.png") });
            await GoAsync(p.Page, "users");
            await p.Page.ClickAsync("[data-a=useropen][data-v=u1]");
            await p.Page.WaitForSelectorAsync("#user-panel");
            Assert.True(await p.Page.Locator(".split-list").IsVisibleAsync());
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-gebruikers-paneel-{width}.png") });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    // The widths of the list and the panel of Diensten, the last column (arrows and Kopiëren) and the
    // empty room to the right of Kopiëren in that column; all in CSS pixels.
    internal sealed record Widths(double List, double Panel, double LastCol, double Room);

    private const string MeasureWidths = """
        () => {
          const w = s => document.querySelector(s).getBoundingClientRect().width;
          const td = document.querySelector(".split-list tbody tr td:last-child");
          const copy = td.querySelector("[data-a=copysvc]");
          return { list: w(".split-list"), panel: w("#svc-panel"), lastCol: td.getBoundingClientRect().width,
                   room: td.getBoundingClientRect().right - copy.getBoundingClientRect().right - parseFloat(getComputedStyle(td).paddingRight) };
        }
        """;

    private static async Task<Widths> OpenServicePanelAsync(IPage page)
    {
        await GoAsync(page, "services");
        await page.ClickAsync("[data-a=editsvc][data-v='1']");
        await page.WaitForSelectorAsync("#svc-panel");
        var e = await page.EvaluateAsync<System.Text.Json.JsonElement>(MeasureWidths);
        return new Widths(e.GetProperty("list").GetDouble(), e.GetProperty("panel").GetDouble(), e.GetProperty("lastCol").GetDouble(), e.GetProperty("room").GetDouble());
    }

    // Measured with a fixed panel of 560 pixels and the same data: the list 324, 404, 490 and 864 pixels,
    // on 1920 pixels 64 pixels of empty room to the right of Kopiëren and about 160 to the right of the page.
    // The services as in the seed, with a long subtitle, so a name can break.
    private static string LongServices() => Services.Replace("\"subtitle\":\"2022\"", "\"subtitle\":\"Uitgifte 2021 en eerder\"").Replace("\"name\":\"Telefoon vervangen\",\"subtitle\":\"\"", "\"name\":\"Telefoon vervangen\",\"subtitle\":\"Uitgifte 2021 en eerder\"");

    private static async Task UseLongServicesAsync(IPage page)
    {
        await page.RouteAsync("http://deskslot.test/api/admin/services", async route =>
        {
            if (route.Request.Method == "GET") await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = LongServices() });
            else await route.FallbackAsync();
        });
        // Kopiëren: the server gives the service without id, as GET /api/admin/services/{id}/copy does.
        await page.RouteAsync("http://deskslot.test/api/admin/services/1/copy", async route =>
        {
            var first = JsonNode.Parse(LongServices())!.AsArray()[0]!.AsObject();
            first.Remove("id"); first["name"] = "Laptop vervangen (kopie)"; first["active"] = false;
            await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = first.ToJsonString() });
        });
    }

    private const string Overflow = """
        () => ({ list: [...document.querySelectorAll(".split-list .scroll")].some(s => s.scrollWidth > s.clientWidth + 1),
                 widths: [...document.querySelectorAll(".split-list .scroll")].map(s => s.scrollWidth + "/" + s.clientWidth + " " + [...s.querySelectorAll("th")].filter(t => t.offsetParent).map(t => Math.round(t.getBoundingClientRect().width)).join(",")).join("; "),
                 page: document.documentElement.scrollWidth > document.documentElement.clientWidth,
                 outside: (() => { const r = document.querySelector(".split-list").getBoundingClientRect();
                   return [...document.querySelectorAll(".split-list th, .split-list td, .split-list button")].filter(e => e.offsetParent && e.getBoundingClientRect().right > r.right + 1).length; })() })
        """;

    private static async Task AssertNothingOutsideAsync(IPage page, string where)
    {
        var o = await page.EvaluateAsync<System.Text.Json.JsonElement>(Overflow);
        Assert.False(o.GetProperty("list").GetBoolean(), $"{where}: de lijst schuift horizontaal ({o.GetProperty("widths").GetString()})");
        Assert.False(o.GetProperty("page").GetBoolean(), $"{where}: de pagina schuift horizontaal");
        Assert.Equal(0, o.GetProperty("outside").GetInt32());
    }

    // Diensten: the list about 600 pixels, the panel the rest (at least 560,
    // at most 1100), and room left over on a very wide screen goes to the list. listBefore: the list with the old fixed panel (laptop).
    private static double ExpectedServicePanel(double split) => Math.Clamp(split - 620, 560, 1100);

    [Theory]
    [InlineData(1280, 404)]
    [InlineData(1366, 490)]
    [InlineData(1536, 0)]
    [InlineData(1920, 0)]
    [InlineData(2560, 0)]
    public async Task With_the_panel_open_the_list_is_compact_and_everything_fits(int width, int listBefore)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, width);
        try
        {
            await UseLongServicesAsync(p.Page);
            var r = await OpenServicePanelAsync(p.Page);
            // Only icon, service, status and appointments; Zichtbaar, Toegang, the arrows and Kopiëren are hidden.
            Assert.Equal(new[] { "", "Dienst", "Status", "Afspraken" }, (await p.Page.Locator(".split-list thead th:visible").AllInnerTextsAsync()).Select(t => t.Trim()).ToArray());
            Assert.Equal(0, await p.Page.Locator(".split-list [data-a=copysvc]:visible, .split-list [data-a=svcup]:visible").CountAsync());
            await AssertNothingOutsideAsync(p.Page, $"Diensten {width}");
            // A name with its subtitle on at most two lines.
            var lines = await p.Page.EvaluateAsync<int[]>("""
                () => [...document.querySelectorAll(".split-list tbody tr")].map(tr => { const td = tr.children[1];
                  const lh = parseFloat(getComputedStyle(td).lineHeight) || 24;
                  return [...td.querySelectorAll("button, span")].reduce((n, e) => n + Math.round(e.getBoundingClientRect().height / lh), 0); })
                """);
            Assert.All(lines, n => Assert.InRange(n, 1, 2));
            var split = await p.Page.EvaluateAsync<double>("() => document.querySelector('.split').getBoundingClientRect().width");
            File.WriteAllText(Path.Combine(Shots(), $"breedte-diensten-{width}.txt"), $"{width}: lijst {r.List:0} paneel {r.Panel:0} (split {split:0})");
            if (width < 1400)
            {
                Assert.True(r.List >= listBefore - 0.5, $"de lijst is smaller dan voorheen: {r.List} < {listBefore}");
                Assert.InRange(r.Panel, 479.5, 560.5);
            }
            else
            {
                Assert.InRange(r.Panel, ExpectedServicePanel(split) - 1, ExpectedServicePanel(split) + 1);
                Assert.InRange(r.Panel, 559.5, 1100.5);
                // The list about 600 pixels; only when the panel is at its maximum the list gets the rest.
                if (r.Panel < 1099.5) Assert.InRange(r.List, 595, 605);
                else Assert.True(r.List >= 600, $"lijst {r.List}");
                // In the wide panel nothing sticks out.
                Assert.Equal(0, await p.Page.EvaluateAsync<int>("() => { const r = document.querySelector('#svc-panel').getBoundingClientRect(); return [...document.querySelectorAll('#svc-panel *')].filter(e => e.offsetParent && e.getBoundingClientRect().right > r.right + 1).length; }"));
                // No empty strip on the right: the split reaches the padding of the content (28 pixels).
                var right = await p.Page.EvaluateAsync<double>("() => innerWidth - document.querySelector('.split').getBoundingClientRect().right");
                Assert.InRange(right, 0, 30);
                // The lead text stays readable: about 90 characters.
                var lead = await p.Page.EvaluateAsync<double>("() => { const l = document.querySelector('.admin-content .lead'); return l.getBoundingClientRect().width / parseFloat(getComputedStyle(l).fontSize); }");
                Assert.InRange(lead, 30, 50);
            }
            // Kopiëren is also in the panel, next to Opslaan.
            Assert.True(await p.Page.Locator("#svc-panel .panel-foot [data-a=copysvc]").IsVisibleAsync());
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-diensten-paneel-breedte-{width}.png") });

            // With the panel closed the list is as it was: all columns (with Middelen), and the last column fits its buttons.
            await p.Page.ClickAsync("#svc-panel [data-a=cancelsvc]");
            await p.Page.WaitForSelectorAsync("#svc-panel", new() { State = WaitForSelectorState.Detached });
            Assert.Equal(8, await p.Page.Locator(".split-list thead th:visible").CountAsync());
            var room = await p.Page.EvaluateAsync<double>("""
                () => { const td = document.querySelector(".split-list tbody tr td:last-child"), c = td.querySelector("[data-a=copysvc]");
                        return td.getBoundingClientRect().right - c.getBoundingClientRect().right - parseFloat(getComputedStyle(td).paddingRight); }
                """);
            Assert.InRange(room, -0.5, 1);
            Assert.True(await p.Page.EvaluateAsync<bool>("() => { const r = [...document.querySelectorAll('.split-list tbody tr:first-child td:last-child button')].map(b => b.getBoundingClientRect()); return Math.max(...r.map(x => x.top)) < Math.min(...r.map(x => x.bottom)); }"), "de knoppen staan niet op één regel");
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-diensten-dicht-breedte-{width}.png") });
            if (width < 1500) Assert.False(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));

            // Gebruikers: the same with the panel open (Naam, Gebruikersnaam, Rol and Status; below 1366 pixels without
            // Gebruikersnaam, which is in the panel).
            await GoAsync(p.Page, "users");
            await p.Page.ClickAsync("[data-a=useropen][data-v=u1]");
            await p.Page.WaitForSelectorAsync("#user-panel");
            Assert.Equal(width < 1366 ? new[] { "Naam", "Rol", "Status" } : new[] { "Naam", "Gebruikersnaam", "Rol", "Status" }, (await p.Page.Locator(".split-list thead th:visible").AllInnerTextsAsync()).Select(t => t.Trim()).ToArray());
            await AssertNothingOutsideAsync(p.Page, $"Gebruikers {width}");
            // Gebruikers keeps its own division (45% of the split, at most 760): that panel holds little.
            var userPanel = await p.Page.EvaluateAsync<double>("() => document.querySelector('#user-panel').getBoundingClientRect().width");
            var userSplit = await p.Page.EvaluateAsync<double>("() => document.querySelector('.split').getBoundingClientRect().width");
            Assert.InRange(userPanel, Math.Clamp(userSplit * 0.45, 560, 760) - 1, Math.Clamp(userSplit * 0.45, 560, 760) + 1);
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-gebruikers-paneel-breedte-{width}.png") });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private const string AccessValues = """
        {"organizations":["Voorbeeld","Andere organisatie"],"departments":[{"main":"AB","departments":["AB","AB/CD"]}],"separator":"/",
         "attributes":[{"key":"organization","name":"Organisatie"},{"key":"department","name":"Afdeling"}],
         "operators":[{"key":"is","name":"is","list":false},{"key":"isOneOf","name":"is een van","list":true},{"key":"startsWith","name":"begint met","list":false}],
         "limits":{"rules":20,"conditions":10,"values":20,"valueLength":200}}
        """;
    private const string Personal = """
        {"items":[{"id":1,"kind":"allow","name":"Jan Voorbeeld","username":"jvb","email":"jan@voorbeeld.nl","remark":"Proefgebruiker voor de nieuwe ronde","endDate":null,"expired":false,"linked":true,"createdBy":"Proef","created":"2026-11-15 10:00"}],
         "limits":{"max":200,"remark":200,"search":2}}
        """;

    // In the wide panel of Diensten the fields, the editor, the icon picker and
    // the rule editor stay inside the panel, and long text lines stay readable.
    [Theory]
    [InlineData(1536)]
    [InlineData(1920)]
    [InlineData(2560)]
    public async Task The_wide_panel_of_Diensten_looks_right_on_every_tab(int width)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, width);
        try
        {
            await UseLongServicesAsync(p.Page);
            // The rule editor and the personal exceptions with data, so the Toegang tab shows them in full.
            await p.Page.RouteAsync("http://deskslot.test/api/admin/access/values", r => r.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = AccessValues }));
            await p.Page.RouteAsync("http://deskslot.test/api/admin/services/1/personal", r => r.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = Personal }));
            await OpenServicePanelAsync(p.Page);
            foreach (var tab in new[] { "general", "access", "text" })
            {
                await p.Page.ClickAsync($"#tab-svc-{tab}");
                await p.Page.WaitForSelectorAsync($"#panel-svc-{tab}:not([hidden])");
                if (tab == "access" && await p.Page.Locator("#panel-svc-access [data-a=accaddrule]").CountAsync() > 0)
                    await p.Page.Locator("#panel-svc-access [data-a=accaddrule]").First.ClickAsync();
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-diensten-paneel-{tab}-{width}.png"), FullPage = true });
                Assert.Equal(0, await p.Page.EvaluateAsync<int>("() => { const r = document.querySelector('#svc-panel').getBoundingClientRect(); return [...document.querySelectorAll('#svc-panel *')].filter(e => e.offsetParent && !e.closest('.scroll') && e.getBoundingClientRect().right > r.right + 1).length; }"));
                // Long text lines (help texts, the editor) at most about 90 characters.
                var widest = await p.Page.EvaluateAsync<double>("""
                    () => Math.max(0, ...[...document.querySelectorAll('#svc-panel .hint, #svc-panel p, #svc-panel .ql-editor')].filter(e => e.offsetParent)
                      .map(e => e.getBoundingClientRect().width / parseFloat(getComputedStyle(e).fontSize)))
                    """);
                Assert.True(widest <= 50, $"{tab}: een tekstregel van {widest:0.0}em");
                Assert.False(await p.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
            }
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Kopieren_in_the_panel_opens_the_copy_as_from_the_list()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, 1280);
        try
        {
            await UseLongServicesAsync(p.Page);
            await OpenServicePanelAsync(p.Page);
            await p.Page.ClickAsync("#svc-panel .panel-foot [data-a=copysvc]");
            await p.Page.WaitForFunctionAsync("() => /kopie/i.test(document.querySelector('#svc-panel-title').textContent)");
            Assert.Equal("Laptop vervangen (kopie)", await p.Page.InputValueAsync("#s-name"));
            // A copy has no Kopiëren of its own; nothing was saved.
            Assert.Equal(0, await p.Page.Locator("#svc-panel [data-a=copysvc]").CountAsync());
            Assert.DoesNotContain(fake.Sent, s => s.Method == "POST" && s.Path == "/api/admin/services");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_internal_id_is_only_in_the_panel_with_a_copy_button()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "users");
            // Not a column of the list; the search field names the id.
            Assert.DoesNotContain("Interne id", await p.Page.Locator(".split-list thead").InnerTextAsync());
            Assert.Equal(0, await p.Page.Locator(".split-list td", new() { HasTextString = "u1" }).CountAsync());
            Assert.Contains("of id", await p.Page.Locator("label[for=u-q]").InnerTextAsync());
            await p.Page.ClickAsync("[data-a=useropen][data-v=u1]");
            await p.Page.WaitForSelectorAsync("#user-panel");
            Assert.Equal("u1", await p.Page.Locator("#user-panel #user-id").InnerTextAsync());
            // The clipboard of the browser needs https; here a stand-in records what is copied.
            await p.Page.EvaluateAsync("() => { window.__copied = null; Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async t => { window.__copied = t; } } }); }");
            await p.Page.ClickAsync("#user-panel button[data-a=usercopyid]");
            await Assertions.Expect(p.Page.Locator("[data-msg][role=status]")).ToHaveTextAsync("De id is gekopieerd.");
            Assert.Equal("u1", await p.Page.EvaluateAsync<string>("() => window.__copied"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "beheer-gebruikers-id.png") });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_user_opens_in_a_panel_with_the_role_and_blocking_and_the_tab_Toegang_holds_the_organisations()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var p = await OpenAsync(fake, scheme: scheme);
            try
            {
                await GoAsync(p.Page, "users");
                Assert.Equal(["Gebruikers", "Toegang"], await p.Page.Locator("[role=tab]").AllTextContentsAsync());
                // All data columns stay in the list; the role select and the buttons are in the panel.
                Assert.Equal(10, await p.Page.Locator("#panel-users-list table thead th").CountAsync());
                Assert.Equal(0, await p.Page.Locator("#panel-users-list table select").CountAsync());
                await p.Page.ClickAsync("[data-a=useropen][data-v=u1]");
                await p.Page.WaitForSelectorAsync("#user-panel");
                Assert.Equal("user-panel-title", await FocusedAsync(p.Page));
                await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-gebruikers-paneel-{(scheme == ColorScheme.Dark ? "donker" : "licht")}.png"), FullPage = true });

                if (scheme == ColorScheme.Light)
                {
                    // Escape with a changed role does nothing; Rol opslaan sends the role of the panel.
                    await p.Page.SelectOptionAsync("#u-role", "Desk");
                    await p.Page.Keyboard.PressAsync("Escape");
                    Assert.True(await p.Page.Locator("#user-panel").IsVisibleAsync());
                    await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#user-panel button[data-a=userrole]"), r => r.Url.Contains("/api/admin/users/u1/role"));
                    Assert.Equal("Desk", (string)JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/users/u1/role").Body)!["role"]!);
                    await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("#user-panel button[data-a=userblock]"), r => r.Url.Contains("/api/admin/users/u1/block"));
                    // Terug naar de lijst: the focus back to the name.
                    await p.Page.ClickAsync("#user-panel button[data-a=userclose]");
                    await p.Page.WaitForSelectorAsync("#user-panel", new() { State = WaitForSelectorState.Detached });
                    Assert.True(await p.Page.EvaluateAsync<bool>("() => document.activeElement.matches('[data-a=useropen][data-v=u1]')"));
                    // The organisations and the separator on the tab Toegang, with their own buttons.
                    await p.Page.ClickAsync("#tab-users-access");
                    Assert.True(await p.Page.Locator("button[data-a=orgsave]").IsVisibleAsync());
                    Assert.True(await p.Page.Locator("button[data-a=sepsave]").IsVisibleAsync());
                }
                Assert.Empty(fake.Errors);
            }
            finally { await CloseAsync(p); }
        }
    }

    [Fact]
    public async Task The_message_after_Blokkeren_Deblokkeren_and_Rol_opslaan_stands_under_the_buttons_of_the_panel()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake);
        try
        {
            await GoAsync(p.Page, "users");
            await p.Page.ClickAsync("[data-a=useropen][data-v=u1]");
            await p.Page.WaitForSelectorAsync("#user-panel");
            // Blokkeren becomes Deblokkeren and back: the message stays under the row of that button in the panel.
            foreach (var (click, after) in new[] { ("userrole", "userrole"), ("userblock", "userunblock"), ("userunblock", "userblock") })
            {
                await p.Page.EvaluateAsync("() => document.querySelectorAll('[data-msg]').forEach(x => x.remove())");
                await p.Page.ClickAsync($"#user-panel button[data-a={click}]");
                await p.Page.WaitForSelectorAsync($"#user-panel button[data-a={after}]");
                await p.Page.WaitForSelectorAsync("[data-msg][role=status]");
                Assert.True(await p.Page.EvaluateAsync<bool>($"() => document.querySelector('[data-msg]').previousElementSibling === document.querySelector('#user-panel button[data-a={after}]').closest('.row')"),
                    $"{click}: de melding staat niet onder de knoppen in het paneel");
            }
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData("users", "[data-a=useropen][data-v=u1]", "#user-panel")]
    [InlineData("services", "[data-a=editsvc][data-v='1']", "#svc-panel")]
    public async Task The_panel_and_the_list_start_at_the_same_height_and_the_list_does_not_move(string page, string open, string panel)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, 1280);
        try
        {
            await GoAsync(p.Page, page);
            const string firstTop = "() => document.querySelector('.split-list').firstElementChild.getBoundingClientRect().top + scrollY";
            var before = await p.Page.EvaluateAsync<double>(firstTop);
            await p.Page.ClickAsync(open);
            await p.Page.WaitForSelectorAsync(panel);
            var list = await p.Page.EvaluateAsync<double>(firstTop);
            var side = await p.Page.EvaluateAsync<double>($"() => document.querySelector('{panel}').getBoundingClientRect().top + scrollY");
            Assert.True(Math.Abs(list - side) < 1, $"{page}: lijst {list}, paneel {side}");
            Assert.True(Math.Abs(list - before) < 1, $"{page}: de lijst verschuift van {before} naar {list}");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task DF_only_the_date_fields_of_the_chosen_period_are_on()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var p = await OpenAsync(fake, scheme: scheme);
            try
            {
                await GoAsync(p.Page, "bookings");
                async Task<(bool Day, bool From, bool To)> On() => (await p.Page.IsEnabledAsync("#bk-date"), await p.Page.IsEnabledAsync("#bk-from"), await p.Page.IsEnabledAsync("#bk-to"));
                Assert.Equal((false, true, true), await On());   // the start: Van – tot en met
                Assert.Contains("Van – tot en met", await p.Page.InnerTextAsync(".day-filter"));
                await p.Page.CheckAsync("input[name=bk-mode][value=day]");
                Assert.Equal((true, false, false), await On());
                await p.Page.CheckAsync("input[name=bk-mode][value=all]");
                Assert.Equal((false, false, false), await On());
                await p.Page.CheckAsync("input[name=bk-mode][value=day]");
                await p.Page.FillAsync("#bk-date", "2026-11-12");
                await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=bksearch]"), r => r.Url.EndsWith("/api/admin/bookings/search"));
                var body = JsonNode.Parse(fake.Sent.Last(s => s.Path == "/api/admin/bookings/search").Body)!;
                Assert.Equal("2026-11-12", (string)body["from"]!);
                Assert.Equal("2026-11-12", (string)body["to"]!);
                Assert.Equal((true, false, false), await On());   // still the choice after drawing again
                await p.Page.Locator(".day-filter").First.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-datumfilter-{(scheme == ColorScheme.Dark ? "donker" : "licht")}.png") });
                Assert.Empty(fake.Errors);
            }
            finally { await CloseAsync(p); }
        }
    }

    [Fact]
    public async Task IG_every_tile_of_the_icon_picker_is_equally_high_with_the_icon_and_the_label_on_one_line()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            var p = await OpenAsync(fake, scheme: scheme);
            try
            {
                await GoAsync(p.Page, "services");
                await p.Page.ClickAsync("[data-a=editsvc][data-v='1']");
                await p.Page.WaitForSelectorAsync("#s-icon-box");
                var m = await p.Page.EvaluateAsync<int[][]>("""
                    () => [...document.querySelectorAll('#s-icon-box .icon-opt')].map(o => {
                      const r = o.getBoundingClientRect(), i = o.querySelector('svg').getBoundingClientRect(), l = o.querySelector('span:last-child').getBoundingClientRect();
                      return [Math.round(r.top), Math.round(r.height), Math.round(i.top - r.top), Math.round(r.bottom - l.bottom)];
                    })
                    """);
                Assert.True(m.Length > 20);
                Assert.Single(m.Select(x => x[1]).Distinct());      // every tile equally high
                Assert.Single(m.Select(x => x[2]).Distinct());      // the icon at the same height in every tile
                Assert.Single(m.Select(x => x[3]).Distinct());      // the label at the bottom
                await p.Page.Locator("#s-icon-box").ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"beheer-icoonkiezer-{(scheme == ColorScheme.Dark ? "donker" : "licht")}.png") });
                Assert.Empty(fake.Errors);
            }
            finally { await CloseAsync(p); }
        }
    }
}
