using System.Collections.Concurrent;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>
/// The organisation name (tab Instellingen) and the colours of tokens.css for the frame of the appointment text.
/// The colours are read once (the file only changes with an update); the name is read fresh.
/// </summary>
public sealed class MailFrameProvider : IMailFrameProvider
{
    private readonly PortalSettings _portal;
    public MailColors Colors { get; }

    public MailFrameProvider(IWebHostEnvironment env, PortalSettings portal)
    {
        _portal = portal;
        var file = env.WebRootFileProvider.GetFileInfo("css/tokens.css");
        var text = "";
        if (file.Exists) { using var s = file.CreateReadStream(); using var r = new StreamReader(s); text = r.ReadToEnd(); }
        Colors = MailColors.FromTokens(text);
    }

    public async Task<MailFrame> GetAsync() => new((await _portal.GetAsync()).OrganizationName, Colors);
}

/// <summary>
/// Previews of the appointment text, kept for a short time in memory, so the admin screen can show them in an iframe
/// from this site with its own strict policy (no scripts, no connections). Only the admin who asked can open one.
/// </summary>
public sealed class AppointmentPreviews
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(10);
    public const int MaxKept = 200;
    private readonly ConcurrentDictionary<Guid, (string Owner, string Html, DateTime ExpiresUtc)> _items = new();
    private readonly TimeProvider _time;

    public AppointmentPreviews(TimeProvider time) => _time = time;

    public Guid Add(string owner, string html)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var (key, item) in _items) if (item.ExpiresUtc <= now) _items.TryRemove(key, out _);
        foreach (var key in _items.OrderBy(i => i.Value.ExpiresUtc).Take(Math.Max(0, _items.Count - MaxKept + 1)).Select(i => i.Key).ToList())
            _items.TryRemove(key, out _);
        var id = Guid.NewGuid();
        // Links in a preview do nothing: both previews (appointment and reminder) come here.
        _items[id] = (owner, AppointmentPreview.InertLinks(html), now + KeepFor);
        return id;
    }

    public string? Get(Guid id, string owner) =>
        _items.TryGetValue(id, out var item) && item.Owner == owner && item.ExpiresUtc > _time.GetUtcNow().UtcDateTime ? item.Html : null;
}

/// <summary>
/// Request of a preview. Null fields: the saved value (default text) or the example (service and instructions). The
/// service form sends its own text and instructions; the tab Agenda en e-mail the default text. The web address is
/// always the saved one of the page Instellingen (a field appUrl in the request is ignored).
/// </summary>
public record AppointmentPreviewRequest(string? ServiceText, string? DefaultText, string? Instructions,
    string? ServiceName, string? ServiceSubtitle);

public static class AppointmentApi
{
    public const string PreviewPath = "/calendar/preview";

    public static void Map(RouteGroupBuilder admin)
    {
        // Builds the text with the same code as a real appointment, with test data. Admins only (the /api/admin group).
        admin.MapPost(PreviewPath, async (AppointmentPreviewRequest req, ClaimsPrincipal user, CalendarSettings settings,
            IMailFrameProvider frames, ISchedulingOptionsProvider scheduling, TimeProvider time, AppointmentPreviews previews, IAppUrlProvider appUrls) =>
        {
            var saved = await settings.GetAsync();
            var options = saved.Copy();
            if (req.DefaultText is not null) options.AppointmentText = RichText.Clean(req.DefaultText);
            var service = new Service
            {
                Name = string.IsNullOrWhiteSpace(req.ServiceName) ? AppointmentTexts.PreviewService : req.ServiceName.Trim(),
                Subtitle = (req.ServiceSubtitle ?? "").Trim(),
                Instructions = req.Instructions is null ? AppointmentTexts.PreviewInstructions : RichText.Clean(req.Instructions),
                AppointmentText = RichText.Clean(req.ServiceText)
            };
            var errors = new List<string>();
            errors.AddRange(RichTextLimits.Check(options.AppointmentText, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, AppointmentTexts.TextTooLong, AppointmentTexts.TextHtmlTooLong));
            errors.AddRange(RichTextLimits.Check(service.AppointmentText, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, AppointmentTexts.TextTooLong, AppointmentTexts.TextHtmlTooLong));
            errors.AddRange(RichTextLimits.Check(service.Instructions, ServiceTexts.MaxInstructions, ServiceTexts.MaxInstructionsHtml, ServiceTexts.InstructionsTooLong, ServiceTexts.InstructionsHtmlTooLong));
            if (service.Name.Length > 80 || service.Subtitle.Length > 120) errors.Add(AppointmentTexts.PreviewNameTooLong);
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            var appUrl = await appUrls.GetAppUrlAsync();

            var zoneId = scheduling.Current.TimeZoneId;
            var start = AppointmentPreview.Start(time.GetUtcNow().UtcDateTime, zoneId);
            var reservation = new Reservation { Id = Guid.Empty, Name = AppointmentTexts.PreviewName, StartUtc = start, EndUtc = start.AddMinutes(25), Assets = BookedAssets.Serialize(BookedAssetTexts.Preview) };
            var data = CalendarAppointment.Build(reservation, service, zoneId, options, appUrl, await frames.GetAsync(), AppointmentTexts.PreviewGivenName);
            var id = previews.Add(UserSession.AdminKey(user), data.Body);
            // Without a web address the sentence with the link is left out; say so above the preview.
            return Results.Ok(new { url = "/api/admin" + PreviewPath + "/" + id.ToString("D"), note = appUrl.Length == 0 ? AppointmentTexts.NoAppUrl : null });
        }).Limit(RateLimits.AppointmentPreview);

        // The preview itself, shown in a sandboxed iframe: its own policy instead of the one of the site (inline styles
        // only, nothing else may load or run), and framing by this site only.
        admin.MapGet(PreviewPath + "/{id:guid}", async (Guid id, ClaimsPrincipal user, HttpContext c, AppointmentPreviews previews, IMailFrameProvider frame) =>
        {
            var html = previews.Get(id, UserSession.AdminKey(user));
            // Replaces the policy of the site (same header name), so only the preview policy applies.
            c.Response.Headers[ContentSecurity.HeaderName] = ContentSecurity.PreviewPolicy;
            c.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
            // Expired, unknown or of another admin: the frame redraws with every action of the screen and
            // asks again (the answer is no-store), so after 10 minutes it gets a small page with the same policy instead of
            // a 404 with frame-ancestors 'none' that the browser blocks. The same answer in all three cases, so it never
            // tells whether a preview existed.
            // In the font and colours of the text of the mail frame.
            if (html is null) return Results.Content(AppointmentPreview.ExpiredPage((await frame.GetAsync()).Colors), "text/html; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            return Results.Content(html, "text/html; charset=utf-8");
        });
    }
}
