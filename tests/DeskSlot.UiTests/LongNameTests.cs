using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// On the page Afspraken a long name (and organisation) without spaces breaks within its cell: it never
/// runs over the edge of its cell, the row or the page, at 1366 and at 390 pixels. Edge with the real admin.js and a
/// simulated server; no running app.
/// </summary>
public class LongNameTests : UiTest
{
    private const string LongName = "Van-der-Wiel-Oosterhout-Brandenburg-Kortenaer-Heemskerck-Lichtenvoorde-Zuidhorn";
    private const string LongWord = "jvanderwieloosterhoutbrandenburgkortenaerheemskercklichtenvoordezuidhorn";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static string Day()
    {
        JsonObject Entry(string id, string name) => new()
        {
            ["id"] = id, ["time"] = "09:00 – 09:40", ["name"] = name, ["organization"] = LongWord, ["serviceId"] = 1,
            ["service"] = "Laptop vervangen", ["status"] = "Booked", ["mark"] = "None", ["actions"] = new JsonArray("Attended", "NoShow"),
            ["invite"] = null, ["canInvite"] = false
        };
        return new JsonObject
        {
            ["date"] = "2026-11-04", ["label"] = "woensdag 4 november 2026", ["today"] = "2026-11-04", ["tomorrow"] = "2026-11-05", ["nextWorkday"] = "2026-11-05",
            ["outsideRetention"] = false, ["closed"] = false, ["closedReason"] = "", ["empty"] = false, ["filtered"] = false, ["maxAppointments"] = 1000,
            ["services"] = new JsonArray(new JsonObject { ["id"] = 1, ["label"] = "Laptop vervangen" }),
            ["shown"] = new JsonArray(new JsonObject { ["id"] = 1, ["label"] = "Laptop vervangen", ["count"] = 2 }),
            ["invitePossible"] = false, ["inviteNote"] = null,
            ["unrecorded"] = new JsonObject { ["total"] = 0, ["days"] = new JsonArray() },
            ["entries"] = new JsonArray(Entry("11111111-1111-1111-1111-111111111111", LongName), Entry("22222222-2222-2222-2222-222222222222", LongWord))
        }.ToJsonString();
    }

    [Theory]
    [InlineData(1366, 900)]
    [InlineData(390, 844)]
    public async Task A_long_name_without_spaces_stays_within_its_cell_and_the_page(int width, int height)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        using var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        try
        {
            var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = width, Height = height } })).NewPageAsync();
            var errors = new List<string>();
            page.PageError += (_, e) => { lock (errors) errors.Add(e); };
            await page.RouteAsync("http://deskslot.test/**", async route =>
            {
                var path = new Uri(route.Request.Url).AbsolutePath;
                if (path.StartsWith("/api/"))
                {
                    await route.FulfillAsync(new() { Status = path == "/api/auth/me" ? 401 : 200, ContentType = "application/json", Body = path == "/api/desk/day" ? Day() : "{}" });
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
            await page.EvaluateAsync("async () => { st.me = { name: 'Balie', role: 'Desk', mustChangePassword: false, source: 'local' }; await loadAll(); render(); }");
            await page.WaitForSelectorAsync("#day-table");

            // Every cell with a name or organisation: its content is not wider than the cell, and the cell stays in its row.
            var over = await page.EvaluateAsync<string[]>(@"() => [...document.querySelectorAll('#day-table td.day-name')].flatMap(td => {
                const tr = td.closest('tr').getBoundingClientRect(), c = td.getBoundingClientRect();
                const bad = [];
                if (td.scrollWidth > td.clientWidth + 1) bad.push('inhoud breder dan de cel: ' + td.scrollWidth + ' > ' + td.clientWidth);
                if (c.right > tr.right + 1) bad.push('cel buiten de rij');
                return bad; })");
            Assert.Empty(over);
            Assert.Equal(4, await page.Locator("#day-table td.day-name").CountAsync());
            // Without breaking, a cell grows to the whole name: at 1366 the table no longer fits its box and the name
            // column is far wider than the screen at 390. With it, the table fits at 1366 and a name cell at 390 is at
            // most half the width of the screen.
            var widest = await page.EvaluateAsync<double>("() => Math.max(...[...document.querySelectorAll('#day-table td.day-name')].map(td => td.getBoundingClientRect().width))");
            if (width >= 1366)
                Assert.True(await page.EvaluateAsync<bool>("() => { const t = document.getElementById('day-table'); return t.scrollWidth <= t.parentElement.clientWidth + 1; }"),
                    "De tabel is breder dan zijn vak.");
            else Assert.True(widest <= width / 2.0, $"Een naamcel is {widest:F0} pixels breed.");
            // The page itself has no horizontal scroll (a wide table scrolls within its own box).
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth + 1"));
            Assert.Contains(LongWord, await page.Locator("#day-table").InnerTextAsync());   // nothing is left out
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); }
    }
}
