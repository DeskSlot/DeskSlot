using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The tab Meldingen on the page Agenda en e-mail, in Edge with the real admin.js and a simulated server:
/// the fields are sent as entered (recipients one per line, the kinds that are on), the message after Opslaan and after
/// Testmelding versturen stands under its own button, and the status shows the last alert and the state of TOPdesk,
/// never an address. The sending itself is tested in AlertTests (unit) and AlertApiTests (web).
/// </summary>
public class AlertTabTests : UiTest
{
    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private const string Status = """{"last":null,"waiting":0,"topdeskDown":true,"topdeskSince":"maandag 5 oktober 2026 om 08:00","notPossible":null}""";
    private const string Tab = """{"enabled":false,"recipients":[],"kinds":[{"id":1008,"label":"Storing van TOPdesk","on":true}],"maxRecipients":10,"status":""" + Status + "}";
    private const string AfterTest = """{"message":"De testmelding is verstuurd.","status":{"last":{"at":"maandag 5 oktober 2026 om 08:05","kind":"Storing van TOPdesk","phase":"Started","test":true,"ok":true,"reason":null},"waiting":0,"topdeskDown":false,"topdeskSince":null,"notPossible":null}}""";

    private static async Task<(IPlaywright, IBrowser, IPage)> OpenAsync(List<(string Path, string Body)> posts, List<string> errors)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1300, Height = 1000 } })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (method is "POST" or "PUT") lock (posts) posts.Add((method + " " + path, route.Request.PostData ?? ""));
            if (path.StartsWith("/api/"))
            {
                var (status, body) = (method, path) switch
                {
                    ("GET", "/api/admin/calendar/alerts") => (200, Tab),
                    ("PUT", "/api/admin/calendar/alerts") when (route.Request.PostData ?? "").Contains("elders") =>
                        (400, """{"errors":["Het adres iemand@elders.example.com valt buiten de toegestane ontvangstdomeinen op het tabblad Verbinding."]}"""),
                    ("PUT", "/api/admin/calendar/alerts") => (200, """{"changes":"meldingen per e-mail: uit → aan","status":""" + Status + "}"),
                    ("POST", "/api/admin/calendar/alerts/test") => (200, AfterTest),
                    ("GET", "/api/auth/me") => (401, "{}"),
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
        // Only the tab itself: the rest of the page has its own tests.
        await page.EvaluateAsync("async () => { st.me = { name: 'Beheer', role: 'Admin', mustChangePassword: false, source: 'local' }; calendarHtml = () => alertsHtml(); st.tab = 'calendar'; await loadAlerts(); render(); }");
        await page.WaitForSelectorAsync("#ntf-form");
        return (pw, browser, page);
    }

    [Fact]
    public async Task The_tab_sends_the_fields_and_the_message_stands_under_the_save_button()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors);
        try
        {
            Assert.False(await page.IsCheckedAsync("#ntf-enabled"));
            Assert.True(await page.IsCheckedAsync("#ntf-kind-1008"));
            Assert.Contains("Storing van TOPdesk", await page.InnerTextAsync("#ntf-form fieldset"));

            await page.CheckAsync("#ntf-enabled");
            await page.FillAsync("#ntf-recipients", "beheer@voorbeeld.nl\niemand@elders.example.com");
            await page.ClickAsync("button[data-a=ntfsave]");
            var refused = page.Locator("#ntf-msg.msg");
            await refused.WaitForAsync();
            Assert.Contains("buiten de toegestane ontvangstdomeinen", await refused.InnerTextAsync());
            Assert.Equal("alert", await refused.GetAttributeAsync("role"));
            // The message stands right under the row with Opslaan, before the test.
            Assert.True(await page.EvaluateAsync<bool>("() => document.querySelector('#ntf-msg').previousElementSibling.querySelector('[data-a=ntfsave]') !== null"));
            var put = JsonNode.Parse(posts.Last(p => p.Path == "PUT /api/admin/calendar/alerts").Body)!;
            Assert.True((bool)put["enabled"]!);
            Assert.Equal(2, put["recipients"]!.AsArray().Count);
            Assert.Equal(1008, (int)put["on"]!.AsArray().Single()!);

            await page.FillAsync("#ntf-recipients", "beheer@voorbeeld.nl");
            await page.UncheckAsync("#ntf-kind-1008");
            await page.ClickAsync("button[data-a=ntfsave]");
            await page.WaitForSelectorAsync("#ntf-msg.note:has-text('De meldingen zijn opgeslagen.')");
            put = JsonNode.Parse(posts.Last(p => p.Path == "PUT /api/admin/calendar/alerts").Body)!;
            Assert.Empty(put["on"]!.AsArray());
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task The_status_and_the_test_alert_with_its_message_under_its_own_button()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors);
        try
        {
            Assert.Equal("Er is nog geen melding verstuurd sinds de start van de app.", await page.InnerTextAsync("#ntf-last"));
            Assert.Equal("TOPdesk: nu een storing, sinds maandag 5 oktober 2026 om 08:00.", await page.InnerTextAsync("#ntf-topdesk"));

            await page.ClickAsync("button[data-a=ntftest]");
            await page.WaitForSelectorAsync("#ntf-msg.note:has-text('De testmelding is verstuurd.')");
            Assert.True(await page.EvaluateAsync<bool>("() => document.querySelector('#ntf-msg').previousElementSibling.querySelector('[data-a=ntftest]') !== null"));
            Assert.Equal("Laatste melding: maandag 5 oktober 2026 om 08:05, testmelding: verstuurd.", await page.InnerTextAsync("#ntf-last"));
            Assert.Equal("TOPdesk: nu geen storing.", await page.InnerTextAsync("#ntf-topdesk"));
            Assert.Single(posts, p => p.Path == "POST /api/admin/calendar/alerts/test");
            Assert.DoesNotContain("@", await page.InnerTextAsync("#ntf-status"));
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }
}
