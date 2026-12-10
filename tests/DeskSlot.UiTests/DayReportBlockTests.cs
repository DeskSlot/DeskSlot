using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The block Dagrapport on the tab Agenda en e-mail and Nu mailen on the tab Afspraken, in Edge with the
/// real admin.js and a simulated server: the fields are sent as entered (recipients one per line, a 24-hour time),
/// the preview shows subject and attachment in the sandboxed frame, an error of the server stays in the block, and
/// Nu mailen posts the day and the address. The sending itself is tested in DayReportMailTests (unit).
/// </summary>
public class DayReportBlockTests : UiTest
{
    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private const string Block = """{"enabled":false,"recipients":[],"sendTime":"16:00","for":"NextWorkday","subject":"[DeskSlot] Afspraken voor {dag} {datum}","text":"","defaultTemplate":"<p>Hierbij de afspraken voor {dag} {datum}: {aantal}.</p>","defaultSubject":"x","maxRecipients":10,"status":{"lastDate":null,"lastState":null,"lastSent":null,"lastReason":null,"lastRecipients":0,"next":null,"nextReport":null,"notPossible":null}}""";
    private const string EmptyDay = """{"date":"2026-11-09","label":"maandag 9 november 2026","today":"2026-11-06","tomorrow":"2026-11-07","nextWorkday":"2026-11-09","outsideRetention":false,"retentionNote":null,"closed":true,"closedReason":"","empty":true,"filtered":false,"maxAppointments":1000,"services":[],"shown":[],"invitePossible":true,"inviteNote":null,"unrecorded":{"total":0,"days":[]},"entries":[]}""";

    private static async Task<(IPlaywright, IBrowser, IPage)> OpenAsync(List<(string Path, string Body)> posts, List<string> errors)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "en-US", ViewportSize = new() { Width = 1300, Height = 1000 } })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        var saved = Block;
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (method is "POST" or "PUT") lock (posts) posts.Add((method + " " + path, route.Request.PostData ?? ""));
            if (path == "/api/admin/calendar/preview/abc")
            {
                await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = "<p>Voorbeeld van het dagrapport</p>" });
                return;
            }
            if (path.StartsWith("/api/"))
            {
                var (status, body) = (method, path) switch
                {
                    ("GET", "/api/admin/calendar/dayreport") => (200, saved),
                    ("PUT", "/api/admin/calendar/dayreport") when (route.Request.PostData ?? "").Contains("elders") =>
                        (400, """{"errors":["Het adres iemand@elders.example.com valt buiten de toegestane ontvangstdomeinen van deze tab."]}"""),
                    ("PUT", "/api/admin/calendar/dayreport") => (200, """{"changes":"aan: uit → aan","status":{}}"""),
                    ("POST", "/api/admin/calendar/dayreport/preview") => (200, """{"url":"/api/admin/calendar/preview/abc","subject":"[DeskSlot] Afspraken voor maandag 9 november 2026","attachment":"afspraken-2026-11-09.pdf","day":"maandag 9 november 2026","count":3,"dayNote":null,"note":null}"""),
                    ("GET", "/api/desk/day") => (200, EmptyDay),
                    ("POST", "/api/desk/day/mail") => (200, """{"message":"Het dagrapport is verstuurd."}"""),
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
        return (pw, browser, page);
    }

    [Fact]
    public async Task The_block_sends_the_fields_shows_the_preview_and_keeps_an_error_in_the_block()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors);
        try
        {
            // Only the block itself: the rest of the tab has its own tests.
            await page.EvaluateAsync("async () => { st.me = { name: 'Beheer', role: 'Admin', mustChangePassword: false, source: 'local' }; calendarHtml = () => dayReportHtml(); st.tab = 'calendar'; await loadDayReport(); render(); }");
            await page.WaitForSelectorAsync("#dr-form");
            Assert.Equal("16", await page.InputValueAsync("#dr-time-h"));   // 24 hours, also in an English browser

            await page.CheckAsync("#dr-enabled");
            await page.FillAsync("#dr-recipients", "balie@voorbeeld.nl\niemand@elders.example.com");
            await page.SelectOptionAsync("#dr-time-h", "15");
            await page.ClickAsync("button[data-a=drsave]");
            await page.WaitForSelectorAsync("#dr-msg.msg:has-text('buiten de toegestane ontvangstdomeinen')");
            var put = JsonNode.Parse(posts.Last(p => p.Path == "PUT /api/admin/calendar/dayreport").Body)!;
            Assert.True((bool)put["enabled"]!);
            Assert.Equal("15:00", (string?)put["sendTime"]);
            Assert.Equal(2, put["recipients"]!.AsArray().Count);

            await page.FillAsync("#dr-recipients", "balie@voorbeeld.nl");
            await page.ClickAsync("button[data-a=drsave]");
            await page.WaitForSelectorAsync("#dr-msg.note:has-text('Het dagrapport is opgeslagen.')");

            await page.ClickAsync("button[data-a=drpreview]");
            await page.WaitForSelectorAsync("#dr-frame");
            Assert.Contains("afspraken-2026-11-09.pdf", await page.InnerTextAsync("#dr-attachment"));
            Assert.Equal("", await page.GetAttributeAsync("#dr-frame", "sandbox"));
            Assert.Contains("maandag 9 november 2026", await page.InnerTextAsync("#dr-subject-preview"));
            // The real number of that day, and no fixed example number in the help text.
            Assert.Equal("Het voorbeeld is het rapport van maandag 9 november 2026, met de afspraken die nu in de app staan: 3 afspraken.", await page.InnerTextAsync("#dr-preview-day"));
            Assert.Contains("{aantal} (het aantal afspraken van die dag)", await page.InnerTextAsync("#dr-subject-help"));
            Assert.DoesNotContain("12 afspraken", await page.InnerTextAsync("#dr-form"));
            var sent = JsonNode.Parse(posts.Last(p => p.Path == "POST /api/admin/calendar/dayreport/preview").Body)!;
            Assert.Equal("NextWorkday", (string?)sent["for"]);
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }

    [Fact]
    public async Task Nu_mailen_posts_the_day_and_the_address_also_for_a_closed_day()
    {
        if (!OperatingSystem.IsWindows()) return;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        var (pw, browser, page) = await OpenAsync(posts, errors);
        try
        {
            await page.EvaluateAsync("async () => { st.me = { name: 'Balie', role: 'Desk', mustChangePassword: false, source: 'local' }; await loadAll(); render(); }");
            await page.WaitForSelectorAsync("details.day-mail");
            await page.ClickAsync("details.day-mail summary");
            await page.FillAsync("#d-mail", "balie@voorbeeld.nl");
            await page.ClickAsync("button[data-a=daymail]");
            await page.WaitForSelectorAsync(".note:has-text('Het dagrapport is verstuurd.')");
            var body = JsonNode.Parse(posts.Single(p => p.Path == "POST /api/desk/day/mail").Body)!;
            Assert.Equal("2026-11-09", (string?)body["date"]);
            Assert.Equal("balie@voorbeeld.nl", (string?)body["address"]);
            Assert.Empty(errors);
        }
        finally { await browser.CloseAsync(); pw.Dispose(); }
    }
}
