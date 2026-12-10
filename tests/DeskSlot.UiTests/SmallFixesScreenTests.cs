using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// Small texts in Edge, with the real admin.js and without a running app: the note at the personal
/// exceptions, the note on the tab Afspraken for a day older than a year and the label of the description of
/// a service. The functions of admin.js are called with a prepared state; the server is not involved.
/// </summary>
public class SmallFixesScreenTests : UiTest
{
    private const string NoRules = "Deze dienst heeft geen regels; iedereen heeft al toegang.";
    private const string Retention = "Het dagoverzicht en de PDF tonen hooguit een jaar terug; oudere afspraken staan op de tab Overzicht en export.";

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync()
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await Ui.NewPageAsync(browser);
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path.StartsWith("/api/")) { await route.FulfillAsync(new() { Status = path == "/api/auth/me" ? 401 : 200, ContentType = "application/json", Body = "{}" }); return; }
            var f = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForFunctionAsync("() => typeof personalHtml === 'function' && typeof dayHtml === 'function'");
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    [Fact]
    public async Task TG_the_note_appears_only_for_Altijd_toelaten_on_a_service_without_rules()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync();
        try
        {
            Task<string> Html(string access, string items, string form) => p.Page.EvaluateAsync<string>($$"""
                () => {
                  st.edit = { id: 1, access: {{access}} };
                  st.px = { items: {{items}}, limits: { max: 200, remark: 200 } };
                  st.pxForm = {{form}};
                  return personalHtml();
                }
                """);
            const string none = "{ allow: [], exclude: [] }";
            const string rules = "{ allow: [{ conditions: [{ attribute: 'organization', operator: 'is', values: ['A'] }] }], exclude: [] }";
            const string item = "{ id: 1, kind: 'KIND', name: 'Jan Voorbeeld', email: 'jan@example.nl', organization: 'A', linked: true, remark: 'proef', endDate: null, expired: false, createdBy: 'beheer', created: '2026-11-02' }";
            string allowItem = "[" + item.Replace("KIND", "allow") + "]", denyItem = "[" + item.Replace("KIND", "deny") + "]";
            const string allowForm = "{ id: 0, userId: null, email: null, label: '', query: '', kind: 'allow', remark: '', endDate: '' }";

            Assert.Contains(NoRules, await Html(none, allowItem, "null"));        // an existing "Altijd toelaten"
            Assert.Contains(NoRules, await Html(none, "[]", allowForm));          // a new one being made
            Assert.DoesNotContain(NoRules, await Html(rules, allowItem, "null")); // with rules it does matter
            Assert.DoesNotContain(NoRules, await Html(none, denyItem, "null"));   // "Altijd weigeren" does something
            Assert.DoesNotContain(NoRules, await Html(none, "[]", "null"));       // nothing to explain
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task M20_a_day_older_than_a_year_shows_the_note_and_not_that_there_are_no_appointments()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync();
        try
        {
            Task<string> Html(bool outside, string? note) => p.Page.EvaluateAsync<string>("""
                ([outside, note]) => {
                  st.dayFilter = [];
                  st.day = { date: "2025-10-03", label: "vrijdag 3 oktober 2025", today: "2026-11-02", tomorrow: "2026-11-03", nextWorkday: "2026-11-03",
                    outsideRetention: outside, retentionNote: note, closed: false, closedReason: "", empty: true, filtered: false,
                    maxAppointments: 1000, services: [], shown: [], entries: [] };
                  return dayHtml();
                }
                """, new object?[] { outside, note });
            var old = await Html(true, Retention);
            Assert.Contains(Retention, old);
            Assert.DoesNotContain("Er zijn geen afspraken op deze dag.", old);
            var nearly = await Html(false, Retention);                  // within the year, but nearly: note and the normal text
            Assert.Contains(Retention, nearly);
            Assert.Contains("Er zijn geen afspraken op deze dag.", nearly);
            Assert.DoesNotContain(Retention, await Html(false, null));
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task P20_the_description_is_labelled_as_only_for_admins()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = await OpenAsync();
        try
        {
            var html = await p.Page.EvaluateAsync<string>("""
                () => {
                  st.edit = { id: 0, name: "", subtitle: "", icon: "laptop", description: "", instructions: "", appointmentText: "", slotMinutes: 25, changeDeadlineHours: 24, reminderDays: 1,
                    visibleFrom: null, visibleUntil: null, active: true, showWithoutAccess: false, access: { allow: [], exclude: [] } };
                  return serviceFormHtml();
                }
                """);
            Assert.Contains("<label for=\"s-description\">Omschrijving (alleen zichtbaar voor beheerders)</label>", html);
            Assert.DoesNotContain("komt in de agenda-afspraak", html);
        }
        finally { await CloseAsync(p); }
    }
}
