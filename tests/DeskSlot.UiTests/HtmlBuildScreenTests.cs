using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// Values from the server never become HTML. A link to the app itself only takes a path of the app
/// (localUrl): an address with another scheme (javascript:) or another host (//host) becomes "#". A name, subtitle or
/// label with markup stays text. With the files from wwwroot and a fake server; HtmlBuildTests checks the code itself.
/// </summary>
public class HtmlBuildScreenTests : UiTest
{
    private const string Payload = "<img src=x onerror=\"window.__xss=1\">\"><script>window.__xss=2</script>";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    /// <summary>Opens a page with a fake server: answers maps an API path to its JSON (missing = 401 for the session, else {}).</summary>
    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page, List<string> Errors)> OpenAsync(string path, Dictionary<string, string?> answers)
    {
        var root = Wwwroot();
        var errors = new List<string>();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1000, Height = 900 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var p = new Uri(route.Request.Url).AbsolutePath;
            if (p.StartsWith("/api/"))
            {
                var (status, body) = p == "/api/announcement" ? (204, "")
                    : answers.TryGetValue(p, out var a) ? (a is null ? (401, "{}") : (200, a)) : (200, "{}");
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = p == "/" ? Path.Combine(root, "index.html") : Path.Combine(root, p.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test" + path);
        return (pw, browser, page, errors);
    }

    public static IEnumerable<object[]> Addresses() =>
    [
        ["/sso/login?returnUrl=%2Fadmin%2F", "/sso/login?returnUrl=%2Fadmin%2F"],
        ["javascript:window.__xss=3", "#"],
        ["//voorbeeld.nl/sso", "#"],
        ["/\\voorbeeld.nl/sso", "#"],
        ["https://voorbeeld.nl/sso", "#"],
    ];

    [Theory]
    [MemberData(nameof(Addresses))]
    public async Task The_sso_button_of_admin_only_takes_a_path_of_the_app(string address, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("/admin/index.html", new()
        {
            ["/api/auth/me"] = null,
            ["/api/sign-in-options"] = $$"""{"sso":true,"ssoAdminUrl":{{Json(address)}},"local":true}"""
        });
        try
        {
            await p.Page.WaitForSelectorAsync("a.btn");
            Assert.Equal(expected, await p.Page.GetAttributeAsync("a.btn", "href"));
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Theory]
    [InlineData("javascript:window.__xss=3")]
    [InlineData("//voorbeeld.nl/sso")]
    public async Task The_sso_button_of_the_user_page_only_takes_a_path_of_the_app(string address)
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("/", new()
        {
            ["/api/me"] = null,
            ["/api/sign-in-options"] = $$"""{"sso":true,"ssoUrl":{{Json(address)}},"local":false}"""
        });
        try
        {
            await p.Page.WaitForSelectorAsync("a.btn");
            Assert.Equal("#", await p.Page.GetAttributeAsync("a.btn", "href"));
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task A_tile_with_markup_in_its_name_shows_the_markup_as_text()
    {
        if (!OperatingSystem.IsWindows()) return;
        var tiles = $$"""[{"id":1,"name":{{Json(Payload)}},"subtitle":{{Json(Payload)}},"icon":"laptop","instructions":"","noAccess":null,"assets":[]}]""";
        var p = await OpenAsync("/", new()
        {
            ["/api/me"] = """{"name":"Testgebruiker","sam":"USER1","source":"dev"}""",
            ["/api/start-page"] = """{"title":"Afspraak maken","subtitle":"","body":""}""",
            ["/api/services"] = Ui.TileList(tiles, applied: false, filtered: false),
            ["/api/my-reservations"] = "[]"
        });
        try
        {
            await p.Page.WaitForSelectorAsync("button.tile");
            Assert.Contains("<img src=x", await p.Page.InnerTextAsync("button.tile"));
            Assert.Equal(0, await p.Page.Locator("button.tile img, main script, img[src='x']").CountAsync());
            Assert.Null(await p.Page.EvaluateAsync<int?>("() => window.__xss"));
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }
}
