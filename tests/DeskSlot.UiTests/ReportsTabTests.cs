using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The tab Rapporten and the block Logo in Edge, with the real admin.js and a simulated
/// server: a desk user sees the tab, every button posts the chosen period and downloads the PDF, an error of the server
/// is shown; the admin uploads a logo (base64 in the body) and removes it. The PDFs themselves are tested in the unit tests.
/// </summary>
public class ReportsTabTests : UiTest
{
    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private const string Defaults = """{"today":"2026-11-04","week":"2026-11-02","progressFrom":"2026-10-01","progressTo":"2026-12-31","noShowFrom":"2026-10-05","noShowTo":"2026-11-04","maxRows":1000}""";

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(List<(string Path, string Body)> posts, List<string> errors, string role,
        bool logoPresent = false)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1300, Height = 1000 }, AcceptDownloads = true })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.AddInitScriptAsync(AppDialogs.AutoAccept);
        var logo = logoPresent;
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                if (route.Request.Method == "POST") lock (posts) posts.Add((path, route.Request.PostData ?? ""));
                if (path.StartsWith("/api/desk/reports/"))
                {
                    var b = JsonNode.Parse(route.Request.PostData ?? "{}")!;
                    if (path.EndsWith("/progress") && (string?)b["from"] == "2026-12-01")
                    {
                        await route.FulfillAsync(new() { Status = 400, ContentType = "application/json", Body = """{"error":"BadPeriod","message":"Kies een geldige periode."}""" });
                        return;
                    }
                    await route.FulfillAsync(new()
                    {
                        Status = 200, ContentType = "application/pdf", BodyBytes = "%PDF-1.4\n"u8.ToArray(),
                        Headers = new Dictionary<string, string> { ["Content-Disposition"] = "attachment; filename=" + path.Split('/')[^1] + "-test.pdf" }
                    });
                    return;
                }
                // The simulated logo: uploading switches it on, removing switches it off.
                if (path == "/api/admin/logo" && route.Request.Method == "POST") logo = true;
                if (path == "/api/admin/logo/remove") logo = false;
                const string present = """{"present":true,"type":"PNG","size":2048,"width":120,"height":30,"maxKb":512}""";
                const string absent = """{"present":false,"type":null,"size":0,"width":0,"height":0,"maxKb":512}""";
                var body = path switch
                {
                    "/api/desk/reports" => Defaults,
                    "/api/admin/logo" or "/api/admin/logo/remove" => logo ? present : absent,
                    "/api/admin/rules" => """{"options":{"breaks":[],"closedDates":[]},"overrides":[]}""",
                    "/api/admin/overbooked" => """{"overbooked":[]}""",
                    _ => "{}"
                };
                await route.FulfillAsync(new() { Status = path is "/api/auth/me" or "/api/admin/backup" or "/api/admin/retention" ? 401 : 200, ContentType = "application/json", Body = body });
                return;
            }
            if (path == "/api/admin/logo/image") { await route.FulfillAsync(new() { Status = 404 }); return; }
            var file = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = file.EndsWith(".js") ? "text/javascript" : file.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(file), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForFunctionAsync("() => typeof act === 'function'");
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync($"async () => {{ st.me = {{ name: 'Iemand', role: '{role}', mustChangePassword: false, source: 'local' }}; st.tab = 'reports'; await loadReports(); render(); }}");
        return (pw, browser, page);
    }

    [Fact]
    public async Task Desk_staff_see_the_tab_and_every_button_posts_its_period_and_downloads_the_pdf()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors, "Desk");
        try
        {
            Assert.Equal(2, await page.Locator(".nav-item").CountAsync());   // Afspraken and Rapporten (the menu)
            Assert.Equal("Week 45: maandag 2 t/m vrijdag 6 november 2026", await page.InnerTextAsync("#rep-week-label"));
            Assert.Equal(0, await page.Locator("#rep-week-box input").CountAsync());   // no date field or calendar any more

            foreach (var kind in new[] { "week", "progress", "noshow", "conflicts" })
            {
                var download = await page.RunAndWaitForDownloadAsync(() => page.ClickAsync("#rep-btn-" + kind));
                Assert.Equal(kind + "-test.pdf", download.SuggestedFilename);
                await page.WaitForSelectorAsync($".note:has-text('{kind}-test.pdf')");
            }
            Assert.Contains(posts, p => p.Path == "/api/desk/reports/week" && p.Body.Contains("\"date\":\"2026-11-02\""));
            Assert.Contains(posts, p => p.Path == "/api/desk/reports/noshow" && p.Body.Contains("\"from\":\"2026-10-05\"") && p.Body.Contains("\"to\":\"2026-11-04\""));

            // A period the server refuses: its message is shown.
            await page.FillAsync("#rep-progressFrom", "2026-12-01");
            await page.ClickAsync("#rep-btn-progress");
            await page.WaitForSelectorAsync(".msg:has-text('Kies een geldige periode.')");
            // The limit of 1000 rows is a plain hint, only at the two lists, not a message on its own.
            Assert.Equal(1, await page.Locator("#rep-noshow-box .hint:has-text('Een rapport bevat ten hoogste 1.000 regels.')").CountAsync());
            Assert.Equal(1, await page.Locator("#rep-conflicts-box .hint:has-text('Een rapport bevat ten hoogste 1.000 regels.')").CountAsync());
            Assert.Equal(0, await page.Locator("#rep-week-box :text('ten hoogste'), #rep-progress-box :text('ten hoogste')").CountAsync());
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task The_week_picker_goes_back_forward_and_to_this_week_also_over_the_turn_of_the_year()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors, "Desk");
        try
        {
            var label = page.Locator("#rep-week-label");
            Assert.Equal("polite", await label.GetAttributeAsync("aria-live"));
            Assert.Equal("Vorige week kiezen", await page.GetAttributeAsync("#rep-week-prev", "aria-label"));
            Assert.Equal("Week 45: maandag 2 t/m vrijdag 6 november 2026", await label.InnerTextAsync());

            await page.ClickAsync("#rep-week-next");
            Assert.Equal("Week 46: maandag 9 t/m vrijdag 13 november 2026", await label.InnerTextAsync());
            await page.ClickAsync("#rep-week-prev");
            await page.ClickAsync("#rep-week-prev");
            Assert.Equal("Week 44: maandag 26 t/m vrijdag 30 oktober 2026", await label.InnerTextAsync());

            // With the keyboard: the focus stays on the button, so Enter goes on week by week.
            await page.FocusAsync("#rep-week-next");
            for (var i = 0; i < 9; i++) await page.Keyboard.PressAsync("Enter");
            Assert.Equal("rep-week-next", await page.EvaluateAsync<string>("() => document.activeElement.id"));
            Assert.Equal("Week 53: maandag 28 december 2026 t/m vrijdag 1 januari 2027", await label.InnerTextAsync());
            await page.Keyboard.PressAsync("Enter");
            Assert.Equal("Week 1: maandag 4 t/m vrijdag 8 januari 2027", await label.InnerTextAsync());

            // The PDF of the chosen week: its Monday goes to the server.
            await page.RunAndWaitForDownloadAsync(() => page.ClickAsync("#rep-btn-week"));
            Assert.Contains(posts, p => p.Path == "/api/desk/reports/week" && p.Body.Contains("\"date\":\"2027-01-04\""));

            await page.ClickAsync("#rep-week-this");
            Assert.Equal("Week 45: maandag 2 t/m vrijdag 6 november 2026", await label.InnerTextAsync());

            // The screen writes every week the same as the server (PeriodReportTexts.WeekLabel), over a few years.
            for (var monday = new DateOnly(2025, 12, 1); monday < new DateOnly(2028, 2, 1); monday = monday.AddDays(7))
            {
                var iso = monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                Assert.Equal(DeskSlot.Core.PeriodReportTexts.WeekLabel(monday), await page.EvaluateAsync<string>($"() => repWeekLabel('{iso}')"));
            }
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task The_periods_have_the_labels_and_a_line_with_the_chosen_period()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors, "Admin");
        try
        {
            Assert.Equal("Van", await page.InnerTextAsync("label[for=rep-progressFrom]"));
            Assert.Equal("Tot en met", await page.InnerTextAsync("label[for=rep-progressTo]"));
            Assert.Equal("Tot en met", await page.InnerTextAsync("label[for=rep-noShowTo]"));
            Assert.Equal("Periode: donderdag 1 oktober 2026 tot en met donderdag 31 december 2026", await page.InnerTextAsync("#rep-progress-period"));
            Assert.Equal("Periode: maandag 5 oktober 2026 tot en met woensdag 4 november 2026", await page.InnerTextAsync("#rep-noshow-period"));
            Assert.Equal("polite", await page.GetAttributeAsync("#rep-noshow-period", "aria-live"));

            // The line follows the fields at once.
            await page.FillAsync("#rep-noShowFrom", "2026-07-15");
            await page.FillAsync("#rep-noShowTo", "2026-11-13");
            Assert.Equal("Periode: woensdag 15 juli 2026 tot en met vrijdag 13 november 2026", await page.InnerTextAsync("#rep-noshow-period"));

            // "Tot en met" before "Van": a message in plain words, and nothing goes to the server.
            await page.FillAsync("#rep-noShowTo", "2026-07-01");
            var reversed = "De datum bij Tot en met ligt vóór de datum bij Van. Kies een einddatum op of na de begindatum.";
            Assert.Equal(reversed, await page.InnerTextAsync("#rep-noshow-period"));
            await page.ClickAsync("#rep-btn-noshow");
            await page.WaitForSelectorAsync($".msg:has-text('{reversed}')");
            Assert.DoesNotContain(posts, p => p.Path == "/api/desk/reports/noshow");
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task The_admin_uploads_and_removes_a_logo()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors, "Admin");
        try
        {
            // Only the block itself: the rest of the tab Instellingen has its own tests.
            await page.EvaluateAsync("async () => { settingsHtml = () => logoHtml(); st.tab = 'settings'; st.logo = await api('/api/admin/logo'); render(); }");
            await page.WaitForSelectorAsync("#logo-form");
            Assert.Contains("Er is geen logo ingesteld.", await page.InnerTextAsync("#lg-current"));
            Assert.Contains("SVG wordt niet ondersteund", await page.InnerTextAsync("#lg-fit"));

            var png = DeskSlot.Tests.TestPng.Make(120, 30);
            await page.SetInputFilesAsync("#lg-file", new FilePayload { Name = "logo.png", MimeType = "image/png", Buffer = png });
            await page.ClickAsync("button[data-a=logosave]");
            await page.WaitForSelectorAsync("#lg-current:has-text('PNG, 2 KB, 120 × 30 pixels')");
            var upload = posts.Single(p => p.Path == "/api/admin/logo");
            Assert.Equal(Convert.ToBase64String(png), (string?)JsonNode.Parse(upload.Body)!["data"]);

            await page.ClickAsync("button[data-a=logoremove]");
            await page.WaitForSelectorAsync("#lg-current:has-text('Er is geen logo ingesteld.')");
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }
}
