using Microsoft.Playwright;

namespace DeskSlot.Screenshots;

/// <summary>One picture: the file name (English, like all names in the code) and the handbook that uses it (D, E).</summary>
public sealed record Shot(string File, string? Handbook);

/// <summary>A part of a picture, in pixels of the picture.</summary>
public sealed record Crop(int X, int Y, int Width, int Height);

/// <summary>
/// The list of pictures, in a fixed order: the user page first (Jan books his laptop), then the desk, then the admin.
/// The order matters: a booking or "Niet verschenen" changes what later pictures show, the same in every run.
/// Names: &lt;part&gt;-&lt;screen&gt;-&lt;width&gt;-&lt;light|dark&gt;.png.
/// </summary>
public sealed class Shots(IBrowser browser, string baseUrl, string outDir, Func<Task> beforeAuditLog, Func<Task> afterBooking)
{
    private readonly List<Shot> _made = new();
    private string? _only;

    private const int Phone = 390, Laptop = 1366, Wide = 1920;

    /// <summary>The largest picture in docs/images: it fits on a page of A4 in the PDF of a handbook.</summary>
    public const int MaxHandbookWidth = 1366, MaxHandbookHeight = 1100;

    /// <summary>
    /// For the handbooks only the part a reader must see (the whole picture stays in artifacts/screenshots): pictures of
    /// a whole page are up to 4536 pixels high and do not fit on A4. A picture without a crop goes to docs/images as it is.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, Crop> HandbookCrops = new Dictionary<string, Crop>
    {
        ["desk-day-1366-light.png"] = new(0, 0, 1200, 1100),
        ["desk-reports-1366-light.png"] = new(240, 62, 960, 840),
        ["admin-service-general-1366-light.png"] = new(0, 0, 1366, 1100),
        ["admin-service-access-1366-light.png"] = new(780, 490, 586, 1100),
        ["admin-service-icon-1366-light.png"] = new(0, 0, 522, 1100),
        ["admin-export-1366-light.png"] = new(240, 160, 980, 1100),
        ["admin-reminders-1366-light.png"] = new(250, 170, 960, 1100),
        ["admin-auditlog-1366-light.png"] = new(250, 80, 960, 1100),
        ["admin-rules-1366-light.png"] = new(0, 0, 1366, 1100),
        ["admin-users-1366-light.png"] = new(0, 0, 1366, 1100)
    };

    public async Task<IReadOnlyList<Shot>> RunAllAsync(string? only)
    {
        _only = only;
        try
        {
            await UserPageAsync();
            await DeskAsync();
            await AdminAsync();
        }
        catch (Exception e) when (e is TimeoutException or PlaywrightException)
        {
            throw new InvalidOperationException($"Mislukt na {(_made.Count > 0 ? _made[^1].File : "het begin")}: {e.Message}", e);
        }
        return _made;
    }

    private bool Wanted(params string[] names) => _only is null || names.Any(n => n.Contains(_only, StringComparison.OrdinalIgnoreCase));

    // ---------------- the user page ----------------

    private async Task UserPageAsync()
    {
        if (Wanted("user-signin-390-light"))
        {
            // The choice screen as in production: only "Aanmelden met SSO" (Development would add "Lokaal aanmelden").
            var page = await NewPageAsync(Phone, 844, dark: false, user: false);
            await ProductionSignInAsync(page);
            await GoUserAsync(page);
            await page.WaitForSelectorAsync("a.btn, button.btn");
            await TakeAsync(page, "user-signin-390-light", null);
            await page.Context.CloseAsync();
        }
        foreach (var (w, h, dark) in new[] { (Phone, 844, false), (Phone, 844, true), (Laptop, 768, false) })
        {
            var name = $"user-tiles-{w}-{(dark ? "dark" : "light")}";
            if (!Wanted(name)) continue;
            var page = await NewPageAsync(w, h, dark, user: true);
            await GoUserAsync(page);
            await TakeAsync(page, name, null, full: true);
            await page.Context.CloseAsync();
        }
        if (Wanted("user-calendar", "user-times", "user-summary", "user-confirmation", "user-existing"))
        {
            var page = await NewPageAsync(Phone, 844, dark: false, user: true);
            await GoUserAsync(page);
            await ClickAsync(page, ".tile[data-a=svc] >> nth=0");
            await page.WaitForSelectorAsync(".d.on");
            await TakeAsync(page, "user-calendar-390-light", null, full: true);
            await ClickAsync(page, ".d.on >> nth=0");
            await page.WaitForSelectorAsync(".slot");
            await TakeAsync(page, "user-times-390-light", null, full: true);
            await ClickAsync(page, ".slot >> nth=2");
            await page.WaitForSelectorAsync("[data-a=yes]");
            await page.WaitForSelectorAsync("#hold-left");
            await TakeAsync(page, "user-summary-390-light", null, full: true);
            await ClickAsync(page, "[data-a=yes]");
            await page.WaitForSelectorAsync(".box.ok");
            await afterBooking();   // the new appointment as processed in the calendar queue (no worker runs here)
            await TakeAsync(page, "user-confirmation-390-light", null, full: true);
            await ClickAsync(page, ".row [data-a=tiles]");
            await page.WaitForSelectorAsync(".tiles-home");
            // A tile with an appointment shows it, with Wijzigen and Annuleren.
            await ClickAsync(page, ".tile[data-a=svc] >> nth=1");
            await page.WaitForSelectorAsync("button.back[data-a=tiles]");
            await TakeAsync(page, "user-existing-390-light", null, full: true);
            await page.Context.CloseAsync();
        }
    }

    // ---------------- the desk (a local account with the role Baliemedewerker) ----------------

    private async Task DeskAsync()
    {
        if (Wanted("desk-login-1366-light"))
        {
            var page = await NewPageAsync(Laptop, 768, dark: false, user: false);
            await ProductionSignInAsync(page);
            await page.GotoAsync($"{baseUrl}/admin/");
            await page.WaitForSelectorAsync("#u");
            await TakeAsync(page, "desk-login-1366-light", "D, E");
            await page.Context.CloseAsync();
        }
        foreach (var dark in new[] { false, true })
        {
            var name = $"desk-day-1366-{(dark ? "dark" : "light")}";
            if (!Wanted(name)) continue;
            var page = await AdminPageAsync(ShowcaseData.DeskUser, Laptop, 768, dark);
            await TakeAsync(page, name, dark ? null : "E", full: true);
            await page.Context.CloseAsync();
        }
        if (Wanted("desk-cancel", "desk-reports", "desk-noshow", "desk-password"))
        {
            var page = await AdminPageAsync(ShowcaseData.DeskUser, Laptop, 768, dark: false);
            // Annuleren door de balie: the dialog with the reason; Escape closes it without cancelling.
            await ClickAsync(page, "[data-a=daycancel] >> nth=3");
            await page.WaitForSelectorAsync("dialog[open]");
            await page.Locator("dialog[open] input, dialog[open] textarea").First.FillAsync("De balie is deze middag gesloten door een storing.");
            await TakeAsync(page, "desk-cancel-1366-light", "E");
            await page.Keyboard.PressAsync("Escape");
            await page.WaitForSelectorAsync("dialog[open]", new() { State = WaitForSelectorState.Detached });

            await GoAsync(page, "reports");
            await TakeAsync(page, "desk-reports-1366-light", "E", full: true);

            // Niet verschenen, then the question "Opnieuw uitnodigen?" (Escape: no invitation).
            await GoAsync(page, "day");
            await ClickAsync(page, "tr:has-text('Kees Smit') [data-a=att][data-v$='|NoShow']");
            await page.WaitForSelectorAsync("dialog[open]");
            await TakeAsync(page, "desk-noshow-1366-light", "E");
            await page.Keyboard.PressAsync("Escape");
            await page.WaitForSelectorAsync("dialog[open]", new() { State = WaitForSelectorState.Detached });

            await ClickAsync(page, "#pw-open");
            await page.WaitForSelectorAsync("input[type=password]");
            await TakeAsync(page, "desk-password-1366-light", "D, E");
            await page.Context.CloseAsync();
        }
    }

    // ---------------- the admin ----------------

    private async Task AdminAsync()
    {
        var pages = new (string Name, string Nav, string? Sub, string? Handbook)[]
        {
            ("admin-day-1366-light", "day", null, null),
            ("admin-export-1366-light", "bookings", null, "D"),
            ("admin-services-1366-light", "services", null, "D"),
            ("admin-rules-1366-light", "rules", null, "D"),
            ("admin-announcement-1366-light", "startPage", "startPage:announcement", "D"),
            ("admin-settings-1366-light", "settings", "settings:general", null),
            ("admin-reminders-1366-light", "calendar", "calendar:reminders", "D"),
            ("admin-auditlog-1366-light", "audit", null, "D"),
            ("admin-privacy-1366-light", "privacy", null, null),
            // For the site and handbook D: the day report, only the screen (last, so it changes no other picture).
            ("admin-dayreport-1366-light", "calendar", "calendar:dayreport", "D"),
            // For the site: alerts by e-mail, only the screen.
            ("admin-alerts-1366-light", "calendar", "calendar:alerts", null)
        };
        if (pages.Any(p => Wanted(p.Name)))
        {
            var page = await AdminPageAsync(ShowcaseData.AdminUser, Laptop, 768, dark: false);
            foreach (var p in pages.Where(p => Wanted(p.Name)))
            {
                if (p.Nav == "audit") await beforeAuditLog();
                await GoAsync(page, p.Nav);
                if (p.Sub != null) await ClickAsync(page, $"[data-sub='{p.Sub}']");
                // The picture of Mededeling with an announcement that is on (the banner of the user page is not in it).
                await TakeAsync(page, p.Name, p.Handbook, full: p.Nav != "privacy" && p.Sub is not ("calendar:dayreport" or "calendar:alerts"));
            }
            await page.Context.CloseAsync();
        }
        if (Wanted("admin-service-general", "admin-service-access", "admin-service-icon", "admin-users"))
        {
            var page = await AdminPageAsync(ShowcaseData.AdminUser, Laptop, 768, dark: false);
            await GoAsync(page, "services");
            await OpenServiceAsync(page, 0);
            await TakeAsync(page, "admin-service-general-1366-light", "D", full: true);
            // Nieuwe medewerker, with the rule "Organisatie is een van Organisatie A, Organisatie B".
            await ClickAsync(page, "#svc-panel [data-a=cancelsvc]");
            await OpenServiceAsync(page, 3);
            await ClickAsync(page, "[data-sub='svc:access']");
            await page.WaitForSelectorAsync("#acc-editor");
            await TakeAsync(page, "admin-service-access-1366-light", "D", full: true);
            // The icon picker of Laptop en telefoon vervangen: a combination of two icons.
            await ClickAsync(page, "#svc-panel [data-a=cancelsvc]");
            await OpenServiceAsync(page, 2);
            await TakeAsync(page, "admin-service-icon-1366-light", "D", element: "#s-icon-box");
            await ClickAsync(page, "#svc-panel [data-a=cancelsvc]");

            await GoAsync(page, "users");
            await ClickAsync(page, "[data-a=useropen] >> nth=1");
            await page.WaitForSelectorAsync("#user-panel");
            await TakeAsync(page, "admin-users-1366-light", "D", full: true);
            await page.Context.CloseAsync();
        }
        if (Wanted("admin-campaign-"))
        {
            // The campaign: its sending, its participants (all, and who did not respond) and a new preview.
            var page = await AdminPageAsync(ShowcaseData.AdminUser, Laptop, 768, dark: false);
            await GoAsync(page, "campaigns");
            await ClickAsync(page, "[data-a=cmpopen]:has-text('Vervanging laptops 2022')");
            await ClickAsync(page, "[data-sub='campaign:sending']");
            await page.WaitForSelectorAsync("#cm-counts");
            await TakeAsync(page, "admin-campaign-sending-1366-light", null, full: true);
            await ClickAsync(page, "[data-sub='campaign:participants']");
            await page.WaitForSelectorAsync("#cm-parts");
            await TakeAsync(page, "admin-campaign-participants-1366-light", null, full: true);
            await page.SelectOptionAsync("#cm-pstate", "NoResponse");
            await page.WaitForSelectorAsync("#cm-parts-total:text-is('2 deelnemers gevonden.')");
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await TakeAsync(page, "admin-campaign-noresponse-1366-light", null, full: true);
            // Voorbeeld reads TOPdesk again with the rules of the tiles; nothing is sent and nothing is stored.
            await ClickAsync(page, "[data-sub='campaign:preview']");
            await ClickAsync(page, "[data-a=cmppreview]");
            await page.WaitForSelectorAsync("#cmp-forecast", new() { Timeout = 60_000 });
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await TakeAsync(page, "admin-campaign-preview-1366-light", null, full: true);
            await page.Context.CloseAsync();
        }
        foreach (var (w, dark) in new[] { (Wide, false), (Laptop, true) })
        {
            var name = $"admin-service-general-{w}-{(dark ? "dark" : "light")}";
            if (!Wanted(name)) continue;
            var page = await AdminPageAsync(ShowcaseData.AdminUser, w, w == Wide ? 1080 : 768, dark);
            await GoAsync(page, "services");
            await OpenServiceAsync(page, 0);
            await TakeAsync(page, name, null);
            await page.Context.CloseAsync();
        }
    }

    // ---------------- helpers ----------------

    private async Task<IPage> NewPageAsync(int width, int height, bool dark, bool user)
    {
        CspWatch.ThrowIfAny("de vorige afbeelding");
        var context = await browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = height }, Locale = "nl-NL", TimezoneId = ShowcaseData.TimeZone,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        if (user)
            await context.AddCookiesAsync(new[] { new Cookie { Name = ShowcaseUserProvider.Cookie, Value = ShowcaseData.Jan.Id, Url = baseUrl } });
        await CspWatch.AttachAsync(context);
        var page = await context.NewPageAsync();
        // The browser has the same fixed moment as the server (the calendar, the countdown of the held time).
        await page.Clock.SetFixedTimeAsync(ShowcaseData.Now.UtcDateTime);
        return page;
    }

    /// <summary>The answer of /api/sign-in-options as in production with SSO on: only "Aanmelden met SSO".</summary>
    private static Task ProductionSignInAsync(IPage page) =>
        page.RouteAsync("**/api/sign-in-options", r => r.FulfillAsync(new()
        {
            Status = 200, ContentType = "application/json",
            Body = """{"ssoSignedIn":false,"ssoAdminUrl":"/sso/login?returnUrl=%2Fadmin%2F","sso":true,"ssoUrl":"/sso/login?returnUrl=%2F","local":false,"signedOut":false,"signedOutNote":null}"""
        }));

    /// <summary>
    /// The block Versie (Instellingen, tab Algemeen) shows the commit of the build and the .NET runtime of this pc: they
    /// change with every commit and every update of .NET. In the pictures they are fixed (ShowcaseData.Version); the
    /// rest of the answer of the server stays as it is. The pictures are taken on 127.0.0.1, while in them the admin uses
    /// the web address of the app itself; so the warning about another host name is left out as well.
    /// </summary>
    private static Task FixedVersionAsync(IPage page) =>
        page.RouteAsync("**/api/admin/settings", async route =>
        {
            if (route.Request.Method != "GET") { await route.FallbackAsync(); return; }
            var response = await route.FetchAsync();
            var json = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
            if (json["version"] is System.Text.Json.Nodes.JsonObject v)
            {
                v["app"] = ShowcaseData.Version; v["commit"] = ShowcaseData.Commit; v["runtime"] = ShowcaseData.Runtime;
            }
            if (json is System.Text.Json.Nodes.JsonObject o) o["appUrlWarning"] = null;
            await route.FulfillAsync(new() { Response = response, Body = json.ToJsonString() });
        });

    private async Task GoUserAsync(IPage page)
    {
        await page.GotoAsync($"{baseUrl}/");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    }

    private async Task<IPage> AdminPageAsync(string username, int width, int height, bool dark)
    {
        var page = await NewPageAsync(width, height, dark, user: false);
        await FixedVersionAsync(page);
        await page.GotoAsync($"{baseUrl}/admin/");
        await page.FillAsync("#u", username);
        await page.FillAsync("#p", ShowcaseData.Password);
        await page.ClickAsync("[data-a=login]");
        await page.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached });
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        return page;
    }

    private static async Task GoAsync(IPage page, string id)
    {
        await page.ClickAsync($".nav-item[data-v={id}]");
        await page.WaitForSelectorAsync($".nav-item[data-v={id}][aria-current=page]", new() { State = WaitForSelectorState.Attached });
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    }

    private static async Task OpenServiceAsync(IPage page, int index)
    {
        await ClickAsync(page, $"[data-a=editsvc] >> nth={index}");
        await page.WaitForSelectorAsync("#svc-panel");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    }

    private static async Task ClickAsync(IPage page, string selector)
    {
        await page.ClickAsync(selector);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
    }

    private async Task TakeAsync(IPage page, string name, string? handbook, bool full = false, string? element = null)
    {
        if (!Wanted(name)) return;
        // Nothing has the focus ring of the last click (it would differ from what a reader sees when opening the page).
        await page.EvaluateAsync("() => document.activeElement && document.activeElement !== document.body && !document.querySelector('dialog[open]') && document.activeElement.blur()");
        var file = Path.Combine(outDir, name + ".png");
        if (element != null)
            await page.Locator(element).ScreenshotAsync(new() { Path = file, Animations = ScreenshotAnimations.Disabled, Caret = ScreenshotCaret.Hide });
        else
            await page.ScreenshotAsync(new() { Path = file, FullPage = full, Animations = ScreenshotAnimations.Disabled, Caret = ScreenshotCaret.Hide });
        _made.Add(new Shot(name + ".png", handbook));
        Console.WriteLine($"Gemaakt: {name}.png");
    }
}
