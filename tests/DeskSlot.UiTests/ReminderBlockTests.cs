using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The block Herinneringen on the tab Agenda en e-mail: the switch, time, number per minute and prefix
/// saved, the text in the editor, the preview in a sandboxed iframe with the subject and the note without a web address
/// the test mail with the Dutch reason of a refusal, and the status without names. Edge with the real
/// wwwroot files and simulated answers of the server. Every check waits for the answer of the request, never for a
/// message that was already on the screen.
/// </summary>
public class ReminderBlockTests : UiTest
{
    public const string Reminders = """
        {"enabled":false,"time":"09:00","perMinute":30,"subjectPrefix":"[DeskSlot] ","text":"","defaultTemplate":"<p>Beste {naam}, dit is een herinnering.</p>","defaultPrefix":"[DeskSlot] ","minPerMinute":1,"maxPerMinute":60,"maxPrefix":40,"services":[{"id":1,"name":"Laptop vervangen","reminderDays":1}],"status":{"sentToday":2,"waiting":1,"failed":[{"id":"aaaaaaaa-1111-2222-3333-444444444444","start":"2026-11-09 10:00","service":"Laptop vervangen","reason":"Exchange weigerde de herinnering (ErrorInvalidRecipients)."}],"blocked":null,"blockedUntil":null,"lastRun":"2026-11-02 09:00","nextPlanned":"2026-11-03 09:00"}}
        """;
    private const string Calendar = """
        {"enabled":true,"kind":"ExchangeOnPremises","kinds":[{"id":"ExchangeOnPremises","name":"Exchange on-premises (EWS)"}],"serviceUrl":"https://mail.voorbeeld.nl/EWS/Exchange.asmx","urlExample":"https://mail.voorbeeld.nl/EWS/Exchange.asmx","mailbox":"balie@voorbeeld.nl","kerberosOnly":true,"allowedDomains":["voorbeeld.nl"],"location":"","category":"Reservering Servicedesk","pendingFuture":0,"maxDomains":50,"development":false,"devEmailDomain":null,"traceFolder":null,"appointmentText":"","defaultTemplate":"<p>x</p>","placeholders":["naam"],"appUrl":"","appUrlExample":"https://deskslot.example.nl/"}
        """;
    private const string Status = """{"pausedUntil":null,"pauseReason":null,"lastSuccess":null,"pending":0,"failed":[],"warnings":[]}""";
    private const string PreviewUrl = "/api/admin/calendar/preview/11111111-2222-3333-4444-555555555555";
    private const string SendAs = "Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.";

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
                await route.FulfillAsync(new() { Status = 200, ContentType = "text/html; charset=utf-8", Body = "<!DOCTYPE html><html><body><p id=\"x\">Beste Jan Voorbeeld, herinnering</p></body></html>" });
                return;
            }
            if (path.StartsWith("/api/"))
            {
                if (method != "GET") lock (sent) sent.Add((method, path, route.Request.PostData ?? ""));
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (401, "{}"),
                    ("GET", "/api/admin/calendar") => (200, Calendar),
                    ("GET", "/api/admin/calendar/status") => (200, Status),
                    ("GET", "/api/admin/calendar/reminders") => (200, Reminders),
                    ("PUT", "/api/admin/calendar/reminders") => (200, """{"changes":"herinneringen: uit → aan"}"""),
                    ("POST", "/api/admin/calendar/reminders/preview") => (200, $$"""{"url":"{{PreviewUrl}}","subject":"[Balie] Herinnering: Laptop vervangen op maandag 9 november 2026","note":"Het webadres van de app is niet ingesteld: de zin met de link wordt weggelaten."}"""),
                    ("POST", "/api/admin/calendar/reminders/test") => (422, $$"""{"error":"TestMailFailed","message":"De testmail is niet verstuurd: {{SendAs}}"}"""),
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
        // The block is on the tab Herinneringen of the page.
        await page.EvaluateAsync("""async () => { await act("tab", "calendar"); showSub("calendar", "reminders"); }""");
        try { await page.WaitForSelectorAsync("#c-rem-editor .ql-editor", new() { Timeout = 5000 }); }
        catch (TimeoutException) { Assert.Fail(string.Join(Environment.NewLine, sent.Where(s => s.Method == "ERROR").Select(s => s.Path)) + Environment.NewLine + await page.InnerTextAsync("body")); }
        return (pw, browser, page);
    }

    [Fact]
    public async Task The_block_shows_the_status_without_names_and_saves_the_settings_and_the_text()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            var status = await page.InnerTextAsync("#rem-status");
            Assert.Contains("De herinneringen staan uit", status);
            Assert.Contains("Vandaag verstuurd: 2.", status);
            Assert.Contains("Wachtend: 1.", status);
            Assert.Contains("Eerstvolgende geplande herinnering: 2026-11-03 09:00.", status);
            Assert.Contains("Exchange weigerde de herinnering (ErrorInvalidRecipients).", status);
            Assert.Equal("Herinnering opnieuw proberen: Laptop vervangen, 2026-11-09 10:00", await page.GetAttributeAsync("[data-a=remretry]", "aria-label"));
            Assert.Equal("c-rem-label", await page.GetAttributeAsync("#c-rem-editor .ql-editor", "aria-labelledby"));
            Assert.False(await page.IsCheckedAsync("#r-enabled"));
            Assert.Equal("09", await page.InputValueAsync("#r-time-h"));

            await page.CheckAsync("#r-enabled");
            await page.SelectOptionAsync("#r-time-h", "08");
            await page.SelectOptionAsync("#r-time .tf-m", "30");
            // The help names a prefix users know, not the name of the app, and says the default is empty.
            var help = await page.InnerTextAsync("#r-prefix-help");
            Assert.Contains("Standaard leeg.", help);
            Assert.Contains("[Servicedesk]", help);
            Assert.DoesNotContain("DeskSlot", help);
            await page.FillAsync("#r-prefix", "[Balie] ");
            await page.ClickAsync("[data-a=remdefault]");
            await page.WaitForSelectorAsync("#c-rem-editor .ql-editor >> text=dit is een herinnering");
            await page.ClickAsync("#c-rem-editor .ql-editor p");
            await page.Keyboard.PressAsync("End");
            await page.ClickAsync("#c-rem-toolbar .ql-bold");
            await page.Keyboard.TypeAsync(" Tot dan!");

            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=remsave]"),
                r => r.Url.EndsWith("/api/admin/calendar/reminders", StringComparison.Ordinal) && r.Request.Method == "PUT");
            var put = JsonNode.Parse(sent.Last(s => s.Method == "PUT" && s.Path == "/api/admin/calendar/reminders").Body)!;
            Assert.True((bool)put["enabled"]!);
            Assert.Equal("08:30", (string)put["time"]!);
            Assert.Equal(30, (int)put["perMinute"]!);   // the number per minute lives on the tab Verbinding: the saved value goes along
            Assert.Equal(0, await page.Locator("#r-perminute").CountAsync());
            Assert.Equal("[Balie] ", (string)put["subjectPrefix"]!);
            Assert.StartsWith("<p>Beste {naam}, dit is een herinnering.<strong> Tot dan!</strong></p>", (string)put["text"]!);
            await page.WaitForSelectorAsync("#r-msg >> text=De instellingen van de herinneringen zijn opgeslagen.");
            Assert.DoesNotContain(sent, s => s.Method == "ERROR");
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task The_number_per_minute_is_on_the_tab_Verbinding_for_all_mails_and_saved_with_the_reminders()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            await page.EvaluateAsync("""() => showSub("calendar", "connection")""");
            Assert.Equal("Maximaal aantal mails per minuut", (await page.InnerTextAsync("label[for=c-perminute]")).Trim());
            Assert.Contains("Geldt voor alle mails van de app samen: herinneringen, opnieuw uitnodigen, annuleren door de balie en de campagnes.",
                await page.InnerTextAsync("#c-perminute-help"));
            Assert.Equal("30", await page.InputValueAsync("#c-perminute"));
            await page.FillAsync("#c-perminute", "20");
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=calsave][data-v=connection]"),
                r => r.Url.EndsWith("/api/admin/calendar/reminders", StringComparison.Ordinal) && r.Request.Method == "PUT");
            var put = JsonNode.Parse(sent.Last(s => s.Method == "PUT" && s.Path == "/api/admin/calendar/reminders").Body)!;
            Assert.Equal(20, (int)put["perMinute"]!);
            Assert.False((bool)put["enabled"]!);                       // the other settings of the reminders as saved
            Assert.Equal("09:00", (string)put["time"]!);
            Assert.Equal("[DeskSlot] ", (string)put["subjectPrefix"]!);
            Assert.DoesNotContain(sent, s => s.Method == "ERROR");
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task The_preview_shows_the_subject_the_note_without_a_web_address_and_the_page_of_the_server()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            await page.FillAsync("#r-prefix", "[Balie] ");
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=rempreview]"),
                r => r.Url.EndsWith("/api/admin/calendar/reminders/preview", StringComparison.Ordinal));
            var frame = page.Locator("#rem-frame");
            await frame.WaitForAsync();
            Assert.Equal("", await frame.GetAttributeAsync("sandbox"));
            Assert.EndsWith(PreviewUrl, await frame.GetAttributeAsync("src"));
            Assert.Equal("Onderwerp: [Balie] Herinnering: Laptop vervangen op maandag 9 november 2026", await page.InnerTextAsync("#rem-subject"));
            Assert.Equal("Het webadres van de app is niet ingesteld: de zin met de link wordt weggelaten.", await page.InnerTextAsync("#rem-note"));
            Assert.Equal("Beste Jan Voorbeeld, herinnering", await page.FrameLocator("#rem-frame").Locator("#x").InnerTextAsync());
            var post = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/calendar/reminders/preview").Body)!;
            Assert.Equal("[Balie] ", (string)post["subjectPrefix"]!);
            Assert.Equal(1, (int)post["serviceId"]!);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    /// <summary>The frame redraws with every action and asks the preview again; after 10 minutes the
    /// server gives a small page with the preview policy. The frame shows the sentence, without a CSP violation.</summary>
    [Fact]
    public async Task An_expired_preview_shows_a_sentence_in_the_frame_without_a_csp_violation()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            await page.RouteAsync("http://deskslot.test" + PreviewUrl, route => route.FulfillAsync(new()
            {
                Status = 404, ContentType = "text/html; charset=utf-8", Body = DeskSlot.Core.AppointmentPreview.ExpiredPage(DeskSlot.Core.MailColors.FromTokens(File.ReadAllText(Path.Combine(Wwwroot(), "css", "tokens.css")))),
                Headers = new Dictionary<string, string> { [DeskSlot.Core.ContentSecurity.HeaderName] = DeskSlot.Core.ContentSecurity.PreviewPolicy, ["X-Frame-Options"] = "SAMEORIGIN" }
            }));
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=rempreview]"),
                r => r.Url.EndsWith("/api/admin/calendar/reminders/preview", StringComparison.Ordinal));
            await page.Locator("#rem-frame").WaitForAsync();
            Assert.Equal(DeskSlot.Core.AppointmentTexts.PreviewExpired, (await page.FrameLocator("#rem-frame").Locator("p").InnerTextAsync()).Trim());
            // The font of the mail frame (--font of tokens.css), not the default of the browser.
            var font = await page.FrameLocator("#rem-frame").Locator("body").EvaluateAsync<string>("b => getComputedStyle(b).fontFamily");
            Assert.Contains("Segoe UI", font);
            Assert.DoesNotContain("Times", font);
            // Another action redraws the page: the new frame asks again and still shows the sentence.
            await page.EvaluateAsync("""() => render()""");
            Assert.Equal(DeskSlot.Core.AppointmentTexts.PreviewExpired, (await page.FrameLocator("#rem-frame").Locator("p").InnerTextAsync()).Trim());
            Assert.DoesNotContain(sent, s => s.Method == "ERROR");
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    /// <summary>In the status boxes (Herinneringen, and Overzicht of Agenda en e-mail) the title of the
    /// box and its part are headings of the same level and the same size; the part is no longer bigger than the box.</summary>
    [Fact]
    public async Task The_title_and_the_part_of_a_status_box_are_headings_of_one_level_and_size()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            foreach (var box in new[] { "#rem-status", "#cal-status" })
            {
                var heads = await page.EvalOnSelectorAllAsync<string[]>($"{box} > h2, {box} > h3",
                    "hs => hs.map(h => h.tagName + ' ' + getComputedStyle(h).fontSize + ' ' + h.textContent)");
                Assert.True(heads.Length >= 2, $"{box}: {string.Join(" | ", heads)}");
                Assert.Single(heads.Select(h => string.Join(' ', h.Split(' ').Take(2))).Distinct());
                Assert.Equal(0, await page.Locator($"{box} > b").CountAsync());
            }
            Assert.StartsWith("H3 17px Status van de herinneringen", (await page.EvalOnSelectorAllAsync<string[]>("#rem-status > h3", "hs => hs.map(h => h.tagName + ' ' + getComputedStyle(h).fontSize + ' ' + h.textContent)"))[0]);
            Assert.Equal("H2 17px Mislukt", (await page.EvalOnSelectorAllAsync<string[]>("#cal-status > h2", "hs => hs.map(h => h.tagName + ' ' + getComputedStyle(h).fontSize + ' ' + h.textContent)"))[1]);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task The_test_mail_sends_the_typed_address_and_shows_the_dutch_reason_of_a_refusal()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync(sent);
        var page = p.Page;
        try
        {
            await page.FillAsync("#r-testaddress", "proef@voorbeeld.nl");
            await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a=remtest]"),
                r => r.Url.EndsWith("/api/admin/calendar/reminders/test", StringComparison.Ordinal));
            await page.WaitForSelectorAsync("#r-msg.msg");
            Assert.Equal("De testmail is niet verstuurd: " + SendAs, await page.InnerTextAsync("#r-msg"));
            Assert.Equal("alert", await page.GetAttributeAsync("#r-msg", "role"));
            var post = JsonNode.Parse(sent.Last(s => s.Path == "/api/admin/calendar/reminders/test").Body)!;
            Assert.Equal("proef@voorbeeld.nl", (string)post["address"]!);
            Assert.Equal(1, (int)post["serviceId"]!);
            // The address stays in the field for a second try.
            Assert.Equal("proef@voorbeeld.nl", await page.InputValueAsync("#r-testaddress"));
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }
}
