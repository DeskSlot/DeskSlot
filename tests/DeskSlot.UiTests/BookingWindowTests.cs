using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The booking window on the tab "Regels en capaciteit" in Edge: a window of 1 to 6 days gives the
/// warning of the server (409) with "Niet opslaan" as the prominent button; "Niet opslaan" saves nothing and shows the
/// saved values again, "Toch opslaan" saves with the confirmation; an empty saved window is shown when the tab opens.
/// The server is simulated with the same rules (BookingWindow); no running app.
/// </summary>
public class BookingWindowTests : UiTest
{
    private const string Message = "Met deze waarden kunnen gebruikers maar 1 dag vooruit kiezen (zaterdag 7 november 2026). Is dat de bedoeling?";

    private sealed class FakeRules
    {
        public int Min = 1, Weeks = 9;
        public string? WindowWarning;
        public readonly List<JsonObject> Puts = new();

        public string Get() =>
            "{\"options\":{\"capacity\":5,\"marginMinutes\":5,\"openingStart\":\"09:00\",\"openingEnd\":\"16:30\",\"minDaysAhead\":" + Min + ",\"maxWeeksAhead\":" + Weeks +
            ",\"holdMinutes\":10,\"breaks\":[],\"closedDates\":[]},\"overrides\":[],\"windowWarning\":" + (WindowWarning is null ? "null" : "\"" + WindowWarning + "\"") + "}";

        public (int, string) Put(string body)
        {
            var d = JsonNode.Parse(body)!.AsObject();
            lock (Puts) Puts.Add(d);
            int min = (int)d["options"]!["minDaysAhead"]!, weeks = (int)d["options"]!["maxWeeksAhead"]!;
            var days = weeks * 7 - min + 1;
            if (days <= 0) return (400, "{\"errors\":[\"Er zou dan niets te boeken zijn.\"]}");
            if (days < 7 && d["confirmShortWindow"]?.GetValue<bool>() != true)
                return (409, "{\"error\":\"ConfirmShortWindow\",\"days\":" + days + ",\"message\":\"" + Message + "\"}");
            (Min, Weeks, WindowWarning) = (min, weeks, null);
            return (200, "{\"overbooked\":[]}");
        }
    }

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(FakeRules rules, List<string> errors)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1200, Height = 1400 } })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (401, "{}"),
                    ("GET", "/api/admin/rules") => (200, rules.Get()),
                    ("PUT", "/api/admin/rules") => rules.Put(route.Request.PostData ?? "{}"),
                    ("GET", "/api/admin/overbooked") => (200, """{"overbooked":[]}"""),
                    ("POST", "/api/admin/rules/check") => (200, """{"overbooked":[]}"""),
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
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync("""async () => { st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; await loadAll(); await act("tab", "rules"); }""");
        await page.WaitForSelectorAsync("#f-min");
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static async Task SetWindow(IPage page, int min, int weeks)
    {
        await page.FillAsync("#f-min", min.ToString());
        await page.FillAsync("#f-max", weeks.ToString());
    }

    [Fact]
    public async Task A_short_window_asks_first_and_Niet_opslaan_saves_nothing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var rules = new FakeRules();
        var errors = new List<string>();
        var p = await OpenAsync(rules, errors);
        try
        {
            await SetWindow(p.Page, 7, 1);
            await p.Page.ClickAsync("button[data-a=save]");
            await p.Page.WaitForSelectorAsync("#r-confirm");
            Assert.Contains(Message, await p.Page.InnerTextAsync("#r-confirm"));
            // "Niet opslaan" is the prominent button, "Toch opslaan" the secondary one; the normal save button is gone.
            Assert.Equal("btn", await p.Page.GetAttributeAsync("button[data-a=rulescancel]", "class"));
            Assert.Equal("btn sec", await p.Page.GetAttributeAsync("button[data-a=rulessaveconfirm]", "class"));
            Assert.Equal(0, await p.Page.Locator("button[data-a=save]").CountAsync());

            await p.Page.ClickAsync("button[data-a=rulescancel]");
            await p.Page.WaitForSelectorAsync("button[data-a=save]");
            Assert.Equal(0, await p.Page.Locator("#r-confirm").CountAsync());
            Assert.Equal((1, 9), (rules.Min, rules.Weeks));
            Assert.Equal("1", await p.Page.InputValueAsync("#f-min"));
            Assert.Equal("9", await p.Page.InputValueAsync("#f-max"));
            Assert.Single(rules.Puts);
            Assert.False(rules.Puts[0]["confirmShortWindow"]!.GetValue<bool>());
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Toch_opslaan_saves_with_the_confirmation()
    {
        if (!OperatingSystem.IsWindows()) return;
        var rules = new FakeRules();
        var errors = new List<string>();
        var p = await OpenAsync(rules, errors);
        try
        {
            await SetWindow(p.Page, 7, 1);
            await p.Page.ClickAsync("button[data-a=save]");
            await p.Page.WaitForSelectorAsync("#r-confirm");
            // Wait for the answer of the request itself, not for a message.
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=rulessaveconfirm]"), r => r.Request.Method == "PUT");
            await p.Page.WaitForFunctionAsync("() => document.body.innerText.includes('De regels zijn opgeslagen')");
            Assert.Equal((7, 1), (rules.Min, rules.Weeks));
            Assert.True(rules.Puts[^1]["confirmShortWindow"]!.GetValue<bool>());
            Assert.Equal("7", await p.Page.InputValueAsync("#f-min"));

            // A window of 7 days or more saves at once, without a warning.
            await SetWindow(p.Page, 1, 9);
            // The message of the first save is still on the screen: wait for the answer of this PUT.
            await p.Page.RunAndWaitForResponseAsync(() => p.Page.ClickAsync("button[data-a=save]"), r => r.Request.Method == "PUT");
            await p.Page.WaitForFunctionAsync("() => document.body.innerText.includes('De regels zijn opgeslagen')");
            Assert.Equal((1, 9), (rules.Min, rules.Weeks));
            Assert.Equal(0, await p.Page.Locator("#r-confirm").CountAsync());
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task An_empty_saved_window_is_shown_when_the_tab_opens()
    {
        if (!OperatingSystem.IsWindows()) return;
        var rules = new FakeRules { Min = 14, Weeks = 1, WindowWarning = "Het boekingsvenster is nu leeg: geen enkele dienst is te boeken." };
        var errors = new List<string>();
        var p = await OpenAsync(rules, errors);
        try
        {
            Assert.Equal(1, await p.Page.Locator("#r-window-warn").CountAsync());
            Assert.Contains("Het boekingsvenster is nu leeg", await p.Page.InnerTextAsync("#r-window-warn"));
            Assert.Equal("14", await p.Page.InputValueAsync("#f-min"));
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }
}
