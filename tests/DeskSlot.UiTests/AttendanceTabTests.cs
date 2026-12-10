using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// Attendance on the tab Afspraken in Edge, with the real admin.js and a small simulated server that keeps
/// the status of three appointments: the buttons send the right request, the row shows the new status, "Opnieuw
/// uitnodigen?" follows Niet verschenen, and "Alles verschenen" asks with the number. No running app; the PDF itself
/// is checked in AttendancePdfTests (unit).
/// </summary>
public class AttendanceTabTests : UiTest
{
    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    /// <summary>The simulated server: per appointment the status, whether it has started, and an invitation.</summary>
    private sealed class FakeDesk
    {
        public readonly Dictionary<string, (string Name, string Time, string Status, bool Started, string? Invite)> Rows = new()
        {
            ["11111111-1111-1111-1111-111111111111"] = ("Collega Een", "09:00 – 09:25", "Booked", true, null),
            ["22222222-2222-2222-2222-222222222222"] = ("Collega Twee", "09:30 – 09:55", "Booked", true, null),
            ["33333333-3333-3333-3333-333333333333"] = ("Collega Drie", "15:00 – 15:25", "Booked", false, null),
        };
        public readonly List<(string Path, string Body)> Posts = new();

        private static string[] Actions(string status, bool started) => !started ? [] : status switch
        {
            "Booked" or "Unregistered" => ["Attended", "NoShow"],
            "Attended" => ["NoShow", "Booked"],
            "NoShow" => ["Attended", "Booked"],
            _ => []
        };

        public string Day()
        {
            var entries = new JsonArray(Rows.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Key, ["time"] = r.Value.Time, ["name"] = r.Value.Name, ["organization"] = "Organisatie A", ["serviceId"] = 1,
                ["service"] = "Laptop vervangen", ["status"] = r.Value.Status, ["mark"] = "None",
                ["actions"] = new JsonArray(Actions(r.Value.Status, r.Value.Started).Select(a => (JsonNode)JsonValue.Create(a)!).ToArray()),
                ["invite"] = r.Value.Invite is null ? null : new JsonObject { ["state"] = r.Value.Invite, ["sent"] = null, ["reason"] = null, ["canRetry"] = false },
                ["canInvite"] = r.Value.Status == "NoShow" && r.Value.Invite is null
            }).ToArray());
            return new JsonObject
            {
                ["date"] = "2026-11-04", ["label"] = "woensdag 4 november 2026", ["today"] = "2026-11-04", ["tomorrow"] = "2026-11-05", ["nextWorkday"] = "2026-11-05",
                ["outsideRetention"] = false, ["closed"] = false, ["closedReason"] = "", ["empty"] = false, ["filtered"] = false, ["maxAppointments"] = 1000,
                ["services"] = new JsonArray(new JsonObject { ["id"] = 1, ["label"] = "Laptop vervangen" }),
                ["shown"] = new JsonArray(new JsonObject { ["id"] = 1, ["label"] = "Laptop vervangen", ["count"] = Rows.Count }),
                ["invitePossible"] = true, ["inviteNote"] = null,
                ["unrecorded"] = new JsonObject
                {
                    ["total"] = 2,
                    ["days"] = new JsonArray(new JsonObject { ["date"] = "2026-11-03", ["label"] = "dinsdag 3 november 2026", ["count"] = 2 })
                },
                ["entries"] = entries
            }.ToJsonString();
        }

        public string Post(string path, string body)
        {
            lock (Posts) Posts.Add((path, body));
            var b = JsonNode.Parse(body)!;
            if (path == "/api/desk/attendance")
            {
                var id = (string)b["id"]!;
                var status = (string)b["status"]!;
                Rows[id] = Rows[id] with { Status = status };
                return new JsonObject { ["status"] = status, ["changed"] = true }.ToJsonString();
            }
            if (path == "/api/desk/attendance/all")
            {
                var changed = 0;
                foreach (var id in b["ids"]!.AsArray().Select(x => (string)x!))
                    if (Rows[id] is { Status: "Booked", Started: true } r) { Rows[id] = r with { Status = "Attended" }; changed++; }
                return new JsonObject { ["changed"] = changed }.ToJsonString();
            }
            if (path == "/api/desk/invite")
            {
                var id = (string)b["id"]!;
                Rows[id] = Rows[id] with { Invite = "Pending" };
                return "{\"message\":\"De uitnodiging wordt verstuurd.\"}";
            }
            return "{}";
        }
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(FakeDesk fake, List<string> errors)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1300, Height = 1000 } })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                var body = route.Request.Method == "POST" ? fake.Post(path, route.Request.PostData ?? "{}") : path == "/api/desk/day" ? fake.Day() : "{}";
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
        await page.EvaluateAsync("async () => { st.me = { name: 'Balie', role: 'Desk', mustChangePassword: false, source: 'local' }; await loadAll(); render(); }");
        await page.WaitForSelectorAsync("#day-table");
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static ILocator Row(IPage page, string id) => page.Locator($"#day-table tr[data-id='{id}']");

    [Fact]
    public async Task The_buttons_change_the_status_in_the_row_and_noshow_asks_to_invite_again()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new FakeDesk();
        List<string> errors = new();
        var p = await OpenAsync(fake, errors);
        try
        {
            const string one = "11111111-1111-1111-1111-111111111111", later = "33333333-3333-3333-3333-333333333333";
            // The warning about earlier days, with a button per day.
            await Assertions.Expect(p.Page.Locator("#d-unrecorded")).ToContainTextAsync("Er staan 2 afspraken van eerdere dagen zonder registratie");
            await Assertions.Expect(p.Page.Locator("button[data-a=daygo][data-v='2026-11-03']")).ToBeVisibleAsync();
            // Not started: no buttons, only the note.
            Assert.Equal(0, await Row(p.Page, later).Locator("button[data-a=att]").CountAsync());
            await Assertions.Expect(Row(p.Page, later)).ToContainTextAsync("Vanaf het begin van de afspraak");

            // Niet verschenen: the request, the status in the row, and the question with the name.
            await Row(p.Page, one).GetByRole(AriaRole.Button, new() { Name = "Niet verschenen: Collega Een, 09:00 – 09:25" }).ClickAsync();
            Assert.Equal(["Uitnodigen", "Niet uitnodigen"], await AppDialogs.ButtonsAsync(p.Page));
            var invite = await AppDialogs.AnswerAsync(p.Page, "Uitnodigen");
            Assert.Equal("Opnieuw uitnodigen", invite.Title);
            Assert.StartsWith("Opnieuw uitnodigen?", invite.Text);
            Assert.Contains("Collega Een", invite.Text);
            await Assertions.Expect(Row(p.Page, one).Locator(".day-status")).ToHaveTextAsync("Niet verschenen");
            await Assertions.Expect(Row(p.Page, one)).ToContainTextAsync("Uitnodiging wacht op versturen");
            Assert.Contains(fake.Posts, x => x.Path == "/api/desk/attendance" && x.Body.Contains("\"NoShow\""));
            Assert.Contains(fake.Posts, x => x.Path == "/api/desk/invite" && x.Body.Contains(one));

            // A wrong click is corrected: back to Geboekt with Terugzetten.
            await Row(p.Page, one).GetByRole(AriaRole.Button, new() { Name = "Terugzetten: Collega Een, 09:00 – 09:25" }).ClickAsync();
            await Assertions.Expect(Row(p.Page, one).Locator(".day-status")).ToHaveTextAsync("Geboekt");

            // Alles verschenen: asks with the number of started Booked rows (two of three), then both are Verschenen.
            await p.Page.ClickAsync("#d-all");
            var all1 = await AppDialogs.AnswerAsync(p.Page, "Op Verschenen zetten");
            Assert.Equal("Alles verschenen", all1.Title);
            Assert.StartsWith("2 afspraken die zijn begonnen", all1.Text);
            await Assertions.Expect(Row(p.Page, one).Locator(".day-status")).ToHaveTextAsync("Verschenen");
            await Assertions.Expect(Row(p.Page, "22222222-2222-2222-2222-222222222222").Locator(".day-status")).ToHaveTextAsync("Verschenen");
            await Assertions.Expect(Row(p.Page, later).Locator(".day-status")).ToHaveTextAsync("Geboekt");
            var all = JsonNode.Parse(fake.Posts.Last(x => x.Path == "/api/desk/attendance/all").Body)!;
            Assert.Equal(2, all["ids"]!.AsArray().Count);
            Assert.Empty(errors);
        }
        finally { await CloseAsync(p); }
    }
}
