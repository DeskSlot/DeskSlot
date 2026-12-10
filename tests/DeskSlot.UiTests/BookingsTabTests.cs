using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The tab "Overzicht en export" (part) in Edge with simulated answers of the server: only for an
/// admin, filters in the body of a POST, pages, and the export offered as a file. No running app.
/// </summary>
public class BookingsTabTests : UiTest
{
    private const string Columns = "[\"Datum\",\"Tijd\",\"Dienst\",\"Gebruikersnaam\",\"Naam\",\"E-mailadres\",\"Organisatie\",\"Status\",\"Geannuleerd door\",\"Keer niet verschenen\"]";
    private const string Statuses = "[{\"code\":\"Booked\",\"label\":\"Geboekt\"},{\"code\":\"Attended\",\"label\":\"Verschenen\"},{\"code\":\"NoShow\",\"label\":\"Niet verschenen\"},{\"code\":\"Cancelled\",\"label\":\"Geannuleerd\"},{\"code\":\"Unregistered\",\"label\":\"Niet geregistreerd\"}]";

    private static string Page(int page) =>
        "{\"total\":60,\"page\":" + page + ",\"pageSize\":50,\"pages\":2,\"maxExportRows\":50000,\"columns\":" + Columns + ",\"rows\":[" +
        string.Join(",", Enumerable.Range(0, page == 1 ? 50 : 10).Select(i => $"[\"2026-11-04\",\"09:{i % 60:00}\",\"Laptop vervangen\",\"T{i:000}\",\"Test {(page - 1) * 50 + i:00}\",\"t{i}@example.nl\",\"Organisatie A\",\"{(i == 1 ? "Geannuleerd" : "Geboekt")}\",\"{(i == 1 ? "Balie" : "")}\",\"0\"]")) +
        "],\"services\":[{\"id\":1,\"label\":\"Laptop vervangen\"},{\"id\":2,\"label\":\"Telefoon vervangen\"}],\"statuses\":" + Statuses + "}";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(string role, List<(string Path, string Url, string Body)> sent, List<string> errors)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1300, Height = 1000 }, AcceptDownloads = true })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var uri = new Uri(route.Request.Url);
            var path = uri.AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                lock (sent) sent.Add((path, route.Request.Url, route.Request.PostData ?? ""));
                if (path == "/api/admin/bookings/export")
                {
                    await route.FulfillAsync(new()
                    {
                        Status = 200, ContentType = "text/csv; charset=utf-8",
                        Headers = new Dictionary<string, string> { ["Content-Disposition"] = "attachment; filename=deskslot-afspraken-2026-11-02-2027-01-04.csv" },
                        Body = "﻿Datum;Tijd\r\n2026-11-04;09:00\r\n"
                    });
                    return;
                }
                var body = path switch
                {
                    "/api/auth/me" => "{}",
                    "/api/admin/bookings/search" => Page((int?)JsonNode.Parse(route.Request.PostData ?? "{}")?["page"] ?? 1),
                    "/api/desk/day" => "{\"date\":\"2026-11-04\",\"label\":\"woensdag 4 november 2026\",\"today\":\"2026-11-04\",\"tomorrow\":\"2026-11-05\",\"nextWorkday\":\"2026-11-05\",\"outsideRetention\":false,\"closed\":false,\"closedReason\":\"\",\"empty\":true,\"filtered\":false,\"maxAppointments\":1000,\"services\":[],\"shown\":[],\"entries\":[]}",
                    "/api/admin/rules" => "{\"options\":{\"capacity\":5,\"marginMinutes\":5,\"openingStart\":\"09:00\",\"openingEnd\":\"16:30\",\"minDaysAhead\":1,\"maxWeeksAhead\":9,\"holdMinutes\":10,\"breaks\":[],\"closedDates\":[]},\"overrides\":[],\"windowWarning\":null}",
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
        await page.EvaluateAsync("async role => { st.me = { name: 'Proef', role, mustChangePassword: false, source: 'local' }; await loadAll(); render(); }", role);
        await page.WaitForSelectorAsync("#admin-nav");
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    [Fact]
    public async Task Desk_staff_do_not_see_the_tab()
    {
        if (!OperatingSystem.IsWindows()) return;
        List<(string, string, string)> sent = new(); List<string> errors = new();
        var p = await OpenAsync("Desk", sent, errors);
        try
        {
            Assert.Equal(0, await p.Page.Locator(".nav-item[data-v=bookings]").CountAsync());
            Assert.Equal(1, await p.Page.Locator(".nav-item[data-v=day]").CountAsync());
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task An_admin_filters_pages_and_exports_with_the_search_text_only_in_the_body()
    {
        if (!OperatingSystem.IsWindows()) return;
        List<(string Path, string Url, string Body)> sent = new(); List<string> errors = new();
        var p = await OpenAsync("Admin", sent, errors);
        try
        {
            await p.Page.ClickAsync(".nav-item[data-v=bookings]");
            await p.Page.WaitForSelectorAsync("#bk-table");
            Assert.Equal("60 afspraken", (await p.Page.TextContentAsync("#bk-total"))!.Trim());
            Assert.Equal(50, await p.Page.Locator("#bk-table tbody tr").CountAsync());
            Assert.Equal(10, await p.Page.Locator("#bk-table thead th").CountAsync());
            // The column Geannuleerd door, right after Status, with the value of the server.
            Assert.Equal("Geannuleerd door", (await p.Page.TextContentAsync("#bk-table thead th:nth-child(9)"))!.Trim());
            Assert.Equal(("Geannuleerd", "Balie"), ((await p.Page.TextContentAsync("#bk-table tbody tr:nth-child(2) td:nth-child(8)"))!.Trim(),
                (await p.Page.TextContentAsync("#bk-table tbody tr:nth-child(2) td:nth-child(9)"))!.Trim()));
            Assert.Equal("", (await p.Page.TextContentAsync("#bk-table tbody tr:nth-child(1) td:nth-child(9)"))!.Trim());

            // Filter: one day, a service, a status and a search text.
            await p.Page.CheckAsync("input[name=bk-mode][value=day]");
            await p.Page.FillAsync("#bk-date", "2026-11-04");
            await p.Page.CheckAsync(".bk-svc[value='2']");
            await p.Page.CheckAsync(".bk-st[value=Unregistered]");
            await p.Page.FillAsync("#bk-search", "jan@example.nl");
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=bksearch]"), r => r.Url.EndsWith("/api/admin/bookings/search", StringComparison.Ordinal));
            var search = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/bookings/search").Body)!;
            Assert.False((bool)search["all"]!);
            Assert.Equal(("2026-11-04", "2026-11-04"), ((string)search["from"]!, (string)search["to"]!));
            Assert.Equal([2], search["services"]!.AsArray().Select(v => (int)v!));
            Assert.Equal(["Unregistered"], search["statuses"]!.AsArray().Select(v => (string)v!));
            Assert.Equal("jan@example.nl", (string)search["search"]!);
            Assert.DoesNotContain(sent, s => s.Url.Contains("example.nl", StringComparison.Ordinal) || s.Url.Contains('?') && s.Path.Contains("bookings"));

            // Next page.
            await p.Page.ClickAsync("button[data-a=bkpage][data-v='1']");
            await p.Page.WaitForFunctionAsync("() => document.getElementById('bk-page')?.textContent === 'Pagina 2 van 2'");
            Assert.Equal(10, await p.Page.Locator("#bk-table tbody tr").CountAsync());
            Assert.True(await p.Page.Locator("button[data-a=bkpage][data-v='1']").IsDisabledAsync());

            // Export: the file is offered for download, with the same filters.
            var download = await p.Page.RunAndWaitForDownloadAsync(() => p.Page.ClickAsync("button[data-a=bkexport][data-v=csv]"));
            Assert.Equal("deskslot-afspraken-2026-11-02-2027-01-04.csv", download.SuggestedFilename);
            var export = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/bookings/export").Body)!;
            Assert.Equal("jan@example.nl", (string)export["search"]!);
            Assert.Equal("csv", (string)export["format"]!);
            // The Excel export: the same filters, another format.
            await p.Page.RunAndWaitForDownloadAsync(() => p.Page.ClickAsync("button[data-a=bkexport][data-v=xlsx]"));
            var xlsx = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/bookings/export").Body)!;
            Assert.Equal("xlsx", (string)xlsx["format"]!);
            Assert.Equal("jan@example.nl", (string)xlsx["search"]!);
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }
}
