using System.Text.Json;
using Microsoft.Playwright;
using DeskSlot.Core;

namespace DeskSlot.UiTests;

/// <summary>
/// The page "Gegevensoverzicht" in Edge, with the real content from DataInventory and
/// simulated answers of the server: headings, the tab only for admins, the print button, and the print layout (no
/// header, tabs or buttons; readable from a dark screen). Screenshots and a PDF of the print view go to bin\...\screenshots.
/// </summary>
public class PrivacyPageTests : UiTest
{
    private static readonly string Inventory = JsonSerializer.Serialize(
        DataInventory.Build(InventoryValues.Standard with { RetentionMonths = 18 }), JsonSerializerOptions.Web);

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

    private static async Task<(IPlaywright, IBrowser, IPage)> OpenAsync(string role, ColorScheme scheme)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ColorScheme = scheme, ViewportSize = new() { Width = 1100, Height = 900 } });
        var page = await context.NewPageAsync();
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/"))
            {
                var (status, body) = path switch
                {
                    "/api/auth/me" => (401, "{}"),
                    "/api/admin/privacy" => (200, Inventory),
                    "/api/desk/day" => (200, """{"date":"2026-10-30","closed":false,"services":[],"lines":[],"grid":null}"""),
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
        await page.WaitForFunctionAsync("() => typeof act === 'function'");
        await page.WaitForSelectorAsync("#p");
        // The print dialog cannot be tested; the button only has to call window.print.
        await page.EvaluateAsync("() => { window.__printed = 0; window.print = () => { window.__printed++; }; }");
        await page.EvaluateAsync("""role => { st.me = { name: "Proef", role, mustChangePassword: false, source: "local" }; st.tab = role === "Desk" ? "day" : "audit"; st.audit = []; render(); }""", role);
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    [Fact]
    public async Task An_admin_sees_the_page_with_headings_and_the_values_of_the_settings()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("Admin", ColorScheme.Light);
        var page = p.Item3;
        try
        {
            await page.ClickAsync("[data-a=tab][data-v=privacy]");
            await page.WaitForSelectorAsync(".privacy h1");
            Assert.Equal(DataInventory.Title, (await page.InnerTextAsync(".privacy h1")).Trim());
            Assert.Equal(DataInventory.Processings.Count, await page.Locator(".priv-proc h3").CountAsync());
            Assert.True(await page.Locator(".privacy h2").CountAsync() >= 6);
            // Every processing is a region named by its heading.
            Assert.Equal(DataInventory.Processings.Count, await page.Locator(".priv-proc[aria-labelledby]").CountAsync());
            var text = await page.InnerTextAsync(".privacy");
            Assert.Contains("18 maanden", text);
            Assert.Contains("afwijkend van de standaard (12 maanden)", text);
            Assert.DoesNotContain("@", text);
            Assert.DoesNotContain("{", text);

            // The print button with the keyboard, in the toolbar.
            Assert.Equal(["Afdrukken"], await page.Locator("[role=toolbar] button").AllTextContentsAsync());
            await page.FocusAsync("[data-a=print]");
            await page.Keyboard.PressAsync("Enter");
            Assert.Equal(1, await page.EvaluateAsync<int>("() => window.__printed"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), "gegevensoverzicht-scherm.png") });
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task A_desk_user_does_not_see_the_tab()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("Desk", ColorScheme.Light);
        try
        {
            await p.Item3.WaitForSelectorAsync("#admin-nav");
            Assert.Equal(0, await p.Item3.Locator("[data-a=tab][data-v=privacy]").CountAsync());
            // Afspraken and Rapporten.
            Assert.Equal(2, await p.Item3.Locator("[data-a=tab]").CountAsync());
            Assert.Equal(1, await p.Item3.Locator("[data-a=tab][data-v=reports]").CountAsync());
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData("licht")]
    [InlineData("donker")]
    public async Task The_print_layout_has_no_menus_and_dark_text_on_white(string mode)
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("Admin", mode == "donker" ? ColorScheme.Dark : ColorScheme.Light);
        var page = p.Item3;
        try
        {
            await page.ClickAsync("[data-a=tab][data-v=privacy]");
            await page.WaitForSelectorAsync(".privacy h1");
            await page.EmulateMediaAsync(new() { Media = Media.Print });
            foreach (var hidden in new[] { "header", ".admin-side", ".noprint" })
                Assert.Equal("none", await page.EvalOnSelectorAsync<string>(hidden, "e => getComputedStyle(e).display"));
            Assert.Equal("avoid", await page.EvalOnSelectorAsync<string>(".priv-proc", "e => getComputedStyle(e).breakInside"));
            // Dark text (the light value of --tx) on a white page, also when the screen is dark.
            Assert.Equal("rgb(27, 36, 48)", await page.EvalOnSelectorAsync<string>(".priv-dl dd", "e => getComputedStyle(e).color"));
            // The page background is the light --bg (browsers leave backgrounds out of a print by default anyway).
            Assert.Equal("rgb(244, 247, 251)", await page.EvalOnSelectorAsync<string>("body", "e => getComputedStyle(e).backgroundColor"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots(), $"gegevensoverzicht-print-{mode}.png"), FullPage = true });
            await page.PdfAsync(new() { Path = Path.Combine(Shots(), $"gegevensoverzicht-print-{mode}.pdf"), Format = "A4" });
        }
        finally { await CloseAsync(p); }
    }

    /// <summary>The printable width of A4 with the default margins of Edge (about 10 mm on each side) at 96 dpi.</summary>
    private const int PrintableWidth = 718;

    [Theory]
    [InlineData("licht")]
    [InlineData("donker")]
    public async Task Every_table_fits_within_the_printable_width_border_included(string mode)
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync("Admin", mode == "donker" ? ColorScheme.Dark : ColorScheme.Light);
        var page = p.Item3;
        try
        {
            await page.ClickAsync("[data-a=tab][data-v=privacy]");
            await page.WaitForSelectorAsync(".privacy h1");
            await page.EmulateMediaAsync(new() { Media = Media.Print });
            await page.SetViewportSizeAsync(PrintableWidth, 1000);
            // Separate borders (a collapsed border lies half outside the table and fell off the page), and every table
            // and cell, border included, within the width of the page.
            var bad = await page.EvaluateAsync<string[]>("""
                () => {
                  const width = document.documentElement.clientWidth, out = [];
                  document.querySelectorAll("table").forEach((t, i) => {
                    const r = t.getBoundingClientRect();
                    if (getComputedStyle(t).borderCollapse !== "separate") out.push(`tabel ${i + 1}: randen samengevoegd (collapse)`);
                    if (r.left < 0 || r.right > width) out.push(`tabel ${i + 1}: ${r.left}-${r.right} px, pagina ${width} px`);
                    t.querySelectorAll("th,td").forEach(c => { if (c.getBoundingClientRect().right > r.right + 0.01) out.push(`tabel ${i + 1}: cel buiten de tabel`); });
                    if (t.scrollWidth > t.clientWidth + 1) out.push(`tabel ${i + 1}: inhoud breder dan de tabel`);
                  });
                  if (document.documentElement.scrollWidth > width) out.push(`pagina ${document.documentElement.scrollWidth} px breed`);
                  return out;
                }
                """);
            Assert.True(bad.Length == 0, string.Join("\n", bad));
            // With the default margins of the browser, for checking by eye.
            await page.PdfAsync(new() { Path = Path.Combine(Shots(), $"gegevensoverzicht-marge-{mode}.pdf"), Format = "A4",
                Margin = new() { Top = "10mm", Bottom = "10mm", Left = "10mm", Right = "10mm" } });
        }
        finally { await CloseAsync(p); }
    }
}
