using System.Text.Json;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The lists of check boxes for services (pages Afspraken and Overzicht en export) and statuses
/// (Overzicht en export) stand in columns of equal width: the boxes of one column start on one line, and on a narrow
/// screen every box has a line of its own. The period choice (radio buttons) stays on one row. Edge with the real
/// wwwroot files and simulated answers of the server, the six sample services of the seed. No running app.
/// </summary>
public class CheckColumnsTests : UiTest
{
    private const string Services = """[{"id":1,"label":"Laptop vervangen (Uitgifte 2021 en eerder)"},{"id":2,"label":"Laptop vervangen (Uitgifte 2022)"},{"id":3,"label":"Telefoon vervangen (Uitgifte 2021 en eerder)"},{"id":4,"label":"Telefoon vervangen (Uitgifte 2022)"},{"id":5,"label":"Monitor vervangen (Uitgifte 2021 en eerder)"},{"id":6,"label":"Tablet vervangen (Uitgifte 2021 en eerder)"}]""";
    private const string Statuses = """[{"code":"Booked","label":"Geboekt"},{"code":"Attended","label":"Verschenen"},{"code":"NoShow","label":"Niet verschenen"},{"code":"Cancelled","label":"Geannuleerd"},{"code":"Unregistered","label":"Niet geregistreerd"}]""";
    private const string Bookings = """{"total":0,"page":1,"pageSize":50,"pages":1,"maxExportRows":50000,"columns":["Datum"],"rows":[],"services":""" + Services + ""","statuses":""" + Statuses + "}";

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

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(int width, List<string> errors)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = width, Height = 1000 } })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                var body = path switch
                {
                    "/api/auth/me" => "{}",
                    "/api/admin/bookings/search" => Bookings,
                    "/api/desk/day" => AdminFrameTests.Day.Replace("\"services\":[]", "\"services\":" + Services),
                    "/api/admin/rules" => AdminFrameTests.Rules,
                    "/api/admin/overbooked" => "{\"overbooked\":[]}",
                    _ => "{}"
                };
                await route.FulfillAsync(new() { Status = path == "/api/auth/me" ? 401 : 200, ContentType = "application/json", Body = body });
                return;
            }
            var file = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = file.EndsWith(".js") ? "text/javascript" : file.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(file), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForFunctionAsync("() => typeof act === 'function'");
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync("async () => { st.me = { name: 'Proef', role: 'Admin', mustChangePassword: false, source: 'local' }; await loadAll(); render(); }");
        await page.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached });
        return (pw, browser, page);
    }

    // Per list of check boxes: the left edge and the top of each box, and whether a label wraps (higher than one line).
    private const string Measure = """
        () => [...document.querySelectorAll(".check-cols")].map(l => [...l.querySelectorAll("label.check")].map(c => {
          const r = c.getBoundingClientRect(), lh = parseFloat(getComputedStyle(c).lineHeight) || 24;
          return { left: Math.round(r.left), top: Math.round(r.top), wraps: r.height > lh * 1.5 };
        }))
        """;

    private static List<List<(int Left, int Top, bool Wraps)>> Lists(JsonElement e) =>
        e.EnumerateArray().Select(l => l.EnumerateArray().Select(c => (c.GetProperty("left").GetInt32(), c.GetProperty("top").GetInt32(), c.GetProperty("wraps").GetBoolean())).ToList()).ToList();

    private static async Task OpenPageAsync(IPage page, string tab, string ready)
    {
        await page.ClickAsync($".nav-item[data-v={tab}]");
        await page.WaitForSelectorAsync(ready);
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(1920)]
    public async Task The_check_boxes_stand_in_columns_and_no_name_wraps(int width)
    {
        if (!OperatingSystem.IsWindows()) return;
        var errors = new List<string>();
        var p = await OpenAsync(width, errors);
        try
        {
            foreach (var (tab, ready, count) in new[] { ("day", ".day-svc", 1), ("bookings", ".bk-svc", 2) })
            {
                await OpenPageAsync(p.Page, tab, ready);
                var lists = Lists(await p.Page.EvaluateAsync<JsonElement>(Measure));
                Assert.Equal(count, lists.Count);
                foreach (var list in lists)
                {
                    Assert.DoesNotContain(list, c => c.Wraps);
                    // Columns: as many distinct left edges as boxes in the first row, and every box on one of them.
                    var firstRow = list.Where(c => c.Top == list[0].Top).Select(c => c.Left).ToList();
                    Assert.True(firstRow.Count >= 2, $"{tab} op {width}: één kolom");
                    Assert.All(list, c => Assert.Contains(c.Left, firstRow));
                    // Equal width: the step between the columns is the same.
                    var steps = firstRow.Zip(firstRow.Skip(1), (a, b) => b - a).Distinct().ToList();
                    Assert.True(steps.Max() - steps.Min() <= 1, $"{tab} op {width}: kolommen niet even breed ({string.Join(", ", steps)})");
                }
                // The period choice (radio buttons) is still one row.
                if (tab == "bookings")
                {
                    var tops = await p.Page.EvaluateAsync<int[]>("() => [...document.querySelectorAll('input[name=bk-mode]')].map(i => Math.round(i.getBoundingClientRect().top))");
                    Assert.Single(tops.Distinct());
                }
                await p.Page.Locator(".check-cols").First.Locator("xpath=..").ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"vinkjes-{tab}-{width}.png") });
            }
            Assert.Empty(errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task On_a_narrow_screen_every_check_box_has_a_line_of_its_own()
    {
        if (!OperatingSystem.IsWindows()) return;
        var errors = new List<string>();
        var p = await OpenAsync(400, errors);
        try
        {
            foreach (var (tab, ready) in new[] { ("day", ".day-svc"), ("bookings", ".bk-svc") })
            {
                await p.Page.ClickAsync("#menu-toggle");
                await OpenPageAsync(p.Page, tab, ready);
                foreach (var list in Lists(await p.Page.EvaluateAsync<JsonElement>(Measure)))
                {
                    Assert.Single(list.Select(c => c.Left).Distinct());
                    Assert.Equal(list.Count, list.Select(c => c.Top).Distinct().Count());
                }
            }
            await p.Page.Locator(".check-cols").First.Locator("xpath=..").ScreenshotAsync(new() { Path = Path.Combine(Shots(), "vinkjes-bookings-400.png") });
            Assert.Empty(errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }
}
