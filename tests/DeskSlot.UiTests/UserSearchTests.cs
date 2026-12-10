using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// Searching on the tab Gebruikers and for a personal exception sends the text in the body of a POST,
/// never in the address (the address lands in the log files of IIS). Edge with simulated answers of the server.
/// </summary>
public class UserSearchTests : UiTest
{
    private const string Users = """{"total":1,"max":200,"organizations":["Organisatie A"],"departments":["AB/CD"],"users":[{"id":"u1","name":"Proef Persoon","username":"pp","email":"proef@voorbeeld.nl","organization":"Organisatie A","department":"AB/CD","role":"User","blocked":false,"firstLogin":"2026-10-01 08:00 UTC","lastLogin":"2026-10-30 08:00 UTC","identities":1}]}""";
    private const string Access = """{"allowedOrganizations":[],"knownOrganizations":["Organisatie A"],"departmentSeparator":"/"}""";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    /// <summary>The list Rol has the names of ROLE_LABELS, "Alle rollen" first; a choice is sent with the
    /// other filters in the body when searching; the hint about local accounts is there.</summary>
    [Fact]
    public async Task The_role_filter_lists_the_roles_and_sends_the_choice_with_the_other_filters()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        var requests = new List<(string Method, string Url, string Body)>();
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await Ui.NewPageAsync(browser);
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var url = new Uri(route.Request.Url);
            if (url.AbsolutePath.StartsWith("/api/"))
            {
                lock (requests) requests.Add((route.Request.Method, route.Request.Url, route.Request.PostData ?? ""));
                var (status, body) = url.AbsolutePath switch
                {
                    "/api/auth/me" => (401, "{}"),
                    "/api/admin/users/search" => (200, Users),
                    "/api/admin/access" => (200, Access),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = Path.Combine(root, url.AbsolutePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForFunctionAsync("() => typeof act === 'function'");
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync("""async () => { st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; st.audit = []; st.tab = "audit"; render(); await act("tab", "users"); }""");
        await page.WaitForSelectorAsync("#u-r");

        Assert.Equal("Rol", (await page.Locator("label[for='u-r']").InnerTextAsync()).Trim());
        var options = await page.EvalOnSelectorAllAsync<string[]>("#u-r option", "os => os.map(o => o.value + '=' + o.textContent)");
        Assert.Equal(new[] { "=Alle rollen", "Admin=Beheerder", "Desk=Baliemedewerker", "User=Gebruiker" }, options);
        Assert.Equal("", await page.InputValueAsync("#u-r"));
        Assert.Contains("Lokale accounts (de noodtoegang) staan niet in deze lijst", await page.InnerTextAsync("#app"));
        // Opening the tab sends no role filter (all users).
        Assert.Equal("", (string?)JsonNode.Parse(requests.Last(r => new Uri(r.Url).AbsolutePath == "/api/admin/users/search").Body)!["role"]);

        await page.SelectOptionAsync("#u-o", "Organisatie A");
        await page.SelectOptionAsync("#u-r", "Desk");
        await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a='usersearch']"), r => r.Url.EndsWith("/api/admin/users/search"));
        var last = JsonNode.Parse(requests.Last(r => new Uri(r.Url).AbsolutePath == "/api/admin/users/search").Body)!;
        Assert.Equal("Desk", (string?)last["role"]);
        Assert.Equal("Organisatie A", (string?)last["organization"]);
        await page.WaitForSelectorAsync("#u-r");
        Assert.Equal("Desk", await page.InputValueAsync("#u-r"));   // the choice stays after the new list

        await page.SelectOptionAsync("#u-r", "");
        await page.RunAndWaitForResponseAsync(() => page.ClickAsync("[data-a='usersearch']"), r => r.Url.EndsWith("/api/admin/users/search"));
        Assert.Equal("", (string?)JsonNode.Parse(requests.Last(r => new Uri(r.Url).AbsolutePath == "/api/admin/users/search").Body)!["role"]);
    }

    [Fact]
    public async Task The_search_text_goes_in_the_body_and_never_in_the_address()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        var requests = new List<(string Method, string Url, string Body)>();
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await Ui.NewPageAsync(browser);
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var url = new Uri(route.Request.Url);
            if (url.AbsolutePath.StartsWith("/api/"))
            {
                lock (requests) requests.Add((route.Request.Method, route.Request.Url, route.Request.PostData ?? ""));
                var (status, body) = url.AbsolutePath switch
                {
                    "/api/auth/me" => (401, "{}"),
                    "/api/admin/users/search" => (200, Users),
                    "/api/admin/access" => (200, Access),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = Path.Combine(root, url.AbsolutePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForFunctionAsync("() => typeof act === 'function'");
        await page.WaitForSelectorAsync("#p");
        await page.EvaluateAsync("""async () => { st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; st.audit = []; st.tab = "audit"; render(); await act("tab", "users"); }""");
        await page.WaitForSelectorAsync("#u-q");

        await page.FillAsync("#u-q", "Proef Persoon");
        await page.PressAsync("#u-q", "Enter");
        await page.WaitForTimeoutAsync(300);

        var searches = requests.Where(r => new Uri(r.Url).AbsolutePath == "/api/admin/users/search").ToList();
        Assert.True(searches.Count >= 2, $"{searches.Count} zoekopdrachten");   // opening the tab, then Enter
        var last = searches[^1];
        Assert.Equal("POST", last.Method);
        Assert.Equal("Proef Persoon", (string?)JsonNode.Parse(last.Body)!["q"]);
        // Nowhere in any address: not the name, not a query string on the search.
        Assert.DoesNotContain(requests, r => Uri.UnescapeDataString(r.Url).Contains("Proef", StringComparison.OrdinalIgnoreCase));
        Assert.All(searches, s => Assert.Equal("", new Uri(s.Url).Query));
    }
}
