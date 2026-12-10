using Microsoft.Playwright;
using DeskSlot.Core;

namespace DeskSlot.UiTests;

/// <summary>
/// Base of every screen test: after each test, DisposeAsync fails the test if a browser context made with
/// <see cref="Ui.NewContextAsync"/> saw a CSP violation. xUnit makes a new instance per test, so each test has its own list.
/// </summary>
public abstract class UiTest : IAsyncLifetime
{
    private readonly List<string> _violations = new();

    // Set in the constructor (synchronous), so the test method and the static helpers it calls see this test's list.
    protected UiTest() => Ui.Current.Value = _violations;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        string[] seen;
        lock (_violations) seen = _violations.ToArray();
        if (seen.Length > 0)
            throw new Xunit.Sdk.XunitException("CSP-schending in de browser (het afgedwongen beleid van de app):\n  " + string.Join("\n  ", seen));
        return Task.CompletedTask;
    }
}

/// <summary>The shared setup of the screen tests: the enforced policy of the app and a listener for CSP violations.</summary>
public static class Ui
{
    /// <summary>The answer of /api/services: the tiles with what the TOPdesk filter did (here: nothing).</summary>
    public static string TileList(string tiles, bool filtered = false, bool showAllLink = false, bool all = false, bool nothingFits = false, bool applied = false) =>
        $"{{\"tiles\":{tiles},\"applied\":{(applied ? "true" : "false")},\"filtered\":{(filtered ? "true" : "false")},\"showAllLink\":{(showAllLink ? "true" : "false")},\"all\":{(all ? "true" : "false")},\"nothingFits\":{(nothingFits ? "true" : "false")}}}";

    internal static readonly AsyncLocal<List<string>?> Current = new();

    private const string Binding = "__deskslot_csp_violation";

    // Registered before any script of the page (also in frames); each violation goes straight to the test.
    private const string Listener = """
        document.addEventListener("securitypolicyviolation", e => {
          try {
            window.__deskslot_csp_violation([e.violatedDirective, "geblokkeerd " + (e.blockedURI || "?"),
              (e.sourceFile || "") + ":" + e.lineNumber + ":" + e.columnNumber, "voorbeeld " + (e.sample || ""), "pagina " + location.pathname].join(" | "));
          } catch (x) { }
        }, true);
        """;

    /// <summary>
    /// The favicon of the pages: the server builds it from icons.js and tokens.css, so a simulated server
    /// that serves files from wwwroot has no file for it. Serves the real icon; false for any other address. Without it
    /// the browser logs a 404, which fails a test that counts console errors.
    /// </summary>
    public static async Task<bool> TryFaviconAsync(IRoute route, string wwwroot)
    {
        if (new Uri(route.Request.Url).AbsolutePath != Favicon.Path) return false;
        var svg = Favicon.Build(File.ReadAllText(Path.Combine(wwwroot, "js", "icons.js")), File.ReadAllText(Path.Combine(wwwroot, "css", "tokens.css")));
        await route.FulfillAsync(new() { Status = 200, ContentType = Favicon.ContentType, Body = svg ?? "" });
        return true;
    }

    /// <summary>The headers for a served file: an HTML page gets exactly the policy of the app (ContentSecurity.Policy).</summary>
    public static Dictionary<string, string> Headers(string type) =>
        type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
            ? new() { [ContentSecurity.HeaderName] = ContentSecurity.Policy }
            : new();

    /// <summary>A browser context with the CSP listener; a violation fails the current test (UiTest).</summary>
    public static async Task<IBrowserContext> NewContextAsync(IBrowser browser, BrowserNewContextOptions? options = null)
    {
        var list = Current.Value ?? throw new InvalidOperationException("Een schermtest moet van UiTest afleiden, anders worden CSP-schendingen niet gezien.");
        var context = await browser.NewContextAsync(options);
        await context.ExposeBindingAsync(Binding, (BindingSource _, string text) => { lock (list) list.Add(text); });
        await context.AddInitScriptAsync(Listener);
        return context;
    }

    /// <summary>
    /// The violations of the current test so far, removed from its list: for a test that expects certain violations and
    /// checks them itself (the paste test). Everything that comes after still fails the test.
    /// </summary>
    public static string[] TakeViolations()
    {
        var list = Current.Value ?? throw new InvalidOperationException("Geen UiTest.");
        lock (list) { var all = list.ToArray(); list.Clear(); return all; }
    }

    /// <summary>A page in its own context with the CSP listener (instead of browser.NewPageAsync).</summary>
    public static async Task<IPage> NewPageAsync(IBrowser browser, BrowserNewContextOptions? options = null) =>
        await (await NewContextAsync(browser, options)).NewPageAsync();
}
