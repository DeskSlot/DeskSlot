using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// In Edge: saving rules that close a day with appointments first shows the warning of the
/// server (days and numbers, "er wordt niets geannuleerd of verzet") through askConfirm; cancelling saves nothing,
/// confirming saves. The server is simulated; no running app.
/// </summary>
public class ClosedDayWarningTests : UiTest
{
    private const string Intro = "Let op: je sluit 1 dag waarop nog afspraken staan.";
    private const string Line = "maandag 14 december 2026: 2 afspraken";
    private const string Footer = "De afspraken blijven staan: er wordt niets geannuleerd of verzet, en de gebruikers krijgen geen bericht. Annuleer ze daarna op de pagina Afspraken met Alle afspraken van deze dag annuleren; de gebruikers krijgen dan een afzegging en kunnen zelf een nieuwe afspraak maken. Toch opslaan?";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private const string Rules = """{"options":{"capacity":5,"marginMinutes":5,"openingStart":"09:00","openingEnd":"16:30","minDaysAhead":1,"maxWeeksAhead":9,"holdMinutes":10,"breaks":[],"closedDates":[]},"overrides":[],"windowWarning":null}""";
    private const string Check = """{"overbooked":[],"closedDays":[{"date":"2026-12-14","count":2,"line":"maandag 14 december 2026: 2 afspraken"}],"closedDaysIntro":"Let op: je sluit 1 dag waarop nog afspraken staan.","closedDaysFooter":"De afspraken blijven staan: er wordt niets geannuleerd of verzet, en de gebruikers krijgen geen bericht. Annuleer ze daarna op de pagina Afspraken met Alle afspraken van deze dag annuleren; de gebruikers krijgen dan een afzegging en kunnen zelf een nieuwe afspraak maken. Toch opslaan?"}""";

    [Fact]
    public async Task Closing_a_day_with_appointments_asks_first_and_cancel_saves_nothing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        var puts = 0;
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1200, Height = 1400 } })).NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, e) => errors.Add(e);
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                if (method == "PUT" && path == "/api/admin/rules") Interlocked.Increment(ref puts);
                var body = (method, path) switch
                {
                    (_, "/api/auth/me") => "{}",
                    ("GET", "/api/admin/rules") => Rules,
                    ("POST", "/api/admin/rules/check") => Check,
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
        await page.WaitForSelectorAsync("#f-min");

        // Cancel: the warning names the day and the number, and nothing is saved.
        await page.RunAndWaitForResponseAsync(() => page.ClickAsync("button[data-a=save]"), r => r.Url.EndsWith("/api/admin/rules/check"));
        // A warning while saving: Niet opslaan is the striking button and has the focus (BE3).
        Assert.Equal(["Niet opslaan", "Toch opslaan"], await AppDialogs.ButtonsAsync(page));
        Assert.Equal("Niet opslaan", await page.EvaluateAsync<string>("() => document.activeElement.textContent"));
        Assert.Equal(new[] { Line }, await page.Locator($"{AppDialogs.Open} .dialog-list li").AllInnerTextsAsync());
        var (title, message) = await AppDialogs.AnswerAsync(page, "Niet opslaan");
        Assert.Equal("Gesloten dagen met afspraken", title);
        Assert.StartsWith(Intro, message);
        Assert.EndsWith(Footer, message.TrimEnd());
        Assert.Equal(0, puts);

        // Confirm: the rules are saved.
        await page.ClickAsync("button[data-a=save]");
        await page.RunAndWaitForResponseAsync(() => AppDialogs.AnswerAsync(page, "Toch opslaan"), r => r.Request.Method == "PUT");
        Assert.Equal(1, puts);
        Assert.Empty(errors);
    }
}
