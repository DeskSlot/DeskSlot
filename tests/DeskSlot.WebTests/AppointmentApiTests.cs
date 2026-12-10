using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// The text of the appointment through the API: the default text on the tab Agenda en e-mail (the web
/// address is on the page Instellingen, see AppUrlSettingsApiTests), the text of a service, the instructions as edited text, the preview with its own policy and limit,
/// the audit lines without the text, and the HTML that goes into the outbox.
/// </summary>
[Collection(WebCollection.Name)]
public class AppointmentApiTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    private const string Address = AdminSession.Address;

    public AppointmentApiTests(DevelopmentApp app) => _app = app;

    // One admin session per app: logging in has a limit per address (10 per minute).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DevelopmentApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "sjabloonbeheer"));

    private static object Calendar(string? text, string? url) => new
    {
        enabled = false, kind = "ExchangeOnPremises", serviceUrl = "", mailbox = "", kerberosOnly = true, allowedDomains = Array.Empty<string>(),
        location = "", category = "Reservering Servicedesk", confirmEnable = false, appointmentText = text, appUrl = url
    };

    private static object Service(string name, string instructions, string appointmentText) => new
    {
        name, subtitle = "", icon = "laptop", description = "", instructions, appointmentText, slotMinutes = 25, visibleFrom = (string?)null,
        visibleUntil = (string?)null, changeDeadlineHours = 24, reminderDays = 1, active = true
    };

    private async Task<List<AuditEntry>> Audit()
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).Select(a => a.Shown()).ToList();
    }

    private static async Task<JsonObject> Json(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    [Fact]
    public async Task The_default_text_is_saved_cleaned_and_audited_without_the_text_and_a_web_address_there_is_ignored()
    {
        var admin = await Admin();
        const string secretWords = "Een geheime zin in de standaardtekst";
        var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar",
            Calendar($"<p>{secretWords} voor {{naam}}</p><script>alert(1)</script>", "https://DeskSlot.Example.nl"), Address)));
        var settings = r["settings"]!;
        Assert.Equal($"<p>{secretWords} voor {{naam}}</p>", (string)settings["appointmentText"]!);
        Assert.Equal(AppointmentTexts.DefaultTemplate, (string)settings["defaultTemplate"]!);

        var line = (await Audit()).Last(a => a.Action == AuditTexts.CalendarChangedText);
        Assert.Contains(AuditTexts.CalendarAppointmentText, line.Details);
        Assert.DoesNotContain(secretWords, line.Details);

        // The calendar API ignores a web address (even a wrong one); it is not stored and not audited here.
        Assert.Equal("", (string)settings["appUrl"]!);
        Assert.DoesNotContain("webadres", line.Details);
        r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar", Calendar(null, "https://10.1.2.3/"), Address)));
        Assert.Equal("", (string)r["settings"]!["appUrl"]!);
        Assert.Equal($"<p>{secretWords} voor {{naam}}</p>", (string)r["settings"]!["appointmentText"]!);   // a request without the text keeps it
        await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar", Calendar("", ""), Address));
    }

    [Fact]
    public async Task The_text_of_a_service_and_its_instructions_are_cleaned_and_audited_without_the_text()
    {
        var admin = await Admin();
        var created = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/services",
            Service("Sjabloondienst", "<p>Neem <strong>je pas</strong> mee</p><img src=x onerror=alert(1)><a href=\"javascript:alert(1)\">x</a>", "<p>Eigen tekst {naam}</p><script>x</script>"), Address)));
        var id = (int)created["id"]!;
        Assert.Equal("<p>Neem <strong>je pas</strong> mee</p>x", (string)created["instructions"]!);
        Assert.Equal("<p>Eigen tekst {naam}</p>", (string)created["appointmentText"]!);

        var changed = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, $"/api/admin/services/{id}",
            Service("Sjabloondienst", "<p>Neem je pas mee</p>", "<p>Andere geheime tekst</p>"), Address)));
        var line = (await Audit()).Last(a => a.Action == AuditTexts.ServiceTextsChangedText);
        Assert.Equal("Sjabloondienst: instructies, tekst van de afspraak", line.Details);
        Assert.DoesNotContain(await Audit(), a => a.Details.Contains("geheime tekst"));

        // The booking screen gets the cleaned HTML.
        var tiles = await UserBooking.Tiles(_app.CreateClient(), "SJABLOON");
        var tile = tiles.AsArray().Single(t => (int)t!["id"]! == id)!;
        Assert.Equal("<p>Neem je pas mee</p>", (string)tile["instructions"]!);

        // Too long visible text: a Dutch message.
        var tooLong = await admin.SendAsync(Limits.Request(HttpMethod.Put, $"/api/admin/services/{id}",
            Service("Sjabloondienst", "<p>" + new string('a', 1001) + "</p>", ""), Address));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("De instructies mogen maximaal 1000 tekens hebben.", await tooLong.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_preview_is_built_by_the_server_and_shown_with_its_own_strict_policy()
    {
        var admin = await Admin();
        await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");   // The saved address of the page Instellingen
        var r = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new
        {
            serviceText = "<p>Hallo {naam}, je komt voor {dienst} op {datum} om {tijd}. {link}</p><p>{instructies}</p>",
            instructions = "<ul><li>laptop</li></ul>", serviceName = "Laptop vervangen", serviceSubtitle = "Uitgifte 2021"
        }, Address)));
        var url = (string)r["url"]!;
        Assert.StartsWith("/api/admin/calendar/preview/", url);

        var page = await admin.SendAsync(Limits.Request(HttpMethod.Get, url, address: Address));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType!.MediaType);
        // The site policy and the preview policy have the same header name; the preview has exactly one,
        // the preview policy (with both, the browser would apply both and block the iframe and the inline styles).
        Assert.Equal(ContentSecurity.PreviewPolicy, Assert.Single(page.Headers.GetValues("Content-Security-Policy")));
        Assert.NotEqual(ContentSecurity.Policy, ContentSecurity.PreviewPolicy);
        Assert.False(page.Headers.Contains("Content-Security-Policy-Report-Only"));
        Assert.Single(page.Headers, h => h.Key.StartsWith("Content-Security-Policy", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("SAMEORIGIN", page.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-store", page.Headers.CacheControl!.ToString());
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Hallo " + AppointmentTexts.PreviewName + ", je komt voor Laptop vervangen (Uitgifte 2021) op ", html);
        Assert.Contains("<li>laptop</li>", html);
        // The link is there with its text and style, but without an address: a click in the preview does nothing.
        Assert.Contains(">" + AppointmentTexts.LinkText + "</a>", html);
        Assert.DoesNotContain("href=", html);
        Assert.Contains("max-width:600px", html);

        // The default text and the example instructions when the screen sends nothing else.
        var standard = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address)));
        var standardHtml = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)standard["url"]!, address: Address))).Content.ReadAsStringAsync();
        // The standard text starts with {aanhef}; the test data have the first name Jan.
        Assert.Contains("Beste " + AppointmentTexts.PreviewGivenName + ", je hebt een afspraak voor " + AppointmentTexts.PreviewService, standardHtml);
        Assert.DoesNotContain(AppointmentTexts.PreviewName, standardHtml);

        // An own text with {naam} keeps the whole name (an own, saved text is never changed).
        var own = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { serviceText = "<p>Beste {naam}, tot dan.</p>" }, Address)));
        var ownHtml = await (await admin.SendAsync(Limits.Request(HttpMethod.Get, (string)own["url"]!, address: Address))).Content.ReadAsStringAsync();
        Assert.Contains("Beste " + AppointmentTexts.PreviewName + ", tot dan.", ownHtml);

        // An unknown id gives nothing.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar/preview/" + Guid.NewGuid(), address: Address))).StatusCode);

        // A web address in the request is ignored; the preview uses the saved one, and says so when it is empty.
        var ignored = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { appUrl = "http://anders.example.nl/" }, Address)));
        Assert.Null((string?)ignored["note"]);
        await AppUrlSetting.SetAsync(_app, "");
        var empty = await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { appUrl = "https://deskslot.example.nl/" }, Address)));
        Assert.Equal(AppointmentTexts.NoAppUrl, (string?)empty["note"]);
    }

    [Fact]
    public async Task Only_admins_reach_the_preview_with_the_csrf_header_and_another_admin_cannot_open_it()
    {
        var admin = await Admin();
        var url = (string)(await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address))))["url"]!;

        var anonymous = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Limits.Request(HttpMethod.Get, url, address: Address))).StatusCode);
        // A user of the booking screen has no admin session: refused as well.
        var user = Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address, sam: "GEBRUIKER");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(user)).StatusCode);

        var desk = await Desk.LoginAsync(_app, "sjabloonbalie", Roles.Desk);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Get, url, address: Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar", Calendar("<p>x</p>", ""), Address))).StatusCode);

        var other = await AdminSession.LoginAsync(_app, "sjabloonander");
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(Limits.Request(HttpMethod.Get, url, address: Address))).StatusCode);

        var noHeader = new HttpRequestMessage(HttpMethod.Post, "/api/admin/calendar/preview") { Content = JsonContent.Create(new { }) };
        noHeader.Headers.Add(AppFactory.ClientAddressHeader, Address);
        var refused = await admin.SendAsync(noHeader);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains(CsrfProtection.ErrorCode, await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public void A_preview_is_kept_ten_minutes_for_its_owner_only()
    {
        var clock = new TestClock();
        var previews = new AppointmentPreviews(clock);
        var id = previews.Add("admin:een", "<p>x</p>");
        Assert.NotNull(previews.Get(id, "admin:een"));
        Assert.Null(previews.Get(id, "admin:twee"));
        clock.Now += AppointmentPreviews.KeepFor;
        Assert.Null(previews.Get(id, "admin:een"));   // expired at the moment itself: the endpoint gives the expired page
    }

    // The colours and the font of the mail frame, read by the app from its tokens.css.
    private MailColors Colors => ((MailFrameProvider)_app.Services.GetRequiredService<IMailFrameProvider>()).Colors;

    [Fact]
    public async Task An_expired_or_unknown_preview_gives_a_small_page_with_the_preview_policy_and_tells_nothing_more()
    {
        // The frame asks again at every redraw; after 10 minutes the answer must still be allowed in the
        // frame (the preview policy and SAMEORIGIN, not frame-ancestors 'none'), with a plain sentence.
        var admin = await Admin();
        var url = (string)(await Json(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address))))["url"]!;
        var unknown = await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar/preview/" + Guid.NewGuid(), address: Address));
        var ofOther = await (await AdminSession.LoginAsync(_app, "verlopen-ander")).SendAsync(Limits.Request(HttpMethod.Get, url, address: Address));

        foreach (var r in new[] { unknown, ofOther })
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("text/html", r.Content.Headers.ContentType!.MediaType);
            Assert.Equal(ContentSecurity.PreviewPolicy, Assert.Single(r.Headers.GetValues("Content-Security-Policy")));
            Assert.False(r.Headers.Contains("Content-Security-Policy-Report-Only"));
            Assert.Equal("SAMEORIGIN", r.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("no-store", r.Headers.CacheControl!.ToString());
            Assert.Equal(AppointmentPreview.ExpiredPage(Colors), await r.Content.ReadAsStringAsync());
        }
        var page = AppointmentPreview.ExpiredPage(Colors);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(AppointmentTexts.PreviewExpired), page);
        Assert.DoesNotContain("<script", page);
        Assert.DoesNotContain("<link", page);
        Assert.DoesNotContain("url(", page);
        // The font and colours of the text of the mail frame, from the real tokens.css,
        // not the default font of the browser; only inline styles (the preview policy allows nothing else).
        Assert.NotNull(Colors.Font);
        Assert.Contains("font-family:" + Colors.Font, page);
        Assert.Contains("color:" + Colors.Text, page);
        Assert.Contains("background-color:" + Colors.Card, page);
        Assert.DoesNotContain("<style", page);
    }

    [Fact]
    public async Task An_appointment_in_the_outbox_gets_the_html_text_with_the_frame_of_the_app()
    {
        var admin = await Admin();
        await Json(await admin.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/calendar", Calendar("", null), Address)));
        await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var serviceId = (int)(await UserBooking.Tiles(client, "HTMLTEKST"))[0]!["id"]!;
        var id = await UserBooking.Book(client, serviceId, "HTMLTEKST", lastDay: true);

        // The real frame provider (tokens.css and the organisation name) with a calendar that only records.
        var calendar = new RecordingCalendar();
        var options = await _app.Services.GetRequiredService<ICalendarOptionsProvider>().GetAsync();
        options.Enabled = true; options.ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx"; options.Mailbox = "balie@voorbeeld.nl";
        options.AllowedDomains = new() { "voorbeeld.nl" };
        var outbox = new CalendarOutbox(_app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>(), calendar, new StaticCalendarOptions(options),
            _app.Services.GetRequiredService<IAppUrlProvider>(), _app.Services.GetRequiredService<ISchedulingOptionsProvider>(), TimeProvider.System, frame: _app.Services.GetRequiredService<IMailFrameProvider>());
        await outbox.RunOnceAsync();

        var data = calendar.Created.Single(d => d.ReservationId == id);
        var colors = ((MailFrameProvider)_app.Services.GetRequiredService<IMailFrameProvider>()).Colors;
        Assert.StartsWith("<!DOCTYPE html>", data.Body);
        Assert.Contains("background-color:" + colors.Accent, data.Body);
        Assert.Contains("href=\"https://deskslot.example.nl/\"", data.Body);
        Assert.Contains("Wil je de afspraak wijzigen of annuleren? Gebruik deze link: ", data.Body);
        await AppUrlSetting.SetAsync(_app, "");
    }

    [Fact]
    public async Task The_preview_has_its_own_limit_per_admin()
    {
        var admin = await AdminSession.LoginAsync(_app, "sjabloonlimiet");
        for (var i = 0; i < RateLimits.AppointmentPreviewsPerAdmin; i++)
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address))).StatusCode);
        await Limits.AssertTooMany(await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/preview", new { }, Address)));
    }

    private sealed class RecordingCalendar : ICalendarService
    {
        public List<AppointmentData> Created { get; } = new();
        public Task<CalendarResult> CreateAsync(AppointmentData data, CancellationToken ct)
        {
            Created.Add(data);
            return Task.FromResult(CalendarResult.Done(new CalendarItemRef("item-" + Created.Count, "v1")));
        }
        public Task<CalendarResult> UpdateAsync(CalendarItemRef item, AppointmentData data, CancellationToken ct) => Task.FromResult(CalendarResult.Done(item));
        public Task<CalendarResult> CancelAsync(CalendarItemRef item, bool notifyAttendee, CancellationToken ct) => Task.FromResult(CalendarResult.Done());
        public Task<CalendarResult> FindByReservationAsync(Guid reservationId, DateTime aroundUtc, CancellationToken ct) => Task.FromResult(new CalendarResult(CalendarOutcome.NotFound));
    }
}
