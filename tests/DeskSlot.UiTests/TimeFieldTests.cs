using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The time fields of the admin screens (timeField in admin.js) always show 24 hours, also in an English browser,
/// where the native time input shows AM/PM. The page runs in Edge with the real wwwroot files and simulated answers
/// of the server, so no running app is needed. Windows only (Edge); elsewhere the test does nothing.
/// </summary>
public class TimeFieldTests : UiTest
{
    private const string Rules = """
        {"options":{"capacity":5,"marginMinutes":5,"openingStart":"08:30","openingEnd":"17:00","minDaysAhead":1,"maxWeeksAhead":9,"holdMinutes":10,
          "breaks":[{"from":"12:00","to":"12:30"}],"closedDates":[]},
         "overrides":[{"id":1,"date":"2026-11-02","weekday":null,"validFrom":null,"validUntil":null,"from":null,"to":null,"places":2,"reason":"hele dag"},
                      {"id":2,"date":null,"weekday":4,"validFrom":null,"validUntil":null,"from":"13:15","to":"25:00","places":3,"reason":"middag"}]}
        """;
    private const string Settings = """{"localLogin":true,"canDisableLocalLogin":false,"ipRanges":["192.0.2.0/24"],"noRestriction":false,"warnNoRestriction":false,"organizationName":"Reserveringssysteem","timeZone":"Europe/Amsterdam","timeZones":[{"id":"Europe/Amsterdam","name":"Amsterdam"}],"clientIp":"192.0.2.10","clientIpAllowed":true,"maxRanges":50,"maxNameLength":80,"version":{"app":"0.1.0","commit":"fa0e8da0123456789","runtime":".NET 10.0.12"}}""";
    private const string Backup = """{"enabled":true,"time":"01:30","dailyRetentionDays":14,"copyRetentionDays":30,"lastAttempt":null,"lastOk":false,"lastReason":null,"lastSuccess":null,"lastFile":null,"next":"2026-10-30 01:30","retryAt":null,"retriesDone":0,"maxRetries":3,"running":false,"warnOld":false,"warnOff":false,"files":[],"listProblem":null,"limits":{"minDaily":1,"maxDaily":90,"minCopies":1,"maxCopies":365}}""";

    internal const string Retention = """{"enabled":false,"time":"02:30","months":12,"auditMonths":12,"lastRun":null,"lastOk":false,"lastWho":null,"lastReason":null,"lastCounts":null,"lastSuccess":null,"next":null,"running":false,"backupRunning":false,"limits":{"minMonths":3,"maxMonths":60}}""";
    internal const string Counts = """{"reservations":4,"markedUnregistered":1,"holds":2,"calendarRows":3,"calendarPending":1,"people":5,"users":1,"auditLines":7}""";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    /// <summary>The admin page in Edge with locale en-US; <paramref name="sent"/> collects the bodies of changing API requests.</summary>
    internal static async Task<(IPlaywright, IBrowser, IPage)> OpenAsync(string tab, List<(string Method, string Path, string Body)> sent)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "en-US", ViewportSize = new() { Width = 1200, Height = 1400 } });
        var page = await context.NewPageAsync();
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                if (method != "GET") lock (sent) sent.Add((method, path, route.Request.PostData ?? ""));
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (401, "{}"),
                    ("GET", "/api/admin/rules") => (200, Rules),
                    ("GET", "/api/admin/overbooked") => (200, """{"overbooked":[]}"""),
                    ("POST", "/api/admin/rules/check") => (200, """{"overbooked":[]}"""),
                    ("GET", "/api/admin/settings") => (200, Settings),
                    ("GET", "/api/admin/backup") => (200, Backup),
                    ("PUT", "/api/admin/backup") => (200, """{"changes":"tijdstip","backup":""" + Backup + "}"),
                    ("GET", "/api/admin/retention") => (200, Retention),
                    ("PUT", "/api/admin/retention") => (200, """{"changes":"tijdstip","retention":""" + Retention + "}"),
                    ("GET", "/api/admin/retention/preview") => (200, Counts),
                    ("POST", "/api/admin/retention/run") => (200, """{"ok":true,"counts":""" + Counts + ""","retention":""" + Retention + "}"),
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
        await page.WaitForFunctionAsync("() => typeof act === 'function'");
        // Wait until the start of the page is done (401: the login form), so it cannot overwrite the session set below.
        await page.WaitForSelectorAsync("#p");
        // "page:tab" opens a tab within the page, for example "settings:backup".
        await page.EvaluateAsync("""async tab => { const [pg, sub] = tab.split(":"); st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; await loadAll(); await act("tab", pg); if (sub) showSub(pg, sub); }""", tab);
        await page.WaitForSelectorAsync("[data-time]", new() { State = WaitForSelectorState.Attached });
        return (pw, browser, page);
    }

    internal static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static Task<string> ValueAsync(IPage page, string group) =>
        page.EvaluateAsync<string>("g => timeValue(document.querySelector(g))", group);

    [Fact]
    public async Task The_rules_tab_shows_24_hours_loads_the_values_and_saves_HH_mm()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync("rules", sent);
        var page = p.Item3;
        try
        {
            Assert.Equal(0, await page.Locator("input[type=time]").CountAsync());
            // 24 hours, also in an English browser: the hours are 00 to 23, never AM/PM.
            var hours = await page.Locator("#f-start .tf-h option").AllInnerTextsAsync();
            Assert.Equal(new[] { "--" }.Concat(Enumerable.Range(0, 24).Select(h => h.ToString("00"))), hours);
            Assert.Equal(61, await page.Locator("#f-start .tf-m option").CountAsync());
            Assert.DoesNotContain("AM", await page.Locator("body").InnerTextAsync());
            Assert.DoesNotContain("PM", await page.Locator("body").InnerTextAsync());

            // Loaded as stored; an empty time stays empty; an invalid one (25:00) shows empty.
            Assert.Equal("08:30", await ValueAsync(page, "#f-start"));
            Assert.Equal("17:00", await ValueAsync(page, "#f-end"));
            Assert.Equal("12:00", await ValueAsync(page, "[data-br] .br-from"));
            Assert.Equal("12:30", await ValueAsync(page, "[data-br] .br-to"));
            Assert.Equal("", await ValueAsync(page, "[data-ov]:nth-child(1) .ov-from"));
            Assert.Equal("", await ValueAsync(page, "[data-ov]:nth-child(1) .ov-to"));
            Assert.Equal("13:15", await ValueAsync(page, "[data-ov]:nth-child(2) .ov-from"));
            Assert.Equal("", await ValueAsync(page, "[data-ov]:nth-child(2) .ov-to"));

            // Accessible names: a group per field, labels on the selects.
            Assert.Equal("Opening", await page.GetAttributeAsync("#f-start", "aria-label"));
            Assert.Equal("group", await page.GetAttributeAsync("#f-start", "role"));
            Assert.Equal("uur", await page.GetAttributeAsync("#f-start-h", "aria-label"));
            Assert.Equal("minuut", await page.GetAttributeAsync("#f-start .tf-m", "aria-label"));
            Assert.Equal(1, await page.Locator("label[for=f-start-h]").CountAsync());

            // Change: opening 07:05; a new break with only an hour gets minute 00; the row without times stays null.
            await page.SelectOptionAsync("#f-start-h", "07");
            await page.SelectOptionAsync("#f-start .tf-m", "05");
            await page.ClickAsync("[data-a=addbreak]");
            await page.SelectOptionAsync("[data-br]:nth-of-type(2) .br-from .tf-h", "15");
            Assert.Equal("00", await page.InputValueAsync("[data-br]:nth-of-type(2) .br-from .tf-m"));
            // Emptying the hour empties the field.
            await page.SelectOptionAsync("[data-ov]:nth-child(2) .ov-from .tf-h", "");
            Assert.Equal("", await page.InputValueAsync("[data-ov]:nth-child(2) .ov-from .tf-m"));

            await page.ClickAsync("[data-a=save]");
            await page.WaitForFunctionAsync("() => document.body.innerText.includes('De regels zijn opgeslagen')");
            var put = JsonNode.Parse(sent.Single(s => s.Method == "PUT" && s.Path == "/api/admin/rules").Body)!;
            var o = put["options"]!;
            Assert.Equal("07:05", (string?)o["openingStart"]);
            Assert.Equal("17:00", (string?)o["openingEnd"]);
            Assert.Equal("12:00", (string?)o["breaks"]![0]!["from"]);
            Assert.Equal("15:00", (string?)o["breaks"]![1]!["from"]);
            Assert.Equal("", (string?)o["breaks"]![1]!["to"]);
            Assert.Null((string?)put["overrides"]![0]!["from"]);
            Assert.Null((string?)put["overrides"]![0]!["to"]);
            Assert.Null((string?)put["overrides"]![1]!["from"]);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_time_field_works_with_the_keyboard_only()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("rules", new());
        var page = p.Item3;
        try
        {
            await page.FocusAsync("#f-start-h");
            await page.Keyboard.PressAsync("ArrowDown");                                       // 08 -> 09
            await page.Keyboard.PressAsync("Tab");
            Assert.Equal("tf-m", await page.EvaluateAsync<string>("() => document.activeElement.className"));
            await page.Keyboard.PressAsync("ArrowUp");                                         // 30 -> 29
            Assert.Equal("09:29", await ValueAsync(page, "#f-start"));
            await page.Keyboard.PressAsync("Tab");                                             // on to the next field, no trap
            Assert.Equal("f-end-h", await page.EvaluateAsync<string>("() => document.activeElement.id"));
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_settings_tab_shows_the_version_with_the_short_commit_and_the_runtime()
    {
        // The block "Versie" at the bottom of the tab (the tab itself is only for admins)
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("settings", new List<(string Method, string Path, string Body)>());
        var page = p.Item3;
        try
        {
            await page.WaitForSelectorAsync("#i-version");
            Assert.Equal("0.1.0 (commit fa0e8da)", (await page.InnerTextAsync("#i-version-app")).Trim());
            Assert.Equal("fa0e8da0123456789", await page.GetAttributeAsync("#i-version-app span", "title"));
            Assert.Equal(".NET 10.0.12", (await page.InnerTextAsync("#i-version-runtime")).Trim());
            var shots = Path.Combine(AppContext.BaseDirectory, "screenshots");
            Directory.CreateDirectory(shots);
            await page.Locator("#i-version").ScreenshotAsync(new() { Path = Path.Combine(shots, "instellingen-versie.png") });
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_backup_time_loads_and_saves_HH_mm()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync("settings:backup", sent);
        var page = p.Item3;
        try
        {
            Assert.Equal(0, await page.Locator("input[type=time]").CountAsync());
            Assert.Equal("01:30", await ValueAsync(page, "#b-time"));
            await page.SelectOptionAsync("#b-time-h", "23");
            await page.SelectOptionAsync("#b-time .tf-m", "45");
            await page.ClickAsync("[data-a=backupsave]");
            await page.WaitForFunctionAsync("() => document.body.innerText.includes('De instellingen van de back-up zijn opgeslagen')");
            var put = JsonNode.Parse(sent.Single(s => s.Method == "PUT" && s.Path == "/api/admin/backup").Body)!;
            Assert.Equal("23:45", (string?)put["time"]);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_retention_time_loads_and_saves_HH_mm()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync("settings:retention", sent);
        var page = p.Item3;
        try
        {
            Assert.Equal("02:30", await ValueAsync(page, "#r-time"));
            await page.SelectOptionAsync("#r-time-h", "04");
            await page.SelectOptionAsync("#r-time .tf-m", "05");
            await page.ClickAsync("[data-a=retsave]");
            await page.WaitForFunctionAsync("() => document.body.innerText.includes('De instellingen van de bewaartermijn zijn opgeslagen')");
            var put = JsonNode.Parse(sent.Single(s => s.Method == "PUT" && s.Path == "/api/admin/retention").Body)!;
            Assert.Equal("04:05", (string?)put["time"]);
            Assert.Equal(12, (int)put["months"]!);
        }
        finally { await CloseAsync(p); }
    }
}
