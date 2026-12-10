using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// Cancelling by the desk on the page Afspraken in Edge, with the real admin.js and dialog.js and a small
/// simulated server: the button in the row and in the toolbar, the dialog with the reason (focus, Escape, an empty
/// reason stays in the dialog), the list "Geannuleerd door de balie", and the tab with the text of the mail and its
/// preview. Screenshots in bin/.../screenshots. No running app; the rules are checked in the unit and web tests.
/// </summary>
public class DeskCancelTests : UiTest
{
    private const string One = "11111111-1111-1111-1111-111111111111", Two = "22222222-2222-2222-2222-222222222222", Started = "33333333-3333-3333-3333-333333333333";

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

    private sealed class FakeDesk
    {
        public readonly Dictionary<string, (string Name, string Time, string Status, bool Started)> Rows = new()
        {
            [One] = ("Collega Een", "09:00 – 09:25", "Booked", false),
            [Two] = ("Collega Twee", "09:30 – 09:55", "Booked", false),
            [Started] = ("Collega Drie", "08:00 – 08:25", "Booked", true),
        };
        public readonly Dictionary<string, string> Cancelled = new();
        public readonly List<(string Path, string Body)> Posts = new();
        public bool Closed;
        /// <summary>Null: the mail goes; Off or MailNotConfigured: no mail (CancellationRules.NoMail).</summary>
        public string? NoMail;

        public string Day() => new JsonObject
        {
            ["date"] = "2026-11-16", ["label"] = "maandag 16 november 2026", ["today"] = "2026-11-12", ["tomorrow"] = "2026-11-13", ["nextWorkday"] = "2026-11-13",
            ["outsideRetention"] = false, ["closed"] = Closed, ["closedReason"] = Closed ? "Studiedag." : "", ["empty"] = Rows.Count == 0, ["filtered"] = false,
            ["maxAppointments"] = 1000, ["maxReason"] = 200, ["cancelMail"] = NoMail is null, ["cancelNoMail"] = NoMail,
            ["cancelNote"] = NoMail is null ? null : "De e-mail bij annuleren staat uit: de gebruiker krijgt alleen de afzegging in de agenda (als de agendakoppeling aan staat).",
            ["services"] = new JsonArray(new JsonObject { ["id"] = 1, ["label"] = "Laptop vervangen" }),
            ["shown"] = new JsonArray(new JsonObject { ["id"] = 1, ["label"] = "Laptop vervangen", ["count"] = Rows.Count }),
            ["invitePossible"] = true, ["inviteNote"] = null,
            ["unrecorded"] = new JsonObject { ["total"] = 0, ["days"] = new JsonArray() },
            ["entries"] = new JsonArray(Rows.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Key, ["time"] = r.Value.Time, ["name"] = r.Value.Name, ["organization"] = "Organisatie A", ["serviceId"] = 1,
                ["service"] = "Laptop vervangen", ["status"] = r.Value.Status, ["mark"] = "None",
                ["actions"] = r.Value.Started ? new JsonArray("Attended", "NoShow") : new JsonArray(),
                ["invite"] = null, ["canInvite"] = false, ["canCancel"] = !r.Value.Started
            }).ToArray()),
            ["cancelled"] = new JsonArray(Cancelled.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Key, ["time"] = c.Key == One ? "09:00 – 09:25" : "09:30 – 09:55", ["service"] = "Laptop vervangen",
                ["name"] = c.Key == One ? "Collega Een" : "Collega Twee", ["organization"] = "Organisatie A", ["reason"] = c.Value,
                ["mail"] = new JsonObject { ["state"] = c.Key == One ? "Failed" : "Pending", ["sent"] = null, ["reason"] = c.Key == One ? "Exchange weigerde de e-mail (ErrorServerBusy)." : null },
                ["canRetry"] = c.Key == One
            }).ToArray())
        }.ToJsonString();

        public (int Status, string Body) Post(string path, string body)
        {
            lock (Posts) Posts.Add((path, body));
            var b = JsonNode.Parse(body)!;
            if (path == "/api/desk/cancel")
            {
                var id = (string)b["id"]!;
                Cancelled[id] = (string)b["reason"]!;
                Rows.Remove(id);
                return (200, """{"cancelled":1,"message":"De afspraak is geannuleerd."}""");
            }
            if (path == "/api/desk/cancel/all")
            {
                var ids = b["ids"]!.AsArray().Select(x => (string)x!).ToList();
                foreach (var id in ids) { Cancelled[id] = (string)b["reason"]!; Rows.Remove(id); }
                return (200, $$"""{"cancelled":{{ids.Count}},"message":"{{ids.Count}} afspraken zijn geannuleerd."}""");
            }
            if (path == "/api/desk/cancel/retry") return (200, """{"message":"De e-mail wordt opnieuw verstuurd."}""");
            return (200, "{}");
        }
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(FakeDesk fake, List<string> errors, string role = "Desk", int width = 1300, bool dark = false)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new()
        {
            Locale = "nl-NL", ViewportSize = new() { Width = width, Height = 1000 }, ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        })).NewPageAsync();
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
                    ("GET", "/api/desk/day") => (200, fake.Day()),
                    ("GET", "/api/admin/rules") => (200, AdminFrameTests.Rules),
                    ("GET", "/api/admin/overbooked") => (200, """{"overbooked":[]}"""),
                    ("GET", "/api/admin/calendar") => (200, AdminFrameTests.Calendar),
                    ("GET", "/api/admin/calendar/status") => (200, AdminFrameTests.CalendarStatus),
                    ("GET", "/api/admin/calendar/reminders") => (200, ReminderBlockTests.Reminders),
                    ("GET", "/api/admin/calendar/invitation") => (200, AdminFrameTests.Invitation),
                    ("GET", "/api/admin/calendar/dayreport") => (200, AdminFrameTests.DayReport),
                    ("GET", "/api/admin/calendar/cancellation") => (200, """{"enabled":true,"text":"","defaultTemplate":"<p>Beste {naam},</p><p>Reden: {reden}</p>","maxReason":200,"note":null}"""),
                    ("PUT", "/api/admin/calendar/cancellation") => Record(fake, path, route.Request.PostData, (200, """{"changes":"e-mail bij annuleren: aan → uit"}""")),
                    ("POST", "/api/admin/calendar/cancellation/preview") => Record(fake, path, route.Request.PostData,
                        (200, """{"url":"/api/admin/calendar/preview/abc","subject":"[DeskSlot] Afspraak geannuleerd: Laptop vervangen op maandag 16 november 2026","note":null}""")),
                    ("GET", "/api/admin/calendar/preview/abc") => (200, "<p>Reden: De balie is op deze dag gesloten.</p>"),
                    ("POST", _) => fake.Post(path, route.Request.PostData ?? "{}"),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = path.Contains("/preview/") ? "text/html" : "application/json", Body = body });
                return;
            }
            var file = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = file.EndsWith(".js") ? "text/javascript" : file.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(file), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForFunctionAsync("() => typeof act === 'function' && !!window.Quill");
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync($"async () => {{ st.me = {{ name: 'Balie', role: '{role}', mustChangePassword: false, source: 'local' }}; await loadAll(); render(); }}");
        await page.WaitForSelectorAsync("#day-table");
        return (pw, browser, page);
    }

    private static (int, string) Record(FakeDesk fake, string path, string? body, (int, string) answer)
    {
        lock (fake.Posts) fake.Posts.Add((path, body ?? ""));
        return answer;
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static ILocator Row(IPage page, string id) => page.Locator($"#day-table tr[data-id='{id}']");

    [Fact]
    public async Task One_appointment_is_cancelled_with_a_reason_and_escape_keeps_it()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new FakeDesk();
        List<string> errors = new();
        var p = await OpenAsync(fake, errors);
        try
        {
            // A started appointment has the attendance buttons and no Annuleren.
            Assert.Equal(0, await Row(p.Page, Started).Locator("button[data-a=daycancel]").CountAsync());
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "annuleren-afspraken.png"), FullPage = true });

            var button = Row(p.Page, One).GetByRole(AriaRole.Button, new() { Name = "Afspraak van Collega Een om 09:00 annuleren" });
            await button.ClickAsync();
            var d = p.Page.Locator(AppDialogs.Open);
            await d.WaitForAsync();
            Assert.Equal("Afspraak annuleren", await d.Locator("h2").InnerTextAsync());
            Assert.Equal(["Afspraak annuleren", "Niet annuleren"], await AppDialogs.ButtonsAsync(p.Page));
            Assert.Contains("Je annuleert de afspraak van Collega Een voor Laptop vervangen op maandag 16 november 2026 om 09:00.", await d.InnerTextAsync());
            // The first focus is in the field of the reason; Escape is Niet annuleren.
            Assert.Equal("Reden (de gebruiker leest deze in de e-mail)", await p.Page.EvaluateAsync<string>("() => document.activeElement.labels[0].innerText"));
            Assert.Equal("200", await d.Locator("input").GetAttributeAsync("maxlength"));
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "annuleren-dialoog.png") });
            await p.Page.Keyboard.PressAsync("Escape");
            await p.Page.Locator("dialog.app-dialog").WaitForAsync(new() { State = WaitForSelectorState.Detached });
            Assert.DoesNotContain(fake.Posts, x => x.Path == "/api/desk/cancel");

            // An empty reason stays in the dialog with a message; then a real reason.
            await button.ClickAsync();
            await d.WaitForAsync();
            await d.GetByRole(AriaRole.Button, new() { Name = "Afspraak annuleren", Exact = true }).ClickAsync();
            await Assertions.Expect(d.Locator(".msg")).ToHaveTextAsync("Vul een reden in; de gebruiker leest die in de e-mail.");
            Assert.Equal("true", await d.Locator("input").GetAttributeAsync("aria-invalid"));
            await d.Locator("input").FillAsync("De balie is op deze dag gesloten.");
            await d.GetByRole(AriaRole.Button, new() { Name = "Afspraak annuleren", Exact = true }).ClickAsync();

            await Assertions.Expect(p.Page.Locator("#day-cancelled")).ToContainTextAsync("De balie is op deze dag gesloten.");
            Assert.Equal(0, await Row(p.Page, One).CountAsync());
            await Assertions.Expect(p.Page.Locator("[data-msg][role=status]")).ToHaveTextAsync("De afspraak is geannuleerd.");
            var post = JsonNode.Parse(fake.Posts.Single(x => x.Path == "/api/desk/cancel").Body)!;
            Assert.Equal(One, (string)post["id"]!);
            Assert.Equal("De balie is op deze dag gesloten.", (string)post["reason"]!);
            await Assertions.Expect(p.Page.Locator("#d-cancelled-title")).ToHaveTextAsync("Geannuleerd door de balie (1)");
            await Assertions.Expect(p.Page.Locator("#day-cancelled")).ToContainTextAsync("E-mail mislukt: Exchange weigerde de e-mail (ErrorServerBusy).");
            await p.Page.GetByRole(AriaRole.Button, new() { Name = "E-mail aan Collega Een opnieuw proberen" }).ClickAsync();
            await Assertions.Expect(p.Page.Locator("[data-msg][role=status]")).ToHaveTextAsync("De e-mail wordt opnieuw verstuurd.");
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "annuleren-geannuleerd.png"), FullPage = true });
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task All_of_the_day_asks_once_with_the_number_and_the_reason_of_a_closed_day()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new FakeDesk { Closed = true };
        List<string> errors = new();
        var p = await OpenAsync(fake, errors);
        try
        {
            await p.Page.ClickAsync("#d-cancelall");
            var d = p.Page.Locator(AppDialogs.Open);
            await d.WaitForAsync();
            Assert.Equal("Alle afspraken van maandag 16 november 2026 annuleren", await d.Locator("h2").InnerTextAsync());
            Assert.Equal(["2 afspraken annuleren", "Niet annuleren"], await AppDialogs.ButtonsAsync(p.Page));
            Assert.Equal(2, await d.Locator(".dialog-list li").CountAsync());
            Assert.Equal("De balie is op deze dag gesloten.", await d.Locator("input").InputValueAsync());
            Assert.Contains("De gebruikers krijgen een afzegging in de agenda en een e-mail met de reden.", await d.InnerTextAsync());
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "annuleren-hele-dag.png") });
            await d.GetByRole(AriaRole.Button, new() { Name = "2 afspraken annuleren", Exact = true }).ClickAsync();

            await Assertions.Expect(p.Page.Locator("[data-msg][role=status]")).ToHaveTextAsync("2 afspraken zijn geannuleerd.");
            var post = JsonNode.Parse(fake.Posts.Single(x => x.Path == "/api/desk/cancel/all").Body)!;
            Assert.Equal([One, Two], post["ids"]!.AsArray().Select(x => (string)x!).Order());
            Assert.Equal(0, await p.Page.Locator("#d-cancelall").CountAsync());   // nothing left to cancel
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    // The field of the reason follows whether a mail goes; the reason stays required in both states.
    [Theory]
    [InlineData(null, "Reden (de gebruiker leest deze in de e-mail)", "Geen namen of persoonsgegevens; hooguit 200 tekens.", "Vul een reden in; de gebruiker leest die in de e-mail.")]
    [InlineData("Off", "Reden (alleen zichtbaar voor de balie; de e-mail staat uit)", "De reden staat bij de afspraak op deze pagina. Geen namen of persoonsgegevens; hooguit 200 tekens.", "Vul een reden in; die staat bij de afspraak op deze pagina.")]
    [InlineData("MailNotConfigured", "Reden (alleen zichtbaar voor de balie; e-mail versturen is niet ingesteld)", "De reden staat bij de afspraak op deze pagina. Geen namen of persoonsgegevens; hooguit 200 tekens.", "Vul een reden in; die staat bij de afspraak op deze pagina.")]
    public async Task The_field_of_the_reason_follows_whether_a_mail_goes(string? noMail, string label, string hint, string empty)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new FakeDesk { NoMail = noMail };
        List<string> errors = new();
        var p = await OpenAsync(fake, errors);
        try
        {
            await Row(p.Page, One).GetByRole(AriaRole.Button, new() { Name = "Afspraak van Collega Een om 09:00 annuleren" }).ClickAsync();
            var d = p.Page.Locator(AppDialogs.Open);
            await d.WaitForAsync();
            Assert.Equal(label, await d.Locator("label").InnerTextAsync());
            Assert.Equal(hint, await d.Locator("p.hint").InnerTextAsync());
            var text = await d.InnerTextAsync();
            if (noMail is null) Assert.Contains("een e-mail met de reden", text);
            else Assert.Contains("de gebruiker krijgt alleen de afzegging", text);
            // The label names the field for a screen reader too.
            Assert.Equal(label, await p.Page.EvaluateAsync<string>("() => document.activeElement.labels[0].innerText"));
            await d.GetByRole(AriaRole.Button, new() { Name = "Afspraak annuleren", Exact = true }).ClickAsync();
            await Assertions.Expect(d.Locator(".msg")).ToHaveTextAsync(empty);   // still required
            Assert.DoesNotContain(fake.Posts, x => x.Path == "/api/desk/cancel");
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"annuleren-reden-{noMail ?? "mail"}.png") });
            await d.Locator("input").FillAsync("Proef.");
            await d.GetByRole(AriaRole.Button, new() { Name = "Afspraak annuleren", Exact = true }).ClickAsync();
            await Assertions.Expect(p.Page.Locator("[data-msg][role=status]")).ToHaveTextAsync("De afspraak is geannuleerd.");
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_tab_with_the_text_of_the_mail_saves_and_shows_a_preview(bool dark)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new FakeDesk();
        List<string> errors = new();
        var p = await OpenAsync(fake, errors, "Admin", dark: dark);
        try
        {
            await p.Page.ClickAsync("button.nav-item[data-v=calendar]");
            await p.Page.ClickAsync("#tab-calendar-cancellation");
            await Assertions.Expect(p.Page.Locator("#cxl-title")).ToHaveTextAsync("Annuleren door de balie");
            Assert.True(await p.Page.Locator("#cxl-enabled").IsCheckedAsync());
            await p.Page.ClickAsync("button[data-a=cxlpreview]");
            await Assertions.Expect(p.Page.Locator("#cxl-subject")).ToHaveTextAsync("Onderwerp: [DeskSlot] Afspraak geannuleerd: Laptop vervangen op maandag 16 november 2026");
            await p.Page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"annuleren-tabblad-{(dark ? "donker" : "licht")}.png"), FullPage = true });

            await p.Page.UncheckAsync("#cxl-enabled");
            await p.Page.ClickAsync("button[data-a=cxlsave]");
            await Assertions.Expect(p.Page.Locator("#cxl-msg")).ToHaveTextAsync("De instellingen voor annuleren door de balie zijn opgeslagen.");
            var put = JsonNode.Parse(fake.Posts.Single(x => x.Path == "/api/admin/calendar/cancellation" && x.Body.Contains("enabled")).Body)!;
            Assert.False((bool)put["enabled"]!);
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }
}
