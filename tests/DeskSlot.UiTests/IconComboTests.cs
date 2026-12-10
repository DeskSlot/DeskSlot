using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// Combination icons: two icons of the library with an ampersand, drawn by Icons.svg in icons.js.
/// The pages run in Edge with the real wwwroot files and simulated answers of the server, so no running app is
/// needed. The screenshots (light and dark, tile and list) go to bin\...\screenshots. Windows only (Edge).
/// </summary>
public class IconComboTests : UiTest
{
    private const string Services = """
        [{"id":1,"name":"Laptop en telefoon","subtitle":"allebei omruilen","icon":"laptop&phone","description":"","instructions":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"futureReservations":3,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""},
         {"id":2,"name":"Monitor vervangen","subtitle":"","icon":"monitor","description":"","instructions":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"futureReservations":0,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""},
         {"id":3,"name":"Oude dienst","subtitle":"onbekend icoon","icon":"bestaat-niet","description":"","instructions":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"futureReservations":0,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""}]
        """;
    private const string Tiles = """
        [{"id":1,"name":"Laptop en telefoon","subtitle":"allebei omruilen","icon":"laptop&phone","instructions":"","noAccess":null},
         {"id":2,"name":"Monitor vervangen","subtitle":"","icon":"monitor","instructions":"","noAccess":null},
         {"id":3,"name":"Oude dienst","subtitle":"onbekend icoon","icon":"bestaat-niet","instructions":"","noAccess":null}]
        """;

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

    private static async Task<(IPlaywright, IBrowser, IPage)> OpenAsync(string file, ColorScheme scheme, List<(string Method, string Path, string Body)> sent)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = 1200, Height = 900 } });
        var page = await context.NewPageAsync();
        // Errors of the page end up in "sent", so a failing test shows them.
        page.PageError += (_, e) => { lock (sent) sent.Add(("ERROR", e, "")); };
        page.Console += (_, m) => { if (m.Type == "error") lock (sent) sent.Add(("ERROR", m.Text, "")); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                if (method != "GET") lock (sent) sent.Add((method, path, route.Request.PostData ?? ""));
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (401, "{}"),
                    (_, "/api/me") => (200, """{"name":"Testgebruiker","sam":"USER1","source":"dev"}"""),
                    (_, "/api/start-page") => (200, """{"title":"Afspraak maken","subtitle":"","body":""}"""),
                    (_, "/api/services") => (200, Ui.TileList(Tiles)),
                    (_, "/api/my-reservations") => (200, "[]"),
                    ("GET", "/api/admin/services") => (200, Services),
                    ("POST", "/api/admin/services") => (200, "{}"),
                    // The blocks for access and personal exceptions are left out (null): not needed for the icon.
                    ("GET", "/api/admin/access/values") => (200, "null"),
                    ("POST", "/api/admin/access/check") => (200, "null"),
                    ("GET", "/api/admin/services/1/personal") => (200, "null"),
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
        await page.GotoAsync("http://deskslot.test/" + file);
        await page.WaitForFunctionAsync("() => typeof Icons === 'object'");
        return (pw, browser, page);
    }

    private static async Task OpenServicesAsync(IPage page)
    {
        await page.WaitForFunctionAsync("() => typeof act === 'function'");
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync("""async () => { st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; await loadAll(); await act("tab", "services"); }""");
        await page.WaitForSelectorAsync("text=Laptop en telefoon");
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    [Fact]
    public async Task A_combination_is_two_icons_and_an_ampersand_that_do_not_touch()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("index.html", ColorScheme.Light, new());
        try
        {
            // The drawing of laptop & phone, large: two groups and one ampersand, apart by at least the gap.
            var r = await p.Item3.EvaluateAsync<JsonElement>("""
                () => {
                  const d = document.createElement("div"); d.innerHTML = Icons.svg("laptop&phone", 640); document.body.appendChild(d);
                  const o = d.querySelector("svg").getBoundingClientRect();
                  const q = s => d.querySelector(s), box = e => { const b = e.getBoundingClientRect(); return [b.left - o.left, b.top - o.top, b.right - o.left, b.bottom - o.top]; };
                  const res = { groups: d.querySelectorAll("svg > g").length, amps: d.querySelectorAll("svg > path[data-part=amp]").length,
                    first: box(q("[data-part=first]")), second: box(q("[data-part=second]")), amp: box(q("[data-part=amp]")),
                    scale: Icons.layout("laptop", "phone").scale, label: Icons.label("laptop&phone") };
                  d.remove(); return res;
                }
                """);
            Assert.Equal(2, r.GetProperty("groups").GetInt32());
            Assert.Equal(1, r.GetProperty("amps").GetInt32());
            Assert.Equal("Laptop en Telefoon", r.GetProperty("label").GetString());
            Assert.InRange(r.GetProperty("scale").GetDouble(), 0.55, 0.8);
            var first = Rect(r.GetProperty("first")); var second = Rect(r.GetProperty("second")); var amp = Rect(r.GetProperty("amp"));
            // 640 px for 64 units: a gap of 3 units plus the stroke is at least 30 px between the outlines.
            Assert.True(Apart(first, second, 30), "eerste en tweede icoon raken elkaar");
            Assert.True(Apart(first, amp, 30) && Apart(second, amp, 30), "het & raakt een icoon");
            Assert.True(first[0] < second[0] && first[1] < second[1], "niet diagonaal: eerste linksboven, tweede rechtsonder");
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Every_pair_of_the_library_has_a_layout_without_touching()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("index.html", ColorScheme.Light, new());
        try
        {
            // All 650 ordered pairs (26 icons), drawn at 640 px; the real outlines of the drawings must stay apart.
            var bad = await p.Item3.EvaluateAsync<string[]>("""
                () => {
                  const out = [], d = document.createElement("div"); document.body.appendChild(d);
                  let o = null;
                  const box = e => { const b = e.getBoundingClientRect(); return [b.left - o.left, b.top - o.top, b.right - o.left, b.bottom - o.top]; };
                  const apart = (a, b) => a[2] + 30 <= b[0] || b[2] + 30 <= a[0] || a[3] + 30 <= b[1] || b[3] + 30 <= a[1];
                  for (const a of Icons.list) for (const b of Icons.list) {
                    if (a.key === b.key) continue;
                    const k = a.key + "&" + b.key, L = Icons.layout(a.key, b.key);
                    if (!L || L.scale < 0.45) { out.push(k + ": schaal " + (L && L.scale)); continue; }
                    d.innerHTML = Icons.svg(k, 640); o = d.querySelector("svg").getBoundingClientRect();
                    const f = box(d.querySelector("[data-part=first]")), s = box(d.querySelector("[data-part=second]")), m = box(d.querySelector("[data-part=amp]"));
                    if (!apart(f, s) || !apart(f, m) || !apart(s, m)) out.push(k + ": raakt");
                    if ([f, s, m].some(r => r[0] < -0.5 || r[1] < -0.5 || r[2] > 640.5 || r[3] > 640.5)) out.push(k + ": buiten het vak");
                  }
                  d.remove(); return out;
                }
                """);
            Assert.True(bad.Length == 0, string.Join("\n", bad));
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_box_of_each_icon_matches_its_drawing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("index.html", ColorScheme.Light, new());
        try
        {
            var bad = await p.Item3.EvaluateAsync<string[]>("""
                () => {
                  const out = [], ns = "http://www.w3.org/2000/svg", s = document.createElementNS(ns, "svg");
                  s.setAttribute("viewBox", "0 0 64 64"); s.setAttribute("width", "64"); s.setAttribute("height", "64"); document.body.appendChild(s);
                  for (const i of Icons.list) {
                    s.innerHTML = "<g>" + i.body + "</g>";
                    const b = s.querySelector("g").getBBox(), m = [b.x, b.y, b.x + b.width, b.y + b.height];
                    if (!i.box || m.some((v, n) => Math.abs(v - i.box[n]) > 0.5)) out.push(i.key + ": box " + JSON.stringify(i.box) + ", gemeten " + JSON.stringify(m.map(v => Math.round(v * 10) / 10)));
                  }
                  s.remove(); return out;
                }
                """);
            Assert.True(bad.Length == 0, string.Join("\n", bad));
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData("bestaat-niet")]
    [InlineData("laptop&laptop")]
    [InlineData("laptop&phone&monitor")]
    [InlineData("laptop&")]
    [InlineData("")]
    public async Task An_invalid_icon_shows_general_without_an_error(string key)
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("index.html", ColorScheme.Light, new());
        try
        {
            var r = await p.Item3.EvaluateAsync<JsonElement>("k => ({ svg: Icons.svg(k), general: Icons.svg('general'), nul: Icons.svg(null), label: Icons.label(k) })", key);
            Assert.Equal(r.GetProperty("general").GetString(), r.GetProperty("svg").GetString());
            Assert.Equal(r.GetProperty("general").GetString(), r.GetProperty("nul").GetString());
            Assert.Equal("Algemeen / overig", r.GetProperty("label").GetString());
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_picker_makes_a_combination_with_the_keyboard_and_saves_first_and_second()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await OpenAsync("admin/index.html", ColorScheme.Light, sent);
        var page = p.Item3;
        try
        {
            await OpenServicesAsync(page);
            await page.ClickAsync("[data-a=newsvc]");
            try { await page.WaitForSelectorAsync("#s-name", new() { Timeout = 5000 }); }
            catch (TimeoutException) { Assert.Fail(string.Join(Environment.NewLine, sent.Where(s => s.Method == "ERROR").Select(s => s.Path)) + Environment.NewLine + await page.InnerTextAsync("body")); }
            Assert.True(await page.Locator("#s-combo").IsHiddenAsync());
            await page.FillAsync("#s-name", "Laptop en telefoon");

            // Keyboard: the radio buttons of the picker are one group; the last one is "Combinatie".
            await page.FocusAsync("input[name=icon][value=laptop]");
            await page.Keyboard.PressAsync("ArrowLeft");
            Assert.True(await page.IsCheckedAsync("input[name=icon][value=combo]"));
            Assert.True(await page.Locator("#s-combo").IsVisibleAsync());
            Assert.Equal("Eerste icoon (linksboven)", (await page.Locator("label[for=s-icon1]").InnerTextAsync()).Trim());
            Assert.Equal("Tweede icoon (rechtsonder)", (await page.Locator("label[for=s-icon2]").InnerTextAsync()).Trim());

            // Two equal icons: a warning; then the second icon by keyboard.
            await page.SelectOptionAsync("#s-icon2", "laptop");
            Assert.True(await page.Locator("#s-combo-same").IsVisibleAsync());
            await page.FocusAsync("#s-icon2");
            await page.Keyboard.PressAsync("ArrowDown");
            Assert.Equal("phone", await page.InputValueAsync("#s-icon2"));
            Assert.True(await page.Locator("#s-combo-same").IsHiddenAsync());
            Assert.Equal("Laptop en Telefoon", await page.GetAttributeAsync("#s-combo-prev", "aria-label"));
            Assert.Equal("img", await page.GetAttributeAsync("#s-combo-prev", "role"));
            Assert.Equal(2, await page.Locator("#svc-preview svg > g").CountAsync());

            await page.ClickAsync("[data-a=savesvc]");
            await page.WaitForFunctionAsync("() => !document.getElementById('s-name')");
            var post = JsonNode.Parse(sent.Single(s => s.Method == "POST" && s.Path == "/api/admin/services").Body)!;
            Assert.Equal("laptop&phone", (string?)post["icon"]);
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData("licht")]
    [InlineData("donker")]
    public async Task Screenshots_of_the_tile_and_the_list(string mode)
    {
        if (!OperatingSystem.IsWindows()) return;
        var scheme = mode == "donker" ? ColorScheme.Dark : ColorScheme.Light;
        var dir = Shots();

        var p = await OpenAsync("index.html", scheme, new());
        try
        {
            await p.Item3.WaitForSelectorAsync(".tile");
            Assert.Equal(2, await p.Item3.Locator(".tile").First.Locator("svg > g").CountAsync());
            await p.Item3.Locator(".tiles").ScreenshotAsync(new() { Path = Path.Combine(dir, $"combinatie-tegel-{mode}.png") });
        }
        finally { await CloseAsync(p); }

        p = await OpenAsync("admin/index.html", scheme, new());
        try
        {
            await OpenServicesAsync(p.Item3);
            await p.Item3.Locator("table").First.ScreenshotAsync(new() { Path = Path.Combine(dir, $"combinatie-lijst-{mode}.png") });
            await p.Item3.ClickAsync("[data-a=editsvc][data-v='1']");
            await p.Item3.WaitForSelectorAsync("#s-combo-prev");
            Assert.True(await p.Item3.IsCheckedAsync("input[name=icon][value=combo]"));
            Assert.Equal("phone", await p.Item3.InputValueAsync("#s-icon2"));
            await p.Item3.Locator("#s-combo").ScrollIntoViewIfNeededAsync();
            Assert.Equal(1, await p.Item3.Locator(".icons").CountAsync());
            await p.Item3.Locator("#s-icon-box").ScreenshotAsync(new() { Path = Path.Combine(dir, $"combinatie-kiezer-{mode}.png") });
        }
        finally { await CloseAsync(p); }
    }

    // The five new icons at 40 px (the size of the list) and the combinations a desk will make.
    private static readonly string[] NewIcons = { "newstarter", "leaver", "account", "repair", "pickup" };
    private static readonly string[] NewCombos = { "repair&return", "repair&pickup", "newstarter&laptop", "leaver&return" };

    [Fact]
    public async Task The_new_icons_are_in_the_library_with_a_label_and_combine_well()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("index.html", ColorScheme.Light, new());
        try
        {
            var r = await p.Item3.EvaluateAsync<JsonElement>("""
                (a) => ({ labels: a.icons.map(k => Icons.label(k)), combos: a.combos.map(k => { const [x, y] = k.split("&"); const L = Icons.layout(x, y); return L ? L.scale : 0; }),
                          comboLabels: a.combos.map(k => Icons.label(k)) })
                """, new { icons = NewIcons, combos = NewCombos });
            Assert.Equal(new[] { "Nieuwe medewerker", "Uit dienst", "Account, wachtwoord of MFA", "Reparatie", "Ophalen" },
                r.GetProperty("labels").EnumerateArray().Select(x => x.GetString()).ToArray());
            Assert.Equal(new[] { "Reparatie en Retour / inleveren", "Reparatie en Ophalen", "Nieuwe medewerker en Laptop", "Uit dienst en Retour / inleveren" },
                r.GetProperty("comboLabels").EnumerateArray().Select(x => x.GetString()).ToArray());
            // The same bar as the existing pairs (Every_pair_of_the_library_has_a_layout_without_touching checks all of them).
            foreach (var s in r.GetProperty("combos").EnumerateArray()) Assert.InRange(s.GetDouble(), 0.5, 0.8);
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData("licht")]
    [InlineData("donker")]
    public async Task Screenshots_of_the_new_icons(string mode)
    {
        if (!OperatingSystem.IsWindows()) return;
        var scheme = mode == "donker" ? ColorScheme.Dark : ColorScheme.Light;
        var p = await OpenAsync("index.html", scheme, new());
        try
        {
            await p.Item3.WaitForSelectorAsync(".tile");
            // A row with the five icons at 40 px and one with the four combinations at 40 px, then both at 96 px.
            await p.Item3.EvaluateAsync("""
                (a) => {
                  const d = document.createElement("div"); d.id = "ic-sheet";
                  const row = (keys, n) => '<p>' + keys.map(k => '<span title="' + k + '">' + Icons.svg(k, n) + '</span>').join(" ") + '</p>';
                  d.innerHTML = row(a.icons, 40) + row(a.combos, 40) + row(a.icons, 96) + row(a.combos, 96);
                  document.body.appendChild(d);
                }
                """, new { icons = NewIcons, combos = NewCombos });
            await p.Item3.Locator("#ic-sheet").ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"iconen-nieuw-{mode}.png") });
        }
        finally { await CloseAsync(p); }
    }

    private static double[] Rect(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();
    private static bool Apart(double[] a, double[] b, double gap) =>
        a[2] + gap <= b[0] || b[2] + gap <= a[0] || a[3] + gap <= b[1] || b[3] + gap <= a[1];
}
