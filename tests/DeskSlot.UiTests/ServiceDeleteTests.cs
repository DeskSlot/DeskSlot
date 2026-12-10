using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// Deleting a service on the tab Diensten, in Edge with the real admin.js and a simulated server: the button
/// only in the block "Niet actief", the dialog of the app (role alertdialog, BE3) with the numbers and the reminder to export, the button
/// off until the typed name is right, Escape closes and changes nothing, and after deleting the service is gone from the list.
/// </summary>
public class ServiceDeleteTests : UiTest
{
    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private static string Svc(int id, string name, string subtitle, bool active, int future) =>
        $$"""{"id":{{id}},"name":"{{name}}","subtitle":"{{subtitle}}","icon":"laptop","description":"","instructions":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":{{(active ? "true" : "false")}},"futureReservations":{{future}},"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""}""";

    private const string Counts = """{"reservations":7,"cancelled":2,"attended":3,"noShow":1,"unregistered":1,"pastBooked":0,"calendarRows":5,"calendarPending":0,"reminders":4,"invitations":1,"holds":0,"accessRules":1,"personalExceptions":2}""";

    [Fact]
    public async Task The_button_is_only_on_inactive_services_and_the_panel_asks_the_exact_name()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Wwwroot();
        var deleted = false;
        var posts = new List<(string Path, string Body)>();
        var errors = new List<string>();
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await (await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1300, Height = 1000 } })).NewPageAsync();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                if (method == "POST") lock (posts) posts.Add((path, route.Request.PostData ?? ""));
                var list = "[" + string.Join(",", new[] { Svc(1, "Laptop vervangen", "2024", true, 3) }
                    .Concat(deleted ? [] : [Svc(2, "Laptop vervangen", "2022", false, 0)])
                    .Append(Svc(3, "Telefoon vervangen", "2021", false, 2))) + "]";
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (401, "{}"),
                    ("GET", "/api/admin/services") => (200, list),
                    ("POST", "/api/admin/services/2/delete/check") => (200, """{"label":"Laptop vervangen (2022)","allowed":true,"refusal":null,"message":null,"future":0,"counts":""" + Counts + "}"),
                    ("POST", "/api/admin/services/3/delete/check") => (200, """{"label":"Telefoon vervangen (2021)","allowed":false,"refusal":"FutureReservations","message":"Deze dienst heeft nog 2 toekomstige afspraken. Een dienst met toekomstige afspraken kan niet worden verwijderd; annuleer of verzet die afspraken eerst.","future":2,"counts":""" + Counts + "}"),
                    ("POST", "/api/admin/services/2/delete") => (200, """{"message":"De dienst Laptop vervangen (2022) is verwijderd."}"""),
                    _ => (200, "{}")
                };
                if (method == "POST" && path == "/api/admin/services/2/delete") deleted = true;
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
        await page.EvaluateAsync("""async () => { st.me = { name: "Beheerder", role: "Admin", mustChangePassword: false, source: "local" }; st.inactiveOpen = true; await act("tab", "services"); }""");
        await page.WaitForSelectorAsync("#svc-inactive");

        // Only in the block "Niet actief": the active service has no button.
        Assert.Equal(0, await page.Locator("#svc-del-1").CountAsync());
        Assert.Equal(2, await page.Locator("#svc-inactive button[data-a=delsvc]").CountAsync());
        Assert.Equal(0, await page.Locator("button[data-a=delsvc]:not(#svc-inactive button)").CountAsync());

        // Refused (future appointments): only the reason and a close button, in the dialog of the app (BE3).
        const string D = AppDialogs.Open;
        await page.ClickAsync("#svc-del-3");
        await page.WaitForSelectorAsync($"{D}[role=alertdialog]");
        Assert.Contains("nog 2 toekomstige afspraken", await page.InnerTextAsync(D));
        Assert.Equal(0, await page.Locator($"{D} input").CountAsync());
        Assert.Equal(["Sluiten"], await AppDialogs.ButtonsAsync(page));
        await page.Keyboard.PressAsync("Escape");
        await page.Locator("dialog.app-dialog").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await page.WaitForFunctionAsync("() => document.activeElement.id === 'svc-del-3'");

        // Allowed: the numbers, the export and the calendar; the focus in the field; the button off until the name is right.
        await page.ClickAsync("#svc-del-2");
        await page.WaitForSelectorAsync($"{D} input");
        Assert.Equal("Dienst verwijderen: Laptop vervangen (2022)", await page.InnerTextAsync($"{D} h2"));
        var text = await page.InnerTextAsync(D);
        Assert.Contains("Met deze dienst verdwijnen 7 afspraken uit het verleden (geannuleerd 2, verschenen 3, niet verschenen 1, niet geregistreerd 1, voorbij zonder registratie 0)", text);
        Assert.Contains("Overzicht en export", text);
        Assert.Contains("agenda van de balie", text);
        Assert.Contains("Typ ter bevestiging de naam van de dienst zoals in de lijst: Laptop vervangen (2022)", text);
        Assert.True(await page.EvaluateAsync<bool>($"() => document.activeElement === document.querySelector('{D} input')"));
        var ok = $"{D} [data-dialog=ok]";
        Assert.True(await page.IsDisabledAsync(ok));
        await page.FillAsync($"{D} input", "Laptop vervangen (2024)");   // the active twin: wrong
        Assert.True(await page.IsDisabledAsync(ok));
        await page.FillAsync($"{D} input", "Laptop vervangen");
        Assert.True(await page.IsDisabledAsync(ok));

        // Escape closes and changes nothing.
        await page.Keyboard.PressAsync("Escape");
        await page.Locator("dialog.app-dialog").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        Assert.DoesNotContain(posts, p => p.Path == "/api/admin/services/2/delete");
        Assert.Equal(2, await page.Locator("#svc-inactive button[data-a=delsvc]").CountAsync());

        // The right name: deleted, and gone from the list.
        await page.ClickAsync("#svc-del-2");
        await page.WaitForSelectorAsync($"{D} input");
        await page.FillAsync($"{D} input", "Laptop vervangen (2022)");
        Assert.False(await page.IsDisabledAsync(ok));
        await page.ClickAsync(ok);
        await page.WaitForSelectorAsync(".note:has-text('De dienst Laptop vervangen (2022) is verwijderd.')");
        Assert.Equal(0, await page.Locator("#svc-del-2").CountAsync());
        Assert.Equal(0, await page.Locator("dialog.app-dialog").CountAsync());
        var sent = JsonNode.Parse(posts.Single(p => p.Path == "/api/admin/services/2/delete").Body)!;
        Assert.Equal("Laptop vervangen (2022)", (string?)sent["name"]);
        Assert.Empty(errors);
    }
}
