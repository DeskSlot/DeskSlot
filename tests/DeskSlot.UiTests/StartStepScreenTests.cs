using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The step for start times in Edge: the choice "Stap voor begintijden (min.)" on the page Regels en capaciteit loads with the saved
/// value, has the explanation below the row, can be changed with the keyboard and is sent when saving. Without the
/// value in the answer the choice shows 15 (the default of the server). The server is simulated; no running app.
/// </summary>
public class StartStepScreenTests : UiTest
{
    private const string Hint = "Stap voor begintijden: alle diensten beginnen op deze stap, vanaf de openingstijd. Kies de duur van een dienst plus de marge als veelvoud van de stap, dan blijft er geen tijd ongebruikt. Laat een pauze op de stap eindigen.";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static string Rules(string step) =>
        $$"""{"options":{"capacity":5,"marginMinutes":5,"openingStart":"09:00","openingEnd":"16:30","minDaysAhead":1,"leadTimeMinutes":0,"maxWeeksAhead":9,"holdMinutes":10{{step}},"breaks":[{"from":"12:00","to":"13:00"}],"closedDates":[]},"overrides":[],"windowWarning":null}""";

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page, List<string> Puts, List<string> Errors)> OpenAsync(string rules)
    {
        var root = Wwwroot();
        var puts = new List<string>();
        var errors = new List<string>();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1200, Height = 1400 } })).NewPageAsync();
        page.PageError += (_, e) => errors.Add(e);
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                if (method == "PUT" && path == "/api/admin/rules") lock (puts) puts.Add(route.Request.PostData ?? "");
                var body = (method, path) switch
                {
                    (_, "/api/auth/me") => "{}",
                    ("GET", "/api/admin/rules") => rules,
                    ("POST", "/api/admin/rules/check") => """{"overbooked":[],"closedDays":[]}""",
                    (_, "/api/admin/overbooked") or ("PUT", "/api/admin/rules") => """{"overbooked":[]}""",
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
        await page.EvaluateAsync("""async () => { st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; await loadAll(); await act("tab", "rules"); }""");
        await page.WaitForSelectorAsync("#f-step");
        return (pw, browser, page, puts, errors);
    }

    [Fact]
    public async Task The_choice_loads_changes_with_the_keyboard_and_is_saved()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (pw, browser, page, puts, errors) = await OpenAsync(Rules(",\"startStepMinutes\":20"));
        try
        {
            Assert.Equal("20", await page.InputValueAsync("#f-step"));
            Assert.Equal(["5", "10", "15", "20", "30"], await page.Locator("#f-step option").AllTextContentsAsync());
            Assert.Equal("Stap voor begintijden (min.)", (await page.Locator("label[for=f-step]").TextContentAsync())!.Trim());
            Assert.Equal("f-step-hint", await page.GetAttributeAsync("#f-step", "aria-describedby"));
            Assert.Equal(Hint, (await page.Locator("#f-step-hint").TextContentAsync())!.Trim());
            // The explanation is below the row of fields, not inside it (the fields keep one bottom line).
            Assert.Equal(0, await page.Locator(".grid #f-step-hint").CountAsync());

            await page.FocusAsync("#f-step");
            await page.Keyboard.PressAsync("ArrowDown");
            Assert.Equal("30", await page.InputValueAsync("#f-step"));

            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("button[data-a=save]"), r => r.Request.Method == "PUT");
            var sent = JsonNode.Parse(Assert.Single(puts))!;
            Assert.Equal(30, (int)sent["options"]!["startStepMinutes"]!);
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task Without_a_value_the_choice_shows_15()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (pw, browser, page, _, errors) = await OpenAsync(Rules(""));
        try
        {
            Assert.Equal("15", await page.InputValueAsync("#f-step"));
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }
}
