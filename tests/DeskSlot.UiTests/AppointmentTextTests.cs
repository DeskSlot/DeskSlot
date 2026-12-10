using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The text of the appointment on the admin screens: the instructions and the own text of a service
/// in the editor of the start page, saved with formatting; the preview in a sandboxed iframe with what the server
/// made; the default text and the web address on the tab Agenda en e-mail. Edge with the real wwwroot files and
/// simulated answers of the server, so no running app is needed. Every check waits for the answer of the request.
/// </summary>
public class AppointmentTextTests : UiTest
{
    private const string Services = """
        [{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","description":"","instructions":"<p>Neem je <strong>pas</strong> mee</p>","appointmentText":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"futureReservations":0,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""}]
        """;
    private const string Calendar = """
        {"enabled":false,"kind":"ExchangeOnPremises","kinds":[{"id":"ExchangeOnPremises","name":"Exchange on-premises (EWS)"}],"serviceUrl":"","urlExample":"https://mail.voorbeeld.nl/EWS/Exchange.asmx","mailbox":"","kerberosOnly":true,"allowedDomains":[],"location":"","category":"Reservering Servicedesk","pendingFuture":0,"maxDomains":50,"development":false,"devEmailDomain":null,"traceFolder":null,"appointmentText":"","defaultTemplate":"<p>Beste {naam}, je hebt een afspraak.</p><p>{instructies}</p>","placeholders":["naam"],"appUrl":"","appUrlExample":"https://deskslot.example.nl/"}
        """;
    private const string Status = """{"pausedUntil":null,"pauseReason":null,"lastSuccess":null,"pending":0,"failed":[],"warnings":[]}""";
    private const string PreviewUrl = "/api/admin/calendar/preview/11111111-2222-3333-4444-555555555555";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(List<(string Method, string Path, string Body)> sent)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1200, Height = 900 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (sent) sent.Add(("ERROR", e, "")); };
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path == PreviewUrl)
            {
                var html = DeskSlot.Core.AppointmentPreview.InertLinks(
                    "<!DOCTYPE html><html><body><p id=\"x\">Beste Jan Voorbeeld</p><p><a id=\"l\" href=\"http://deskslot.test/\" style=\"color:#1f4e9a;text-decoration:underline\">http://deskslot.test/</a></p></body></html>");
                await route.FulfillAsync(new()
                {
                    Status = 200, ContentType = "text/html; charset=utf-8", Body = html,
                    Headers = new Dictionary<string, string> { ["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; img-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'; sandbox" }
                });
                return;
            }
            if (path == "/" || path == "/index.html")
            {
                // The app itself may not be framed: a click in the preview may not open it in the frame (the cause of a frame-ancestors message).
                lock (sent) sent.Add(("NAVIGATED", path, ""));
                await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = "<p>app</p>",
                    Headers = new Dictionary<string, string> { ["Content-Security-Policy"] = "frame-ancestors 'none'", ["X-Frame-Options"] = "DENY" } });
                return;
            }
            if (path.StartsWith("/api/"))
            {
                if (method != "GET") lock (sent) sent.Add((method, path, route.Request.PostData ?? ""));
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (401, "{}"),
                    ("GET", "/api/admin/services") => (200, Services),
                    ("GET", "/api/admin/access/values") => (200, "null"),
                    ("POST", "/api/admin/access/check") => (200, "null"),
                    ("GET", "/api/admin/services/1/personal") => (200, "null"),
                    ("GET", "/api/admin/calendar") => (200, Calendar),
                    ("GET", "/api/admin/calendar/status") => (200, Status),
                    ("GET", "/api/admin/calendar/reminders") => (200, ReminderBlockTests.Reminders),
                    ("PUT", "/api/admin/calendar") => (200, """{"changes":"x","switchedOff":false}"""),
                    ("POST", "/api/admin/calendar/preview") => (200, $$"""{"url":"{{PreviewUrl}}"}"""),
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
        await page.WaitForFunctionAsync("() => typeof act === 'function' && !!window.Quill");
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync("""async () => { st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; await loadAll(); }""");
        return (pw, browser, page);
    }

    private static async Task OpenServiceAsync(IPage page, List<(string Method, string Path, string Body)> sent)
    {
        await page.EvaluateAsync("""() => act("tab", "services")""");
        await page.ClickAsync("[data-a=editsvc][data-v='1']");
        // The service opens in a panel; the own text is on the tab Afspraaktekst.
        try { await page.ClickAsync("#tab-svc-text", new() { Timeout = 5000 }); await page.WaitForSelectorAsync("#s-appt-editor .ql-editor", new() { Timeout = 5000 }); }
        catch (TimeoutException) { Assert.Fail(string.Join(Environment.NewLine, sent.Where(s => s.Method == "ERROR").Select(s => s.Path)) + Environment.NewLine + await page.InnerTextAsync("body")); }
    }

    [Fact]
    public async Task The_service_form_edits_the_instructions_and_the_own_text_with_formatting()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            await OpenServiceAsync(page, sent);
            // The saved instructions are shown with their formatting, in the editor of the start page.
            Assert.Equal("pas", await page.InnerTextAsync("#s-instr-editor .ql-editor strong"));
            Assert.Equal("textbox", await page.GetAttributeAsync("#s-appt-editor .ql-editor", "role"));
            Assert.Equal("s-appt-label", await page.GetAttributeAsync("#s-appt-editor .ql-editor", "aria-labelledby"));

            // Bold, a list and a link in the own text of the service.
            await page.ClickAsync("#s-appt-editor .ql-editor");
            await page.Keyboard.TypeAsync("Hallo {naam} ");
            await page.ClickAsync("#s-appt-toolbar .ql-bold");
            await page.Keyboard.TypeAsync("vet");
            await page.ClickAsync("#s-appt-toolbar .ql-bold");
            await page.Keyboard.PressAsync("Enter");
            await page.ClickAsync("#s-appt-toolbar .ql-list[value=bullet]");
            await page.Keyboard.TypeAsync("punt");
            await page.Keyboard.PressAsync("Enter");
            await page.ClickAsync("#s-appt-toolbar .ql-list[value=bullet]");
            await page.Keyboard.TypeAsync("info");
            for (var i = 0; i < 4; i++) await page.Keyboard.PressAsync("Shift+ArrowLeft");
            await page.ClickAsync("#s-appt-toolbar .ql-link");
            Assert.Equal("https://", await page.InputValueAsync($"{AppDialogs.Open} input"));
            await page.FillAsync($"{AppDialogs.Open} input", "https://example.nl/info");
            await AppDialogs.AnswerAsync(page, "Toevoegen");

            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=savesvc]"),
                r => r.Url.EndsWith("/api/admin/services/1", StringComparison.Ordinal) && r.Request.Method == "PUT");
            var put = JsonNode.Parse(sent.Last(s => s.Method == "PUT" && s.Path == "/api/admin/services/1").Body)!;
            var text = (string)put["appointmentText"]!;
            Assert.Contains("Hallo {naam} <strong>vet</strong>", text);
            Assert.Contains("<ul><li>punt</li></ul>", text);
            Assert.Contains("<a href=\"https://example.nl/info\"", text);
            Assert.DoesNotContain("data-list", text);
            Assert.Equal("<p>Neem je <strong>pas</strong> mee</p>", (string)put["instructions"]!);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task The_preview_shows_the_page_of_the_server_in_a_sandboxed_iframe()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            await OpenServiceAsync(page, sent);
            await page.ClickAsync("#s-appt-editor .ql-editor");
            await page.Keyboard.TypeAsync("Eigen tekst");
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=apptpreview][data-v=svc]"),
                r => r.Url.EndsWith("/api/admin/calendar/preview", StringComparison.Ordinal));
            var frame = page.Locator("#svc-appt-frame");
            await frame.WaitForAsync();
            Assert.Equal("", await frame.GetAttributeAsync("sandbox"));   // no scripts, no forms, no same origin
            Assert.EndsWith(PreviewUrl, await frame.GetAttributeAsync("src"));
            Assert.Equal("Beste Jan Voorbeeld", await page.FrameLocator("#svc-appt-frame").Locator("#x").InnerTextAsync());

            // A click on a link in the preview goes nowhere, and the screen says so.
            Assert.Equal("Links zijn in het voorbeeld niet aanklikbaar.", await page.InnerTextAsync("#svc-appt-links"));
            var console = new List<string>();
            page.Console += (_, m) => { lock (console) console.Add(m.Text); };
            var link = page.FrameLocator("#svc-appt-frame").Locator("#l");
            Assert.Null(await link.GetAttributeAsync("href"));
            Assert.Null(await link.GetAttributeAsync("target"));
            await link.ClickAsync();
            await page.WaitForTimeoutAsync(500);
            Assert.Equal("Beste Jan Voorbeeld", await page.FrameLocator("#svc-appt-frame").Locator("#x").InnerTextAsync());
            Assert.DoesNotContain(sent, s => s.Method == "NAVIGATED");
            Assert.DoesNotContain(console, m => m.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase));
            Assert.Single(page.Context.Pages);

            // The screen sends the texts of the form; the server builds the page (the screen builds nothing itself).
            var post = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/calendar/preview").Body)!;
            Assert.Equal("<p>Eigen tekst</p>", (string)post["serviceText"]!);
            Assert.Equal("<p>Neem je <strong>pas</strong> mee</p>", (string)post["instructions"]!);
            Assert.Equal("Laptop vervangen", (string)post["serviceName"]!);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task The_calendar_page_saves_the_default_text_and_only_names_the_web_address()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            // On Verbinding only a sentence (here "niet ingesteld": the fake server has no web address).
            await page.EvaluateAsync("""async () => { await act("tab", "calendar"); showSub("calendar", "connection"); }""");
            Assert.Equal(0, await page.Locator("#c-appurl").CountAsync());
            Assert.Contains("niet ingesteld", await page.InnerTextAsync("#c-appurl-now"));
            Assert.Contains("pagina Instellingen, tabblad Algemeen", await page.InnerTextAsync("#c-appurl-now"));
            await page.ClickAsync("#tab-calendar-text");
            await page.WaitForSelectorAsync("#c-appt-editor .ql-editor");
            await page.ClickAsync("[data-a=apptdefault]");
            await page.WaitForSelectorAsync("#c-appt-editor .ql-editor >> text=Beste {naam}");

            // The preview sends only the text; the server uses the saved web address.
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=apptpreview][data-v=cal]"),
                r => r.Url.EndsWith("/api/admin/calendar/preview", StringComparison.Ordinal));
            await page.Locator("#cal-appt-frame").WaitForAsync();
            var post = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/calendar/preview").Body)!;
            Assert.Null(post["appUrl"]);
            Assert.NotNull(post["defaultText"]);

            // Opslaan on Afspraaktekst: the text, without a web address.
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("#panel-calendar-text [data-a=calsave]"),
                r => r.Url.EndsWith("/api/admin/calendar", StringComparison.Ordinal) && r.Request.Method == "PUT");
            var put = JsonNode.Parse(sent.Last(s => s.Method == "PUT" && s.Path == "/api/admin/calendar").Body)!;
            Assert.Null(put["appUrl"]);
            Assert.StartsWith("<p>Beste {naam}, je hebt een afspraak.</p>", (string)put["appointmentText"]!);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }
}
