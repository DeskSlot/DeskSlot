using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The page Auditlog in Edge with simulated answers of the server: the filters (period with
/// the date fields of the period, kind grouped per area, who and a search text) go in the body of a POST, the list pages, and
/// the export is offered as a file. Screenshots in bin/.../screenshots. No running app.
/// </summary>
public class AuditLogTabTests : UiTest
{
    private const string Columns = "[\"Tijdstip\",\"Wie\",\"Soort\",\"Details\",\"Gebruiker\",\"Afspraak\"]";
    private const string Groups = """
        [{"code":"login","label":"Inloggen en sessies","kinds":[{"code":"login.succeeded","label":"lokale login"},{"code":"password.changed","label":"wachtwoord gewijzigd"}]},
         {"code":"appointments","label":"Afspraken en aanwezigheid","kinds":[{"code":"attendance.set","label":"aanwezigheid vastgelegd"}]},
         {"code":"old","label":"Oudere regels","kinds":[{"code":"old","label":"Oudere regels (van vóór de vaste soorten)"}]}]
        """;
    private const string Who = """[{"code":"system","label":"systeem"},{"code":"commandline","label":"opdrachtregel"},{"code":"sso","label":"SSO"},{"code":"unknown","label":"onbekend"}]""";

    /// <summary>An empty answer, for the tests of other pages that open the page Auditlog.</summary>
    internal const string Empty = "{\"total\":0,\"page\":1,\"pageSize\":50,\"pages\":1,\"maxExportRows\":50000,\"all\":false,\"from\":\"2026-10-14\",\"to\":\"2026-11-12\",\"columns\":"
        + Columns + ",\"rows\":[],\"groups\":" + Groups + ",\"who\":" + Who + "}";

    private static string Answer(JsonNode req)
    {
        var filtered = (string?)req["whoText"] is { Length: > 0 };
        var page = (int?)req["page"] ?? 1;
        var total = filtered ? 2 : 60;
        var count = filtered ? 2 : page == 1 ? 50 : 10;
        var rows = Enumerable.Range(0, count).Select(i => filtered
            ? (i == 0
                ? $"[\"2026-11-10 09:10:00\",\"anna.beheer\",\"aanwezigheid vastgelegd\",\"afspraak 7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e: Geboekt → Verschenen\",\"\",\"Laptop vervangen (2022), maandag 9 november 2026 09:00\"]"
                : $"[\"2026-11-11 09:11:00\",\"anna.beheer\",\"rol van gebruiker gewijzigd\",\"gebruiker 1592b1e5-0000-4000-8000-000000000001: Gebruiker → Baliemedewerker\",\"jan.jansen (id 1592b1e5)\",\"\"]")
            : $"[\"2026-11-12 0{i % 10}:{i % 60:00}:00\",\"{(i % 3 == 0 ? "systeem" : "beheerder")}\",\"lokale login\",\"\",\"\",\"\"]");
        return "{\"total\":" + total + ",\"page\":" + page + ",\"pageSize\":50,\"pages\":" + (filtered ? 1 : 2) + ",\"maxExportRows\":50000,\"all\":false,\"from\":\"2026-10-14\",\"to\":\"2026-11-12\",\"columns\":"
            + Columns + ",\"rows\":[" + string.Join(",", rows) + "],\"groups\":" + Groups + ",\"who\":" + Who + "}";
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

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(List<(string Path, string Body)> sent, List<string> errors, bool dark = false)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new()
        {
            Locale = "nl-NL", ViewportSize = new() { Width = 1300, Height = 1000 }, AcceptDownloads = true, ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                lock (sent) sent.Add((path, route.Request.PostData ?? ""));
                if (path == "/api/admin/auditlog/export")
                {
                    await route.FulfillAsync(new()
                    {
                        Status = 200, ContentType = "text/csv; charset=utf-8",
                        Headers = new Dictionary<string, string> { ["Content-Disposition"] = "attachment; filename=deskslot-auditlog-2026-10-14-2026-11-12.csv" },
                        Body = "﻿Tijdstip;Wie;Soort;Details;Gebruiker;Afspraak\r\n"
                    });
                    return;
                }
                var body = path switch
                {
                    "/api/auth/me" => "{}",
                    "/api/admin/auditlog/search" => Answer(JsonNode.Parse(route.Request.PostData ?? "{}")!),
                    "/api/desk/day" => "{\"date\":\"2026-11-12\",\"label\":\"donderdag 12 november 2026\",\"today\":\"2026-11-12\",\"tomorrow\":\"2026-11-13\",\"nextWorkday\":\"2026-11-13\",\"outsideRetention\":false,\"closed\":false,\"closedReason\":\"\",\"empty\":true,\"filtered\":false,\"maxAppointments\":1000,\"services\":[],\"shown\":[],\"entries\":[]}",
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
        await page.EvaluateAsync("async () => { st.me = { name: 'Proef', role: 'Admin', mustChangePassword: false, source: 'local' }; await loadAll(); render(); }");
        await page.WaitForSelectorAsync("#admin-nav");
        await page.ClickAsync(".nav-item[data-v=audit]");
        await page.WaitForSelectorAsync("#au-table");
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    [Fact]
    public async Task Filters_go_in_the_body_the_list_pages_and_the_export_is_a_file()
    {
        if (!OperatingSystem.IsWindows()) return;
        List<(string Path, string Body)> sent = new();
        List<string> errors = new();
        var p = await OpenAsync(sent, errors);
        try
        {
            var page = p.Page;
            // The first time the server chose the last 30 days; the fields show them.
            Assert.Equal("2026-10-14", await page.InputValueAsync("#au-from"));
            Assert.Equal("2026-11-12", await page.InputValueAsync("#au-to"));
            Assert.True(await page.IsDisabledAsync("#au-date"));
            await Assertions.Expect(page.Locator("#au-total")).ToHaveTextAsync("60 regels");
            Assert.Equal(["Exporteren naar Excel", "Exporteren naar CSV"], await page.Locator("[role=toolbar] button").AllInnerTextsAsync());
            // The kinds are grouped per area, with "Alles in …" and the old lines.
            Assert.Equal(["Inloggen en sessies", "Afspraken en aanwezigheid", "Oudere regels"], await page.Locator("#au-kind optgroup").EvaluateAllAsync<string[]>("o => o.map(x => x.label)"));
            Assert.Equal(1, await page.Locator("#au-kind option[value='area:login']").CountAsync());
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "auditlog-filters.png"), FullPage = true });

            // Next page.
            await page.ClickAsync("button[data-a=aupage][data-v='1']");
            await Assertions.Expect(page.Locator("#au-page")).ToHaveTextAsync("Pagina 2 van 2");

            // Eén dag switches the date fields at once.
            await page.CheckAsync("input[name=au-mode][value=day]");
            Assert.False(await page.IsDisabledAsync("#au-date"));
            Assert.True(await page.IsDisabledAsync("#au-from"));
            await page.CheckAsync("input[name=au-mode][value=range]");

            // A filter on kind (a whole area), who and a name: in the body of a POST, never in the address.
            await page.SelectOptionAsync("#au-kind", "area:login");
            await page.SelectOptionAsync("#au-who", "");
            await page.FillAsync("#au-whotext", "anna");
            await page.FillAsync("#au-search", "verschenen");
            await page.ClickAsync("button[data-a=ausearch]");
            await Assertions.Expect(page.Locator("#au-total")).ToHaveTextAsync("2 regels");
            var body = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/auditlog/search").Body)!;
            Assert.Equal(["login.succeeded", "password.changed"], body["kinds"]!.AsArray().Select(x => (string)x!));
            Assert.Equal("anna", (string)body["whoText"]!);
            Assert.Equal("verschenen", (string)body["search"]!);
            Assert.Equal(1, (int)body["page"]!);
            Assert.All(sent, s => Assert.DoesNotContain("anna", s.Path));
            await Assertions.Expect(page.Locator("#au-table")).ToContainTextAsync("Laptop vervangen (2022), maandag 9 november 2026 09:00");
            Assert.Equal(["Tijdstip", "Wie", "Soort", "Details", "Gebruiker", "Afspraak"], await page.Locator("#au-table thead th").AllInnerTextsAsync());
            Assert.Equal("jan.jansen (id 1592b1e5)", await page.Locator("#au-table tbody tr:nth-child(2) td:nth-child(5)").InnerTextAsync());
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "auditlog-gefilterd.png"), FullPage = true });

            // Export: the file with the same filters, and the message under the toolbar.
            var download = await page.RunAndWaitForDownloadAsync(() => page.ClickAsync("button[data-a=auexport][data-v=csv]"));
            Assert.Equal("deskslot-auditlog-2026-10-14-2026-11-12.csv", download.SuggestedFilename);
            var export = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/auditlog/export").Body)!;
            Assert.Equal("csv", (string)export["format"]!);
            Assert.Equal("anna", (string)export["whoText"]!);
            await Assertions.Expect(page.Locator("[data-msg][role=status]")).ToHaveTextAsync("Het bestand deskslot-auditlog-2026-10-14-2026-11-12.csv is gemaakt.");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "auditlog-export.png") });
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_page_reads_well_in_dark()
    {
        if (!OperatingSystem.IsWindows()) return;
        List<(string Path, string Body)> sent = new();
        List<string> errors = new();
        var p = await OpenAsync(sent, errors, dark: true);
        try
        {
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "auditlog-donker.png"), FullPage = true });
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }
}
